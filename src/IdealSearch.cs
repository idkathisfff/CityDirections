using System;
using System.Collections.Generic;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using Call=CityDirections.TransitData.Call;
using Service=CityDirections.TransitData.Service;
using Arc=CityDirections.IdealGraph.Arc;
using Kind=CityDirections.IdealGraph.Kind;

namespace CityDirections
{
    internal sealed partial class TripQuery
    {
        // Keep normal results immutable, including the user's expanded list,
        // ranking and selection. The comparison has its own job state.
        sealed class Plan
        {
            internal readonly IdealTimes Times=new IdealTimes();
            internal readonly List<Call> Calls=new List<Call>();
            internal readonly List<Service> Services=new List<Service>();
            internal readonly Dictionary<Arc,List<PathfindPath>> Walks=new Dictionary<Arc,List<PathfindPath>>();
            internal readonly List<Arc> Checking=new List<Arc>();
            internal readonly Dictionary<int,Targets> Access=new Dictionary<int,Targets>();
            internal IdealGraph Graph;
            internal int NextLine,Checked;
            internal Itinerary Best;
            internal IdealGraph.Rank BestRank;
            internal float Normal;
            internal List<Arc> Path;
        }
        Plan plan;
        List<Itinerary> savedRoutes;
        string savedNotice;
        internal int PreviousChoice { get; private set; }
        internal bool LoadingTheory=>plan!=null;
        internal bool Theoretical=>!LoadingTheory&&savedRoutes!=null;
        internal bool CanCompare=>!primaryOnly && !Busy && start!=null && end!=null &&
            (mode==RouteLogic.Drive&&Routes.Count>0 || mode==RouteLogic.Transit&&
                math.distance(start.Pin.Position,end.Pin.Position)>=3);

        void ResetTheory()
        {
            plan=null;savedRoutes=null;savedNotice=null;PreviousChoice=0;
        }

        internal void BeginTheory(int selected)
        {
            if(!CanCompare||Theoretical)return;
            savedRoutes=new List<Itinerary>(Routes);
            savedNotice=Notice;PreviousChoice=selected;
            plan=new Plan();Notice="";
            if(mode==RouteLogic.Drive)Schedule(start,end,freeFlow:true);
            else{
                network.Transit.Refresh(true);
                foreach(var service in network.Transit.Ordered){
                    if(!service.Info.active||service.Info.vehicles<=0||service.Calls.Count<2||!filters.Allows(service.Info))continue;
                    plan.Services.Add(service);
                    foreach(var stop in service.Calls)if(stop.Available)plan.Calls.Add(stop);
                }
            }
        }

        internal int EndTheory()
        {
            if(savedRoutes==null)return 0;
            if(LoadingTheory)ClearJobs();
            int choice=PreviousChoice;
            Routes.Clear();Routes.AddRange(savedRoutes);Notice=savedNotice;
            ResetTheory();
            return choice;
        }

        void Consider(Itinerary trip,NativePathfindData graph)
        {
            if(trip==null||trip.Source==null||trip.HasGap)return;
            float seconds,normal=trip.Seconds;
            if(mode==RouteLogic.Drive){
                if(!IdealTimes.Drive(trip,network,graph,out seconds,out normal))return;
            }else seconds=trip.IdealTransit(plan.Times,false);
            if(!math.isfinite(seconds)||seconds<=0)return;
            var rank=new IdealGraph.Rank(seconds,trip.Journey?.transfers??0);
            if(mode==RouteLogic.Transit&&filters.Rejection(trip.Journey)!=null)return;
            if(plan.Best!=null){
                if(filters.preferDirect&&(trip.Boardings==1)!=(plan.Best.Boardings==1)){
                    if(trip.Boardings!=1)return;
                }else if(rank.CompareTo(plan.BestRank)>=0)return;
            }
            plan.Best=trip;plan.BestRank=rank;plan.Normal=normal;
        }

        void CompareExisting(NativePathfindData graph)
        {
            // Some valid candidates were outside the short list. Compare
            // these too, even if the player never opened More routes.
            foreach(var trip in savedRoutes)Consider(trip,graph);
            foreach(var trip in extra)Consider(trip,graph);
            foreach(var trip in full)if(!savedRoutes.Contains(trip))Consider(trip,graph);
        }

        bool FinishTheory()
        {
            var winner=plan.Best;
            if(winner!=null){
                var route=Itinerary.Create(network,winner.Source,mode,winner.Meters,winner.Seconds,end.Pin.Name,start.Pin.Name);
                if(route!=null && !route.HasGap && (mode==RouteLogic.Drive||math.isfinite(route.IdealTransit(plan.Times,true)))){
                    if(mode==RouteLogic.Drive){
                        route.Seconds=plan.BestRank.Seconds;route.NormalSeconds=plan.Normal;
                        route.NormalSimulationSeconds=winner.SimulationSeconds;
                        route.SimulationSeconds=route.Seconds*.5f;
                    }
                    route.Source=winner.Source;
                    Routes.Clear();Routes.Add(route);
                    plan=null;
                    Notice=route.Journey!=null && route.Journey.transfers>IdealGraph.PreferredLimit?
                        "All verified routes need more than four transfers. Showing the fewest changes.":"";
                    return true;
                }
            }
            EndTheory();
            Notice="No connected theoretical route was found. Try different pins or refresh.";
            return true;
        }

