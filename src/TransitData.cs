using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Pathfind;
using Game.Routes;
using Game.Prefabs;
using Game.UI.InGame;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Clock = UnityEngine.Time;
using TransportStop = Game.Routes.TransportStop;
using Position = Game.Routes.Position;
using Route = Game.Routes.Route;

namespace CityDirections
{
    internal sealed partial class TransitData
    {
        float Now=>Clock.unscaledTime;
        uint Frame=>simulation.frameIndex;
        readonly Network network;
        readonly EntityManager em;
        readonly EntityQuery lineQuery;
        readonly Game.Simulation.TimeSystem time;
        readonly Game.Simulation.SimulationSystem simulation;
        internal readonly Dictionary<Entity,Service> Lines = new Dictionary<Entity,Service>();
        internal readonly Dictionary<int,Call> ById = new Dictionary<int,Call>();
        internal readonly List<Service> Ordered = new List<Service>();
        float lastScan = -100;
        int scanFrame = -1;

        public TransitData(Network network,EntityQuery lineQuery,Game.Simulation.TimeSystem time)
        {
            this.network=network;
            em=network.EM;
            this.lineQuery=lineQuery;
            this.time=time;
            simulation=time.World.GetOrCreateSystemManaged<Game.Simulation.SimulationSystem>();
        }
        public void Clear()
        {
            Lines.Clear(); ById.Clear(); Ordered.Clear();
            lastScan=-100; scanFrame=-1;
        }
        public void Refresh(bool force=false)
        {
            if(scanFrame==Clock.frameCount || (!force && Clock.unscaledTime-lastScan<8)) return;
            Clear();
            scanFrame=Clock.frameCount;
            lastScan=Clock.unscaledTime;
            using (var entities=lineQuery.ToEntityArray(Allocator.TempJob)) {
                foreach(var line in entities) {
                    if (!network.Valid(line)) continue;
                    ReadService(line);
                }
            }
            Ordered.Sort((a,b)=>{
                int order=string.CompareOrdinal(a.Info.type,b.Info.type);
                if(order==0) order=a.Info.number.CompareTo(b.Info.number);
                if(order==0) order=a.Entity.Index.CompareTo(b.Entity.Index);
                return order;
            });
        }

        static string Hex(UnityEngine.Color32 c) => "#"+c.r.ToString("X2")+c.g.ToString("X2")+c.b.ToString("X2");

