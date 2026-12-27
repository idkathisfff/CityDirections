using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.UI.Binding;
using Game.Net;
using Newtonsoft.Json;
using Unity.Entities;
using Unity.Mathematics;
using Clock=UnityEngine.Time;

namespace CityDirections
{
    internal struct TrafficRoad
    {
        public Entity Edge;
        public Bezier4x3 Curve;
        public int MapIndex,Weight;
        public TrafficScale Color;

        // NetColorSystem.UpdateEdgeColorsJob stores separate bytes for the
        // two endpoints. A 0/0 history slot is empty, not a stopped queue.
        internal static float Flow(float4 duration,float4 distance)
        {
            float4 speed=math.select(new float4(1),NetUtils.GetTrafficFlowSpeed(duration,distance),duration>0);
            float value=math.csum(speed)*.125f+math.cmin(speed)*.5f;
            return math.isfinite(value)?math.saturate(value):1;
        }
        internal static float Volume(float4 distance)
        {
            float value=math.csum(math.sqrt(math.max(0,distance)*5.3333335f))*.25f/20;
            return math.isfinite(value)?math.saturate(value):0;
        }
        internal static int2 Value(float4 duration,float4 distance)
            =>(int2)math.round(new float2(Flow(duration,distance),Volume(distance))*255);

        public static TrafficScale Read(Network network,Entity edge,int layer,float2 span)
        {
            if(layer==0||!network.RoadColors(edge,out var a,out var b))return default;
            float2 first=math.lerp(a,b,span.x),last=math.lerp(a,b,span.y);
            return new TrafficScale(layer,first.x,last.x,first.y,last.y);
        }
        public static Bezier4x3 Cut(Bezier4x3 c,int ink)=>ink<16?c:
            MathUtils.Cut(c,new float2(TrafficScale.Start(ink),TrafficScale.End(ink)));
    }

    internal sealed partial class Network
    {
        // The game joins endpoint colours where two road meshes touch
        // without separate intersection geometry. Cache topology for the
        // current street snapshot and share recent samples across both maps.
        struct EdgeReading
        {
            public Edge Ends;
            public bool JoinStart,JoinEnd;
            public int2 A,B;
            public float Time;
        }
        readonly Dictionary<Entity,EdgeReading> trafficCache=new Dictionary<Entity,EdgeReading>();

        static bool Separate(EdgeNodeGeometry node)=>math.any(node.m_Left.m_Length>.05f)||math.any(node.m_Right.m_Length>.05f);

        bool RawRoad(Entity edge,float now,out EdgeReading item)
        {
            bool known=trafficCache.TryGetValue(edge,out item);
            if(known&&now>=item.Time&&now-item.Time<.75f)return true;
            if(!EM.HasComponent<Road>(edge)||!EM.HasComponent<Edge>(edge))return false;
            if(!known){
                item.Ends=EM.GetComponentData<Edge>(edge);
                item.JoinStart=!EM.HasComponent<StartNodeGeometry>(edge)||
                    !Separate(EM.GetComponentData<StartNodeGeometry>(edge).m_Geometry);
                item.JoinEnd=!EM.HasComponent<EndNodeGeometry>(edge)||
                    !Separate(EM.GetComponentData<EndNodeGeometry>(edge).m_Geometry);
            }
            var r=EM.GetComponentData<Road>(edge);
            item.A=TrafficRoad.Value(r.m_TrafficFlowDuration0,r.m_TrafficFlowDistance0);
            item.B=TrafficRoad.Value(r.m_TrafficFlowDuration1,r.m_TrafficFlowDistance1);
            item.Time=now;
            trafficCache[edge]=item;
            return true;
        }
        int2 Joined(Entity node,Entity own,int2 ownValue,float now)
        {
            if(!EM.HasBuffer<ConnectedEdge>(node))return ownValue;
            var edges=EM.GetBuffer<ConnectedEdge>(node,true);
            int count=1;
            int2 sum=ownValue;
            foreach(var connection in edges){
                var other=connection.m_Edge;
                if(other==own||!RawRoad(other,now,out var r))continue;
                if(r.Ends.m_Start==node)sum+=r.A;
                else if(r.Ends.m_End==node)sum+=r.B;
                else continue;
                count++;
            }
            return sum/count;
        }
        internal bool RoadColors(Entity edge,out float2 a,out float2 b)
        {
            float now=Clock.unscaledTime;
            if(!RawRoad(edge,now,out var r)){a=b=default;return false;}
            a=(float2)(r.JoinStart?Joined(r.Ends.m_Start,edge,r.A,now):r.A)/255;
            b=(float2)(r.JoinEnd?Joined(r.Ends.m_End,edge,r.B,now):r.B)/255;
            return true;
        }
    }

