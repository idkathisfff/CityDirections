using System;
using System.Collections.Generic;

namespace CityDirections
{
    // Plain delivery objects shared by routing, the map and the journey timeline.
    // Missing measurements use -1 so zero counts and free tickets remain visible.
    internal sealed class ServiceInfo
    {
        public int id, number, fare = -1, interval, vehicles, riders, capacity, stops;
        public string name, type, color, schedule;
        public bool active, shortage, offHours;
    }

    internal sealed class StopInfo
    {
        public int id, number, waiting = -1, seconds;
        public string name;
        public float x, z, at;
        internal int link;
    }

    internal sealed class SpeedInfo
    {
        public int limit,peak;
        public string basis;
        public bool partial,assumedRates;
    }

    internal sealed class TransitLeg
    {
        public string kind, from, to;
        public int meters, seconds, wait, first, last;
        public int trafficSeconds, measuredStops;
        public int simulationSeconds;
        public SpeedInfo speeds;
        // Wait is measured until departure. Vehicle arrival is relative to
        // reaching this platform. A negative value means frequency only.
        public int untilArrival=-1,readyIn;
        public string waitBasis,waitReason;
        internal int vehicleIndex,vehicleVersion;
        public float at;
        public ServiceInfo line;
        public List<StopInfo> stops;
    }

    internal sealed class TransitJourney
    {
        public readonly List<TransitLeg> legs = new List<TransitLeg>();
        public int walkMeters, walkSeconds, rideSeconds, waitSeconds, fare, boardings;
        public int simulationSeconds;
        public int transfers => Math.Max(0,boardings-1);
        public int moving => walkSeconds + rideSeconds;
        public int total => moving + waitSeconds;
        public bool complete = true;

        public void Add(TransitLeg leg)
        {
            legs.Add(leg);
            if (leg.kind == "walk") {
                walkMeters += leg.meters;
                walkSeconds += leg.seconds;
                return;
            }
            boardings++;
            rideSeconds += leg.seconds;
            waitSeconds += leg.wait;
            if (leg.line == null || leg.line.fare < 0) fare = -1;
            else if (fare >= 0) fare += leg.line.fare;
            if (leg.line == null || leg.stops == null || leg.stops.Count < 2) complete = false;
        }

        public string Identity(bool detailed)
        {
            var parts = new List<string>();
            foreach (var leg in legs) {
                if (leg.line == null) continue;
                string item = leg.line.id.ToString();
                if (detailed && leg.stops != null && leg.stops.Count > 1)
                    item += "/" + leg.stops[0].id + "/" + leg.stops[leg.stops.Count-1].id;
                parts.Add(item);
            }
            return string.Join(">",parts);
        }
    }

    internal static class TransitLogic
    {
        internal static string BoardingText(TransitLeg leg) => "Take "+leg.line.name+" from "+leg.from+" to "+leg.to;

        // A transit preview visits the actual line waypoints. Generate walking
        // directions independently for each walk so platform connectors cannot
        // move a boarding instruction onto the street before the station.
        public static List<Instruction> Steps(TransitJourney journey, List<SegmentInfo> parts, double length, string destination)
        {
            var steps=new List<Instruction>();
            for(int i=0;i<journey.legs.Count;i++) {
                var leg=journey.legs[i];
                if(leg.line==null) {
                    var walking=RouteLogic.Steps(parts.GetRange(leg.first,leg.last-leg.first+1),leg.to,RouteLogic.Walk);
                    foreach(var step in walking) {
                        if(step.kind=="arrive")continue;
                        step.leg=i;
                        step.segment+=leg.first;
                        step.at+=leg.at;
                        if(step.kind=="start" || walking.Count==2) {
                            step.kind="walk";step.approach=true;step.target=leg.to;
                            step.text="Walk to "+(string.IsNullOrEmpty(leg.to)?"the stop":leg.to);
                        }
                        steps.Add(step);
                    }
                    continue;
                }
                steps.Add(new Instruction {kind="board",target=leg.line.name,origin=leg.from,alight=leg.to,text=BoardingText(leg),
                    segment=leg.first,at=leg.at,leg=i,stop=0});
                if(leg.stops==null || !journey.complete)continue;
                for(int j=1;j<leg.stops.Count-1;j++) {
                    var stop=leg.stops[j];
                    steps.Add(new Instruction {kind="stop",text=stop.name,leg=i,stop=j,at=stop.at,segment=stop.link});
                }
            }
            if(steps.Count>0)steps[0].at=0;
            steps.Add(new Instruction {kind="arrive",target=destination,text="Arrive at "+(string.IsNullOrEmpty(destination)?"destination":destination),
                at=length,segment=parts.Count-1});
            for(int i=0;i+1<steps.Count;i++)steps[i].meters=Math.Max(0,steps[i+1].at-steps[i].at);
            return steps;
        }

        // Used for screening and as the last resort without a matching
        // departure. A measured wait can be shorter than half an interval.
        public static int Wait(float interval, int observed)
        {
            var nominal = interval > 0 && !float.IsInfinity(interval) ? interval * .5 : 0;
            return observed>0?observed:(int)Math.Round(nominal);
        }