        void ReadService(Entity line)
        {
            var prefab=em.GetComponentData<PrefabRef>(line).m_Prefab;
            if(!network.Valid(prefab) || !em.HasComponent<TransportLineData>(prefab))return;
            var def=em.GetComponentData<TransportLineData>(prefab);
            if(!def.m_PassengerTransport)return;
            var route=em.GetComponentData<Route>(line);
            var data=em.GetComponentData<TransportLine>(line);
            var points=em.GetBuffer<RouteWaypoint>(line,true);
            var segments=em.GetBuffer<RouteSegment>(line,true);
            if(points.Length<2 || segments.Length!=points.Length)return;
            bool day=RouteUtils.CheckOption(route,RouteOption.Day);
            bool night=RouteUtils.CheckOption(route,RouteOption.Night);
            bool enabled=!RouteUtils.CheckOption(route,RouteOption.Inactive) && (route.m_Flags & RouteFlags.Complete)!=0;
            var period=RouteUtils.GetPublicTransportMethods(time.normalizedTime);
            bool offHours=enabled && day!=night && (period & (day ? PathMethod.PublicTransportDay : PathMethod.PublicTransportNight))==0;
            int riders=0,capacity=0;
            int vehicles=TransportUIUtils.GetRouteVehiclesCount(em,line,ref riders,ref capacity);
            string type=def.m_TransportType.ToString();
            string color=em.HasComponent<Game.Routes.Color>(line)?Hex(em.GetComponentData<Game.Routes.Color>(line).m_Color):"#6550C8";
            float interval=math.isfinite(data.m_VehicleInterval) && data.m_VehicleInterval>0 ? data.m_VehicleInterval : 0;
            var info=new ServiceInfo {
                id=line.Index, number=em.HasComponent<RouteNumber>(line)?em.GetComponentData<RouteNumber>(line).m_Number:0,
                type=type,name=network.CurrentLineName(line,type),color=color,fare=data.m_TicketPrice,
                interval=(int)math.round(interval),active=enabled&&!offHours,offHours=offHours,vehicles=vehicles,riders=riders,capacity=capacity,
                shortage=(data.m_Flags & TransportLineFlags.NotEnoughVehicles)!=0,
                schedule=day&&!night?"Day":night&&!day?"Night":"Day & night"
            };
            var service=new Service{Entity=line,Definition=def,Info=info,Interval=interval,Times=new float[points.Length],Segments=new Entity[points.Length],Waypoints=new Entity[points.Length]};
            for(int i=0;i<points.Length;i++) {
                var seg=segments[i].m_Segment;
                service.Segments[i]=seg;
                if(network.Valid(seg) && em.HasComponent<RouteInfo>(seg)){
                    ReadDuration(service,i,em.GetComponentData<RouteInfo>(seg));
                }
                var w=points[i].m_Waypoint;
                service.Waypoints[i]=w;
                if(!network.Valid(w) || !em.HasComponent<Connected>(w) || !em.HasComponent<Position>(w))continue;
                var stop=em.GetComponentData<Connected>(w).m_Connected;
                if(!network.Valid(stop) || !em.HasComponent<TransportStop>(stop))continue;
                var p=em.GetComponentData<Position>(w).m_Position;
                if(!math.all(math.isfinite(p)))continue;
                var flags=em.GetComponentData<TransportStop>(stop).m_Flags;
                string name=network.StopName(w);
                var call=new Call {Service=service,Waypoint=w,Place=stop,Index=i,Ordinal=service.Calls.Count+1,Point=p,
                    Name=string.IsNullOrWhiteSpace(name) ? string.Format(GeneratedNames.Text("{0} stop {1}"),GeneratedNames.Text(type),service.Calls.Count+1) : name,
                    Available=(flags&StopFlags.Active)!=0 };
                service.At.Add(i,call); service.Calls.Add(call);
            }
            if(service.Calls.Count<2)return;
            info.stops=service.Calls.Count;
            // The same street often has several platforms or stops in a row.
            // The ordinal follows passenger stops only, skipping shaping points.
            var counts=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            foreach(var call in service.Calls) {
                counts.TryGetValue(call.Name,out int n);
                counts[call.Name]=n+1;
            }
            foreach(var call in service.Calls) {
                call.MapName=call.Name;
                if(counts[call.Name]>1)call.Name+=" · "+call.Ordinal;
                ById[call.Waypoint.Index]=call;
            }
            Lines[line]=service;Ordered.Add(service);
        }

        public Targets Access(Pin pin,NativePathfindData graph)
        {
            if(!network.Valid(pin.Stop)||!em.HasComponent<AccessLane>(pin.Stop))return null;
            var access=em.GetComponentData<AccessLane>(pin.Stop);
            var lane=access.m_Lane;
            if(!network.Valid(lane)||!em.HasComponent<Game.Net.Curve>(lane)||!graph.GetEdge(lane,out var id))return null;
            var spec=graph.GetReadOnlyData().GetEdge(id).m_Specification;
            if((spec.m_Methods & PathMethod.Pedestrian)==0 || !math.isfinite(access.m_CurvePos))return null;
            float t=math.saturate(access.m_CurvePos);
            var point=MathUtils.Position(em.GetComponentData<Game.Net.Curve>(lane).m_Bezier,t);
            var exact=new Pin{Position=point,Stop=pin.Stop,Name=pin.Name,ExactStop=pin.ExactStop};
            var result=new Targets{Pin=exact};
            result.Lanes.Add(new PathTarget(pin.Stop,lane,t,0));
            return result;
        }
    }
}
