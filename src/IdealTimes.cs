using System;
using System.Collections.Generic;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using NetCurve=Game.Net.Curve;
using TransportStop=Game.Routes.TransportStop;

namespace CityDirections
{
    // This table belongs to a single explicit what-if request. No lane speed,
    // stop or cost on the simulation's own graph is ever changed.
    internal sealed class IdealTimes
    {
        internal sealed class Service
        {
            public float[] Run,Dwell;
            internal TransitData.ServiceClock Clock;
            public readonly Dictionary<int,int> Index=new Dictionary<int,int>();
        }
        readonly Dictionary<Entity,Service> data=new Dictionary<Entity,Service>();
        internal Service Get(Entity line)=>data.TryGetValue(line,out var value)?value:null;

        static float VehicleSpeed(Network network,TransitData.Service line)
        {
            var em=network.EM;
            if(!em.HasBuffer<RouteVehicle>(line.Entity))return 0;
            var vehicles=em.GetBuffer<RouteVehicle>(line.Entity,true);
            foreach(var v in vehicles){
                if(!network.Valid(v.m_Vehicle)||!em.HasComponent<PrefabRef>(v.m_Vehicle))continue;
                var model=em.GetComponentData<PrefabRef>(v.m_Vehicle).m_Prefab;
                if(!network.Valid(model))continue;
                if(em.HasComponent<CarData>(model))return em.GetComponentData<CarData>(model).m_MaxSpeed;
                if(em.HasComponent<TrainData>(model))return em.GetComponentData<TrainData>(model).m_MaxSpeed;
            }
            return 0;
        }

        static float RunSeconds(Network network,Entity segment,string type,float cap,float meters,float duration,float dwell)
        {
            // Road services may already include queues in both the measured
            // run and path duration. Reconstruct an uncongested trip from
            // the service's clipped vehicle lanes instead of subtracting wait.
            bool surface=RideTiming.Road(type);
            var em=network.EM;
            if(surface && em.HasBuffer<PathElement>(segment)){
                var lanes=em.GetBuffer<PathElement>(segment,true);
                float time=0,covered=0;
                foreach(var item in lanes){
                    var lane=item.m_Target;
                    if(!network.Valid(lane)||!em.HasComponent<NetCurve>(lane))continue;
                    float length=em.GetComponentData<NetCurve>(lane).m_Length*
                        math.abs(item.m_TargetDelta.y-item.m_TargetDelta.x);
                    float speed=em.HasComponent<Game.Net.CarLane>(lane)?em.GetComponentData<Game.Net.CarLane>(lane).m_SpeedLimit:
                        em.HasComponent<Game.Net.TrackLane>(lane)?em.GetComponentData<Game.Net.TrackLane>(lane).m_SpeedLimit:0;
                    if(!(length>0 && speed>0))continue;
                    time+=TransitLogic.LaneSeconds(length,speed,cap,0);
                    covered+=length;
                }
                if(covered>0 && time>0)return time+math.max(0,meters-covered)*.09f;
            }
            if(surface){
                float vehicle=DriveTiming.RoadSpeed(cap);
                return meters/(vehicle>0?math.min(vehicle,11.1f):11.1f);
            }
            // Water and air services retain their ride
            // times. Their terminal dwell is not part of an arrival.
            if(duration>dwell)return duration-dwell;
            if(duration>0)return duration;
            return meters/(cap>0?cap:14);
        }

