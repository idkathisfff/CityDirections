using System;
using System.Collections.Generic;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;

namespace CityDirections
{
    internal sealed partial class TripQuery
    {
        // Keep the first choices usable while a wider search runs. Probes
        // are pairs of read-only pathfinder jobs, limited to four at a time.
        static readonly float[] fractions={.5f,.24f,.76f,.44f,.58f,.16f,.84f,.50f};
        static readonly float[] offsets={.35f,1.08f,1.08f,1.72f,1.72f,.48f,.48f,2.15f};
        struct ProbePlan
        {
            public Targets To,From;
            public DirectRide Ride;
        }
        readonly Queue<ProbePlan> pending=new Queue<ProbePlan>();
        readonly List<Itinerary> extra=new List<Itinerary>();
        readonly List<Itinerary> initial=new List<Itinerary>();
        readonly List<Itinerary> full=new List<Itinerary>();
        internal bool LoadingMore { get; private set; }
        internal bool Expanded { get; private set; }
        internal bool MoreSearched { get; private set; }
        internal bool CanExpand => !Theoretical && !LoadingTheory && !primaryOnly && start!=null && end!=null &&
            (Routes.Count!=0 || (mode==RouteLogic.Transit && math.distance(start.Pin.Position,end.Pin.Position)>=45));
        internal int ExtraCount=>full.Count-initial.Count;

        void ResetExpansion()
        {
            pending.Clear();extra.Clear();initial.Clear();full.Clear();
            triedDirect.Clear();triedVia.Clear();
            LoadingMore=Expanded=MoreSearched=false;
        }
        internal void SetExpanded(bool show,Itinerary selected)
        {
            if(Busy || !CanExpand || show==Expanded)return;
            if(!MoreSearched){
                initial.AddRange(Routes);
                LoadingMore=alternatives=true;
                if(mode==RouteLogic.Transit)TransitAlternatives(true);
                else Alternatives(true);
                if(pending.Count>0){NextBatch();return;}
                CompleteExpansion();
                return;
            }
            Routes.Clear();
            Routes.AddRange(show?full:initial);
            // A selection made in the wider list must survive collapsing it.
            if(!show && selected!=null && !Routes.Contains(selected)){
                if(Routes.Count>0)Routes.RemoveAt(Routes.Count-1);
                Routes.Add(selected);
            }
            Expanded=show;
        }

        void NextBatch()
        {
            while(pending.Count>0 && batch.Count<8){
                var probe=pending.Dequeue();
                Schedule(start,probe.To,probe.Ride);
                Schedule(probe.From,end,probe.Ride);
            }
        }

        void CompleteExpansion()
        {
            LoadingMore=false;
            Expanded=MoreSearched=true;
            full.AddRange(initial);
            extra.Sort((a,b)=>a.Seconds.CompareTo(b.Seconds));
            if(mode==RouteLogic.Transit){
                var options=new List<Itinerary>(initial);
                options.AddRange(extra);
                var order=filters.Select(options.ConvertAll(r=>r.Journey),12,true);
                foreach(int i in order){
                    if(full.Count>=12)break;
                    if(!full.Contains(options[i]))full.Add(options[i]);
                }
            }else{
                for(int i=0;i<extra.Count && full.Count<8;i++)full.Add(extra[i]);
            }
            extra.Clear();
            Routes.Clear();
            Routes.AddRange(full);
            if(Routes.Count>0)Notice="";
            else if(mode==RouteLogic.Transit)TransitNotice();
        }

        sealed class DirectRide
        {
            public TransitData.Call Board,Exit;
            public Entity[] Segments;
            public float Length,Duration;
            public PathMethod Methods;
        }

        static bool SameAccess(Targets a,Targets b)
        {
            foreach(var from in a.Lanes)foreach(var to in b.Lanes){
                if(from.m_Entity==to.m_Entity && math.abs(from.m_Delta-to.m_Delta)<.00001f &&
                   math.distancesq(a.Pin.Position,b.Pin.Position)<1f)return true;
            }
            return false;
        }

        // Route only the two walks on the pedestrian graph. The middle must
        // be the complete, directed sequence of an operating passenger line.
        // This avoids substituting an extra transfer for a long expected wait.
        bool PlanDirect(TransitData.Call board,TransitData.Call exit,NativePathfindData graph,out ProbePlan plan)
        {
            plan=default;
            var line=board.Service;
            if(!line.Info.active || line.Info.vehicles<=0 || !board.Available || !exit.Available ||
               exit.Service!=line || !network.Valid(board.Waypoint) || !network.Valid(exit.Waypoint))return false;
            var a=network.Transit.Access(new Pin{Stop=board.Waypoint,Position=board.Point,Name=board.Name},graph);
            var b=network.Transit.Access(new Pin{Stop=exit.Waypoint,Position=exit.Point,Name=exit.Name},graph);
            if(a==null || b==null)return false;
            int n=line.Segments.Length;
            int count=TransitLogic.ForwardCount(board.Index,exit.Index,n);
            if(count==0)return false;
            var allowed=RouteUtils.GetPublicTransportMethods(time.normalizedTime);
            var ride=new DirectRide{Board=board,Exit=exit,Segments=new Entity[count]};
            for(int j=0;j<count;j++){
                int index=(board.Index+j)%n;
                var seg=line.Segments[index];
                if(!network.Valid(seg) || !graph.GetEdge(seg,out var id))return false;
                var spec=graph.GetReadOnlyData().GetEdge(id).m_Specification;
                if((spec.m_Methods&allowed)==0 || (spec.m_Flags&EdgeFlags.Forward)==0 ||
                    !math.isfinite(spec.m_Length) || spec.m_Length<0)return false;
                ride.Segments[j]=seg;
                ride.Methods|=spec.m_Methods&allowed;
                ride.Length+=spec.m_Length;
                ride.Duration+=line.Times[index];
            }
            if(!(ride.Length>0))return false;
            plan=new ProbePlan{To=a,From=b,Ride=ride};
            return true;
        }

        bool AppendDirect(DirectRide ride,List<PathfindPath> path,ref float length,ref float seconds,ref PathMethod methods)
        {
            var line=ride.Board.Service;
            var em=network.EM;
            if(!network.Valid(line.Entity) || !em.HasBuffer<RouteSegment>(line.Entity) ||
                !network.Valid(ride.Board.Waypoint) || !network.Valid(ride.Exit.Waypoint))return false;
            var current=em.GetBuffer<RouteSegment>(line.Entity,true);
            if(current.Length!=line.Segments.Length)return false;
            for(int j=0;j<ride.Segments.Length;j++){
                var seg=ride.Segments[j];
                if(!network.Valid(seg) || current[(ride.Board.Index+j)%current.Length].m_Segment!=seg ||
                   !em.HasComponent<Segment>(seg) || network.Parent(seg)!=line.Entity)return false;
                path.Add(new PathfindPath{m_Target=seg,m_TargetDelta=new float2(0,1)});
            }
            length+=ride.Length;
            seconds+=math.max(1,ride.Duration);
            methods|=ride.Methods;
            return true;
        }
    }
}