        public static int ForwardCount(int from, int to, int size)
        {
            if (size <= 0 || from < 0 || to < 0 || from >= size || to >= size) return -1;
            return (to - from + size) % size;
        }

        // UpdateAverageTravelTime subtracts unsigned frames and blends half
        // of the new reading into history. A future departure can therefore
        // contribute 2^32 / 120 seconds, then decay across successive trips.
        // Check one stop interval against an independent reference, never
        // against RouteInfo (which can contain the same bad observation).
        // Allow severe queues, long intercity runs and up to 30 minutes
        // even for a short hop. Discard an outlier instead of charging a cap.
        internal static float RunSample(float value,float reference)
        {
            float ceiling=Math.Max(1800,300+12*Positive(reference));
            return value>0&&value<=ceiling&&value<=86400?value:0;
        }

        // Game time advances at 60 simulation ticks per movement second.
        // Each RouteInfo already includes boarding at the *next* stop.
        // Split it out before comparing with measured arrival and lane times.
        public static float BusRun(float route,float observed,float dwell,float path,float lanes,
            float free,out float extra)
        {
            float baseline=Math.Max(Positive(lanes),Positive(free));
            float native=RunSample(route-Positive(dwell),baseline);
            float minimum=Math.Max(RunSample(path,baseline),Positive(free));
            float driving=Math.Max(Positive(lanes),minimum);
            float recorded=Math.Max(RunSample(observed,baseline),native);
            float result=Math.Max(recorded,driving);
            extra=Math.Max(0,driving-Math.Max(minimum,recorded));
            return result;
        }

        public static float Positive(float value)=>value>0 && !float.IsInfinity(value)?value:0;

        // The lane offset is a speed loss in 256ths. Cap the extrapolation
        // for a stationary queue. An observed longer run still takes priority.
        public static float LaneSeconds(float length,float limit,float vehicleLimit,byte offset)
        {
            if(Positive(limit)==0 || Positive(length)==0)return 0;
            // Both the lane and its vehicle cap are still in game units.
            // Observed stop-to-stop times never go through this conversion.
            float free=DriveTiming.RoadSpeed(Positive(vehicleLimit)>0?Math.Min(limit,vehicleLimit):limit);
            float speed=free*Math.Max(.10f,1-offset/256f);
            return length/speed;
        }



        // Keep the recorded leg durations. Share only a missing portion of
        // the native duration between legs without usable timing data.
        public static int[] LegTimes(int movement,IList<float> durations,IList<TransitLeg> legs)
        {
            double known=0,missing=0;
            for(int i=0;i<legs.Count;i++){
                if(Positive(durations[i])>0)known+=durations[i];
                else missing+=Math.Max(1,legs[i].meters);
            }
            int[] result=new int[legs.Count];
            for(int i=0;i<legs.Count;i++){
                double seconds=Positive(durations[i]);
                if(seconds<=0){
                    var m=Math.Max(1,legs[i].meters);
                    double remainder=Math.Max(1,movement-known);
                    // A failed native search can carry a broken interval
                    // into its total. Never hand that total to an untimed leg.
                    seconds=RunSample((float)remainder,(float)(missing/11.1))>0
                        ?remainder*m/missing:m/11.1;
                    if(legs[i].line?.type=="Bus")seconds=Math.Max(seconds,m/11.1);
                }
                result[i]=Math.Max(1,(int)Math.Round(seconds));
                // Before a complete service snapshot is available (e.g. a
                // route edit), reject an impossibly short native tram time.
                // The matched departure replaces this provisional allocation.
                if(legs[i].line?.type=="Tram"){
                    var assumed=new RideTiming.Stock().Complete("Tram");
                    result[i]=Math.Max(result[i],(int)Math.Ceiling(legs[i].meters/assumed.Speed));
                }
            }
            return result;
        }

        // Distribute a leg's time over stop intervals with exact rounding.
        public static int[] Allocate(int seconds, IList<float> weights)
        {
            var result = new int[weights.Count];
            double total=0, sum=0;
            foreach (float w in weights) if (w > 0 && !float.IsInfinity(w)) total += w;
            if (seconds <= 0 || result.Length == 0) return result;
            int previous=0;
            for (int i=0;i<result.Length;i++) {
                if (weights[i]>0 && !float.IsInfinity(weights[i])) sum+=weights[i];
                int next = i==result.Length-1 ? seconds : (int)Math.Round(seconds *
                    (total>0 ? sum/total : (i+1.0)/result.Length));
                result[i]=next-previous;
                previous=next;
            }
            return result;
        }

