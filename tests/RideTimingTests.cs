using System;
using System.Collections.Generic;
using System.Globalization;
using CityDirections;
using Section=CityDirections.RideTiming.Section;
using Stock=CityDirections.RideTiming.Stock;
using Timing=CityDirections.RideTiming.Timing;

static class RideTimingTests
{
    static int count;
    static void Check(bool condition,string message){
        if(!condition)throw new Exception("FAIL ride timing "+message);
        count++;
    }
    static bool Near(double actual,double value,double tolerance=.001)=>Math.Abs(actual-value)<tolerance;

    static Stock Vehicle(float speed=20,float a=1,float b=1,string type="Train"){
        var stock=new Stock();
        stock.Include(speed*2,a*4,b*4);
        return stock.Complete(type);
    }

    static Timing Run(float length,float cap=0,byte flow=0,float observed=0,float native=0,float dwell=0,float path=0)=>
        RideTiming.Measure(new List<Section>{new Section(length,cap,0,flow)},Vehicle(),observed,native,dwell,null,path);

    // Independent envelope at each piece boundary. Any restriction ahead
    // must be reachable by braking and every previous one limits acceleration.
    static double Reference(List<Section> list,Stock stock,bool traffic)
    {
        var x=new double[list.Count+1];
        var limits=new double[list.Count];
        for(int i=0;i<list.Count;i++){
            x[i+1]=x[i]+list[i].Meters;
            limits[i]=Math.Min(stock.Speed,list[i].Limit)*(traffic?Math.Max(.1,1-list[i].Flow/256.0):1);
        }
        double a=stock.Acceleration,b=stock.Braking;
        double At(double p){
            double q=Math.Min(2*a*p,2*b*(x[list.Count]-p));
            for(int i=0;i<list.Count;i++){
                double v=limits[i];
                q=Math.Min(q,v*v+2*a*Math.Max(0,p-x[i+1])+2*b*Math.Max(0,x[i]-p));
            }
            return Math.Sqrt(q);
        }
        double total=0;
        for(int i=0;i<list.Count;i++){
            double d=list[i].Meters,v0=At(x[i]),v1=At(x[i+1]),cap=limits[i];
            double up=(cap*cap-v0*v0)/(2*a),down=(cap*cap-v1*v1)/(2*b);
            if(up+down<=d){
                total+=2*up/(v0+cap)+2*down/(v1+cap)+(d-up-down)/cap;
            }else{
                double cut=(2*b*d+v1*v1-v0*v0)/(2*(a+b));
                double peak=Math.Sqrt(v0*v0+2*a*cut);
                total+=2*cut/(v0+peak)+2*(d-cut)/(peak+v1);
            }
        }
        return total;
    }

