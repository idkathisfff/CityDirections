using System;
using System.Collections.Generic;
using Game.Routes;
using Game.UI.InGame;
using Game.Vehicles;
using Game.Prefabs;
using Unity.Entities;

namespace CityDirections
{
    internal sealed partial class TransitData
    {
        static bool Serving(PublicTransportFlags state)=>
            (state&PublicTransportFlags.EnRoute)!=0 &&
            (state&(PublicTransportFlags.AbandonRoute|PublicTransportFlags.Returning|PublicTransportFlags.Disabled|PublicTransportFlags.DummyTraffic))==0;

        // Count the next vehicle as a consist. Looking at the leading engine
        // alone would report no seats on many trains.
        void AddPassengers(Entity vehicle,ref int count,ref int seats)
        {
            if(!network.Valid(vehicle)||!em.HasComponent<PrefabRef>(vehicle))return;
            var prefab=em.GetComponentData<PrefabRef>(vehicle).m_Prefab;
            if(!network.Valid(prefab)||!em.HasComponent<PublicTransportVehicleData>(prefab)||
                !em.HasBuffer<Passenger>(vehicle))return;
            seats+=em.GetComponentData<PublicTransportVehicleData>(prefab).m_PassengerCapacity;
            count+=em.GetBuffer<Passenger>(vehicle,true).Length;
        }
        internal void Onboard(Entity v,out int count,out int capacity)
        {
            count=capacity=0;
            if(!network.Valid(v))return;
            if(!em.HasBuffer<LayoutElement>(v)){
                AddPassengers(v,ref count,ref capacity);
                return;
            }
            var consist=em.GetBuffer<LayoutElement>(v,true);
            if(consist.Length==0)AddPassengers(v,ref count,ref capacity);
            for(int i=0;i<consist.Length;i++)AddPassengers(consist[i].m_Vehicle,ref count,ref capacity);
        }
        // The live stop board and planned transfers share a service clock.
        internal object Conditions(Call boarding,uint frame,IList<StopInfo> calls=null,TransitLeg planned=null)
        {
            var service=boarding.Service;
            var line=service.Entity;
            if(!network.Valid(line) || !network.Valid(boarding.Waypoint))return null;
            int riders=0,capacity=0;
            int vehicles=TransportUIUtils.GetRouteVehiclesCount(em,line,ref riders,ref capacity);
            var clock=ClockFor(service);
            if(clock==null)return null;
            var board=clock.Board(boarding.Index);
            var arrivals=new List<int>(3);
            var departures=new List<int>(3);
            int elapsed=frame>clock.Frame?(int)((frame-clock.Frame)/60):0;
            int serving=clock.ServingCount;
            bool boardingNow=false;
            int plannedIndex=-1;
            Entity next=Entity.Null;
            foreach(var item in board){
                if(item.Leaves<elapsed)continue;
                if(arrivals.Count==0){next=item.Entity;boardingNow=item.Here;}
                if(planned!=null&&planned.untilArrival>=0&&planned.vehicleIndex==item.Entity.Index&&
                    planned.vehicleVersion==item.Entity.Version&&network.Valid(item.Entity)&&!item.Full)
                    plannedIndex=arrivals.Count;
                arrivals.Add(Math.Max(0,item.Arrival-elapsed));
                departures.Add(item.Leaves-elapsed);
                if(arrivals.Count==3)break;
            }
            Onboard(next,out var nextRiders,out var nextCapacity);
            Dictionary<int,int> queues=null;
            if(calls!=null) {
                queues=new Dictionary<int,int>();
                foreach(var p in calls)
                    if(ById.TryGetValue(p.id,out var call)&&call.Service.Entity==line)
                        queues[p.id]=Stop(call).waiting;
            }
            return new { line=service.Info.id, stop=boarding.Waypoint.Index, arrivals, departures, plannedIndex, boardingNow, waiting=Stop(boarding).waiting,
                vehicles, serving, riders, capacity, nextRiders, nextCapacity, queues };
        }
    }
}