        bool CompareDrive(NativePathfindData graph)
        {
            var path=new List<PathfindPath>();
            float meters=0,seconds=0;PathMethod methods=0;
            try{
                if(Read(batch[0],path,ref meters,ref seconds,ref methods)){
                    var trip=Itinerary.Create(network,path,mode,meters,seconds,end.Pin.Name,start.Pin.Name);
                    if(trip!=null){trip.Source=path;Consider(trip,graph);}
                }
            }finally{ClearJobs();}
            CompareExisting(graph);
            return FinishTheory();
        }

        // The transfer graph has directed service hops plus possible walking
        // links. Euclidean distances only prioritize the walking checks.
        // Every walk in a returned itinerary is verified on the pedestrian graph.
        void BuildConnections()
        {
            var calls=plan.Calls;
            var g=plan.Graph=new IdealGraph(calls.Count);
            var index=new Dictionary<Call,int>();
            const float range=450;
            var buckets=new Dictionary<(int,int),List<int>>();
            (int x,int y) Cell(float3 p)=>((int)math.floor(p.x/range),(int)math.floor(p.z/range));
            for(int i=0;i<calls.Count;i++){
                var c=calls[i];index[c]=i;
                var cell=Cell(c.Point);
                if(!buckets.TryGetValue(cell,out var here))buckets[cell]=here=new List<int>();
                here.Add(i);
            }
            void Endpoint(float3 point,bool origin)
            {
                var near=new List<(float dist,int i)>();
                for(int i=0;i<calls.Count;i++){
                    float d=math.distance(point,calls[i].Point);
                    if(d<=2000)near.Add((d,i));
                }
                near.Sort((a,b)=>a.dist.CompareTo(b.dist));
                for(int j=0;j<math.min(48,near.Count);j++){
                    var p=near[j];
                    g.Add(origin?g.Start:IdealGraph.Arrive(p.i),origin?IdealGraph.Board(p.i):g.End,
                        math.max(0,p.dist-16)/1.4f,Kind.Walk);
                }
            }
            Endpoint(start.Pin.Position,true);
            Endpoint(end.Pin.Position,false);
            var neighbours=new List<(float dist,int id)>();
            for(int i=0;i<calls.Count;i++){
                var call=calls[i];var line=call.Service;
                var times=plan.Times.Get(line.Entity);
                if(times==null)continue;
                int arrived=IdealGraph.Arrive(i),ready=IdealGraph.Board(i);
                g.Add(arrived,ready,times.Dwell[call.Index],Kind.Dwell);
                int n=line.Segments.Length;
                float run=0;
                for(int j=0;j<n;j++){
                    int seg=(call.Index+j)%n;
                    run+=times.Run[seg];
                    if(!line.At.TryGetValue((seg+1)%n,out var next))continue;
                    if(!index.TryGetValue(next,out var dest))continue;
                    if(dest!=i)g.Add(ready,IdealGraph.Arrive(dest),math.max(1,run),Kind.Ride);
                    break;
                }
                var cell=Cell(call.Point);
                neighbours.Clear();
                for(int y=cell.y-1;y<=cell.y+1;y++)for(int x=cell.x-1;x<=cell.x+1;x++){
                    if(!buckets.TryGetValue((x,y),out var list))continue;
                    foreach(var k in list){
                        if(calls[k].Service==line)continue;
                        float d=math.distance(call.Point,calls[k].Point);
                        if(d<=range)neighbours.Add((d,k));
                    }
                }
                neighbours.Sort((a,b)=>a.dist.CompareTo(b.dist));
                for(int j=0;j<math.min(20,neighbours.Count);j++){
                    var p=neighbours[j];
                    g.Add(arrived,IdealGraph.Board(p.id),math.max(0,p.dist-10)/1.4f,Kind.Walk);
                }
            }
        }

        Targets AccessPoint(int node,NativePathfindData graph)
        {
            if(node==plan.Graph.Start)return start;
            if(node==plan.Graph.End)return end;
            int k=node/2;
            if(plan.Access.TryGetValue(k,out var cached))return cached;
            var c=plan.Calls[k];
            var pin=new Pin{Stop=c.Waypoint,Position=c.Point,Name=c.Name};
            return plan.Access[k]=network.Transit.Access(pin,graph);
        }

        void CollectWalks()
        {
            try{
                for(int i=0;i<batch.Count;i++){
                    var a=plan.Checking[i];
                    var path=new List<PathfindPath>();
                    float meters=0,seconds=0;PathMethod methods=0;
                    bool ok=Read(batch[i],path,ref meters,ref seconds,ref methods);
                    IdealGraph.Walked(a,ok?meters:-1);
                    if(ok)plan.Walks[a]=path;
                }
            }finally{plan.Checking.Clear();ClearJobs();}
        }

