using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace CityDirections
{
    internal sealed partial class Network
    {
        internal float2 EdgeSpan(Entity lane,float2 delta)
        {
            float2 ends=EM.HasComponent<EdgeLane>(lane)?EM.GetComponentData<EdgeLane>(lane).m_EdgeDelta:new float2(0,1);
            return math.saturate(ends.x+(ends.y-ends.x)*math.saturate(delta));
        }

        // Use the same joined endpoints as Flow, even when the overlay is
        // hidden or showing volume. Node connectors use their own lane flow.
        internal float2 RouteFlow(Entity road,float2 span,byte offset)
        {
            if(road!=Entity.Null&&RoadColors(road,out var a,out var b))
                return math.lerp(new float2(a.x),new float2(b.x),span);
            return new float2(1-offset/256f);
        }
        internal byte DriveLoss(Entity lane,Entity road,float2 span,CarLane car)
        {
            if(car.m_FlowOffset==0)return 0;
            byte loss=RoadPace.Loss(car.m_FlowOffset,Demand(lane,road));
            if(!RoadPace.NeedsRoad(loss))return loss;
            float2 flow=RouteFlow(road,span,car.m_FlowOffset);
            return RoadPace.Confirm(loss,flow.x,flow.y);
        }

        // A bus can spend just part of a stop interval on the motorway.
        // Keep its urban lane readings unchanged.
        internal byte BusLoss(Entity lane,float2 delta,CarLane car,out bool highway)
        {
            highway=(car.m_Flags&CarLaneFlags.Highway)!=0;
            if(!highway||car.m_FlowOffset==0)return car.m_FlowOffset;
            return DriveLoss(lane,Parent(lane),EdgeSpan(lane,delta),car);
        }

        // Use the same two time-of-day buckets as TrafficFlowSystem. A
        // lane's normalized duration measures demand even in standing queues.
        internal float Demand(Entity lane,Entity road)
        {
            float4 duration=default;
            bool direct=EM.HasComponent<LaneFlow>(lane);
            if(direct)duration=EM.GetComponentData<LaneFlow>(lane).m_Duration;
            if(EM.HasComponent<SecondaryFlow>(lane)){
                duration+=EM.GetComponentData<SecondaryFlow>(lane).m_Duration;
                direct=true;
            }
            if(!direct){
                // The pathfinder can return a grouped lane. Only use road
                // demand for support, never the speed of opposing traffic.
                if(road==Entity.Null||!EM.HasComponent<Road>(road))return -1;
                var r=EM.GetComponentData<Road>(road);
                duration=math.max(r.m_TrafficFlowDuration0,r.m_TrafficFlowDuration1);
            }
            float phase=DayFraction*4;
            int i=(int)phase;
            float value=math.lerp(duration[i&3],duration[(i+1)&3],phase-i);
            return math.isfinite(value)?math.max(0,value):-1;
        }
    }
}
