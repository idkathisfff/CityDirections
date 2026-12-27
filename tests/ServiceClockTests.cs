// Offline integration check. Use the installed game's actual component
// types, curve math, vehicle turning limits, boarding and departure helpers.
// Only entity storage, the frame clock and the pathfinding inputs are local.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Colossal.Mathematics;
using Game.Common;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using CarLane=Game.Net.CarLane;
using TrackLane=Game.Net.TrackLane;
using Curve=Game.Net.Curve;
using PublicTransport=Game.Vehicles.PublicTransport;
using Waypoint=Game.Routes.Waypoint;
using TransportStop=Game.Routes.TransportStop;
using Service=CityDirections.TransitData.Service;

class ServiceClockTests
{
    static int Main(string[] args)
    {
        var managed=Path.GetFullPath(args[0]);
        AppDomain.CurrentDomain.AssemblyResolve+=(o,e)=>{
            var file=Path.Combine(managed,new AssemblyName(e.Name).Name+".dll");
            return File.Exists(file)?Assembly.LoadFrom(file):null;
        };
        try{Run();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()=>CityDirections.ClockCases.Run();
}

namespace CityDirections
{
    // Every buffer except the empty route modifier list is iterated here.
    // The one-vehicle departure helper explicitly skips that list.
    sealed class Buffer<T>:List<T> where T:unmanaged,IBufferElementData
    {
        internal int Length=>Count;
        public static implicit operator DynamicBuffer<T>(Buffer<T> input){
            if(input!=null&&input.Count>0)throw new InvalidOperationException("Native modifier data isn't part of the fixture.");
            return default;
        }
    }
    sealed class EntityManager
    {
        readonly Dictionary<(Entity,Type),object> items=new Dictionary<(Entity,Type),object>();
        int last;
        internal int Reads;
        internal Entity New()=>new Entity{Index=++last,Version=1};
        internal void Set<T>(Entity e,T value)=>items[(e,typeof(T))]=value;
        internal bool HasComponent<T>(Entity e)=>items.ContainsKey((e,typeof(T)));
        internal T GetComponentData<T>(Entity e){Reads++;return (T)items[(e,typeof(T))];}
        internal void Add<T>(Entity e,params T[] entries) where T:unmanaged,IBufferElementData
        {
            if(!HasBuffer<T>(e))Set(e,new Buffer<T>());
            GetBuffer<T>(e,true).AddRange(entries);
        }
        internal bool HasBuffer<T>(Entity e) where T:unmanaged,IBufferElementData=>HasComponent<Buffer<T>>(e);
        internal Buffer<T> GetBuffer<T>(Entity e,bool readOnly) where T:unmanaged,IBufferElementData=>GetComponentData<Buffer<T>>(e);
    }
    static class TransportUIUtils
    {
        internal static int GetRouteVehiclesCount(EntityManager em,Entity e,ref int riders,ref int capacity)=>
            em.HasBuffer<RouteVehicle>(e)?em.GetBuffer<RouteVehicle>(e,true).Length:0;
    }
    sealed partial class Network
    {
        internal EntityManager EM=new EntityManager();
        internal float DayFraction;
        internal Entity Parent(Entity lane)=>EM.HasComponent<Owner>(lane)?EM.GetComponentData<Owner>(lane).m_Owner:Entity.Null;
        internal bool RoadColors(Entity edge,out float2 a,out float2 b){
            a=b=default;
            if(!EM.HasComponent<float2>(edge))return false;
            var endpoints=EM.GetComponentData<float2>(edge);
            a.x=endpoints.x;b.x=endpoints.y;
            return true;
        }
        internal TransitData Transit;
        internal Network(){Transit=new TransitData(this);}
        internal static float Round(float f)=>f;
        internal bool Valid(Entity e)=>e.Index>0&&e.Version==1;
    }
    internal sealed partial class TransitData
    {
        readonly Network network;
        readonly EntityManager em;
        internal readonly Dictionary<Entity,Service> Lines=new Dictionary<Entity,Service>();
        internal readonly Dictionary<int,Call> ById=new Dictionary<int,Call>();
        internal uint Frame=60000;
        internal float Now=20;
        internal TransitData(Network value){network=value;em=value.EM;}
    }
    internal sealed partial class Itinerary
    {
        internal TransitJourney Journey=new TransitJourney();
        internal bool HasGap;
        internal float Wait,Seconds;
        internal bool DrivingTimes(Network n,out float free,out float actual){free=actual=0;throw new NotSupportedException();}
        internal class Ride{internal int FirstIndex,Count;internal Entity Line;}
        readonly List<Ride> rides=new List<Ride>();
        internal void Walk(int seconds)=>Journey.Add(new TransitLeg{kind="walk",seconds=seconds,meters=(int)(seconds*1.4)});
        internal TransitLeg Add(Service line,params int[] calls)
        {
            var leg=new TransitLeg{kind="ride",line=line.Info,seconds=1,wait=700,stops=new List<StopInfo>()};
            foreach(int k in calls)leg.stops.Add(new StopInfo{id=line.Waypoints[k].Index});
            Journey.Add(leg);
            rides.Add(new Ride{Line=line.Entity,FirstIndex=calls[0],Count=TransitLogic.ForwardCount(calls[0],calls[calls.Length-1],line.Segments.Length)});
            return leg;
        }
    }
    sealed class ClockCases
    {
        static int checks;
        static void Check(bool value,string message){
            if(!value)throw new Exception("FAIL clock "+message);
            checks++;
        }
        static bool Near(float value,float expected)=>Math.Abs(value-expected)<.02f;
        readonly Network net=new Network();
        EntityManager em=>net.EM;
        TransitData data=>net.Transit;

        // Four directed segments, calls at 0, 2, 3 and a shaping waypoint at 1.
        // Each run is one kilometre including a clipped or reversed lane.
        Service Line(string type="Train",bool geometry=true,byte flow=0,float curve=0,float limit=40)
        {
            var line=new Service{Entity=em.New(),Definition=new TransportLineData{m_StopDuration=15},
                Interval=120,Segments=new Entity[4],Waypoints=new Entity[4],Times=new float[4]};
            line.Info=new ServiceInfo{id=line.Entity.Index,type=type,active=true,name=type};
            data.Lines.Add(line.Entity,line);
            for(int i=0;i<4;i++){
                var w=line.Waypoints[i]=em.New();
                em.Set(w,new Waypoint{m_Index=i});
                if(i!=1){
                    var place=em.New();
                    em.Set(place,new TransportStop{m_LoadingFactor=1});
                    var call=new TransitData.Call{Index=i,Waypoint=w,Place=place,Service=line,Ordinal=line.Calls.Count+1,
                        Point=new float3(i==0?0:i==2?1000:500,0,0)};
                    line.Calls.Add(call);line.At.Add(i,call);data.ById.Add(w.Index,call);
                }
                var s=line.Segments[i]=em.New();
                float meters=i<2?500:1000;
                line.Times[i]=i<2?20:40;
                em.Set(s,new RouteInfo{m_Distance=meters,m_Duration=line.Times[i]});
                if(!geometry)continue;
                var lane=em.New();
                var bezier=new Bezier4x3{a=new float3(0,0,0),b=new float3(1000f/3,0,0),c=new float3(2000f/3,0,0),d=new float3(1000,0,0)};
                em.Set(lane,new Curve{m_Bezier=bezier,m_Length=1000});
                if(RideTiming.Road(type))em.Set(lane,new CarLane{m_SpeedLimit=limit,m_Curviness=curve,m_FlowOffset=flow});
                else em.Set(lane,new TrackLane{m_SpeedLimit=limit,m_Curviness=curve});
                em.Add(s,new PathElement{m_Target=lane,m_TargetDelta=i<2?new float2(.75f,.25f):new float2(0,1)});
            }
            return line;
        }
        Entity Stock(string type,float cap,float a=1,float b=1)
        {
            var prefab=em.New();
            if(RideTiming.Road(type))em.Set(prefab,new CarData{m_MaxSpeed=cap*2,m_Acceleration=a*4,m_Braking=b*4,m_Turning=new float2(1.5f,.3f)});
            else em.Set(prefab,new TrainData{m_MaxSpeed=cap*2,m_Acceleration=a*4,m_Braking=b*4,m_Turning=new float2(1.5f,.3f)});
            return prefab;
        }
        Entity Vehicle(Service line,int target,int elapsed,float cap,PublicTransportFlags extra=0)
        {
            var v=em.New();
            em.Add(line.Entity,new RouteVehicle{m_Vehicle=v});
            em.Set(v,new PrefabRef{m_Prefab=Stock(line.Info.type,cap)});
            em.Set(v,new PublicTransport{m_State=PublicTransportFlags.EnRoute|extra,m_DepartureFrame=(uint)(data.Frame-elapsed*60)});
            em.Set(v,new Target{m_Target=line.Waypoints[target]});
            em.Set(v,new CurrentRoute{m_Route=line.Entity});
            return v;
        }
        void FleetAndForecast()
        {
            var line=Line();
            Vehicle(line,0,20,40,PublicTransportFlags.Returning);
            Vehicle(line,0,20,40,PublicTransportFlags.Disabled);
            Vehicle(line,0,20,40,PublicTransportFlags.DummyTraffic);
            var foreign=Vehicle(line,0,15,40);
            em.Set(foreign,new CurrentRoute{m_Route=em.New()});
            // 110 road seconds are 55 simulation seconds. Start 25 s into
            // this run to preserve the 30 s arrival used by the board tests.
            var later=Vehicle(line,0,25,10);
            var here=Vehicle(line,0,-15,36,PublicTransportFlags.Boarding);
            em.Set(line.At[0].Place,new BoardingVehicle{m_Vehicle=here});
            // The powered car is faster, but braking and speed are both
            // restricted by the carriage in the passenger's actual consist.
            var coach=em.New();
            em.Set(coach,new PrefabRef{m_Prefab=Stock("Train",20,2,1)});
            em.Add(here,new LayoutElement{m_Vehicle=here},new LayoutElement{m_Vehicle=coach});
            var clock=data.ClockFor(line);
            Check(clock.ServingCount==2,"ignore inactive and foreign vehicles");
            Check(clock.Typical.Basis=="fleet"&&Near(clock.Typical.Vehicle.Limits.Speed,10),"mixed fleet conservative tie");
            var rows=clock.Board(0);
            Check(rows.Count==2&&rows[0].Entity==here&&rows[0].Confirmed&&rows[1].Entity==later,"platform identity and arrival order");
            Check(rows[0].Arrival==0&&rows[0].Leaves==15&&rows[1].Arrival==30&&rows[1].Leaves==45,"departure and arrival clocks");
            var board=clock.Choose(0,12);
            Check(board.Basis=="boarding"&&board.Wait==3&&board.UntilArrival==0,"catch open doors");
            Check(Near(board.Vehicle.Limits.Speed,20)&&Near(board.Vehicle.Limits.Acceleration,1),"active train and slow carriage");
            var missed=clock.Choose(0,16);
            Check(missed.Basis=="expected"&&missed.Wait==29&&missed.UntilArrival==14&&Near(missed.Vehicle.Limits.Speed,10),
                "missed boarding uses next physical train");
            Check(clock.Choose(0,43).Wait==2&&clock.Choose(0,43).UntilArrival==0,"arrive while later train boards");
            Check(clock.Choose(0,46).Wait==119&&clock.Choose(0,46).WaitBasis=="interval","last observed departure anchors interval");
            var run=clock.Time(0,board.Vehicle);
            Check(Near(run.Clear,70)&&Near(run.Normal,70),"clipped reverse geometry and through waypoint");
            Check(Near(clock.Time(0,missed.Vehicle).Clear,110),"same line, slower actual vehicle");
            var onTime=new Itinerary();
            onTime.Walk(12);
            var leg=onTime.Add(line,0,2,3);
            Check(onTime.RefreshTransitTimes(net)&&leg.seconds==155&&leg.stops[1].seconds==70&&leg.stops[2].seconds==155,
                "one consist through all stops and one intermediate dwell");
            Check(leg.speeds.limit==72&&leg.speeds.peak==72&&leg.speeds.basis=="boarding"&&!leg.speeds.partial,"speed details");
            Check(onTime.Wait==3&&onTime.Seconds==170&&onTime.Journey.total==170&&leg.wait==3,"arrival, wait and transfer total");
            Check(onTime.SimulationSeconds==100&&leg.simulationSeconds==85,"only vehicle motion changes clocks");
            var longer=new Itinerary();
            longer.Walk(16);
            var slow=longer.Add(line,0,2,3);
            longer.RefreshTransitTimes(net);
            Check(slow.seconds==235&&slow.speeds.limit==36&&slow.wait==29&&longer.Seconds==280,"walk changes train, duration and wait together");
            int before=em.Reads;
            for(int i=0;i<100;i++)if(onTime.RefreshTransitTimes(net))throw new Exception("non-idempotent refresh");
            Check(em.Reads==before,"repeated candidate pricing reuses roster and lanes");
            var live=data.Conditions(line.At[0],data.Frame,slow.stops,slow);
            Check((int)live.GetType().GetProperty("plannedIndex").GetValue(live)==1,"board highlights the second train after a missed departure");
            var arrivals=(List<int>)live.GetType().GetProperty("arrivals").GetValue(live);
            var departures=(List<int>)live.GetType().GetProperty("departures").GetValue(live);
            Check(arrivals[1]==30&&departures[1]==45&&departures[1]-16==slow.wait,"live board agrees with planned wait");
            leg.stops[2].id=-1;
            Check(!clock.Ride(leg,0,missed,false,true,out _,out _)&&leg.seconds==155&&leg.stops[1].seconds==70&&leg.speeds.limit==72,
                "line edit does not partially update an existing ride");
            data.Now+=12;
            Check(data.ClockFor(line)==clock,"paused simulation reuses snapshot");
            data.Frame+=60;
            Check(data.ClockFor(line)!=clock&&line.Clock.Choose(0,12).Wait==2,"moving game clock refreshes doors");

            var fullLine=Line("Bus");
            Vehicle(fullLine,0,-15,20,PublicTransportFlags.Boarding|PublicTransportFlags.Full);
            Vehicle(fullLine,0,10,20);
            var full=data.ClockFor(fullLine);
            Check(full.Choose(0,0).Wait==40&&full.Board(0)[0].Full,"skip a bus that is already boarding full");
            var gap=Line("Train");
            var loading=Vehicle(gap,2,-24,20,PublicTransportFlags.Boarding);
            em.Set(loading,new Target());
            em.Set(gap.At[2].Place,new BoardingVehicle{m_Vehicle=loading});
            var direct=data.ClockFor(gap).Choose(2,8);
            Check(direct.Departure==loading&&direct.Wait==16&&direct.Basis=="boarding","confirmed vehicle temporarily has no waypoint");
            var helper=Line("Subway");
            em.Add<RouteModifier>(helper.Entity);
            em.Set(helper.Entity,new TransportLine{m_VehicleInterval=120});
            Vehicle(helper,0,15,20);
            Check(data.ClockFor(helper).Board(0)[0].Leaves==35,"game departure helper with station loading time");
        }

        void PositionAndLimits()
        {
            var line=Line();
            var v=Vehicle(line,1,5,20,PublicTransportFlags.Arriving);
            var clock=data.ClockFor(line);
            Check(clock.Board(2)[0].Arrival==30,"a shape target is not a platform");
            var lane=em.GetBuffer<PathElement>(line.Segments[1],true)[0].m_Target;
            em.Set(v,new TrainCurrentLane{m_Front=new TrainBogieLane{m_Lane=lane,m_CurvePosition=new float4(.5f)}});
            line.Clock=null;
            int at=data.ClockFor(line).Board(2)[0].Arrival;
            Check(at==9,"front bogie on clipped reverse lane at one quarter of 35 s remaining");
            var bus=Line("Bus",true,128);
            var b=Vehicle(bus,0,600,20);
            var last=em.GetBuffer<PathElement>(bus.Segments[3],true)[0].m_Target;
            em.Set(b,new CarCurrentLane{m_Lane=last,m_CurvePosition=new float3(.5f)});
            var busClock=data.ClockFor(bus);
            Check(busClock.Board(0)[0].Arrival==28,"half of a 55 s congested run corrects a stale departure");
            Check(busClock.Board(2)[0].Arrival==98,"forward call including stop dwell on circular route");
            var busRun=busClock.Time(0,busClock.Typical.Vehicle);
            Check(Near(busRun.Clear,70)&&Near(busRun.Normal,110)&&Near(busRun.Traffic,40),"bus flow and physical floor");
            var train=Line("Train",true,0,.1f,60);
            Vehicle(train,0,20,20);
            var tc=data.ClockFor(train);
            float speed=VehicleUtils.GetMaxDriveSpeed(tc.Typical.Vehicle.Train,60,.1f)*.5f;
            var curved=tc.Time(0,tc.Typical.Vehicle);
            Check(speed>0&&speed<20&&Near(curved.Peak,speed)&&Near(curved.Clear,1000/speed+speed),"native train turning limits");
            var urban=Line("Bus",true,0,.15f,60);
            Vehicle(urban,0,20,20);
            var uc=data.ClockFor(urban);
            float busSpeed=VehicleUtils.GetMaxDriveSpeed(uc.Typical.Vehicle.Bus,60,.15f)*.5f;
            Check(busSpeed<20&&Near(uc.Time(0,uc.Typical.Vehicle).Peak,busSpeed),"native bus turning limits");
            var slower=Line("Subway",true,0,0,20);
            Vehicle(slower,0,10,40);
            var sc=data.ClockFor(slower);
            Check(Near(sc.Time(0,sc.Typical.Vehicle).Clear,110),"track limit over faster subway");
        }
        void TramCases()
        {
            // Four platforms 480 m apart and a shaping point before the
            // first arrival. The native segment times total just 30 s.
            var line=new Service{Entity=em.New(),Definition=new TransportLineData{m_StopDuration=15},
                Interval=120,Segments=new Entity[5],Waypoints=new Entity[5],Times=new float[]{5,5,10,10,90}};
            line.Info=new ServiceInfo{id=line.Entity.Index,type="Tram",active=true,name="T3"};
            data.Lines.Add(line.Entity,line);
            var positions=new[]{0f,240,480,960,1440,0};
            var track=new Entity[5];
            for(int i=0;i<5;i++){
                var w=line.Waypoints[i]=em.New();
                em.Set(w,new Waypoint{m_Index=i});
                if(i!=1){
                    var place=em.New();
                    em.Set(place,new TransportStop{m_LoadingFactor=1});
                    var c=new TransitData.Call{Index=i,Waypoint=w,Place=place,Service=line,Ordinal=line.Calls.Count+1,
                        Point=new float3(positions[i],0,0)};
                    line.Calls.Add(c);line.At.Add(i,c);data.ById.Add(w.Index,c);
                }
                var segment=line.Segments[i]=em.New();
                var lane=track[i]=em.New();
                float length=Math.Abs(positions[i+1]-positions[i]);
                em.Set(segment,new RouteInfo{m_Distance=length,m_Duration=line.Times[i]});
                em.Set(lane,new Curve{m_Length=length});
                em.Set(lane,new TrackLane{m_SpeedLimit=40});
                // Shared road and rail lanes must use the rail speed.
                em.Set(lane,new CarLane{m_SpeedLimit=10,m_FlowOffset=245});
                em.Add(segment,new PathElement{m_Target=lane,m_TargetDelta=new float2(0,1)});
            }
            var vehicle=Vehicle(line,0,-12,20,PublicTransportFlags.Boarding);
            em.Set(line.At[0].Place,new BoardingVehicle{m_Vehicle=vehicle});
            var trailer=em.New();
            em.Set(trailer,new PrefabRef{m_Prefab=Stock("Tram",15)});
            em.Add(vehicle,new LayoutElement{m_Vehicle=vehicle},new LayoutElement{m_Vehicle=trailer});
            var trip=new Itinerary();
            var leg=trip.Add(line,0,2,3,4);
            leg.meters=1440;
            leg.seconds=(int)line.Duration(0,4);
            Check(leg.seconds==30,"reported three-stop input");
            trip.RefreshTransitTimes(net);
            Check(line.Clock.Modeled&&leg.speeds?.limit==54&&leg.speeds.peak==54&&leg.speeds.basis=="boarding",
                "tram uses the boarding consist and its slowest car");
            // 15 s each for acceleration and braking, 17 s cruising.
            Check(leg.stops[1].seconds==47&&leg.stops[2].seconds==109&&leg.stops[3].seconds==171,
                "stop timetable with two intermediate dwells and no dwell at the shape");
            Check(leg.seconds==171&&leg.wait==12&&trip.Seconds==183&&leg.simulationSeconds==101&&trip.SimulationSeconds==113,
                "tram ride, wait and simulation totals");
            Check(line.Clock.Board(4)[0].Arrival==113,"onward tram arrival follows the simulation clock");
            Check(!trip.RefreshTransitTimes(net)&&leg.seconds==171,"stable tram refresh");
            Console.WriteLine("T3 fixture: native 30, ride "+leg.seconds+", wait "+leg.wait+", simulation ride "+leg.simulationSeconds);
            var transfer=new Itinerary();
            transfer.Add(line,0,2,3,4);
            transfer.Walk(6);
            var bus=Line("Bus");
            Vehicle(bus,0,-120,20,PublicTransportFlags.Boarding);
            var onward=transfer.Add(bus,0,2);
            transfer.RefreshTransitTimes(net);
            Check(onward.readyIn==119&&onward.wait==1,"tram to bus transfer includes dwell and walking");
            em.Set(track[2],new TrackLane{m_SpeedLimit=20});
            em.Set(line.Waypoints[2],new VehicleTiming{m_AverageTravelTime=5});
            em.Set(line.Waypoints[4],new VehicleTiming{m_AverageTravelTime=85});
            line.Clock=null;
            trip.RefreshTransitTimes(net);
            Check(leg.stops[1].seconds==47&&leg.stops[2].seconds==120&&leg.seconds==220,
                "tram track restriction and slower measured interval, ignoring impossible quick sample");
            Check(trip.IdealTransit(Theory(line),true)==182&&leg.wait==0&&leg.stops[3].seconds==182&&
                trip.NormalSeconds==232&&trip.NormalWait==12,"theoretical tram retains physical limits and intermediate dwell");
            var missing=Line("Tram",false);
            var clock=data.ClockFor(missing);
            var run=clock.Time(0,clock.Typical.Vehicle);
            Check(clock.Typical.Basis=="estimate"&&run.Clear>80&&run.Clear<90,
                "tram without track and vehicle data uses route distance and tram fallback");
            em.Set(line.Waypoints[4],new VehicleTiming());
            em.Set(track[3],new Curve{m_Length=1});
            em.Set(line.Segments[3],new RouteInfo{m_Distance=1,m_Duration=1});
            line.Clock=null;
            var partial=data.ClockFor(line);
            Check(Near(partial.Time(3,partial.Typical.Vehicle).Clear,47),"tram uses platform separation if track is truncated");
        }

        void HighwayCases()
        {
            var bus=Line("Bus",true,100,0,120/1.8f);
            var vehicle=Vehicle(bus,0,-13,20,PublicTransportFlags.Boarding);
            Entity Lane(int i)=>em.GetBuffer<PathElement>(bus.Segments[i],true)[0].m_Target;
            void Sample(int i,bool highway,byte offset,float duration)
            {
                var lane=Lane(i);
                var road=em.GetComponentData<CarLane>(lane);
                road.m_FlowOffset=offset;
                road.m_Flags=highway?Game.Net.CarLaneFlags.Highway:0;
                em.Set(lane,road);em.Set(lane,new Game.Net.LaneFlow{m_Duration=new float4(duration)});
                bus.Clock=null;
            }
            RideTiming.Timing Time(){
                var clock=data.ClockFor(bus);
                return clock.Time(0,clock.Typical.Vehicle);
            }
            var urban=Time();
            Sample(0,true,100,4);
            var mixed=Time();
            Sample(1,true,100,4);
            var express=Time();
            Check(urban.Normal>mixed.Normal&&mixed.Normal>express.Normal,"only highway portions change on a mixed bus run");
            Check(Near(express.Normal,70)&&Near(express.Peak,20)&&Near(express.Clear,urban.Clear),"bus stays under vehicle limit");
            Sample(0,true,180,0);Sample(1,true,180,0);
            Check(Near(Time().Normal,express.Normal),"no history is not a highway jam");
            Sample(0,true,207,20);Sample(1,true,207,20);
            Check(Time().Normal>140&&Time().Traffic>70&&Near(Time().Clear,express.Clear),"supported highway queue");
            var edge=em.New();
            for(int i=0;i<2;i++)em.Set(Lane(i),new Owner{m_Owner=edge});
            em.Set(edge,new float2(.78f,.94f));bus.Clock=null;
            Check(Near(Time().Normal,express.Normal),"slow lane on flowing motorway cannot hold the whole bus run");
            em.Set(edge,new float2(.1f));bus.Clock=null;
            Check(Time().Normal>140,"road and lane agree on queue");
            em.Set(edge,new float2(.05f,1));
            em.Set(Lane(0),new Game.Net.EdgeLane{m_EdgeDelta=new float2(1,.25f)});
            var sample=em.GetComponentData<CarLane>(Lane(0));
            var near=net.BusLoss(Lane(0),new float2(.15f,0),sample,out _);
            var far=net.BusLoss(Lane(0),new float2(.9f,1),sample,out _);
            Check(near<20&&far>near,"clipped reversed lane uses the occupied end only");
            Sample(0,true,0,10);Sample(1,true,0,10);Sample(2,false,0,10);
            em.Set(bus.Waypoints[2],new VehicleTiming{m_AverageTravelTime=95});
            var observed=Time();
            Check(Near(observed.Normal,95)&&Near(observed.Clear,70),"observed bus delay survives a clear highway");
            var trip=new Itinerary();
            var leg=trip.Add(bus,0,2,3);
            trip.RefreshTransitTimes(net);
            Check(leg.wait==13&&leg.seconds==95+15+70&&leg.stops[1].seconds==95,"boarding and intermediate dwell retained");
            var end=Lane(3);
            em.Set(end,new Game.Net.LaneFlow{m_Duration=new float4(0,1,2,3)});
            em.Set(end,new Game.Net.SecondaryFlow{m_Duration=new float4(.5f)});
            net.DayFraction=.875f;
            Check(Near(net.Demand(end,Entity.Null),2),"midnight interpolation includes secondary traffic");
            net.DayFraction=0;
        }
        static IdealTimes Theory(params Service[] services)
        {
            var table=new IdealTimes();
            var data=(Dictionary<Entity,IdealTimes.Service>)typeof(IdealTimes).GetField("data",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(table);
            foreach(var line in services){
                var entry=new IdealTimes.Service{Clock=line.Clock,Run=new float[line.Segments.Length],Dwell=line.Clock.Dwell};
                foreach(var call in line.Calls)entry.Run[call.Index]=line.Clock.Time(call.Index,line.Clock.Typical.Vehicle).Clear;
                data[line.Entity]=entry;
            }
            return table;
        }

        void TransfersAndDefaults()
        {
            var first=Line();
            Vehicle(first,0,-15,20,PublicTransportFlags.Boarding);
            var second=Line("Bus");
            Vehicle(second,2,-10,20,PublicTransportFlags.Boarding);
            Vehicle(second,2,-30,10,PublicTransportFlags.Boarding);
            var trip=new Itinerary();
            trip.Walk(12);
            trip.Add(first,0,2,3);
            trip.Walk(10);
            var transfer=trip.Add(second,0,2);
            trip.RefreshTransitTimes(net);
            Check(transfer.wait==0&&transfer.untilArrival==0&&transfer.speeds.limit==72&&trip.Seconds==250,
                "arrive during boarding at the transfer, with no extra wait");
            var miss=new Itinerary();
            miss.Walk(12);
            miss.Add(first,0,2,3);
            miss.Walk(11);
            var next=miss.Add(second,0,2);
            miss.RefreshTransitTimes(net);
            Check(next.readyIn==111&&next.wait==59&&next.untilArrival==44&&next.speeds.limit==36&&miss.Seconds==350,
                "one extra second misses transfer and changes bus");
            Check(miss.Journey.rideSeconds==265&&miss.Wait==62&&miss.Journey.moving==288&&miss.SimulationSeconds==225,"exact accounting after two boardings");
            var table=Theory(first,second);
            Check(miss.IdealTransit(table,false)==248&&miss.Wait==62&&next.speeds.limit==36&&miss.Seconds==350,
                "theoretical scoring is read-only");
            Check(miss.IdealTransit(table,true)==248&&miss.Wait==0&&miss.Journey.waitSeconds==0&&miss.Seconds==248&&
                miss.NormalSeconds==350&&miss.NormalWait==62&&next.wait==0&&next.waitBasis==null&&next.speeds.limit==72&&
                miss.NormalSimulationSeconds==225&&miss.SimulationSeconds==143,
                "zero wait re-evaluates transfers and preserves the comparison");
            // Ignoring a wait can move the passenger early enough to
            // see a local bus that the normal trip misses. The faster
            // departure from the original trip is still available.
            var origin=Line();
            Vehicle(origin,0,-60,20,PublicTransportFlags.Boarding);
            var mixed=Line("Bus");
            Vehicle(mixed,0,-90,5,PublicTransportFlags.Boarding);
            Vehicle(mixed,2,-1,20,PublicTransportFlags.Boarding);
            var early=new Itinerary();
            early.Add(origin,0,2);
            var connection=early.Add(mixed,0,2,3);
            early.RefreshTransitTimes(net);
            Check(early.Seconds==295&&connection.readyIn==95&&connection.wait==10&&connection.speeds.limit==72,
                "the occupied platform delays the later bus until 105 simulation seconds");
            var compare=Theory(origin,mixed);
            Check(early.IdealTransit(compare,false)==225&&early.IdealTransit(compare,true)==225&&connection.speeds.limit==72,
                "zero wait never forces a slower earlier bus");
            table.Get(first.Entity).Run[1]=float.PositiveInfinity;
            Check(float.IsPositiveInfinity(miss.IdealTransit(table,false)),"a missing shape path never becomes a shortcut");

            var busy=Line("Bus",true,128);
            Vehicle(busy,0,-12,20,PublicTransportFlags.Boarding);
            em.Set(busy.Waypoints[2],new VehicleTiming{m_AverageTravelTime=101});
            em.Set(busy.Segments[2],new RouteInfo{m_Distance=1000,m_Duration=146});
            var rush=new Itinerary();
            var congested=rush.Add(busy,0,2,3);
            rush.RefreshTransitTimes(net);
            Check(congested.seconds==256&&congested.trafficSeconds==9&&congested.measuredStops==1&&congested.wait==12,
                "mixed measured and delayed times retain only extra flow delay");
            Check(rush.IdealTransit(Theory(busy),true)==155&&congested.trafficSeconds==0&&congested.measuredStops==0,
                "same bus physics, no congestion on the theoretical trip");
            var partial=Line("Train",false);
            var slow=Stock("Train",10);
            em.Add(partial.Entity,new VehicleModel{m_PrimaryPrefab=Stock("Train",20),m_SecondaryPrefab=slow});
            em.Set(partial.Waypoints[0],new WaitingPassengers{m_AverageWaitingTime=19});
            var route=new Itinerary();
            var ride=route.Add(partial,0,2);
            route.RefreshTransitTimes(net);
            Check(ride.seconds==110&&ride.speeds.limit==36&&ride.speeds.partial&&ride.speeds.basis=="line",
                "configured model on an incomplete track");
            Check(ride.wait==19&&ride.waitBasis=="average"&&ride.untilArrival<0,"prefer recent wait if no live vehicle");
            var bare=Line("Train",false);
            var unknown=new Itinerary();
            var guess=unknown.Add(bare,0,2);
            unknown.RefreshTransitTimes(net);
            Check(guess.wait==60&&guess.waitBasis=="frequency"&&guess.speeds.assumedRates&&guess.speeds.basis=="estimate",
                "unobserved line has visibly estimated vehicle and wait");
            var absent=Line("Train",false);
            em.Set(absent.Segments[0],new RouteInfo());
            em.Set(absent.Segments[1],new RouteInfo());
            var fallback=data.ClockFor(absent);
            Check(fallback.Time(0,fallback.Typical.Vehicle).Clear>60,"missing path still spans the platforms");
            var old=Line();
            var invalid=Vehicle(old,0,20,20);
            em.Set(invalid,new Target{m_Target=absent.Waypoints[0]});
            var oldClock=data.ClockFor(old);
            Check(oldClock.Board(0).Count==0&&oldClock.Choose(0,0).Basis=="fleet","unrelated target is never an actual departure");
            var boat=Line("Ship");
            Vehicle(boat,0,-16,20,PublicTransportFlags.Boarding);
            var ferry=new Itinerary();
            var sailing=ferry.Add(boat,0,2);
            sailing.seconds=175;
            ferry.RefreshTransitTimes(net);
            Check(sailing.wait==16&&sailing.speeds==null&&sailing.seconds==175&&ferry.Seconds==191,
                "other modes get live departures without road motion");
        }
        void RefreshCases()
        {
            var line=Line("Bus");
            var bus=Vehicle(line,0,-15,20,PublicTransportFlags.Boarding);
            var clock=data.ClockFor(line);
            var start=clock.Time(0,clock.Typical.Vehicle);
            Check(Near(start.Normal,70),"initial cached speed");
            data.Frame+=60;
            data.Now+=1;
            Check(data.ClockFor(line)==clock&&clock.Choose(0,12).Wait==2,"sub-refresh waits use elapsed simulation frames");
            data.Frame+=60;
            data.Now+=1;
            var moved=data.ClockFor(line);
            Check(moved!=clock&&ReferenceEquals(clock.Typical.Vehicle.Runs,moved.Typical.Vehicle.Runs),
                "fresh departures can reuse unchanged profiles");
            Check(moved.Choose(0,12).Wait==1,"refreshed vehicle boarding countdown");
            for(int i=0;i<2;i++){
                Entity lane=em.GetBuffer<PathElement>(line.Segments[i],true)[0].m_Target;
                em.Set(lane,new CarLane{m_SpeedLimit=80,m_FlowOffset=128});
            }
            data.Frame+=240;
            data.Now+=4;
            var changed=data.ClockFor(line);
            Check(!ReferenceEquals(changed.Typical.Vehicle.Runs,moved.Typical.Vehicle.Runs)&&
                Near(changed.Time(0,changed.Typical.Vehicle).Normal,110),"traffic refresh replaces motion data");
            em.Set(bus,new PrefabRef{m_Prefab=Stock("Bus",10)});
            data.Frame+=120;
            data.Now+=2;
            var swapped=data.ClockFor(line);
            Check(!ReferenceEquals(swapped.Typical.Vehicle.Runs,changed.Typical.Vehicle.Runs)&&
                Near(swapped.Time(0,swapped.Typical.Vehicle).Clear,110),"fleet replacement invalidates the speed table");
            em.Set(line.At[2].Place,new TransportStop{m_LoadingFactor=.5f});
            data.Frame+=120;
            data.Now+=2;
            var dwell=data.ClockFor(line);
            Check(!ReferenceEquals(dwell.Typical.Vehicle.Runs,swapped.Typical.Vehicle.Runs)&&dwell.Dwell[2]==30,"loading change refreshes dwell");
            data.Frame-=600;
            var restored=data.ClockFor(line);
            Check(restored!=dwell&&!ReferenceEquals(restored.Typical.Vehicle.Runs,dwell.Typical.Vehicle.Runs),"rewound city clock never reuses future samples");
        }

        Entity Road(float start,float end)
        {
            var lane=em.New();
            var a=new float3(start,0,0);
            var b=new float3(end,0,0);
            em.Set(lane,new Curve{m_Bezier=new Bezier4x3{a=a,b=math.lerp(a,b,1f/3),c=math.lerp(a,b,2f/3),d=b},
                m_Length=Math.Abs(end-start)});
            em.Set(lane,new CarLane{m_SpeedLimit=40});
            return lane;
        }
        void ApproachCases()
        {
            // The nominal route uses a different lane. A current 66 m
            // approach must beat an old half-hour average and a delayed run.
            var line=Line("Bus");
            em.Set(line.Waypoints[0],new WaitingPassengers{m_AverageWaitingTime=1800});
            em.Set(line.Waypoints[0],new VehicleTiming{m_AverageTravelTime=2100});
            var bus=Vehicle(line,0,15,20);
            var lane=Road(-100,0);
            em.Set(bus,new Game.Objects.Moving{m_Velocity=new float3(24,0,0)});
            em.Set(bus,new CarCurrentLane{m_Lane=lane,m_CurvePosition=new float3(.34f,.5f,1),
                m_LaneFlags=CarLaneFlags.EndOfPath});
            var clock=data.ClockFor(line);
            var row=clock.Board(0)[0];
            Check(data.Wait(line.At[0])==1800&&row.Arrival>=4&&row.Arrival<=8,"oncoming bus supersedes a 30-minute historical wait");
            Check(row.Leaves==row.Arrival+15&&clock.Choose(0,0).Wait==row.Leaves,"arrival and door time are distinct");
            Check(clock.Choose(0,0).UntilArrival==row.Arrival&&clock.Choose(0,10).UntilArrival==0,"boarding countdown after walking");
            Check(clock.Choose(0,row.Leaves+1).Skipped=="early","explain missed vehicle");
            var trip=new Itinerary();
            trip.Walk(5);
            var ride=trip.Add(line,0,2);
            trip.RefreshTransitTimes(net);
            Check(ride.wait==row.Leaves-5&&ride.readyIn==5&&ride.waitBasis=="live"&&ride.waitReason==null,
                "planned walk is deducted once");
            var wait=clock.Choose(0,0);
            Check(wait.Departure==bus&&wait.Wait<30,"right vehicle after lane change");
            var hold=Line("Bus");
            Vehicle(hold,0,-130,20,PublicTransportFlags.Boarding);
            var held=data.ClockFor(hold).Choose(0,2);
            Check(held.Wait==128&&held.UntilArrival==0&&held.WaitBasis=="boarding","long confirmed hold is not initial arrival time");
            var full=Line("Bus");
            Vehicle(full,0,-15,10,PublicTransportFlags.Boarding|PublicTransportFlags.Full);
            Vehicle(full,0,20,20);
            Check(data.ClockFor(full).Choose(0,0).Skipped=="full","explain why full bus was skipped");

            // The final lane can be loaded before EndOfPath is set. Include
            // clipped current, navigation and still-unread path sections.
            var through=Line("Bus");
            var v=Vehicle(through,0,1,20);
            var first=Road(-300,-240);
            em.Set(v,new CarCurrentLane{m_Lane=first,m_CurvePosition=new float3(.5f,.9f,1)});
            em.Set(v,new PathOwner{m_ElementIndex=1});
            em.Set(v,new Game.Objects.Moving{m_Velocity=new float3(20,0,0)});
            var mid=Road(-240,-120);
            var end=Road(-120,0);
            em.Add(v,new CarNavigationLane{m_Lane=mid,m_CurvePosition=new float2(0,1)});
            em.Add(v,new PathElement{m_Target=mid,m_TargetDelta=new float2(0,1)},
                new PathElement{m_Target=end,m_TargetDelta=new float2(0,1)});
            var current=data.ClockFor(through).Board(0)[0];
            Check(current.Arrival>=10&&current.Arrival<=16,"unread tail and clipped navigation are counted once");
            em.Set(v,new PathOwner{m_ElementIndex=2});
            em.Add(v,new CarNavigationLane{m_Lane=end,m_CurvePosition=new float2(0,1)});
            through.Clock=null;
            Check(data.ClockFor(through).Board(0)[0].Arrival==current.Arrival,"no jump at navigation-buffer handoff");
            em.Set(v,new PathOwner{m_ElementIndex=2,m_State=PathFlags.Pending});
            through.Clock=null;
            Check(data.ClockFor(through).Board(0)[0].Arrival==34,"pending path falls back to the remaining 34 simulation seconds");
            em.Set(v,new PathOwner{m_ElementIndex=2});
            em.Set(v,new Target{m_Target=through.Waypoints[2]});
            through.Clock=null;
            Check(data.ClockFor(through).Board(0)[0].Arrival>100,"road alongside the wrong platform is not due here");
            Check(through.Clock.Board(2)[0].Arrival==34,"unmarked route ending away from the target needs fallback");
            em.Set(v,new PathInformation{m_Destination=through.Waypoints[2]});
            through.Clock=null;
            Check(data.ClockFor(through).Board(2)[0].Arrival==34,"truncated route with an old destination is not due");
            through.At[2].Point=new float3(40,0,0);
            through.Clock=null;
            Check(data.ClockFor(through).Board(2)[0].Arrival==current.Arrival,"authoritative destination on a large platform");
            em.Set(v,new Target{m_Target=through.Waypoints[1]});
            through.Clock=null;
            Check(data.ClockFor(through).Board(2)[0].Arrival==34,"shape point cannot be treated as an alighting stop");

            // Behind one shaping waypoint, the active path terminates
            // 350 m before the stop, where the reference line continues.
            var shaped=Line("Bus");
            var shuttle=Vehicle(shaped,1,0,20);
            em.Set(shuttle,new PathOwner());
            em.Add<PathElement>(shuttle);
            em.Set(shuttle,new CarCurrentLane{m_Lane=Road(450,650),m_CurvePosition=new float3(0,.1f,1)});
            em.Set(shuttle,new Game.Objects.Moving{m_Velocity=new float3(30,0,0)});
            em.GetBuffer<PathElement>(shaped.Segments[1],true).Clear();
            em.Add(shaped.Segments[1],new PathElement{m_Target=Road(650,1000),m_TargetDelta=new float2(0,1)});
            em.Set(shaped.Segments[1],new RouteInfo{m_Distance=350,m_Duration=20});
            em.Set(shaped.Waypoints[2],new VehicleTiming{m_AverageTravelTime=200});
            var via=data.ClockFor(shaped).Board(2)[0];
            Check(via.Arrival>=18&&via.Arrival<=21,"continue through a shaping waypoint without a stop or historical delay");
            em.Set(shuttle,new CarCurrentLane{m_Lane=Road(450,380),m_CurvePosition=new float3(0,.1f,1)});
            shaped.Clock=null;
            Check(data.ClockFor(shaped).Board(2)[0].Arrival>=190,"disconnected shaping lane must not give a short ETA");
            em.Set(shuttle,new CarCurrentLane{m_Lane=Road(450,650),m_CurvePosition=new float3(0,.1f,1)});
            em.Set(shuttle,new Target{m_Target=shaped.Waypoints[2]});
            em.Add(shuttle,new CarNavigationLane{m_Lane=Road(650,1000),m_CurvePosition=new float2(0,1)});
            shaped.Clock=null;
            Check(data.ClockFor(shaped).Board(2)[0].Arrival==via.Arrival,"no jump when the target advances past a shaping point");
            var onwards=Line("Bus");
            Vehicle(onwards,0,-2,20,PublicTransportFlags.Boarding);
            em.Set(onwards.Waypoints[2],new VehicleTiming{m_AverageTravelTime=39});
            var future=data.ClockFor(onwards);
            Check(future.Board(2)[0].Arrival==41,"use timed stop-to-stop travel on the live clock");
            Check(Near(future.Time(0,future.Typical.Vehicle).Normal,70),"live clock does not replace ride physics");
            em.Set(onwards.Waypoints[2],new VehicleTiming{m_AverageTravelTime=1});
            onwards.Clock=null;
            Check(data.ClockFor(onwards).Board(2)[0].Arrival==37,"reject physically impossible sample on a later stop");

            var queued=Line("Bus");
            var inbound=Vehicle(queued,0,2,20);
            em.Set(inbound,new Game.Objects.Moving{m_Velocity=new float3(30,0,0)});
            em.Set(inbound,new CarCurrentLane{m_Lane=Road(-510,-480),m_CurvePosition=new float3(0,.1f,1)});
            em.Set(inbound,new PathOwner());
            for(int i=-16;i<0;i++){
                var lanePart=Road(i*30,(i+1)*30);
                if(i<-4)em.Add(inbound,new CarNavigationLane{m_Lane=lanePart,m_CurvePosition=new float2(0,1)});
                else em.Add(inbound,new PathElement{m_Target=lanePart,m_TargetDelta=new float2(0,1)});
            }
            var ahead=data.ClockFor(queued).Board(0)[0];
            Check(ahead.Arrival>=17&&ahead.Arrival<=21,"complete twelve-lane queue plus four unread lanes");
            em.Set(inbound,new PathInformation{m_Destination=queued.Waypoints[2]});
            queued.Clock=null;
            Check(data.ClockFor(queued).Board(0)[0].Arrival==33,"a stale target must not override an unrelated destination");
            em.Set(inbound,new PathInformation{m_Destination=queued.Waypoints[0]});
            em.Set(inbound,new PathOwner{m_State=PathFlags.Obsolete});
            queued.Clock=null;
            Check(data.ClockFor(queued).Board(0)[0].Arrival==33,"obsolete route is ignored");
            var trainLine=Line("Train");
            var train=Vehicle(trainLine,0,20,30);
            var track=Road(-300,0);
            em.Set(track,new TrackLane{m_SpeedLimit=60});
            em.Set(train,new TrainCurrentLane{m_Front=new TrainBogieLane{m_Lane=track,m_CurvePosition=new float4(.5f,.5f,.7f,1),
                m_LaneFlags=TrainLaneFlags.EndOfPath}});
            em.Set(train,new Game.Objects.Moving{m_Velocity=new float3(30,0,0)});
            var incoming=data.ClockFor(trainLine).Board(0)[0];
            Check(incoming.Arrival>=8&&incoming.Arrival<=11,"live front bogie feeds the train braking calculation");
            em.Set(train,new TrainCurrentLane{m_Front=new TrainBogieLane{m_Lane=track,m_CurvePosition=new float4(.5f,.999f,1,1),
                m_LaneFlags=TrainLaneFlags.EndOfPath}});
            em.Set(train,new Game.Objects.Moving());
            trainLine.Clock=null;
            Check(data.ClockFor(trainLine).Board(0)[0].Arrival==2,"use advancing bogie position on the final lane");
            em.Set(train,new TrainCurrentLane{m_Front=new TrainBogieLane{m_Lane=track,m_CurvePosition=new float4(1,0,.1f,0),
                m_LaneFlags=TrainLaneFlags.EndOfPath}});
            trainLine.Clock=null;
            Check(data.ClockFor(trainLine).Board(0)[0].Arrival==1,"reversed track at the platform");
        }

        // Synthetic 284 from calls 6 through 21, with the same access walk
        // and departure for both choices. Feed the installed game's real
        // frame arithmetic into both copies of one bad observation.
        void DirectBus()
        {
            const int n=16;
            var line=new Service{Entity=em.New(),Definition=new TransportLineData{m_StopDuration=15},
                Interval=240,Segments=new Entity[n],Waypoints=new Entity[n],Times=new float[n]};
            line.Info=new ServiceInfo{id=line.Entity.Index,type="Bus",active=true,name="284",vehicles=1};
            data.Lines.Add(line.Entity,line);
            float stale=RouteUtils.UpdateAverageTravelTime(70,data.Frame+60,data.Frame);
            Check(stale>35000000,"game clock with departure one second in the future");
            for(int i=0;i<n;i++){
                var w=line.Waypoints[i]=em.New();
                var s=line.Segments[i]=em.New();
                var place=em.New();
                em.Set(w,new Waypoint{m_Index=i});
                em.Set(place,new TransportStop{m_LoadingFactor=1});
                var call=new TransitData.Call{Index=i,Waypoint=w,Place=place,Service=line,Ordinal=i+1,
                    Name=i==11?"Lyss Platz":i==15?"Grande Arche de la Defense":"Stop "+(i+6),Available=true,
                    Point=new float3(344*i,0,0)};
                line.Calls.Add(call);line.At.Add(i,call);data.ById.Add(w.Index,call);
                float duration=i==11?stale:i>11?50:70;
                var info=new RouteInfo{m_Distance=344,m_Duration=duration+15};
                em.Set(s,info);
                em.Set(s,new PathInformation{m_Distance=344,m_Duration=39});
                data.ReadDuration(line,i,info);
                em.Add(s,new PathElement{m_Target=Road(i*344,(i+1)*344),m_TargetDelta=new float2(0,1)});
            }
            for(int i=1;i<n;i++)em.Set(line.Waypoints[i],new VehicleTiming{m_AverageTravelTime=i==12?stale:i>12?50:70});
            Check(line.RecoverTiming&&line.Times[11]==39&&line.Times[10]==85,"screen bad edge before ranking exits");
            var destination=line.Calls[15].Point;
            Check(line.LaterExit(line.Calls[0],line.Calls[11],destination)==line.Calls[15],"stay on 284 to the closest exit");
            Check(line.LaterExit(line.Calls[0],line.Calls[15],line.Calls[2].Point)==null,"no second lap");
            line.Calls[15].Available=false;
            Check(line.LaterExit(line.Calls[0],line.Calls[11],destination)==line.Calls[14],"skip inactive exit");
            line.Calls[15].Available=true;
            Check(line.LaterExit(line.Calls[12],line.Calls[15],line.Calls[2].Point)==line.Calls[2],"one valid wrap");
            Vehicle(line,0,-173,20,PublicTransportFlags.Boarding);
            Itinerary Plan(int last,int walk,out TransitLeg leg){
                var trip=new Itinerary();
                trip.Walk(50);
                var calls=new int[last+1];
                for(int k=0;k<=last;k++)calls[k]=k;
                leg=trip.Add(line,calls);
                trip.Walk(walk);
                trip.RefreshTransitTimes(net);
                return trip;
            }
            var early=Plan(11,1379,out var a);
            var direct=Plan(15,143,out var b);
            var rank=TransitLogic.SelectJourneys(new[]{early.Journey,direct.Journey},4,false);
            var later=line.Clock.Board(12);
            var normal=direct.Seconds;
            float clear=direct.IdealTransit(Theory(line),true);
            Console.WriteLine("284 fixture: early="+early.Seconds+" direct="+normal.ToString("F0")+" clear="+clear+
                " wait="+direct.NormalWait+" onward="+later[0].Arrival);
            Check(a.wait==123&&direct.NormalWait==123&&early.Seconds==2472,"same departure, 41 minute early exit");
            Check(normal<early.Seconds&&rank[0]==1,"keep riding past Lyss Platz");
            Check(normal==193+123+11*70+3*50+39+14*15&&direct.NormalSeconds==normal,"only the corrupted run uses path timing");
            Check(clear>930&&clear<990&&direct.Wait==0,"16 minute theoretical bus");
            Check(later[0].Arrival>0&&later[0].Arrival<1500,"bad stop cannot contaminate downstream arrivals");
            var refresh=Plan(15,143,out var corrected);
            Check(refresh.Seconds==normal&&corrected.measuredStops==14,"discarded measurement and stable live refresh");
            Check(corrected.stops[12].seconds-corrected.stops[11].seconds==54,"valid path and intermediate dwell");
        }

        internal static void Run(){
            var test=new ClockCases();
            test.FleetAndForecast();
            test.PositionAndLimits();
            test.TramCases();
            test.HighwayCases();
            test.TransfersAndDefaults();
            test.RefreshCases();
            test.ApproachCases();
            test.DirectBus();
            Console.WriteLine(checks+" service integration checks passed");
        }
    }
}
