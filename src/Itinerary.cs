using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using NetCurve = Game.Net.Curve;
using Edge = Game.Net.Edge;

namespace CityDirections
{
    internal sealed partial class Itinerary
    {
        public struct Link
        {
            public Entity Entity;
            public Bezier4x3 Curve;
            public float Offset, Length;
            public int Style;
            public TrafficScale Traffic;
            public float2 EdgeSpan;
            public Entity Road;
            public bool Motor;
        }
        public readonly List<Link> Links = new List<Link>();
        public readonly List<SegmentInfo> Parts = new List<SegmentInfo>();
        public readonly List<float[]> Lines = new List<float[]>();
        public List<Instruction> Directions;
        public Dictionary<int,double> Footprint;
        public float3 Start => Links[0].Curve.a;
        public float3 End => Links[Links.Count - 1].Curve.d;
        public float2 Low = new float2(float.MaxValue), High = new float2(float.MinValue);
        public float Meters, Seconds, DrawLength, Delayed, Wait;
        public int Boardings;
        public bool HasGap;
        public string Via;
        public string[] Services = Array.Empty<string>();

        void Add(Entity lane, Bezier4x3 curve, SegmentInfo info, int style, Entity road=default, bool motor=false)
        {
            if (!math.all(math.isfinite(curve.a)) || !math.all(math.isfinite(curve.d))) return;
            float length = MathUtils.Length(curve);
            if (!math.isfinite(length) || length < .06f) return;
            info.Meters = length;
            var enter = math.normalizesafe(MathUtils.Tangent(curve, 0).xz, math.normalizesafe(curve.d.xz - curve.a.xz));
            var leave = math.normalizesafe(MathUtils.Tangent(curve, 1).xz, enter);
            info.EnterX = enter.x; info.EnterZ = enter.y;
            info.LeaveX = leave.x; info.LeaveZ = leave.y;
            if (Links.Count > 0 && math.distance(End, curve.a) > 45) HasGap = true;
            Links.Add(new Link { Entity = lane, Curve = curve, Offset = DrawLength, Length = length, Style = style, Road = road, Motor = motor });
            Parts.Add(info);
            DrawLength += length;
            Low = math.min(Low, math.min(math.min(curve.a.xz,curve.b.xz), math.min(curve.c.xz,curve.d.xz)));
            High = math.max(High, math.max(math.max(curve.a.xz,curve.b.xz), math.max(curve.c.xz,curve.d.xz)));
            // Each curve has a new start. Missing geometry is never bridged with a
            // straight line across a lake or an incomplete transit connection.
            Lines.Add(new [] { (float)style, Network.Round(curve.a.x), Network.Round(curve.a.z),
                Network.Round(curve.b.x), Network.Round(curve.b.z), Network.Round(curve.c.x),
                Network.Round(curve.c.z), Network.Round(curve.d.x), Network.Round(curve.d.z) });
        }

        static int TurnFlags(CarLaneFlags f)
        {
            if ((f & (CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight)) != 0) return 2;
            if ((f & CarLaneFlags.TurnLeft) != 0) return -1;
            if ((f & CarLaneFlags.TurnRight) != 0) return 1;
            return 0;
        }

        internal static Bezier4x3 Slice(Bezier4x3 curve, float2 delta)
        {
            float2 t = math.saturate(delta);
            if (t.x > t.y) return MathUtils.Invert(MathUtils.Cut(curve, t.yx));
            return MathUtils.Cut(curve, t);
        }

        void AddLane(Network network, Entity lane, float2 delta, int mode, string vehicle = "")
        {
            var em = network.EM;
            if (!network.Valid(lane) || !em.HasComponent<NetCurve>(lane)) return;
            var full = em.GetComponentData<NetCurve>(lane).m_Bezier;
            var curve = Slice(full, delta);
            var owner = network.Parent(lane);
            if (em.HasComponent<Edge>(lane)) owner = lane;
            bool onRoad = network.Valid(owner) && em.HasComponent<Edge>(owner);
            bool junction = em.HasComponent<NodeLane>(lane) || !onRoad;
            bool foot = em.HasComponent<PedestrianLane>(lane);
            bool drive = em.HasComponent<CarLane>(lane);
            var car = drive ? em.GetComponentData<CarLane>(lane) : default;
            int style = vehicle.Length != 0 ? 4 : foot || mode == RouteLogic.Walk ? 3 : 0;
            bool motor = drive && style != 3 && mode != RouteLogic.Cycle;
            var street = onRoad ? network.Street(owner) : Entity.Null;
            var info = new SegmentInfo {
                Edge = onRoad ? owner.Index : 0, Street = street.Index,
                Junction = junction && vehicle.Length == 0, Vehicle = vehicle,
                Name = onRoad ? network.Label(street, foot ? "the path" : "the road") : "",
                Turn = TurnFlags(car.m_Flags),
                Roundabout = (car.m_Flags & CarLaneFlags.Roundabout) != 0,
                Ramp = (car.m_Flags & CarLaneFlags.Highway) != 0
            };
            int before=Links.Count;
            Add(lane, curve, info, style, motor && onRoad && em.HasComponent<Road>(owner) ? owner : Entity.Null, motor);
            if(Links.Count==before)return;
            if(motor && onRoad){
                // Lane direction can oppose the parent edge. Preserve clipped
                // stops and pins, including lanes that span only half an edge.
                var link=Links[before];
                link.EdgeSpan=network.EdgeSpan(lane,delta);
                Links[before]=link;
            }
            if(mode==RouteLogic.Drive)AddDriveSection(network,Links[before],info,car);
        }

