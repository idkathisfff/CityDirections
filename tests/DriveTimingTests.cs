using System;
using System.Globalization;
using CityDirections;
using Control=CityDirections.DriveTiming.Control;

static class DriveTimingTests
{
    static int tests;
    static void Check(bool pass,string reason)
    {
        if(!pass)throw new Exception("Driving time failed for "+reason);
        tests++;
    }
    static (float clear,float normal) Read(DriveTiming trip)
    {
        if(!trip.Measure(out float clear,out float normal))throw new Exception("Invalid drive");
        return (clear,normal);
    }
    static (float clear,float normal) Street(float distance,float kmh,byte offset=0,int pieces=1)
    {
        var trip=new DriveTiming();
        for(int i=0;i<pieces;i++)trip.Add(distance/pieces,kmh/1.8f,offset,0,Control.None);
        return Read(trip);
    }
    static bool Near(double a,double b)=>Math.Abs(a-b)<.001;

    // Replay frozen departure inputs through the release estimator. No
    // finishing frame or other future observation enters this calculation.
    public static void Recorded()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var model=new DriveTiming();
        string row;
        while((row=Console.ReadLine())!=null){
            if(row.Length==0){
                var t=Read(model);
                Console.WriteLine(t.clear.ToString("R")+","+t.normal.ToString("R")+","+model.Simulation(t.clear,t.normal).ToString("R"));
                model=new DriveTiming();continue;
            }
            var v=Array.ConvertAll(row.Split(','),double.Parse);
            var control=(Control)(int)v[4];
            if(v[6]!=0&&v[5]==0)control|=Control.Signal;
            if(v[8]==0&&((int)v[4]&7)!=0)control|=Control.JunctionTurn;
            var loss=RoadPace.Loss((byte)v[2],(float)v[7]);
            if(v.Length>=12)loss=RoadPace.Confirm(loss,(float)v[10],(float)v[11]);
            model.Add((float)v[0],(float)v[1],loss,v[3],control);
        }
    }

    // Optional replay. The browser harness supplies the captured curves
    // and an explicit test speed because the snapshots omit individual limits.
    public static void Replay()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var model=new DriveTiming();
        string row;
        while((row=Console.ReadLine())!=null){
            if(row.Length==0)continue;
            var v=Array.ConvertAll(row.Split(','),double.Parse);
            double bend=DriveTiming.Bend(v[3],v[4],v[5],v[6],v[7],v[8]);
            model.Add((float)v[0],(float)v[1],(byte)v[2],bend,(Control)(int)v[9]);
        }
        var trip=Read(model);
        Console.Write(trip.clear.ToString("R")+","+trip.normal.ToString("R"));
    }

    static void CheckFlowEvidence()
    {
        // Controlled disagreement between one slow lane and a faster road.
        // The two paths in the report have different lengths. Keep the 971 m
        // slow section on the normal path and test the other path separately.
        void Corridor(float distance,float slow,byte offset,int oldMinutes){
            var trip=new DriveTiming();
            byte loss=RoadPace.Loss(offset,3);
            float limit=120/1.8f;
            trip.Add(3600,27.5f/1.8f,0,0,Control.None);
            trip.Add(distance-3600-slow,limit,loss,0,Control.None);
            if(slow>0)trip.Add(slow,limit,loss,0,Control.None);
            var prior=Read(trip);
            trip.Update(1,limit,RoadPace.Confirm(loss,.78f,.49f));
            if(slow>0)trip.Update(2,limit,RoadPace.Confirm(loss,.12f,.15f));
            var corrected=Read(trip);
            Check(Math.Round(prior.normal/60)==oldMinutes&&Near(prior.clear,corrected.clear),"reproduce lane-only penalty");
            Check(corrected.normal>=corrected.clear&&corrected.normal<corrected.clear*1.2,"mostly flowing highway");
            if(slow>0)Check(corrected.normal>corrected.clear+60,"the short queue still costs time");
            trip.Update(1,limit,RoadPace.Confirm(loss,.10f,.10f));
            Check(Near(prior.normal,Read(trip).normal),"same slow lane is credible in a full queue");
            Console.WriteLine($"Synthetic {distance} m, slow {slow} m, 0.7.5 {prior.normal:F1}, current {corrected.normal:F1}, clear {corrected.clear:F1} s");
        }
        Corridor(27800,0,216,85);
        Corridor(28400,971,213,82);
        Check(RoadPace.Confirm(0,.02f,.02f)==0,"other lanes cannot make a fast direction slow");
        Check(RoadPace.Confirm(220,.43f,.49f)<=43,"moderate readings cannot support gridlock");
        Check(RoadPace.Confirm(222,.10f,.10f)==222,"stopped traffic retained");
        Check(RoadPace.Confirm(205,float.NaN,1)==205,"unavailable endpoint keeps usable lane data");
        byte partial=RoadPace.Confirm(230,.08f,.88f);
        Check(partial>14&&partial<205&&partial==RoadPace.Confirm(230,.88f,.08f),"partially congested reversed edge");
        bool stable=true;
        for(int i=1;i<=255;i++){
            float a=1-(i-1)/255f,b=1-i/255f;
            stable&=RoadPace.Confirm(226,b,b)>=RoadPace.Confirm(226,a,a);
            for(int j=0;j<256;j++){
                var lane=(byte)j;
                var flow=RoadPace.Confirm(lane,b,.65f);
                stable&=flow<=lane&&flow==RoadPace.Confirm(lane,.65f,b);
            }
        }
        Check(stable,"corroboration is symmetric, monotonic for uniform roads, and never adds a penalty");
    }

    public static void Run()
    {
        CheckFlowEvidence();
        Check(Near(DriveTiming.RoadSpeed(50/1.8f),50/3.6),"internal lane speed to SI");
        Check(DriveTiming.RoadSpeed(float.NaN)==0&&DriveTiming.RoadSpeed(-1)==0,"missing lane speed");
        Check(!new DriveTiming().Measure(out _,out _),"empty path");
        var shortTrip=Street(673,50);
        var straight=Street(1000,50);
        Check(Near(straight.clear,72+(50/3.6)*(.5/2.4+.5/3.2))&&straight.clear==straight.normal,
            "accelerate, cruise and brake");
        Check(shortTrip.clear>53&&shortTrip.clear<54,"673 m at 50 km/h");
        Check(Near(straight.clear,Street(1000,50,0,100).clear),"100 pieces with no false stops");
        Check(Near(Street(10,90).clear,Math.Sqrt(20*(1/2.4+1/3.2))),"no time to reach full speed");
        Check(Near(Street(8000,140).clear,Street(8000,90).clear),"passenger speed cap");
        var queue=Street(1000,50,128);
        Check(Near(queue.clear,straight.clear)&&Near(queue.normal,Street(1000,25).clear),
            "only the normal pass includes flow");
        Check(Street(1000,50,255).normal>700,"near standstill");
        Check(RoadPace.Loss(0,100)==0&&RoadPace.Loss(255,0)==0,"empty demand is not stopped traffic");
        Check(RoadPace.Loss(190,4)==190&&RoadPace.Loss(255,-1)==255,"preserve corroborated or unclassified queues");
        Check(RoadPace.Loss(90,1)<15&&RoadPace.Loss(90,.01f)<RoadPace.Loss(90,1),"light traffic allowance");
        bool increasing=true;
        for(int i=1;i<256;i++)increasing&=RoadPace.Loss((byte)i,1)>=RoadPace.Loss((byte)(i-1),1);
        Check(increasing,"monotone slowdown across bands");
        var fast=Street(10000,120,64);
        Check(Near(fast.clear,fast.normal),"90 km/h stream carries a 90 km/h car");
        var slow=Street(10000,120,192);
        Check(Near(slow.normal,Street(10000,30).clear),"a supported 30 km/h queue still delays the drive");
        var green=Street(8500,70,RoadPace.Loss(101,2));
        Check(green.normal>green.clear&&green.normal<green.clear*1.06,"ordinary green street is close to free flow");
        // Controlled 27.6 km route, with a slow approach and sparse traffic
        // history. These inputs do not come from a personal save.
        var example=new DriveTiming();
        example.Add(3600,27.5f/1.8f,0,0,Control.None);
        example.Add(24000,50,142,0,Control.None);
        var old=Read(example);
        example.Update(1,120/1.8f,RoadPace.Loss(142,.02f));
        var recent=Read(example);
        Check(Math.Round(old.normal/60)==44&&Math.Round(recent.clear/60)==24&&Near(old.clear,recent.clear),
            "27.6 km comparison");
        Check(recent.normal>=recent.clear&&recent.normal<recent.clear*1.05,"sparse highway avoids phantom delay");
        example.Update(1,120/1.8f,RoadPace.Loss(194,20));
        var jam=Read(example);
        Check(jam.normal>recent.normal*2&&Near(jam.clear,recent.clear),"a queue returning changes only normal time");
        Check(Near(example.Simulation(jam.clear,jam.normal,true),jam.clear*.5)&&
              example.Simulation(jam.clear,jam.normal)>recent.clear*.5,"simulation comparison excludes the queue");
        var controlTrip=new DriveTiming();
        controlTrip.Add(100,25,0,0,Control.Signal);
        controlTrip.Add(30,25,0,0,Control.Signal|Control.JunctionTurn);
        var crossings=Read(controlTrip);
        Check(Near(controlTrip.Simulation(crossings.clear,crossings.normal),crossings.clear*.5+4.75),
            "one signal across two connected lane sections");
        Console.WriteLine($"Synthetic 27.6 km, previous {old.normal:F1}, clear {recent.clear:F1}, usual {recent.normal:F1}, jam {jam.normal:F1} s");
        double halfTurn=DriveTiming.Bend(1,0,1,1,0,1);
        Check(Near(halfTurn,Math.PI*.5)&&Near(DriveTiming.Bend(1,0,0,1,1,0),Math.PI),"curvature in both directions");
        float Through(Control control,double bend=0){
            var trip=new DriveTiming();
            trip.Add(490,50/1.8f,0,0,Control.None);
            trip.Add(20,50/1.8f,0,bend,control);
            trip.Add(490,50/1.8f,0,0,Control.None);
            return Read(trip).clear;
        }
        Check(Near(Through(Control.Stop),Street(490,50).clear+Street(510,50).clear),"brake before stop sign");
        Check(Through(Control.Circle)>straight.clear&&Through(Control.Turn)>straight.clear,"slower at roundabouts and turns");
        Check(Through(Control.UTurn)>Through(Control.Turn,halfTurn)&&Through(Control.Turn,halfTurn)>Through(Control.Turn),
            "slow for tight bends and U-turns");
        var limit=new DriveTiming();
        limit.Add(700,50,0,0,Control.None);
        limit.Add(1,8,0,0,Control.None);
        limit.Add(700,50,0,0,Control.None);
        var approach=Read(limit);
        Check(approach.clear>Street(1401,90).clear+5,"braking before a short slower section");
        Check(limit.Update(0,50,128)&&!limit.Update(0,50,128),"flow refresh");
        var refreshed=Read(limit);
        Check(Near(refreshed.clear,approach.clear)&&refreshed.normal>approach.normal,"updated flow keeps free time");
        var random=new Random(6502);
        for(int i=0;i<240;i++){
            int distance=random.Next(1,35000),kmh=random.Next(8,140);
            byte flow=(byte)random.Next(256);
            var one=Street(distance,kmh,flow);
            var split=Street(distance,kmh,flow,random.Next(1,135));
            Check(Math.Abs(one.clear-split.clear)<.005&&Math.Abs(one.normal-split.normal)<.025,
                "continuous speed across random splits");
            Check(one.clear>=distance/(Math.Min(kmh,90)/3.6)-.001&&one.normal>=one.clear,"speed limit and flow ordering");
        }
        Console.WriteLine(tests+" drive time checks passed. 673 m straight at 50 km/h takes "+
            shortTrip.clear.ToString("0.0",CultureInfo.InvariantCulture)+" s.");
    }
}
