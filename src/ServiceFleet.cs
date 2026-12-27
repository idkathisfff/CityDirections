using System;
using System.Collections.Generic;
using Game.Common;
using Game.Prefabs;
using Game.Routes;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using TransportStop=Game.Routes.TransportStop;
using Waypoint=Game.Routes.Waypoint;
using PublicTransport=Game.Vehicles.PublicTransport;

namespace CityDirections
{
    internal sealed partial class TransitData
    {
        // A service snapshot is reused by all candidate trips in this search.
        // Keep the roster, track data and timing table out of the UI binding.
        internal ServiceClock ClockFor(Service service)
        {
            if(!network.Valid(service.Entity)||service.Calls.Count<2)return null;
            uint frame=Frame;
            var clock=service.Clock;
            if(clock==null||clock.Frame>frame||
                (clock.Frame!=frame&&(Now-clock.Created>=2||frame-clock.Frame>=360)))
                service.Clock=new ServiceClock(this,service,frame);
            return service.Clock;
        }

        internal sealed partial class ServiceClock
        {
            internal sealed class Model
            {
                internal RideTiming.Stock Limits;
                internal TrainData Train;
                internal CarData Bus;
                internal int Count;
                internal Dictionary<int,RideTiming.Timing> Runs;
                internal bool Matches(RideTiming.Stock stock,TrainData train,CarData bus)=>
                    Limits.Speed==stock.Speed&&Limits.Acceleration==stock.Acceleration&&
                    Limits.Braking==stock.Braking&&Limits.AssumedRates==stock.AssumedRates&&
                    Limits.AssumedSpeed==stock.AssumedSpeed&&math.all(Train.m_Turning==train.m_Turning)&&
                    math.all(Bus.m_Turning==bus.m_Turning);
                internal float CurveLimit(RideTiming.Section p)
                {
                    float limit=p.Limit>0?p.Limit*2:Limits.Speed*2;
                    if(Train.m_Turning.x>0&&math.all(math.isfinite(Train.m_Turning)))
                        return DriveTiming.RoadSpeed(VehicleUtils.GetMaxDriveSpeed(Train,limit,p.Curvature));
                    if(Bus.m_Turning.x>0&&math.all(math.isfinite(Bus.m_Turning)))
                        return DriveTiming.RoadSpeed(VehicleUtils.GetMaxDriveSpeed(Bus,limit,p.Curvature));
                    return 0;
                }
            }
            internal readonly struct Choice
            {
                internal readonly Model Vehicle;
                internal readonly string Basis,WaitBasis,Skipped;
                internal readonly int Wait,UntilArrival;
                internal readonly Entity Departure;
                internal Choice(Model vehicle,string basis,int wait=0,string waitBasis=null,int arrival=-1,Entity departure=default,string skipped=null){
                    Departure=departure;Skipped=skipped;
                    Vehicle=vehicle;Basis=basis;Wait=wait;WaitBasis=waitBasis;UntilArrival=arrival;
                }
            }
            sealed class Vehicle
            {
                public Entity Entity,Front;
                public Model Model;
                public int Target;
                public uint Departure;
                public bool Here,Approaching,Full;
                // Cached once per frame snapshot, shared by all boarding stops.
                public float Incoming=float.NaN;
            }

            internal readonly float Created;
            internal readonly uint Frame;
            readonly uint sampleFrame;
            readonly float sampled;
            readonly EntityManager em;
            readonly Network network;
            readonly Service line;
            readonly TransitData data;
            readonly List<Vehicle> roster=new List<Vehicle>();
            readonly List<Model> models=new List<Model>();
            internal readonly Choice Typical;
            internal readonly float[] Dwell;
            internal readonly bool Modeled;
            readonly bool road;
            internal int ServingCount { get; private set; }

            internal ServiceClock(TransitData data,Service line,uint frame)
            {
                em=data.em;network=data.network;this.line=line;Frame=frame;Created=data.Now;this.data=data;
                Modeled=RideTiming.Applies(line.Info.type);
                road=RideTiming.Road(line.Info.type);
                Dwell=new float[line.Segments.Length];
                foreach(var c in line.Calls)
                    if(network.Valid(c.Place)&&em.HasComponent<TransportStop>(c.Place))
                        Dwell[c.Index]=TransitLogic.Positive(RouteUtils.GetStopDuration(line.Definition,em.GetComponentData<TransportStop>(c.Place)));

                // Position and boarding change faster than the route. Reuse
                // clipped geometry and motion profiles up to the traffic
                // refresh, only for this exact service and unchanged dwell.
                var previous=line.Clock;
                bool reuse=previous!=null&&frame>=previous.Frame&&frame-previous.sampleFrame<720&&
                    Created>=previous.sampled&&Created-previous.sampled<6;
                for(int i=0;reuse&&i<Dwell.Length;i++)reuse=previous.Dwell[i]==Dwell[i];
                sampled=reuse?previous.sampled:Created;
                sampleFrame=reuse?previous.sampleFrame:Frame;
                spans=reuse?previous.spans:new Dictionary<int,Run>();

                // A route vehicle can be a controller. Use the cars actually
                // attached to it, including trailers with a lower limit.
                if(em.HasBuffer<RouteVehicle>(line.Entity)){
                    var vehicles=em.GetBuffer<RouteVehicle>(line.Entity,true);
                    foreach(var entry in vehicles)ReadVehicle(entry.m_Vehicle);
                }
                if(!Modeled)return;
                string source="fleet";
                if(models.Count==0&&em.HasBuffer<VehicleModel>(line.Entity)){
                    source="line";
                    var options=em.GetBuffer<VehicleModel>(line.Entity,true);
                    foreach(var option in options){
                        var spec=new Spec();
                        Include(option.m_PrimaryPrefab,ref spec);
                        Include(option.m_SecondaryPrefab,ref spec);
                        Register(spec);
                    }
                }
                if(models.Count==0){
                    source="estimate";
                    models.Add(new Model{Limits=new RideTiming.Stock().Complete(line.Info.type)});
                }
                // Use a complete representative vehicle when no departure
                // can be identified. Prefer the slower one on a frequency tie.
                var typical=models[0];
                foreach(var m in models)if(m.Count>typical.Count || (m.Count==typical.Count &&
                    (m.Limits.Speed<typical.Limits.Speed || m.Limits.Speed==typical.Limits.Speed &&
                    (m.Limits.Acceleration<typical.Limits.Acceleration || m.Limits.Acceleration==typical.Limits.Acceleration &&
                    m.Limits.Braking<typical.Limits.Braking))))typical=m;
                Typical=new Choice(typical,source);
                foreach(var model in models){
                    if(reuse){
                        foreach(var old in previous.models){
                            if(!old.Matches(model.Limits,model.Train,model.Bus))continue;
                            model.Runs=old.Runs;
                            break;
                        }
                    }
                    if(model.Runs==null)model.Runs=new Dictionary<int,RideTiming.Timing>();
                }
            }