        // Look at the connected stops at the actual ends of this ride. A
        // route may also contain intermediate waypoints that are not stops.
        static Entity FindStop(Network network, Entity line, float3 pos)
        {
            var em=network.EM;
            if (!em.HasBuffer<RouteWaypoint>(line)) return Entity.Null;
            var points=em.GetBuffer<RouteWaypoint>(line,true);
            float best=120*120;
            Entity result=Entity.Null;
            for(int j=0;j<points.Length;j++) {
                Entity w=points[j].m_Waypoint;
                if (!network.Valid(w) || !em.HasComponent<Connected>(w) ||
                    !em.HasComponent<Game.Routes.Position>(w)) continue;
                float d=math.distancesq(pos,em.GetComponentData<Game.Routes.Position>(w).m_Position);
                if (d<best) {best=d; result=w;}
            }
            return result;
        }

        struct Ride
        {
            public Entity Line;
            public int Begin, End, FirstIndex, LastIndex, Count;
            // Each route segment expands to a variable number of curves. Keep
            // the boundary even for a route with non-stop shaping waypoints.
            public List<int> Boundaries;
        }
        readonly List<Ride> rides = new List<Ride>();
        bool AddTransit(Network network, Entity segment, IList<string> services, ref Entity previousLine)
        {
            var em = network.EM;
            Entity line = network.Parent(segment);
            if (!network.Valid(line) || !em.HasComponent<TransportLine>(line)) return false;
            int before = Links.Count;
            string label = network.Label(line, "Public transport");
            // The decorative line curves have no lane or road identity. Prefer the
            // real bus path if it is intact, including clipped end lanes.
            if (network.Transit.Lines.TryGetValue(line,out var service) && service.Info.type=="Bus"
                && em.HasBuffer<PathElement>(segment)) {
                var path=em.GetBuffer<PathElement>(segment,true);
                bool intact=path.Length>0;
                for(int i=0;i<path.Length && intact;i++){
                    var target=path[i].m_Target;
                    intact=network.Valid(target) && em.HasComponent<NetCurve>(target);
                }
                if(intact)for(int i=0;i<path.Length;i++)
                    AddLane(network,path[i].m_Target,path[i].m_TargetDelta,RouteLogic.Transit,label);
            }
            if (Links.Count == before && em.HasBuffer<CurveElement>(segment)) {
                var curves = em.GetBuffer<CurveElement>(segment, true);
                for (int i = 0; i < curves.Length; i++) {
                    var c = curves[i].m_Curve;
                    Add(segment, c, new SegmentInfo { Edge = segment.Index, Street = line.Index,
                        Name = label, Vehicle = label }, 4);
                }
            }
            if (Links.Count == before && em.HasBuffer<PathElement>(segment)) {
                var lanes = em.GetBuffer<PathElement>(segment, true);
                for (int i = 0; i < lanes.Length; i++)
                    AddLane(network, lanes[i].m_Target, lanes[i].m_TargetDelta, RouteLogic.Transit, label);
            }
            if (Links.Count == before) return false;
            int segmentIndex=em.GetComponentData<Game.Routes.Segment>(segment).m_Index;
            if (previousLine != line) {
                rides.Add(new Ride { Line=line, Begin=before, End=Links.Count-1,
                    FirstIndex=segmentIndex, LastIndex=segmentIndex, Count=1, Boundaries=new List<int>{before} });
                Boardings++;
                services.Add(label);
                previousLine = line;
            } else {
                var ride=rides[rides.Count-1]; ride.End=Links.Count-1;
                ride.Boundaries.Add(before);
                ride.LastIndex=segmentIndex; ride.Count++; rides[rides.Count-1]=ride;
            }
            return true;
        }

