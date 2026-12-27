using System.Collections.Generic;
using Game.Prefabs;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;

namespace CityDirections
{
    internal sealed partial class TransitData
    {
        internal sealed class Call
        {
            public Service Service;
            public Entity Waypoint, Place;
            public int Index, Ordinal;
            public string Name,MapName;
            public float3 Point;
            public bool Available;
        }
        internal sealed class Service
        {
            public Entity Entity;
            public ServiceInfo Info;
            public TransportLineData Definition;
            public float Interval;
            public Entity[] Segments,Waypoints;
            internal ServiceClock Clock;
            public float[] Times;
            internal bool RecoverTiming;
            public readonly List<Call> Calls=new List<Call>();
            public readonly Dictionary<int,Call> At=new Dictionary<int,Call>();
            // The first pass scores exits using straight-line walks. A
            // later call may be much nearer once actual footpaths are used.
            // Stay on the same service and never pass the boarding stop again.
            internal Call LaterExit(Call board,Call exit,float3 destination)
            {
                if(board.Service!=this||exit.Service!=this||board==exit)return null;
                float original=math.distance(exit.Point,destination);
                if(original<TransitLogic.WalkSaving)return null;
                float best=original;
                Call closest=null;
                int remaining=TransitLogic.ForwardCount(exit.Ordinal-1,board.Ordinal-1,Calls.Count);
                for(int i=1;i<remaining;i++){
                    var stop=Calls[(exit.Ordinal-1+i)%Calls.Count];
                    if(!stop.Available)continue;
                    float distance=math.distance(stop.Point,destination);
                    if(distance<best){best=distance;closest=stop;}
                }
                return original-best>=TransitLogic.WalkSaving?closest:null;
            }
            public float Duration(int begin, int count)
            {
                float sum=0;
                for(int i=0;i<count;i++)sum+=Times[(begin+i)%Times.Length];
                return sum;
            }
        }

        // RouteInfo redistributes the whole stop interval over its shape
        // segments. Screen these costs before selecting a boarding or exit.
        // Affected buses can then use their full lane profile in the search.
        internal void ReadDuration(Service service,int index,RouteInfo info)
        {
            float meters=TransitLogic.Positive(info.m_Distance);
            float sample=TransitLogic.RunSample(info.m_Duration,meters/11.1f);
            if(sample==0&&info.m_Duration!=0){
                service.RecoverTiming=true;
                var segment=service.Segments[index];
                if(em.HasComponent<Game.Pathfind.PathInformation>(segment)){
                    var path=em.GetComponentData<Game.Pathfind.PathInformation>(segment);
                    if(meters==0)meters=TransitLogic.Positive(path.m_Distance);
                    sample=TransitLogic.RunSample(path.m_Duration,meters/11.1f);
                }
                if(sample==0)sample=meters/11.1f;
            }
            service.Times[index]=sample;
        }

        public StopInfo Stop(Call call,int elapsed=0)
        {
            int waiting=-1;
            if(network.Valid(call.Waypoint) && em.HasComponent<WaitingPassengers>(call.Waypoint))
                waiting=em.GetComponentData<WaitingPassengers>(call.Waypoint).m_Count;
            return new StopInfo { id=call.Waypoint.Index,name=call.Name,number=call.Ordinal,
                x=Network.Round(call.Point.x),z=Network.Round(call.Point.z),waiting=waiting,seconds=elapsed };
        }
        internal int ObservedWait(Call call)
        {
            int observed=0;
            if(network.Valid(call.Waypoint) && em.HasComponent<WaitingPassengers>(call.Waypoint))
                observed=em.GetComponentData<WaitingPassengers>(call.Waypoint).m_AverageWaitingTime;
            return observed;
        }
        public int Wait(Call call)
        {
            return TransitLogic.Wait(call.Service.Interval,ObservedWait(call));
        }
    }
}
