using System;
using System.Collections.Generic;

namespace CityDirections
{
    // Pure station-to-station calculator, shared by ordinary and zero-wait
    // journeys. All quantities downstream of Stock are metres and seconds.
    internal static class RideTiming
    {
        // Trams run on TrackLane with TrainData, even on a shared street.
        internal static bool Rail(string type)=>type=="Train" || type=="Subway" || type=="Tram";
        internal static bool Road(string type)=>type=="Bus" || type=="Trolleybus";
        internal static bool Applies(string type)=>Road(type)||Rail(type);

        internal struct Stock
        {
            public float Speed,Acceleration,Braking;
            public bool AssumedSpeed,AssumedRates;

            // TrainNavigationSystem applies a separate minimum across the
            // consist for each property. Zero or missing data isn't a limit.
            static float Lower(float current,float value)=>
                value>0 && !float.IsInfinity(value) ? (current>0?Math.Min(current,value):value) : current;
            internal void Include(float speed,float acceleration,float braking)
            {
                Speed=Lower(Speed,DriveTiming.RoadSpeed(speed));
                // Halving velocity at fixed distance doubles elapsed time.
                // Acceleration in that time scale therefore divides by four.
                Acceleration=Lower(Acceleration,acceleration*.25f);
                Braking=Lower(Braking,braking*.25f);
            }
            internal Stock Complete(string type)
            {
                var result=this;
                bool metro=type=="Subway",tram=type=="Tram",bus=Road(type);
                result.AssumedSpeed=Speed<=0;
                result.AssumedRates=Acceleration<=0||Braking<=0;
                if(Speed<=0)result.Speed=(bus?65:tram?50:metro?80:100)/3.6f;
                if(Acceleration<=0)result.Acceleration=bus?1.2f:tram?1:metro?1.1f:.8f;
                if(Braking<=0)result.Braking=bus?1.65f:tram?1.2f:metro?1.25f:1;
                return result;
            }
        }

        internal readonly struct Section
        {
            public readonly float Meters,Limit,Curvature;
            public readonly byte Flow;
            public readonly bool Highway;
            public Section(float meters,float limit,float curvature=0,byte flow=0,bool highway=false){
                Meters=meters;Limit=limit;Curvature=curvature;Flow=flow;Highway=highway;
            }
        }

        internal readonly struct Timing
        {
            public readonly float Clear,Normal,Peak,Traffic,Observed;
            public readonly float FallbackSeconds;
            readonly float[] passage;
            public Timing(float clear,float normal,float peak,float traffic=0,float[] passage=null,float observed=0,float fallbackSeconds=0){
                Clear=clear;Normal=normal;Peak=peak;Traffic=traffic;this.passage=passage;Observed=observed;
                FallbackSeconds=fallbackSeconds>0?fallbackSeconds:normal;
            }

            // Simulation movement is on the engine clock. Recorded intervals
            // are already in seconds and start at the scheduled departure.
            // At the first stop separate the typical boarding overrun from
            // the ride. At intermediate stops it stays in the through time.
            internal float Simulation(bool ideal,bool first,string type)
            {
                if(ideal)return Clear*.5f;
                if(Observed<=0)return FallbackSeconds;
                float floor=Clear*.5f;
                float prediction=.85f*Observed+.15f*floor;
                // The measured 16 s boarding overrun came from train
                // stations. No such correction was measured for trams.
                if(first&&type!="Tram")prediction-=Road(type)?2:16;
                return Math.Max(floor,prediction);
            }

            // Translate a live lane match into remaining time. Interpolate
            // only within that lane, with each lane weighted by its speed.
            internal float Remaining(int section,float position){
                if(passage==null||section<0||section>=passage.Length||float.IsNaN(position))return -1;
                float start=section==0?0:passage[section-1];
                float seconds=start+(passage[section]-start)*Math.Min(1,Math.Max(0,position));
                return Math.Max(0,Normal*(1-seconds/passage[passage.Length-1]));
            }
        }