        public static Itinerary Create(Network network, IList<PathfindPath> path, int mode,
            float meters, float seconds, string destination, string origin="")
        {
            var result = new Itinerary { Meters = meters, Seconds = seconds };
            var em = network.EM;
            if (mode==RouteLogic.Transit) network.Transit.Refresh();
            var services = new List<string>();
            Entity previousLine = Entity.Null;
            foreach (var item in path) {
                Entity target = item.m_Target;
                if (!network.Valid(target)) { result.HasGap = true; continue; }
                if (em.HasComponent<Game.Routes.Segment>(target)) {
                    if (!result.AddTransit(network, target, services, ref previousLine)) result.HasGap = true;
                } else if (em.HasComponent<NetCurve>(target)) {
                    result.AddLane(network, target, item.m_TargetDelta, mode);
                    if (em.HasComponent<PedestrianLane>(target)) previousLine = Entity.Null;
                }
            }
            if (result.Links.Count == 0 || result.DrawLength < 1) return null;
            if (mode == RouteLogic.Transit && result.Boardings == 0) return null;
            if (mode==RouteLogic.Transit) result.DescribeTransit(network,origin,destination);
            else foreach (var ride in result.rides) {
                var first=FindStop(network,ride.Line,result.Links[ride.Begin].Curve.a);
                var last=FindStop(network,ride.Line,result.Links[ride.End].Curve.d);
                var board=result.Parts[ride.Begin];
                board.BoardAt=network.StopName(first);
                board.LeaveAt=network.StopName(last);
                // This estimates a wait at each boarding, not a timetable.
                var interval=em.GetComponentData<TransportLine>(ride.Line).m_VehicleInterval;
                float wait=math.isfinite(interval) && interval>0 ? interval*.5f : 0;
                if (network.Valid(first) && em.HasComponent<WaitingPassengers>(first))
                    wait=math.max(wait,em.GetComponentData<WaitingPassengers>(first).m_AverageWaitingTime);
                result.Wait+=wait;
            }
            result.Services = new List<string>(services).ToArray();
            if (result.Meters <= 0) result.Meters = result.DrawLength;
            if(mode==RouteLogic.Drive && result.driving!=null && result.driving.Measure(out float clear,out var drivingSeconds)){
                if(!result.HasGap)result.Meters=result.DrawLength;
                result.ClearDriveSeconds=clear;
                result.Seconds=drivingSeconds;
                result.SimulationSeconds=result.driving.Simulation(clear,drivingSeconds);
            }
            result.Seconds += result.Wait;
            if(result.Journey!=null)result.RefreshTransitTimes(network);
            result.Footprint = RouteLogic.Footprint(result.Parts);
            result.Directions = result.Journey==null ? RouteLogic.Steps(result.Parts, destination, mode) :
                TransitLogic.Steps(result.Journey,result.Parts,result.DrawLength,destination);
            return result;
        }

        public int LinkAt(float along)
        {
            int l = 0, h = Links.Count - 1;
            while (l < h) {
                int mid = (l + h + 1) / 2;
                if (Links[mid].Offset <= along) l = mid; else h = mid - 1;
            }
            return l;
        }

        public float3 PointAt(float along)
        {
            if (along <= 0) return Start;
            if (along >= DrawLength) return End;
            Link link = Links[LinkAt(along)];
            return MathUtils.Position(link.Curve, math.saturate((along - link.Offset) / link.Length));
        }

        public List<object> Labels()
        {
            var roads = new Dictionary<string, Link>();
            for (int i = 0; i < Parts.Count; ++i) {
                var p=Parts[i]; string name=p.Name;
                if (p.Junction || string.IsNullOrWhiteSpace(name) || name=="the road" || name=="the path") continue;
                if (!roads.TryGetValue(name,out var earlier) || earlier.Length<Links[i].Length) roads[name]=Links[i];
            }
            var entries=new List<KeyValuePair<string,Link>>(roads);
            entries.Sort((a,b)=>b.Value.Length.CompareTo(a.Value.Length));
            var output=new List<object>();
            foreach (var entry in entries) {
                if (entry.Key!=Via && output.Count>=7) continue;
                var p=MathUtils.Position(entry.Value.Curve,.5f);
                output.Add(new { name=entry.Key,x=Network.Round(p.x),z=Network.Round(p.z) });
            }
            return output;
        }
        // Whole-line geometry is checked only when the transit snapshot changes.
        public bool HasMissingLane(Network network)
        {
            foreach(var link in Links)if(!network.Valid(link.Entity))return true;
            return false;
        }

    }
}
