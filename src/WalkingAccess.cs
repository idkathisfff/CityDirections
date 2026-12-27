using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Colossal.UI.Binding;
using Game.Pathfind;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;
using Clock = UnityEngine.Time;
using Transform = Game.Objects.Transform;

namespace CityDirections
{
    internal sealed partial class Network
    {
        // Hold the positions array for this analysis only. Panning or refreshing
        // the base map may replace it while the search is still in progress.
        internal sealed class WalkIndex
        {
            const int Capacity = 2048;
            readonly Location[] positions;
            readonly List<Location>[] rings;
            readonly Entity excluded;
            readonly float2 origin;
            int cursor, ring, item, candidates;
            internal int Total => Math.Min(candidates,Capacity);
            internal bool Limited => candidates>Capacity;
            internal WalkIndex(Network network,Targets anchor,int seconds)
            {
                if(network.sites!=null&&network.sites.Length!=network.buildings.CalculateEntityCountWithoutFiltering())
                    network.sites=null;
                network.UpdateSites();
                positions=network.sites;
                origin=anchor.Pin.Position.xz;
                excluded=anchor.Pin.Site;
                if(excluded==Entity.Null && anchor.Pin.Stop!=Entity.Null &&
                   network.EM.HasComponent<Game.Routes.Connected>(anchor.Pin.Stop))
                    excluded=network.BuildingOwner(network.EM.GetComponentData<Game.Routes.Connected>(anchor.Pin.Stop).m_Connected);
                // The centre is a sampling bound, never a test of reachability.
                rings=new List<Location>[(int)math.ceil(seconds*1.4f)+141];
            }

            internal bool Scan()
            {
                int end=Math.Min(cursor+4096,positions.Length);
                float radius=rings.Length-1;
                for(;cursor<end;cursor++){
                    var p=positions[cursor];
                    if(p.Entity==excluded)continue;
                    float d=math.distancesq(p.Point,origin);
                    if(!(d<=radius*radius))continue;
                    int index=(int)math.sqrt(d);
                    (rings[index]??=new List<Location>()).Add(p);
                    candidates++;
                }
                return cursor==positions.Length;
            }

            internal Entity Next(out float2 point)
            {
                while(ring<rings.Length){
                    var list=rings[ring];
                    if(list!=null&&item<list.Count){
                        var loc=list[item++];
                        point=loc.Point;
                        return loc.Entity;
                    }
                    ring++;item=0;
                }
                point=default;
                return Entity.Null;
            }
        }

        internal int WalkRoadCount => query.CalculateEntityCountWithoutFiltering();
        internal bool WalkLocation(Entity site,float2 point)
        {
            return Valid(site)&&EM.HasComponent<Game.Buildings.Building>(site)&&
                EM.HasComponent<Transform>(site)&&
                math.distancesq(point,EM.GetComponentData<Transform>(site).m_Position.xz)<.25f;
        }
        internal float[] WalkShape(Entity site) => Lot(site,EM.GetComponentData<Transform>(site));
        internal Targets WalkTarget(Entity site,NativePathfindData graph)
            => ResolveBuilding(new Pin{Site=site},RouteLogic.Walk,graph,false);
    }

    // A separate query instance owns the walking jobs. Each result has its
    // own ordinary one-to-one action, even if two buildings share a lane.
    internal sealed partial class TripQuery
    {
        internal bool WalkGraph(out NativePathfindData graph)
        {
            graph=queue.GetDataContainer(out var writer);
            if(!writer.IsCompleted)return false;
            writer.Complete();
            return graph.IsCreated&&graph.Size>0;
        }
        internal bool WalkReady
        {
            get{
                foreach(var w in batch)if(!w.Handle.IsCompleted)return false;
                return true;
            }
        }
        internal static bool SameWalkPoint(Targets a,Targets b)=>SameAccess(a,b);
        internal void QueueWalk(Targets a,Targets b)
        {
            mode=RouteLogic.Walk;
            Schedule(a,b);
        }
        List<PathfindPath> accessPath;
        internal int ReadWalk(int index,bool trace,out Itinerary route)
        {
            route=null;
            if(trace)(accessPath??=new List<PathfindPath>()).Clear();
            float meters=0,seconds=0;
            PathMethod used=0;
            if(!Read(batch[index],trace?accessPath:null,ref meters,ref seconds,ref used) ||
               meters<1 || seconds<=0 || seconds>=int.MaxValue)return -1;
            if(trace){
                route=Itinerary.Create(network,accessPath,RouteLogic.Walk,meters,seconds,"");
                if(route==null || route.HasGap)return -1;
            }
            return math.max(1,(int)math.round(seconds));
        }
    }