    internal sealed partial class Itinerary
    {
        public readonly List<int> TrafficParts=new List<int>();
        public bool RefreshTraffic(Network network,int layer)
        {
            bool changed=false,timeChanged=false;
            for(int i=0;i<Links.Count;i++){
                var part=Links[i];
                if(!part.Motor)continue;
                TrafficScale color=default;
                if(part.Road!=Entity.Null)color=TrafficRoad.Read(network,part.Road,layer,part.EdgeSpan);
                bool connector=part.Road==Entity.Null && (layer==1 || layer==3);
                if((driving!=null||connector) && network.EM.HasComponent<CarLane>(part.Entity)){
                    var lane=network.EM.GetComponentData<CarLane>(part.Entity);
                    if(connector){
                        float speed=1-lane.m_FlowOffset/256f;
                        color=new TrafficScale(layer,speed,speed,0,0);
                    }
                    if(driving!=null)timeChanged|=driving.Update(i,lane.m_SpeedLimit,network.DriveLoss(part.Entity,part.Road,part.EdgeSpan,lane));
                }
                if(color.Key==part.Traffic.Key)continue;
                part.Traffic=color;
                Links[i]=part;
                changed=true;
            }
            if(changed){
                Delayed=0;
                TrafficParts.Clear();
                for(int i=0;i<Links.Count;i++){
                    var part=Links[i];
                    if(part.Traffic.Peak<2)continue;
                    int t=0;
                    while(part.Traffic.Next(ref t,out int ink)){
                        if((ink&3)<2)continue;
                        TrafficParts.Add(i);TrafficParts.Add(ink);
                        Delayed+=ink<16?part.Length:MathUtils.Length(TrafficRoad.Cut(part.Curve,ink));
                    }
                }
            }
            // Display colours (including volume) never change the ETA.
            if(timeChanged && driving.Measure(out float clear,out float seconds)){
                changed|=math.round(Seconds)!=math.round(seconds);
                changed|=math.round(ClearDriveSeconds)!=math.round(clear);
                ClearDriveSeconds=clear;
                float elapsed=driving.Simulation(clear,seconds);
                changed|=math.round(SimulationSeconds)!=math.round(elapsed);
                SimulationSeconds=elapsed;
                Seconds=seconds;
            }
            return changed;
        }
    }

    public partial class DirectionsUISystem
    {
        int trafficLayer=1,trafficIndex,detailTrafficIndex;
        uint trafficFrame;
        float nextTraffic;
        bool restartTraffic=true,trafficChanged,detailChanged;
        Itinerary sampledRoute;
        ValueBinding<string> nearbyTraffic;
        readonly List<TrafficRoad> tripRoads=new List<TrafficRoad>();
        readonly List<TrafficRoad> lineRoads=new List<TrafficRoad>();
        readonly List<TrafficRoad> highlightedRoads=new List<TrafficRoad>();
        readonly List<int> trafficParts=new List<int>();

