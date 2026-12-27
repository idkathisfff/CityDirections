using System;
using System.Collections.Generic;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using Call=CityDirections.TransitData.Call;
using Departure=CityDirections.ConnectionLogic.Departure;

namespace CityDirections
{
    internal sealed partial class Itinerary
    {
        internal sealed class Boarding
        {
            internal TransitLeg Ride;
            internal Call Entry,Exit;
            internal int LegIndex,WalkIndex=-1,Walk,Meters;
            internal Itinerary Path;
            internal Targets From,To;
        }

        // Resolve every stop, including repeated visits to a loop. A different
        // line at the same station or an edited call order invalidates the test.
        internal List<Boarding> Connections(Network network,out int tail)
        {
            var result=new List<Boarding>();
            tail=0;
            if(Journey==null||!Journey.complete||HasGap)return null;
            int meters=0,walkIndex=-1;
            for(int i=0;i<Journey.legs.Count;i++){
                var leg=Journey.legs[i];
                if(leg.kind!="ride"){tail+=leg.seconds;meters+=leg.meters;walkIndex=i;continue;}
                if(result.Count>=rides.Count||leg.stops==null||leg.stops.Count<2)return null;
                var ride=rides[result.Count];
                if(!network.Transit.Lines.TryGetValue(ride.Line,out var line)||
                    !line.At.TryGetValue(ride.FirstIndex,out var entry))return null;
                Call exit=null;
                for(int j=0;j<leg.stops.Count;j++){
                    exit=line.Calls[(entry.Ordinal-1+j)%line.Calls.Count];
                    if(exit.Waypoint.Index!=leg.stops[j].id||!network.Valid(exit.Waypoint)||!network.Valid(exit.Place))return null;
                }
                if(!entry.Available||!exit.Available)return null;
                result.Add(new Boarding{Ride=leg,LegIndex=i,Entry=entry,Exit=exit,Walk=tail,Meters=meters,WalkIndex=walkIndex});
                meters=tail=0;walkIndex=-1;
            }
            return result.Count>0&&result.Count==rides.Count?result:null;
        }

        internal float ObservationTiming(Network network)
        {
            // An observed route was built in Observe mode, without driving
            // timings. Price a private copy of its remaining car lanes once.
            var copy=new Itinerary();
            for(int i=0;i<Links.Count;i++){
                var link=Links[i];
                if(!link.Motor||!network.Valid(link.Entity)||!network.EM.HasComponent<Game.Net.CarLane>(link.Entity))return 0;
                copy.AddDriveSection(network,link,Parts[i],network.EM.GetComponentData<Game.Net.CarLane>(link.Entity));
            }
            if(copy.driving==null||!copy.driving.Measure(out var clear,out var usual))return 0;
            return copy.driving.Simulation(clear,usual);
        }
    }

    internal sealed partial class TransitData
    {
        // Read a detached set of departures at each exact call. Predict the
        // ride of each vehicle using its own consist, with no changes to the
        // journey currently used by the cards, preview, map or routing.
        internal ConnectionLogic.Leg ConnectionLeg(Itinerary.Boarding b)
        {
            var line=b.Entry.Service;
            var clock=ClockFor(line);
            if(clock==null||!line.Info.active)return null;
            var result=new ConnectionLogic.Leg{service=line.Info.name,from=b.Entry.Name,to=b.Exit.Name,
                walk=b.Walk,meters=b.Meters,leg=b.LegIndex,change=b.WalkIndex,hours=line.Info.schedule};
            int index=b.Entry.Index;
            float day=network.DayFraction;
            if(line.Info.schedule=="Day"||line.Info.schedule=="Night"){
                PathMethod method=line.Info.schedule=="Day"?PathMethod.PublicTransportDay:PathMethod.PublicTransportNight;
                result.runsAt=seconds=>(RouteUtils.GetPublicTransportMethods(math.frac(day+seconds*(60f/262144)))&method)!=0;
            }
            int elapsed=Frame>clock.Frame?(int)((Frame-clock.Frame)/60):0;
            Departure Read(ServiceClock.Choice choice,int arrival,int leaves,bool here,bool full)
            {
                int ride=b.Ride.seconds,run=b.Ride.simulationSeconds;
                if(clock.Modeled){
                    if(!clock.Ride(b.Ride,index,choice,false,false,out ride,out _,out run))return null;
                }else if(run<=0)run=ride;
                var vehicle=choice.Departure;
                Onboard(vehicle,out int count,out int capacity);
                return new Departure{arrival=arrival,leaves=leaves,here=here,full=full,
                    vehicle=vehicle.Index,version=vehicle.Version,count=count,capacity=capacity,ride=ride,run=run};
            }
            foreach(var d in clock.Board(index)){
                if(d.Leaves<elapsed||!network.Valid(d.Entity))continue;
                var choice=new ServiceClock.Choice(d.Model??clock.Typical.Vehicle,"expected",departure:d.Entity);
                var row=Read(choice,math.max(0,d.Arrival-elapsed),d.Leaves-elapsed,d.Here,d.Full);
                if(row==null)return null;
                result.board.Add(row);
            }
            result.board.Sort((a,b)=>a.leaves.CompareTo(b.leaves));
            result.interval=ready=>{
                var choice=clock.Choose(index,ready);
                if(choice.Departure!=Entity.Null||choice.Wait<0||choice.WaitBasis=="unknown"||choice.WaitBasis==null)return null;
                return Read(choice,-1,ready+choice.Wait,false,false);
            };
            return result;
        }
    }
}