    internal static void Run()
    {
        Check(RideTiming.Rail("Train")&&RideTiming.Rail("Subway")&&!RideTiming.Rail("Bus"),"rail modes");
        Check(RideTiming.Rail("Tram")&&RideTiming.Applies("Tram")&&!RideTiming.Road("Tram"),"tram track profile");
        Check(RideTiming.Road("Bus")&&RideTiming.Road("Trolleybus")&&!RideTiming.Applies("Airplane"),"road modes");
        Timing Approach(float distance,float start)=>RideTiming.Measure(new List<Section>{new Section(distance,20,0,0)},
            Vehicle(),0,0,0,initialSpeed:start);
        Check(Near(Approach(1000,20).Normal,60)&&Near(Approach(1000,0).Normal,70),"a moving vehicle does not restart at rest");
        Check(Near(Approach(50,20).Normal,10),"clip starting speed to available braking distance");
        Check(Near(Approach(1000,80).Normal,60),"clip reported velocity to the vehicle limit");
        Check(Near(Approach(1000,float.NaN).Normal,70)&&Near(Approach(1000,float.PositiveInfinity).Normal,70),
            "ignore corrupt velocity");
        var movingSplit=RideTiming.Measure(new List<Section>{new Section(750,20,0,0),new Section(250,20,0,0)},
            Vehicle(),0,0,0,initialSpeed:20);
        Check(Near(movingSplit.Normal,60)&&Near(movingSplit.Remaining(1,0),22.5),"speed persists across lane boundaries");
        var mixed=new Stock();
        mixed.Include(float.NaN,float.PositiveInfinity,-1);
        mixed.Include(80,4,6);
        mixed.Include(40,6,3);
        mixed.Include(0,0,0);
        var chosen=mixed.Complete("Train");
        Check(chosen.Speed==20&&chosen.Acceleration==1&&chosen.Braking==.75f,"separate consist minima and unit conversion");
        Check(!chosen.AssumedSpeed&&!chosen.AssumedRates,"fully specified model");
        var incomplete=new Stock();
        incomplete.Include(36,0,3);
        var fallback=incomplete.Complete("Subway");
        Check(fallback.AssumedRates&&!fallback.AssumedSpeed&&fallback.Speed==18&&
            Near(fallback.Acceleration,1.1)&&Near(fallback.Braking,.75),"partial fallback");
        Check(new Stock().Complete("Train").AssumedSpeed&&Near(new Stock().Complete("Train").Speed*3.6,100),"unknown train");
        Check(new Stock().Complete("Bus").AssumedRates&&Near(new Stock().Complete("Bus").Speed*3.6,65),"unknown bus");
        Check(Near(new Stock().Complete("Subway").Speed*3.6,80),"unknown metro");
        var tram=new Stock().Complete("Tram");
        Check(tram.AssumedSpeed&&tram.AssumedRates&&Near(tram.Speed*3.6,50)&&Near(tram.Acceleration,1)&&
            Near(tram.Braking,1.2),"unknown tram");

        var km=Run(1000);
        Check(Near(km.Clear,70)&&Near(km.Peak,20),"1 km at 72 km/h including both ramps");
        Check(Near(km.Simulation(false,true,"Bus"),35)&&Near(km.Simulation(true,true,"Bus"),35),
            "one kilometre on the engine clock without a measured time");
        var timedRun=Run(1000,20,0,75);
        Check(Near(timedRun.Simulation(false,true,"Bus"),67)&&Near(timedRun.Simulation(false,false,"Bus"),69),
            "bus boarding overrun belongs to the preceding boarding, once");
        Check(Near(timedRun.Simulation(false,true,"Train"),53)&&Near(timedRun.Simulation(false,false,"Train"),69),
            "rail overrun and intermediate hold");
        Check(Near(timedRun.Simulation(false,true,"Tram"),69)&&Near(timedRun.Simulation(true,true,"Tram"),35),
            "do not subtract train station overrun from tram data");
        Check(Near(Run(1000,20,0,5).Simulation(false,true,"Bus"),35),"live sample cannot beat feasible time");
        Check(Near(Run(1000,20,0,0,67,15,47).Simulation(false,true,"Train"),52),"native estimate already uses seconds");
        Check(Near(Run(1000,20,128,0,0,0,40).Simulation(false,true,"Bus"),55),"physical floor on the fallback clock");
        var freeway=RideTiming.Measure(new List<Section>{new Section(10000,120/3.6f,0,RoadPace.Loss(100,10),true)},
            Vehicle(20,1,1,"Bus"),0,0,0);
        var legacy=Run(10000,120/3.6f,100);
        Check(Near(freeway.Clear,legacy.Clear)&&Near(freeway.Normal,520)&&legacy.Normal>825,"clear express bus keeps its own top speed");
        Console.WriteLine($"10 km bus at 72 km/h on 120 km/h highway, prior {legacy.Normal:F1}, normal {freeway.Normal:F1}, clear {freeway.Clear:F1} s");
        Check(Near(Run(100).Clear,20)&&Near(Run(100).Peak,10),"short station spacing, triangular profile");
        Check(Near(Run(400).Clear,40)&&Near(Run(400).Peak,20),"just reaches top speed");
        Check(Near(Run(1000,10).Clear,110),"lower line limit");
        Check(Near(Run(1000,50).Clear,70),"lower vehicle limit");
        Check(Near(Run(1000,0,128).Normal,110)&&Near(Run(1000,0,128).Clear,70),"traffic excluded from comparison");
        Check(Near(Run(1000,0,128).Traffic,40),"additional bus delay");
        Check(Near(Run(1000,0,128,102).Traffic,8),"previous observation absorbs most delay");
        Check(Near(Run(1000,0,128,125).Normal,125)&&Near(Run(1000,0,128,125).Traffic,0),"observations already include traffic");
        Check(Near(Run(1000,0,0,1,1,12).Normal,70),"impossibly short measurement");
        Check(Near(Run(1000,0,0,1,117,12).Normal,105),"deduct destination boarding time once");
        Check(Near(Run(1000,0,0,1,117,12,116).Normal,116),"native bus path can be slower");
        Check(Near(Run(1000,0,0,125,120,12,116).Clear,70),"theoretical ignores delays");
        Check(Near(Run(1000,0,0,float.NaN,float.PositiveInfinity,float.NaN,float.NaN).Normal,70),"missing data stays finite");
        Check(Run(-1).Clear==0&&Run(float.NaN).Clear==0&&Run(float.PositiveInfinity).Clear==0,"invalid geometry");
        var curve=RideTiming.Measure(new List<Section>{new Section(1000,15,.5f,64)},Vehicle(),0,0,0,p=>10);
        Check(Near(curve.Clear,110)&&Near(curve.Normal,110)&&curve.Peak==10,"curve and flow do not double-charge");
        var slow=RideTiming.Measure(new List<Section>{new Section(800,30),new Section(100,5),new Section(100,5)},Vehicle(),0,0,0);
        Check(slow.Clear>90&&slow.Peak==20,"brakes for lower lane limits");
        Check(Near(slow.Remaining(0,0),slow.Normal)&&Near(slow.Remaining(2,1),0)&&
            Near(slow.Remaining(0,1),slow.Remaining(1,0))&&slow.Remaining(1,0)>slow.Remaining(2,0),"live progress across speed changes");
        Check(slow.Remaining(3,0)<0&&slow.Remaining(0,float.NaN)<0,"invalid lane matching is unavailable");
        var timeline=new RideTiming.Timeline();
        Check(timeline.Arrive(km,true,15)==70&&timeline.Arrive(km,true,80)==155,"only intermediate dwell counts");
        timeline=default;
        Check(timeline.Arrive(new Timing(1.14f,2.4f,1),false,3.6f)==3&&
            timeline.Arrive(new Timing(1.1f,2.4f,1),false,70)==9,"round only cumulative times");
        timeline=default;
        Check(timeline.Arrive(new Timing(1.14f,2.4f,1),true,3.6f)==2&&
            timeline.Arrive(new Timing(1.1f,2.4f,1),true,70)==6,"ideal still waits at intermediate stops");

        Check(RideTiming.Reachable(4,0,5,false)&&RideTiming.Reachable(5,0,5,false)&&
            !RideTiming.Reachable(6,0,5,false),"boarding window");
        Check(RideTiming.Reachable(33,41,52,false)&&RideTiming.Reachable(48,41,52,false)&&
            !RideTiming.Reachable(48,41,52,true),"future boarding and full vehicle");
        Check(!RideTiming.Reachable(35,-1,48,false)&&!RideTiming.Reachable(10,20,15,false),"invalid forecast");
        Check(RideTiming.Fallback(130,120,80,10,out var basis)==0&&basis=="interval","exact next departure");
        Check(RideTiming.Fallback(131,120,80,10,out basis)==119&&basis=="interval","just missed an interval");
        Check(RideTiming.Fallback(400,120,30,10,out basis)==30&&basis=="average","avoid stale projection");
        Check(RideTiming.Fallback(10,120,14,null,out basis)==14&&basis=="average","short observed wait respected");
        Check(RideTiming.Fallback(10,120,0,null,out basis)==60&&basis=="frequency","frequency only");
        Check(RideTiming.Fallback(10,float.NaN,0,null,out basis)==0&&basis=="unknown","empty timetable");

        var random=new Random(714);
        for(int sample=0;sample<350;sample++){
            var stock=Vehicle(random.Next(8,66),random.Next(3,24)/10f,random.Next(2,27)/10f);
            int n=random.Next(1,12);
            var lanes=new List<Section>();
            var split=new List<Section>();
            float distance=0;
            for(int i=0;i<n;i++){
                int d=random.Next(1,721);
                var lane=new Section(d,random.Next(1,65),0,(byte)random.Next(0,256));
                lanes.Add(lane);distance+=d;
                split.Add(new Section(d*.25f,lane.Limit,0,lane.Flow));
                split.Add(new Section(d*.75f,lane.Limit,0,lane.Flow));
            }
            var run=RideTiming.Measure(lanes,stock,0,0,0);
            var divided=RideTiming.Measure(split,stock,0,0,0);
            Check(Near(run.Clear,Reference(lanes,stock,false),.005),"reference clear "+sample);
            Check(Near(run.Normal,Reference(lanes,stock,true),.005),"reference congested "+sample);
            Check(Near(run.Clear,divided.Clear)&&Near(run.Normal,divided.Normal)&&Near(run.Peak,divided.Peak),
                "splitting a lane never invents a stop "+sample);
            Check(run.Normal>=run.Clear&&run.Clear>=distance/stock.Speed-.001&&run.Peak<=stock.Speed+.001,
                "speed bounds "+sample);
        }
        Console.WriteLine(count+" vehicle motion and wait checks passed");
    }