        public static bool Practical(TransitJourney candidate, float directDistance)
        {
            if (candidate == null || !candidate.complete || candidate.boardings == 0 ||
                candidate.boardings > 5 || candidate.total < 1) return false;
            var lines = new HashSet<int>();
            int ridden=0;
            foreach (var leg in candidate.legs) {
                if (leg.line == null) continue;
                // Reboarding the same line after a forced detour isn't a useful alternative.
                if (!leg.line.active || !lines.Add(leg.line.id) || leg.meters<8) return false;
                var seen=new HashSet<int>();
                foreach (var stop in leg.stops) if (!seen.Add(stop.id)) return false;
                ridden+=leg.meters;
            }
            return ridden > 0 && candidate.walkMeters <= Math.Max(1350, directDistance*1.16f)
                && ridden + candidate.walkMeters < directDistance*4.7f+2400;
        }

        // Unusual native routes are kept. Filter only the additional candidates.
        public static bool Competitive(TransitJourney other, TransitJourney best)
        {
            if (best==null || other==best) return true;
            // Waiting is an estimate at boarding. Do not reject a usable
            // one-seat ride, or the best physical trip, on that estimate.
            if(other.complete && (other.moving < best.moving ||
                (other.boardings==1 && (best.transfers>0 || other.moving<=best.moving*1.6f+120)) ||
                (other.transfers < best.transfers && other.moving <= best.moving*1.4f+60)))return true;
            bool benefit=other.transfers<best.transfers || other.walkMeters+150<best.walkMeters ||
                (other.fare>=0 && best.fare>=0 && other.fare<best.fare);
            if (other.total > best.total*(benefit ? 2.15 : 1.72)+135) return false;
            return benefit || other.transfers<=best.transfers || other.total < best.total+150;
        }

        internal const int WalkSaving=125;

        // The first result is always the lowest total, including all waits.
        // Reserve space for a direct service and a short trip once aboard.
        // Different stops can save walking even on the same departure.
        // Keep a meaningful shorter walk alongside a faster early exit.
        public static List<int> SelectJourneys(IList<TransitJourney> trips,int limit,bool more)
        {
            var order=new List<int>();
            for(int i=0;i<trips.Count;i++)order.Add(i);
            int Compare(int a,int b){
                int time=trips[a].total.CompareTo(trips[b].total);
                return time!=0?time:a.CompareTo(b);
            }
            order.Sort(Compare);
            var chosen=new List<int>();
            if(order.Count==0 || limit<1)return chosen;
            var first=trips[order[0]];
            var fastest=new Dictionary<string,int>();
            var shorter=new Dictionary<string,int>();
            foreach(var i in order){
                var trip=trips[i];
                if(!more && !Competitive(trip,first))continue;
                var key=trip.Identity(false);
                if(!fastest.TryGetValue(key,out int index)){fastest[key]=i;continue;}
                var quick=trips[index];
                if(!trip.complete || trip.Identity(true)==quick.Identity(true))continue;
                bool lessWalking=trip.walkMeters+WalkSaving<=quick.walkMeters;
                bool lessMotion=trip.waitSeconds>quick.waitSeconds && trip.moving+30<=quick.moving;
                if(!lessWalking&&!lessMotion)continue;
                if(!shorter.TryGetValue(key,out int prev) || (lessWalking&&trip.walkMeters<trips[prev].walkMeters) ||
                   (trips[prev].walkMeters+WalkSaving>quick.walkMeters && trip.moving<trips[prev].moving))shorter[key]=i;
            }
            var eligible=new HashSet<int>(fastest.Values);
            eligible.UnionWith(shorter.Values);
            order.RemoveAll(i=>!eligible.Contains(i));
            void Choose(Func<TransitJourney,int> score){
                if(chosen.Count>=limit)return;
                int pick=-1,best=int.MaxValue;
                foreach(var i in order){
                    int value=score(trips[i]);
                    if(value<best){pick=i;best=value;}
                }
                if(pick>=0 && !chosen.Contains(pick))chosen.Add(pick);
            }
            Choose(t=>t.total);
            Choose(t=>t.boardings==1 && t.complete?t.moving:int.MaxValue);
            Choose(t=>t.moving);
            Choose(t=>t.transfers);
            Choose(t=>t.walkMeters);
            Choose(t=>t.fare<0?int.MaxValue:t.fare);
            foreach(var i in order){
                if(chosen.Count>=limit)break;
                if(!chosen.Contains(i))chosen.Add(i);
            }
            chosen.Sort(Compare);
            return chosen;
        }

        // Estimate a vehicle's progress from its last departure and the line's
        // measured travel duration. Missing or stale timing is never a timetable.
        public static int NextArrival(uint frame, uint departed, float toNext, float beyond,
            bool atStop, bool approaching)
        {
            if (beyond < 0 || float.IsInfinity(beyond) || float.IsNaN(beyond)) return -1;
            if (atStop) {
                if (beyond<.5f) return 0;
                var dwell = departed > frame ? Math.Min((departed-frame)/60.0,180) : 0;
                return (int)Math.Round(beyond+dwell);
            }
            if (approaching) return (int)Math.Round(beyond+5);
            if (departed==0 || frame<departed || !(toNext>0) || float.IsInfinity(toNext)) return -1;
            double elapsed=(frame-departed)/60.0;
            if (elapsed>toNext*1.75+75) return -1;
            return (int)Math.Round(beyond+Math.Max(6,toNext-elapsed));
        }
    }
}