        void ResetTraffic()
        {
            restartTraffic=true;
            trafficIndex=detailTrafficIndex=0;
            highlightedRoads.Clear();
            nearbyTraffic?.Update("{}");
            sampledRoute=painted=null;
        }
        void UpdateTraffic()
        {
            bool line=ViewingLine && serviceShape!=null;
            if(!line && search.Theoretical){detailTrafficIndex=0;return;}
            var route=line?serviceShape:Active;
            if(route==null){
                // A pre-trip layer belongs only to the map. Never draw the
                // entire network over the 3D city when there is no trip.
                if(detailId==0 || !browseTraffic)return;
                if(detailTrafficIndex==0 && Clock.unscaledTime>=nextTraffic && trafficFrame!=simulation.frameIndex){
                    detailChanged=false;detailTrafficIndex=1;
                }
                if(detailTrafficIndex==1){nextTraffic=Clock.unscaledTime+6;trafficFrame=simulation.frameIndex;}
                if(detailTrafficIndex!=0)
                    SampleStreets(detailRoads,ref detailTrafficIndex,ref detailChanged,512,1,false,false,true);
                return;
            }
            int layer=mode==RouteLogic.Drive || mode==RouteLogic.Observe || mode==RouteLogic.Transit?trafficLayer:0;
            float now=Clock.unscaledTime;
            uint frame=simulation.frameIndex;
            if(restartTraffic || route!=sampledRoute || (trafficIndex==0 && now>=nextTraffic && trafficFrame!=frame)){
                trafficFrame=frame;
                sampledRoute=route;
                nextTraffic=now+6;
                bool changed=false;
                if(line){
                    if(route.RefreshTraffic(network,layer)){
                        publishLine?.Invoke();
                        painted=null;
                    }
                }else{
                    foreach(var option in search.Routes){
                        changed|=option.RefreshTraffic(network,layer);
                        // The selected journey follows its departure board
                        // in UpdateTransitPanel. Alternatives keep the slower
                        // traffic refresh and never trigger extra map reads.
                        if(option.Journey!=null&&(option!=route||!hasConditions))
                            changed|=option.RefreshTransitTimes(network);
                    }
                    if(changed){painted=null;routeSnapshot=null;dirty=true;}
                }
                if(trafficIndex==0){
                    trafficChanged=restartTraffic;
                    trafficIndex=layer!=0?1:0;
                }
                if(detailId!=0 && detailTrafficIndex==0 && layer!=0){
                    detailChanged=restartTraffic;
                    detailTrafficIndex=1;
                }
                restartTraffic=false;
            }
            if(layer==0){detailTrafficIndex=0;return;}

            // The 3D overlay stays with the trip. Panning the overview only
            // restarts its own small queue, never the route or bus timing jobs.
            // Keep the same per-frame road read budget across both views.
            int budget=512;
            if(detailTrafficIndex!=0)
                budget-=SampleStreets(detailRoads,ref detailTrafficIndex,ref detailChanged,
                    trafficIndex==0?budget:320,layer,line,false,true);
            if(trafficIndex!=0 && budget>0)
                SampleStreets(line?lineRoads:tripRoads,ref trafficIndex,ref trafficChanged,
                    budget,layer,line,true,detailId==0);
        }

        void RestartDetailTraffic()
        {
            detailChanged=true;
            detailTrafficIndex=1;
        }

        int SampleStreets(List<TrafficRoad> watch,ref int index,ref bool changed,int budget,
                          int layer,bool line,bool city,bool publish)
        {
            int first=index-1,end=math.min(watch.Count,first+budget);
            for(int i=first;i<end;i++){
                var road=watch[i];
                var color=TrafficRoad.Read(network,road.Edge,layer,new float2(0,1));
                if(road.Color.Key==color.Key)continue;
                road.Color=color;
                watch[i]=road;
                changed=true;
            }
            index=end<watch.Count?end+1:0;
            if(index!=0 || !changed)return end-first;
            if(city){
                // Keep the 3D navigation view light. The independent overview
                // layer below covers all streets, including free-flowing ones.
                highlightedRoads.Clear();painted=null;
                for(int band=3;band>=2;band--){
                    foreach(var road in watch){
                        if(highlightedRoads.Count>=1800)break;
                        if(road.Color.Peak==band)highlightedRoads.Add(road);
                    }
                }
            }
            if(publish){
                trafficParts.Clear();
                foreach(var road in watch){
                    if(road.MapIndex<0)continue;
                    int t=0;
                    while(road.Color.Next(ref t,out int ink)){
                        trafficParts.Add(road.MapIndex);trafficParts.Add(ink);
                    }
                }
                nearbyTraffic.Update(JsonConvert.SerializeObject(new {id=line?mapped.Entity.Index:0,detailId,
                    layer,parts=trafficParts}));
            }
            return end-first;
        }
    }
}
