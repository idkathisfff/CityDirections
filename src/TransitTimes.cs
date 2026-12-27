namespace CityDirections
{
    internal sealed partial class Itinerary
    {
        // Plan the journey in travel order. Walking and every earlier wait
        // and ride affect the next vehicle the passenger can actually catch.
        public bool RefreshTransitTimes(Network network,int readyOffset=0)
        {
            if(Journey==null||!Journey.complete||rides.Count==0)return false;
            // Parking or an earlier visit affects what can still be caught.
            // The caller owns that earlier time, so don't add it to this leg.
            readyOffset=System.Math.Max(0,readyOffset);
            int index=0,rideTime=0,waiting=0,ready=readyOffset;
            bool changed=false;
            foreach(var leg in Journey.legs){
                if(leg.kind!="ride"){ready+=leg.seconds;continue;}
                var ride=rides[index++];
                if(network.Transit.Lines.TryGetValue(ride.Line,out var line)&&
                    line.At.TryGetValue(ride.FirstIndex,out var stop)&&leg.stops?.Count>=2&&
                    stop.Waypoint.Index==leg.stops[0].id){
                    var clock=network.Transit.ClockFor(line);
                    if(clock!=null){
                        var choice=clock.Choose(ride.FirstIndex,ready);
                        bool updated=false;
                        if(!clock.Modeled||clock.Ride(leg,ride.FirstIndex,choice,false,true,out _,out updated)){
                            changed|=updated||choice.Wait!=leg.wait||choice.WaitBasis!=leg.waitBasis||
                                choice.UntilArrival!=leg.untilArrival||choice.Skipped!=leg.waitReason||ready!=leg.readyIn;
                            leg.readyIn=ready;leg.waitReason=choice.Skipped;
                            leg.wait=choice.Wait;leg.waitBasis=choice.WaitBasis;leg.untilArrival=choice.UntilArrival;
                            leg.vehicleIndex=choice.Departure.Index;leg.vehicleVersion=choice.Departure.Version;
                        }
                    }
                }
                // Transfers follow the vehicle clock. The sign-speed
                // estimate remains available for comparison on the card.
                ready+=leg.wait+(leg.simulationSeconds>0?leg.simulationSeconds:leg.seconds);
                waiting+=leg.wait;
                rideTime+=leg.seconds;
            }
            Journey.rideSeconds=rideTime;
            Journey.waitSeconds=waiting;
            ready-=readyOffset;
            changed|=Journey.simulationSeconds!=ready;
            Journey.simulationSeconds=ready;
            SimulationSeconds=ready;
            Wait=waiting;
            Seconds=Journey.total;
            return changed;
        }
    }
}