    public partial class DirectionsUISystem
    {
        sealed class WalkRequest
        {
            public int sequence {get;set;}
            public int token {get;set;}
            public int id {get;set;}
            public int line {get;set;}
            public bool from {get;set;}
            public int seconds {get;set;}=900;
            public int site {get;set;}
        }
        sealed class WalkLot
        {
            internal Entity Site;
            internal float2 Position;
            internal float[] Box;
            internal int Seconds;
        }
        sealed class WalkStudy
        {
            internal WalkRequest Request;
            internal Pin Selection;
            internal Targets Anchor;
            internal Network.WalkIndex Index;
            internal bool Ready,Done;
            internal int Roads,Within,Unknown,Over,Published;
            internal float NextPublish,NextCheck,Waiting;
            internal string Notice="";
            internal readonly Dictionary<int,WalkLot> Results = new Dictionary<int,WalkLot>();
            internal readonly StringBuilder Rows = new StringBuilder();

            // Coordinates and the lot vectors are already at decimetre precision.
            // Write JSON numbers without a serializer and eight boxes per lot.
            void Coordinate(float value)
            {
                int tenths=(int)math.round(value*10);
                if(tenths<0){Rows.Append('-');tenths=-tenths;}
                Rows.Append(tenths/10);
                if(tenths%10!=0)Rows.Append('.').Append(tenths%10);
                Rows.Append(',');
            }

            internal void Record(WalkLot lot,int seconds)
            {
                lot.Seconds=seconds;
                Results.Add(lot.Site.Index,lot);
                if(seconds<0)Unknown++;
                else if(seconds<=Request.seconds)Within++;
                else Over++;
                var box=lot.Box;
                if(Rows.Length>0)Rows.Append(',');
                Rows.Append('[');
                Coordinate(lot.Position.x);Coordinate(lot.Position.y);
                for(int i=0;i<4;i++)Coordinate(box?[i]??0);
                Rows.Append(lot.Site.Index).Append(',');
                if(seconds<0)Rows.Append("-1");else Rows.Append(seconds);
                Rows.Append(']');
            }
        }

        ValueBinding<string> walkingAccess,walkingPath;
        TripQuery walks;
        WalkStudy study,walkOwner;
        WalkRequest nextStudy,nextTrace;
        readonly List<WalkLot> walkBatch=new List<WalkLot>(4);
        int traceSite;
        bool tracing;
        bool WalkingBusy => study!=null&&!study.Done;