        // Model one uninterrupted run between two passenger calls. Shape
        // waypoints and lane joins do not introduce new starts or stops.
        // A backwards pass propagates braking for stations and restrictions
        // into preceding lanes. The forward pass limits each attainable peak.
        internal static Timing Measure(List<Section> tracks,Stock stock,float observed,float native,
            float dwell,Func<Section,float> curveLimit=null,float path=0,float initialSpeed=0)
        {
            double a=stock.Acceleration,b=stock.Braking;
            if(!(a>0&&b>0&&stock.Speed>0)||tracks.Count==0)return default;
            int n=tracks.Count;
            var limit2=new double[n];
            var exit2=new double[n];
            var passage=new float[n];
            bool congestion=false;
            for(int i=0;i<n;i++){
                var track=tracks[i];
                if(!(track.Meters>0)||float.IsInfinity(track.Meters))return default;
                double v=stock.Speed;
                if(track.Limit>0)v=Math.Min(v,track.Limit);
                if(curveLimit!=null&&track.Curvature>0){
                    float curve=curveLimit(track);
                    if(curve>0)v=Math.Min(v,curve);
                }
                limit2[i]=v*v;
                congestion|=track.Flow!=0;
            }
            float Profile(bool traffic,out float maximum)
            {
                double next=0;
                for(int i=n-1;i>=0;i--){
                    var track=tracks[i];
                    if(traffic&&track.Flow!=0){
                        // Avoid counting a bend twice if it caused slow flow.
                        double v=track.Limit>0?Math.Min(stock.Speed,track.Limit):stock.Speed;
                        v=RoadPace.Speed(track.Highway&&track.Limit>0?track.Limit:v,v,track.Flow);
                        limit2[i]=Math.Min(limit2[i],v*v);
                    }
                    exit2[i]=Math.Min(limit2[i],next);
                    next=Math.Min(limit2[i],exit2[i]+2*b*track.Meters);
                }
                // A live vehicle is usually already moving. Carry its
                // observed speed into the first section, constrained by
                // braking distance. A planned ride still starts at rest.
                double v0=TransitLogic.Positive(initialSpeed);
                double start=Math.Min(next,v0*v0),seconds=0,maxPeak=0;
                for(int i=0;i<n;i++){
                    double d=tracks[i].Meters,end=Math.Min(exit2[i],start+2*a*d);
                    double peak2=Math.Min(limit2[i],(2*a*b*d+b*start+a*end)/(a+b));
                    double peak=Math.Sqrt(peak2);
                    double cruise=Math.Max(0,d-(peak2-start)/(2*a)-(peak2-end)/(2*b));
                    seconds+=(peak-Math.Sqrt(start))/a+cruise/peak+(peak-Math.Sqrt(end))/b;
                    passage[i]=(float)seconds;
                    maxPeak=Math.Max(maxPeak,peak);
                    start=end;
                }
                maximum=(float)maxPeak;
                return TransitLogic.Positive((float)seconds);
            }
            float clear=Profile(false,out float top);
            if(clear<=0)return default;
            float actual=congestion?Profile(true,out _):clear;
            if(actual<=0)return default;
            // RouteInfo includes dwell at the destination. Keep any longer
            // observed travel time and avoid charging for slow traffic twice.
            float normal=TransitLogic.BusRun(native,observed,dwell,path,actual,clear,out float extra);
            float baseline=Math.Max(actual,clear);
            float fallback=Math.Max(baseline*.5f,Math.Max(TransitLogic.RunSample(native-TransitLogic.Positive(dwell),baseline),
                TransitLogic.RunSample(path,baseline)));
            return new Timing(clear,normal,top,extra,passage,TransitLogic.RunSample(observed,baseline),fallback);
        }

        // A passenger catches a departure while the doors are still open.
        // Compare times in seconds from the same snapshot for every transfer.
        internal static bool Reachable(int ready,int arrival,int departure,bool full)=>
            !full&&arrival>=0&&departure>=arrival&&departure>=ready;

        // Beyond the visible fleet, use the interval anchored to a recent
        // departure when possible, then observed waits or half the interval.
        internal static int Fallback(int ready,float interval,int observed,int? previous,out string basis)
        {
            double period=TransitLogic.Positive(interval);
            if(period>=1&&previous.HasValue&&previous.Value<ready&&ready-previous.Value<=period*3){
                double gap=ready-previous.Value;
                basis="interval";
                return (int)Math.Max(0,Math.Ceiling((Math.Ceiling(gap/period)*period-gap)-.00001));
            }
            if(observed>0){basis="average";return observed;}
            basis=period>0?"frequency":"unknown";
            return TransitLogic.Wait(interval,0);
        }

        internal struct Timeline
        {
            double elapsed;
            int previous;
            internal int Arrive(Timing run,bool ideal,float dwell)
            {
                elapsed+=ideal?run.Clear:run.Normal;
                previous=Math.Max(previous+1,(int)Math.Ceiling(elapsed-1e-5));
                // Dwell affects only a subsequent departure, never the
                // arrival printed at this stop or the final alighting time.
                elapsed+=TransitLogic.Positive(dwell);
                return previous;
            }
        }
    }
}