        bool Materialize(NativePathfindData graph)
        {
            var path=new List<PathfindPath>();
            float meters=0,seconds=0;
            foreach(var a in plan.Path){
                if(!a.Checked||!math.isfinite(a.Cost))return false;
                seconds+=a.Cost;
                if(a.Type==Kind.Walk){
                    if(!plan.Walks.TryGetValue(a,out var walk))return false;
                    path.AddRange(walk);meters+=a.Cost*1.4f;
                }else if(a.Type==Kind.Ride){
                    var from=plan.Calls[a.From/2];var to=plan.Calls[a.To/2];
                    var line=from.Service;
                    if(!network.Valid(line.Entity)||!network.Valid(from.Waypoint)||!network.Valid(to.Waypoint)
                        || !network.EM.HasBuffer<RouteSegment>(line.Entity))return false;
                    var current=network.EM.GetBuffer<RouteSegment>(line.Entity,true);
                    if(current.Length!=line.Segments.Length)return false;
                    int count=TransitLogic.ForwardCount(from.Index,to.Index,current.Length);
                    for(int j=0;j<count;j++){
                        int k=(from.Index+j)%current.Length;
                        var segment=line.Segments[k];
                        if(!network.Valid(segment)||current[k].m_Segment!=segment||!graph.GetEdge(segment,out var edge)||
                            network.Parent(segment)!=line.Entity)return false;
                        meters+=graph.GetReadOnlyData().GetEdge(edge).m_Specification.m_Length;
                        path.Add(new PathfindPath{m_Target=segment,m_TargetDelta=new float2(0,1)});
                    }
                }
            }
            var route=Itinerary.Create(network,path,mode,meters,seconds,end.Pin.Name,start.Pin.Name);
            if(route==null || route.HasGap || route.Journey==null || !route.Journey.complete || filters.Rejection(route.Journey)!=null)return false;
            route.Source=path;Consider(route,graph);
            return true;
        }

        bool PollTheory()
        {
            try{
                var graph=ReadGraph();
                if(!graph.IsCreated){ClearJobs();return FinishTheory();}
                if(mode==RouteLogic.Drive)return CompareDrive(graph);
                if(plan.Graph==null){
                    // Spread transit segment reads over updates on large networks.
                    int budget=240;
                    var allowed=RouteUtils.GetPublicTransportMethods(time.normalizedTime);
                    while(plan.NextLine<plan.Services.Count && budget>0){
                        var service=plan.Services[plan.NextLine++];
                        if(!network.Valid(service.Entity))continue;
                        plan.Times.Add(network,service,graph,allowed);
                        budget-=service.Segments.Length;
                    }
                    if(plan.NextLine<plan.Services.Count)return false;
                    CompareExisting(graph);
                    BuildConnections();
                }
                if(batch.Count>0){
                    CollectWalks();
                    // Keep a verified candidate even if the next lower-bound
                    // search switches to a different, unverified combination.
                    if(plan.Path.TrueForAll(a=>a.Checked && math.isfinite(a.Cost))){
                        if(!Materialize(graph))RejectPath();
                        else if(plan.Path.TrueForAll(a=>a.Type!=Kind.Walk||a.Cost==0))return FinishTheory();
                    }
                }
                for(int pass=0;pass<4 && plan.Checked<64;pass++){
                    var previous=plan.Path;
                    plan.Path=plan.Graph.Solve();
                    if(plan.Path==null)return FinishTheory();
                    bool retry=false;
                    foreach(var a in plan.Path){
                        if(a.Type!=Kind.Walk||a.Checked)continue;
                        var from=AccessPoint(a.From,graph);
                        var to=AccessPoint(a.To,graph);
                        plan.Checked++;
                        if(from==null||to==null){IdealGraph.Walked(a,-1);retry=true;break;}
                        plan.Checking.Add(a);
                        Schedule(from,to,idealWalk:true);
                        if(batch.Count>=6||plan.Checked>=64)break;
                    }
                    if(batch.Count>0)return false;
                    if(retry)continue;
                    if(previous!=null && previous.Count==plan.Path.Count && previous.TrueForAll(a=>plan.Path.Contains(a)))
                        return FinishTheory();
                    if(Materialize(graph))return FinishTheory();
                    RejectPath();
                }
                if(plan.Checked>=64)return FinishTheory();
                return false;
            }catch(Exception ex){
                EndTheory();
                Notice="Could not verify a theoretical route. The normal choices are still available.";
                Mod.Log.Warn("Theoretical route unavailable: "+ex.Message);
                return true;
            }
        }

        void RejectPath()
        {
            // Broken geometry tends to be a platform connector. Do not
            // insert a synthetic straight line to repair a failed transfer.
            var a=plan.Path.Find(x=>x.Type==Kind.Walk&&x.From!=plan.Graph.Start&&x.To!=plan.Graph.End)
                ??plan.Path.Find(x=>x.Type==Kind.Ride);
            if(a!=null)a.Cost=float.PositiveInfinity;
            plan.Checked++;
        }
    }
}