        void CreateWalkingAccess()
        {
            walks=new TripQuery(World,network);
            AddBinding(walkingAccess=new ValueBinding<string>(Group,"walkingAccess","{}"));
            AddBinding(walkingPath=new ValueBinding<string>(Group,"walkingPath","{}"));
            AddBinding(new TriggerBinding<string>(Group,"walkingRequest",s=>ReceiveWalk(s,false)));
            AddBinding(new TriggerBinding<string>(Group,"walkingTrace",s=>ReceiveWalk(s,true)));
        }
        void ReceiveWalk(string data,bool trace)
        {
            if(!open || string.IsNullOrEmpty(data) || data.Length>512)return;
            try{
                var request=JsonConvert.DeserializeObject<WalkRequest>(data);
                if(request==null)return;
                if(trace)nextTrace=request;
                else {nextStudy=request;nextTrace=null;}
            }catch(JsonException){}
        }
        void CloseWalkingAccess()
        {
            nextStudy=nextTrace=null;
            study=null;
            traceSite=0;
            if(walkingAccess!=null&&walkingAccess.value!="{}")walkingAccess.Update("{}");
            if(walkingPath!=null&&walkingPath.value!="{}")walkingPath.Update("{}");
            // The job still owns its buffers. UpdateWalkingAccess also runs
            // while closed, so cancellation never waits for pathfinding.
        }
        void DisposeWalkingAccess()
        {
            CloseWalkingAccess();
            walks?.Dispose();
            walkBatch.Clear();
            walkOwner=null;
        }
        void PublishWalk()
        {
            var q=study.Request;
            var p=study.Selection;
            float2 point=study.Anchor?.Pin.Position.xz??p?.Marker.xz??default;
            study.NextPublish=Clock.unscaledTime+.34f;
            study.Published=study.Results.Count;
            walkingAccess.Update(JsonConvert.SerializeObject(new {
                q.sequence,q.token,q.id,q.line,q.from,q.seconds,
                x=Network.Round(point.x),z=Network.Round(point.y),name=p?.Name??"",
                running=!study.Done,total=study.Ready?study.Index.Total:0,
                checkedCount=study.Results.Count,unknown=study.Unknown,within=study.Within,over=study.Over,
                limited=study.Ready&&study.Index.Limited,notice=study.Notice,
                lots=new JRaw("["+study.Rows.ToString()+"]")
            }));
        }
        void WalkError(string message)
        {
            study=new WalkStudy{Request=study.Request,Selection=study.Selection,Done=true,Notice=message};
            traceSite=0;
            walkingPath.Update("{}");
            PublishWalk();
        }
        void PublishWalkTrace(WalkLot lot,int seconds,Itinerary route=null)
        {
            if(traceSite<=0)return;
            var q=study.Request;
            string name=lot==null?"":network.BuildingPin(lot.Site)?.Name??"Building";
            string notice=seconds<0?"No verified walk. Recalculate after checking the entrance.":
                seconds==0?"Same pedestrian access point.":
                lot.Seconds!=seconds?"The walk has changed. Recalculate the access map.":"";
            walkingPath.Update(JsonConvert.SerializeObject(new {
                q.sequence,q.token,site=traceSite,name,seconds,notice,meters=route?.Meters??0,
                lines=seconds>0?route.Lines:new List<float[]>()
            }));
            traceSite=0;
        }
        void FinishWalkBatch()
        {
            try{
                if(study==null||walkOwner!=study)return;
                for(int i=0;i<walkBatch.Count;i++){
                    var lot=walkBatch[i];
                    if(tracing&&lot.Site.Index!=traceSite)continue;
                    Itinerary path=null;
                    int seconds=network.WalkLocation(lot.Site,lot.Position)?walks.ReadWalk(i,tracing,out path):-1;
                    if(tracing)PublishWalkTrace(lot,seconds,path);
                    else study.Record(lot,seconds);
                }
            }finally{
                walks.Reset();
                walkBatch.Clear();
                walkOwner=null;
            }
        }
        void WalkOne(WalkLot lot,NativePathfindData graph,bool trace)
        {
            var access=network.WalkLocation(lot.Site,lot.Position)?
                network.WalkTarget(lot.Site,graph):null;
            if(access==null||TripQuery.SameWalkPoint(study.Anchor,access)){
                int seconds=access==null?-1:0;
                if(trace)PublishWalkTrace(lot,seconds);
                else study.Record(lot,seconds);
                return;
            }
            tracing=trace;
            walkOwner=study;
            if(study.Request.from)walks.QueueWalk(study.Anchor,access);
            else walks.QueueWalk(access,study.Anchor);
            walkBatch.Add(lot);
        }