            struct Spec
            {
                internal RideTiming.Stock Limits;
                internal TrainData Train;
                internal CarData Bus;
            }
            void Include(Entity prefab,ref Spec spec)
            {
                if(!network.Valid(prefab))return;
                if(road&&em.HasComponent<CarData>(prefab)){
                    var bus=em.GetComponentData<CarData>(prefab);
                    if(spec.Limits.Speed<=0)spec.Bus=bus;
                    spec.Limits.Include(bus.m_MaxSpeed,bus.m_Acceleration,bus.m_Braking);
                }else if(!road&&em.HasComponent<TrainData>(prefab)){
                    var t=em.GetComponentData<TrainData>(prefab);
                    if(spec.Limits.Speed<=0)spec.Train=t;
                    spec.Limits.Include(t.m_MaxSpeed,t.m_Acceleration,t.m_Braking);
                }
            }
            void IncludeCar(Entity car,ref Spec spec)
            {
                if(network.Valid(car)&&em.HasComponent<PrefabRef>(car))
                    Include(em.GetComponentData<PrefabRef>(car).m_Prefab,ref spec);
            }
            Model Register(Spec spec)
            {
                if(spec.Limits.Speed<=0)return null;
                var stock=spec.Limits.Complete(line.Info.type);
                foreach(var m in models){
                    if(!m.Matches(stock,spec.Train,spec.Bus))continue;
                    m.Count++;
                    return m;
                }
                if(road)spec.Bus.m_MaxSpeed=stock.Speed*2;
                else spec.Train.m_MaxSpeed=stock.Speed*2;
                var item=new Model{Limits=stock,Train=spec.Train,Bus=spec.Bus,Count=1};
                models.Add(item);
                return item;
            }

            void ReadVehicle(Entity v)
            {
                if(!network.Valid(v)||!em.HasComponent<PublicTransport>(v))return;
                if(em.HasComponent<CurrentRoute>(v)&&em.GetComponentData<CurrentRoute>(v).m_Route!=line.Entity)return;
                var transit=em.GetComponentData<PublicTransport>(v);
                if(!Serving(transit.m_State))return;
                ServingCount++;
                Entity front=v;
                Model model=null;
                if(Modeled){
                    var spec=new Spec();
                    if(em.HasBuffer<LayoutElement>(v)){
                        var layout=em.GetBuffer<LayoutElement>(v,true);
                        if(layout.Length>0)front=layout[0].m_Vehicle;
                        foreach(var part in layout)IncludeCar(part.m_Vehicle,ref spec);
                    }
                    if(spec.Limits.Speed<=0)IncludeCar(v,ref spec);
                    model=Register(spec);
                }
                var w=em.HasComponent<Target>(v)?em.GetComponentData<Target>(v).m_Target:Entity.Null;
                int target=network.Valid(w)&&em.HasComponent<Waypoint>(w)?em.GetComponentData<Waypoint>(w).m_Index:-1;
                if(target<0||target>=line.Waypoints.Length||line.Waypoints[target]!=w){
                    // While a vehicle is boarding its next target can briefly
                    // be absent. Match a unique, confirmed platform only.
                    if((transit.m_State&PublicTransportFlags.Boarding)==0)return;
                    target=-1;
                    foreach(var call in line.Calls)if(IsBoarding(call,v)){
                        if(target>=0)return;
                        target=call.Index;
                    }
                    if(target<0)return;
                }
                roster.Add(new Vehicle{Entity=v,Front=front,Model=model,Target=target,Departure=transit.m_DepartureFrame,
                    Here=(transit.m_State&PublicTransportFlags.Boarding)!=0,
                    Approaching=(transit.m_State&PublicTransportFlags.Arriving)!=0,
                    Full=(transit.m_State&PublicTransportFlags.Full)!=0});
            }
        }
    }
}