        internal void Add(Network network,TransitData.Service service,NativePathfindData graph,PathMethod allowed)
        {
            var em=network.EM;
            int n=service.Segments.Length;
            var times=new Service{Run=new float[n],Dwell=new float[n]};
            data[service.Entity]=times;
            foreach(var call in service.Calls){
                times.Index[call.Waypoint.Index]=call.Index;
                if(network.Valid(call.Place)&&em.HasComponent<TransportStop>(call.Place))
                    times.Dwell[call.Index]=TransitLogic.Positive(RouteUtils.GetStopDuration(
                        service.Definition,em.GetComponentData<TransportStop>(call.Place)));
            }
            if(RideTiming.Applies(service.Info.type)){
                times.Clock=network.Transit.ClockFor(service);
                // A line can vanish during a search. Do not price a stale
                // rail trip using the raw segment duration.
                if(times.Clock==null&&RideTiming.Rail(service.Info.type)){
                    for(int i=0;i<n;i++)times.Run[i]=float.PositiveInfinity;
                    return;
                }
            }
            float cap=times.Clock==null?VehicleSpeed(network,service):0;
            for(int i=0;i<n;i++){
                var segment=service.Segments[i];
                times.Run[i]=float.PositiveInfinity;
                if(!network.Valid(segment)||!graph.GetEdge(segment,out var edge))continue;
                var spec=graph.GetReadOnlyData().GetEdge(edge).m_Specification;
                if((spec.m_Methods&allowed)==0||(spec.m_Flags&EdgeFlags.Forward)==0||
                    !math.isfinite(spec.m_Length)||spec.m_Length<0)continue;
                // One vehicle cost per passenger interval. The zeroes between
                // calls are only intermediate geometry, not passenger stops.
                if(times.Clock!=null){
                    times.Run[i]=0;
                    if(service.At.ContainsKey(i)){
                        float clear=times.Clock.Time(i,times.Clock.Typical.Vehicle).Clear;
                        times.Run[i]=clear>0?clear:float.PositiveInfinity;
                    }
                    continue;
                }
                times.Run[i]=RunSeconds(network,segment,service.Info.type,cap,
                    spec.m_Length,service.Times[i],times.Dwell[(i+1)%n]);
            }
        }

        internal static bool Drive(Itinerary trip,Network network,NativePathfindData graph,
            out float free,out float actual)
        {
            free=actual=0;
            foreach(var step in trip.Source)if(!graph.GetEdge(step.m_Target,out _))return false;
            return trip.DrivingTimes(network,out free,out actual);
        }
    }

    internal sealed partial class Itinerary
    {
        internal List<PathfindPath> Source;
        internal float NormalSeconds,NormalWait;
        internal float SimulationSeconds,NormalSimulationSeconds;
        internal float IdealTransit(IdealTimes table,bool apply)
        {
            if(Journey==null||!Journey.complete||HasGap||Journey.boardings==0)return float.PositiveInfinity;
            int index=0,total=0,walked=0,simulated=0;
            foreach(var leg in Journey.legs){
                if(leg.kind=="walk"){walked+=leg.seconds;continue;}
                var ride=rides[index++];
                var times=table.Get(ride.Line);
                if(times==null || ride.FirstIndex<0 || ride.Count>times.Run.Length)return float.PositiveInfinity;
                if(times.Clock!=null){
                    // Preserve segment access checks, then reprice the whole
                    // ride with one vehicle at this passenger's boarding time.
                    for(int k=0;k<ride.Count;k++)
                        if(!math.isfinite(times.Run[(ride.FirstIndex+k)%times.Run.Length]))return float.PositiveInfinity;
                    if(!times.Clock.ClearRide(leg,ride.FirstIndex,walked+simulated,apply,out int seconds,out int interval))
                        return float.PositiveInfinity;
                    simulated+=interval;
                    if(apply){leg.wait=0;leg.waitBasis=leg.waitReason=null;leg.untilArrival=-1;leg.readyIn=0;}
                    total+=seconds;
                    continue;
                }
                int previous=0;
                float elapsed=0;
                for(int j=0;j<leg.stops.Count-1;j++){
                    var a=leg.stops[j];var b=leg.stops[j+1];
                    if(!times.Index.TryGetValue(a.id,out var from)||!times.Index.TryGetValue(b.id,out var to))return float.PositiveInfinity;
                    int n=TransitLogic.ForwardCount(from,to,times.Run.Length);
                    if(n<=0)return float.PositiveInfinity;
                    for(int k=0;k<n;k++)elapsed+=times.Run[(from+k)%times.Run.Length];
                    if(!math.isfinite(elapsed))return float.PositiveInfinity;
                    previous=math.max(previous+1,(int)math.round(elapsed));
                    if(apply)b.seconds=previous;
                    if(j+2<leg.stops.Count)elapsed+=times.Dwell[to];
                }
                if(apply){
                    leg.seconds=leg.simulationSeconds=previous;leg.wait=leg.trafficSeconds=leg.measuredStops=0;
                    leg.waitBasis=leg.waitReason=null;leg.untilArrival=-1;leg.readyIn=0;
                }
                total+=previous;simulated+=previous;
            }
            if(apply){
                NormalSeconds=Seconds;NormalWait=Wait;
                NormalSimulationSeconds=SimulationSeconds;
                SimulationSeconds=Journey.simulationSeconds=simulated+Journey.walkSeconds;
                Journey.rideSeconds=total;Journey.waitSeconds=0;
                Wait=0;Seconds=Journey.total;
            }
            return total+Journey.walkSeconds;
        }
    }
}
