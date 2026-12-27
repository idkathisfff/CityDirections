using System;
using System.Collections.Generic;
using Game.Common;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace CityDirections
{
    // A private request uses only read access to a game-owned graph. No PathOwner
    // component is created, and no simulation-owned result or random seed is consumed.
    internal sealed partial class TripQuery : IDisposable
    {
        readonly PathfindQueueSystem queue;
        readonly NetInitializeSystem netInit;
        readonly TransportLineSystem lines;
        readonly TimeSystem time;
        readonly Network network;
        readonly List<Work> batch = new List<Work>();
        Targets start, end;
        int mode;
        TransitPreferences filters = new TransitPreferences();
        string filteredReason;
        int readyOffset;
        bool alternatives, primaryOnly;
        internal bool StationApproach { get; private set; }
        bool retriedApproach;
        internal bool Busy => batch.Count != 0 || LoadingTheory;
        internal readonly List<Itinerary> Routes = new List<Itinerary>();
        internal string Notice = "";
        internal Pin Start => start?.Pin;
        internal Pin End => end?.Pin;

        sealed class Work : IDisposable
        {
            public PathfindAction Action;
            public JobHandle Handle;
            public bool Allocated;
            public DirectRide Direct;
            public bool SameAccess;
            public void Dispose()
            {
                if (!Allocated) return;
                Handle.Complete();
                Action.Dispose();
                Allocated = false;
            }
        }

        public TripQuery(World world, Network network)
        {
            queue = world.GetOrCreateSystemManaged<PathfindQueueSystem>();
            netInit = world.GetOrCreateSystemManaged<NetInitializeSystem>();
            lines = world.GetOrCreateSystemManaged<TransportLineSystem>();
            time = world.GetOrCreateSystemManaged<TimeSystem>();
            this.network = network;
        }

        internal NativePathfindData ReadGraph()
        {
            var graph = queue.GetDataContainer(out var writer);
            writer.Complete();
            return graph;
        }

        internal static PathfindParameters Parameters(int mode, float timeOfDay)
        {
            bool car = mode == RouteLogic.Drive;
            float maxSpeed = car ? DriveTiming.MaxGameSpeed : mode == RouteLogic.Cycle ? 6.4f : 1.4f;
            var methods = car ? PathMethod.Road | PathMethod.MediumRoad :
                mode == RouteLogic.Cycle ? PathMethod.Bicycle | PathMethod.BicycleParking | PathMethod.Pedestrian : PathMethod.Pedestrian;
            if (mode == RouteLogic.Transit) methods |= PathMethod.Boarding |
                Game.Routes.RouteUtils.GetPublicTransportMethods(timeOfDay);
            return new PathfindParameters {
                m_Methods = methods, m_MaxSpeed = new float2(maxSpeed),
                m_WalkSpeed = new float2(1.4f),
                m_MaxCost = 1000000f, m_MaxResultCount = 1,
                m_VehicleTypes = car || mode == RouteLogic.Cycle ? CarTypes.PersonalCar : CarTypes.None,
                m_Weights = new PathfindWeights(1f, 1f, .05f, .1f),
                m_PathfindFlags = PathfindFlags.Stable,
                m_IgnoredRules = car ? RuleFlags.ForbidHeavyTraffic | RuleFlags.ForbidSlowTraffic |
                    RuleFlags.AvoidBicycles : mode == RouteLogic.Cycle ? VehicleUtils.GetIgnoredPathfindRulesBicycleDefaults() : default
            };
        }

        void Schedule(Targets a, Targets b,DirectRide direct=null,bool idealWalk=false,bool freeFlow=false)
        {
            var parameters = Parameters(direct==null&&!idealWalk?mode:RouteLogic.Walk, time.normalizedTime);
            if(freeFlow||idealWalk)parameters.m_PathfindFlags|=PathfindFlags.IgnoreFlow;
            var w = new Work{Direct=direct};
            batch.Add(w);
            if((direct!=null||idealWalk) && SameAccess(a,b)){w.SameAccess=true;return;}
            w.Action = new PathfindAction(a.Lanes.Count, b.Lanes.Count, Allocator.Persistent,
                parameters, SetupTargetType.CurrentLocation, SetupTargetType.CurrentLocation);
            w.Allocated = true;
            ref var data = ref w.Action.data;
            // These lists already have their final length after construction.
            for (int i = 0; i < a.Lanes.Count; i++) data.m_StartTargets[i] = a.Lanes[i];
            for (int i = 0; i < b.Lanes.Count; i++) data.m_EndTargets[i] = b.Lanes[i];
            var graph = queue.GetDataContainer(out var writer);
            lines.GetMaxTransportSpeed(out var passenger, out var cargo);
            var job = new PathfindJobs.PathfindJob {
                m_PathfindData = graph,
                m_PathfindHeuristicData = netInit.GetHeuristicData(),
                m_MaxPassengerTransportSpeed = passenger,
                m_MaxCargoTransportSpeed = cargo,
                m_RandomSeed = default(RandomSeed),
                m_Action = w.Action
            };
            w.Handle = job.Schedule(writer);
            queue.AddDataReader(w.Handle);
        }

        public void StartSearch(Pin a, Pin b, int selectedMode, bool firstOnly = false,
            TransitPreferences preferences=null,int readyIn=0)
        {
            Reset();
            mode = selectedMode;
            if(mode==RouteLogic.Transit){
                if(preferences!=null)filters=preferences.Copy();
                readyOffset=math.max(0,readyIn);
            }
            primaryOnly = firstOnly;
            if (!firstOnly) network.Refresh();
            if (mode==RouteLogic.Transit) network.Transit.Refresh(!firstOnly);
            var graph = ReadGraph();
            if (!graph.IsCreated || graph.Size == 0) {
                Notice = "The city network is still loading. Try again in a moment.";
                return;
            }
            start = network.Resolve(a, mode, graph);
            end = network.Resolve(b, mode, graph);
            if(mode==RouteLogic.Transit && start!=null && end!=null)
                StationApproach=(a.Stop!=Entity.Null && start.Pin.Edge!=Entity.Null) ||
                    (b.Stop!=Entity.Null && end.Pin.Edge!=Entity.Null);
            if (start == null || end == null) {
                string where = start == null ? "starting point" : "destination";
                string lane = mode == RouteLogic.Drive ? "public road" : mode == RouteLogic.Cycle ? "cycle access" : "footpath";
                Notice = "No " + lane + " at the " + where + ". Move that pin closer to a usable street.";
                return;
            }
            if (math.distance(start.Pin.Position, end.Pin.Position) < 3f) {
                Notice = "The pins are in the same place. Pick another destination.";
                return;
            }
            Schedule(start, end);
        }

        static bool Read(Work work, List<PathfindPath> path, ref float meters, ref float seconds, ref PathMethod used)
        {
            if(work.SameAccess)return true;
            work.Handle.Complete();
            var data = work.Action.readOnlyData;
            if (data.m_Result.Length == 0 || data.m_Path.Length == 0) return false;
            var result = data.m_Result[0];
            if (result.m_Distance < 0 || result.m_Duration < 0 || result.m_ErrorCode != ErrorCode.None ||
                !math.isfinite(result.m_Duration) || !math.isfinite(result.m_Distance)) return false;
            meters += result.m_Distance;
            seconds += result.m_Duration;
            used |= result.m_Methods;
            // Coverage needs the cost only. A later trace is a separate query.
            if(path!=null)for (int i = 0; i < data.m_Path.Length; i++) path.Add(data.m_Path[i]);
            return true;
        }

        partial void CheckDirect(Itinerary route);
        bool Collect(int index, bool via)
        {
            var path = new List<PathfindPath>();
            float length = 0, duration = 0;
            PathMethod methods = 0;
            if (!Read(batch[index], path, ref length, ref duration, ref methods)) return false;
            int split=path.Count;
            var ride=batch[index].Direct;
            if(ride!=null && !AppendDirect(ride,path,ref length,ref duration,ref methods))return false;
            if (via && !Read(batch[index + 1], path, ref length, ref duration, ref methods)) return false;
            if (via && ride==null && mode==RouteLogic.Transit && !JoinSegment(path,split)) return false;
            if (length < 1 || duration <= 0) return false;
            if (mode == RouteLogic.Cycle && (methods & PathMethod.Bicycle) == 0) {
                if (!via) Notice = "Only a walk is available here. Move a pin closer to a street open to bicycles.";
                return false;
            }
            if (mode == RouteLogic.Transit && (methods & (PathMethod.PublicTransportDay | PathMethod.PublicTransportNight)) == 0) {
                if(!via)Notice = "Only a walk was found. Try another stop or a different destination.";
                return false;
            }
            var route = Itinerary.Create(network, path, mode, length, duration, end.Pin.Name,start.Pin.Name);
            if (route == null) return false;
            if(mode==RouteLogic.Transit){
                if(readyOffset>0)route.RefreshTransitTimes(network,readyOffset);
                var reason=filters.Rejection(route.Journey);
                if(reason!=null||filters.Active&&route.HasGap){
                    if(filteredReason==null)filteredReason=reason??"incomplete route";
                    return false;
                }
            }
            if (via && mode!=RouteLogic.Transit && !RouteLogic.SensibleAlternate(route.Meters,route.Seconds,Routes[0].Meters,Routes[0].Seconds))return false;
            if (mode==RouteLogic.Transit && route.Journey.complete &&
                route.Journey.legs.Exists(leg=>leg.line!=null && (!leg.line.active || leg.line.vehicles==0))) return false;
            if (via && mode==RouteLogic.Transit) {
                if (!TransitLogic.Practical(route.Journey,math.distance(start.Pin.Position,end.Pin.Position)))return false;
                if(ride!=null && (route.Boardings!=1 || route.HasGap))return false;
                var key=route.Journey.Identity(true);
                if(Routes.Exists(r=>r.Journey.Identity(true)==key) || extra.Exists(r=>r.Journey.Identity(true)==key))return false;
            } else if (via) {
                if (RouteLogic.Backtracks(route.Parts)) return false;
                foreach (var other in Routes)
                    if (!RouteLogic.Different(other.Footprint, route.Footprint)) return false;
                foreach(var other in extra)
                    if(!RouteLogic.Different(other.Footprint, route.Footprint))return false;
            }
            if(!primaryOnly && (mode==RouteLogic.Drive||mode==RouteLogic.Transit))route.Source=path;
            if(ride!=null)CheckDirect(route);
            (LoadingMore?extra:Routes).Add(route);
            Notice = "";
            return true;
        }

        void Alternatives(bool more=false)
        {
            var a = start.Pin.Position;
            var b = end.Pin.Position;
            var heading = math.normalizesafe(b.xz - a.xz);
            float length = math.distance(a.xz, b.xz);
            if (length < 120 || mode == RouteLogic.Transit) return;
            var graph = ReadGraph();
            var omitted = new HashSet<int>(Routes[0].Footprint.Keys);
            if(more){
                foreach(var route in Routes)omitted.UnionWith(route.Footprint.Keys);
                foreach(var route in extra)omitted.UnionWith(route.Footprint.Keys);
            }
            var axis = new float3(-heading.y, 0, heading.x);
            float gap = math.clamp(length * .155f, 60, 950);
            for (int j = 0; j < (more?16:6); j++) {
                float fraction = more?fractions[j/2]:j < 2 ? .50f : j < 4 ? .34f : .68f;
                float side = (j % 2 == 0 ? 1 : -1) * (more?offsets[j/2]:j < 2 ? 1 : .7f);
                var pos = math.lerp(a, b, fraction) + axis * (gap * side);
                var via = network.Resolve(new Pin { Position = pos }, mode, graph, omitted, heading, gap * 1.12f);
                if (via == null) continue;
                omitted.Add(via.Pin.Edge.Index);
                if(more)pending.Enqueue(new ProbePlan{To=via,From=via});
                else{Schedule(start, via); Schedule(via, end);}
            }
        }

        // Return true only for a change worth publishing to the UI. The primary
        // result appears immediately. Alternates finish in a second job batch.
        public bool Poll()
        {
            if (!Busy) return false;
            foreach (var work in batch) if (!work.Handle.IsCompleted) return false;
            if(through!=null)return FinishThrough();
            if(LoadingTheory)return PollTheory();
            bool first = !alternatives;
            try {
                if (first) {
                    if (!Collect(0, false) && Notice == "")
                        Notice = "No connected route for this mode. Check access, one-way streets and network gaps.";
                } else {
                    for (int i = 0; i + 1 < batch.Count; i += 2) Collect(i, true);
                    if (!LoadingMore && mode==RouteLogic.Transit)RankJourneys();
                    else if (!LoadingMore && Routes.Count > 1) {
                        // Keep the original suggestion stable while ranking the alternatives.
                        Routes.Sort(1, Routes.Count - 1, Comparer<Itinerary>.Create((x,y) => x.Seconds.CompareTo(y.Seconds)));
                        if (Routes.Count > 3){
                            extra.AddRange(Routes.GetRange(3,Routes.Count-3));
                            Routes.RemoveRange(3, Routes.Count - 3);
                        }
                    }
                }
            } finally { ClearJobs(); }
            if(LoadingMore){
                if(pending.Count!=0){NextBatch();return false;}
                CompleteExpansion();
                return true;
            }
            if(first && mode==RouteLogic.Transit && (!primaryOnly || Routes.Count==0 || filters.preferDirect)){
                alternatives=true;
                TransitAlternatives();
                if(!Busy && Routes.Count==0)TransitNotice();
            } else if (first && !primaryOnly && Routes.Count > 0) {
                alternatives = true;
                Alternatives();
            }
            if(mode==RouteLogic.Transit && !Busy && Routes.Count==0 && !retriedApproach &&
                (start.Pin.Stop!=Entity.Null || end.Pin.Stop!=Entity.Null)) {
                retriedApproach=true;
                RetryStationApproach();
            }
            return mode!=RouteLogic.Transit || !Busy;
        }

        void ClearJobs()
        {
            foreach (var work in batch) work.Dispose();
            batch.Clear();
        }
        public void Reset()
        {
            ClearJobs();
            through=null;
            if(filters.Active)filters=new TransitPreferences();
            readyOffset=0;filteredReason=null;
            ResetTheory();
            ResetExpansion();
            Routes.Clear(); Notice = ""; start = null; end = null; alternatives = StationApproach = retriedApproach = false;
        }
        public void Dispose() { Reset(); }
    }
}