    // Test-only bridge used by the visual replays. Each distance ends at a
    // passenger stop. A single road limit and flow value apply to all lanes.
    internal static void Replay(string[] args){
        var culture=CultureInfo.InvariantCulture;
        float Get(int i)=>float.Parse(args[i],culture);
        string type=args[1];
        var model=Vehicle(Get(2)/3.6f,Get(3),Get(4),type);
        var clock=new RideTiming.Timeline();
        var times=new List<int>{0};
        float peak=0,extra=0,sim=0;
        int seconds=0;
        for(int i=8;i<args.Length;i++){
            var lane=new Section(Get(i),Get(6)/3.6f,0,(byte)Get(7));
            var run=RideTiming.Measure(new List<Section>{lane},model,0,0,0);
            extra+=run.Traffic;
            sim+=run.Simulation(false,i==8,type);
            if(i+1<args.Length)sim+=Get(5);
            seconds=clock.Arrive(run,false,Get(5));
            peak=Math.Max(peak,run.Peak);
            times.Add(seconds);
        }
        Console.WriteLine("{\"limit\":"+(int)Math.Round(model.Speed*3.6)+",\"peak\":"+(int)Math.Round(peak*3.6)+
            ",\"delay\":"+(int)Math.Round(extra)+",\"seconds\":"+seconds+",\"simulationSeconds\":"+Math.Ceiling(sim)+
            ",\"arrivals\":["+string.Join(",",times)+"]}");
    }
}