        void StepWalkingAccess()
        {
            long start=Stopwatch.GetTimestamp();
            if(nextStudy!=null){
                var request=nextStudy;
                var trace=nextTrace;
                CloseWalkingAccess();
                if(request.token>0){
                    request.seconds=math.clamp(request.seconds,1,900);
                    study=new WalkStudy{Request=request};
                    nextTrace=trace;
                }
            }
            if(nextTrace!=null){
                if(study!=null&&(nextTrace.sequence==study.Request.sequence||nextTrace.site==0)){
                    traceSite=math.max(0,nextTrace.site);
                    walkingPath.Update("{}");
                }
                nextTrace=null;
            }
            if(walks.Busy){
                if(!walks.WalkReady)return;
                FinishWalkBatch();
                // Leave dispatch for the next frame if collecting the previous
                // results was already expensive. Trace requests take priority.
                if(traceSite==0&&(Stopwatch.GetTimestamp()-start)*10000>=Stopwatch.Frequency)return;
            }
            if(!open||study==null||study.Done&&traceSite==0||search.Busy||comparing||
               commands.Count>0||pendingSlot>=0||Game.SceneFlow.GameManager.instance.gameMode!=Game.GameMode.Game)return;
            if(study.Selection==null){
                study.Selection=network.StationPin(study.Request.token,out string error);
                if(study.Selection==null){WalkError(error??"Select the station again.");return;}
                PublishWalk();
            }
            var pin=study.Selection;
            pin.ExactEntrance=pin.Site!=Entity.Null;
            if(traceSite>0 || study.Ready && study.Results.Count==study.Index.Total){
                var latest=network.StationPin(study.Request.token,out string reason);
                if(latest==null||latest.Site!=pin.Site||latest.Stop!=pin.Stop){
                    WalkError(string.IsNullOrEmpty(reason)?"The station changed. Reopen its platforms.":reason);
                    return;
                }
            }
            if(!walks.WalkGraph(out var graph)){
                if(study.Waiting==0)study.Waiting=Clock.unscaledTime;
                if(Clock.unscaledTime-study.Waiting>12)WalkError("The walking network is busy. Try again.");
                return;
            }
            study.Waiting=0;
            // Explicit platforms must resolve to their own pedestrian access.
            // Ordinary Resolve would otherwise snap a missing stop to a road.
            var anchor=pin.Site==Entity.Null?network.Transit.Access(pin,graph):
                network.Resolve(pin,RouteLogic.Walk,graph);
            if(anchor==null||pin.Site!=Entity.Null&&anchor.Pin.Stop!=Entity.Null){
                WalkError("No pedestrian access here. Choose another entrance or platform.");
                return;
            }
            if(study.Anchor==null){
                study.Anchor=anchor;
                study.Roads=network.WalkRoadCount;
                study.Index=new Network.WalkIndex(network,anchor,study.Request.seconds);
                return;
            }
            if(!TripQuery.SameWalkPoint(study.Anchor,anchor)){
                WalkError("Station access changed. Select the station again.");
                return;
            }
            if(Clock.unscaledTime>=study.NextCheck||traceSite!=0){
                study.NextCheck=Clock.unscaledTime+.75f;
                if(study.Roads!=network.WalkRoadCount){
                    WalkError("The network changed. Recalculate walking access.");
                    return;
                }
            }
            if(traceSite>0){
                if(study.Results.TryGetValue(traceSite,out var selected))WalkOne(selected,graph,true);
                else PublishWalkTrace(null,-1);
                return;
            }
            if(!study.Ready){
                if(!study.Index.Scan())return;
                study.Ready=true;
                if(study.Index.Total==0)study.Notice="No nearby buildings found.";
                PublishWalk();
            }
            if(study.Results.Count==study.Index.Total){
                study.Done=true;
                PublishWalk();
                return;
            }
            if(study.Published!=study.Results.Count&&Clock.unscaledTime>=study.NextPublish){
                PublishWalk();
                return;
            }

            // Limit both work issued per update and the number of live readers.
            // Resolve one at minimum so slow machines still make progress.
            for(int i=0;i<4 && study.Results.Count+walkBatch.Count<study.Index.Total;i++){
                if(i>0&&(Stopwatch.GetTimestamp()-start)*10000>Stopwatch.Frequency*2)break;
                var site=study.Index.Next(out float2 point);
                var box=network.WalkLocation(site,point)?network.WalkShape(site):null;
                WalkOne(new WalkLot{Site=site,Position=point,Box=box},graph,false);
            }
        }

        void UpdateWalkingAccess()
        {
            if(walks==null||study==null&&nextStudy==null&&!walks.Busy)return;
            try{StepWalkingAccess();}
            catch(Exception ex){
                Mod.Log.Warn("Walking access unavailable: "+ex.Message);
                if(study!=null)WalkError("Could not finish walking access. Try another platform.");
                walkOwner=null;
            }
        }
    }
}
