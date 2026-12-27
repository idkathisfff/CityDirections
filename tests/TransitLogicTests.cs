using System;
using System.Linq;
using System.Collections.Generic;
using CityDirections;

static class TransitLogicTests
{
    static int checks;
    static void Check(bool good,string label)
    {
        if(!good)throw new Exception("Transit check failed for "+label);
        checks++;
    }
    static TransitLeg Ride(int id,int price=8,int wait=50)
    {
        return new TransitLeg { kind="ride", from="City Hall", to="Garden", at=55,
            line=new ServiceInfo {active=true,id=id,name="Metro "+id, fare=price},
            meters=700,seconds=180,wait=wait,first=1,last=3,
            stops=new List<StopInfo> {
                new StopInfo {id=14,at=55,link=1,name="City Hall"},
                new StopInfo {id=37,at=235,link=2,name="Bay",seconds=46},
                new StopInfo {id=58,at=755,link=3,name="Garden",seconds=180} } };
    }
    static TransitJourney Trip(params TransitLeg[] legs)
    {
        var trip=new TransitJourney();
        foreach(var leg in legs)trip.Add(leg);
        return trip;
    }
    public static void Run()
    {
        // An intermediate dwell belongs to passengers staying aboard.
        // A rider who changes services pays the actual transfer walk instead.
        var network=new IdealGraph(5);
        var access=network.Add(network.Start,0,0,IdealGraph.Kind.Walk);
        network.Add(0,3,45,IdealGraph.Kind.Ride);
        network.Add(3,2,12,IdealGraph.Kind.Dwell);
        network.Add(2,5,85,IdealGraph.Kind.Ride);
        var leave=network.Add(5,network.End,0,IdealGraph.Kind.Walk);
        var transfer=network.Add(3,6,2,IdealGraph.Kind.Walk);
        network.Add(6,9,10,IdealGraph.Kind.Ride);
        network.Add(9,network.End,6,IdealGraph.Kind.Walk);
        Check(!network.Solve().Contains(transfer),"79 seconds saved is too little to change lines");
        var throughLeg=network.Solve().Last(a=>a.Type==IdealGraph.Kind.Ride);
        throughLeg.Cost+=60;
        Check(network.Solve().Contains(transfer),"worth changing for a saving of 139 seconds");
        IdealGraph.Walked(transfer,140);
        var through=network.Solve();
        Check(!through.Contains(transfer) && through.Sum(a=>a.Cost)==202,"real walk changes best route and keeps dwell");
        IdealGraph.Walked(leave,-1);
        Check(network.Solve().Contains(transfer),"reject disconnected exit");
        IdealGraph.Walked(transfer,-1);
        Check(network.Solve()==null,"inaccessible walks cannot form a route");
        IdealGraph.Walked(leave,0);
        IdealGraph.Walked(access,70);
        Check(network.Solve().Sum(a=>a.Cost)==252,"start access, transfer and dwell");
        Check(network.Add(0,1,float.PositiveInfinity,IdealGraph.Kind.Ride)==null,"skip closed segment");
        TransferTests.Run();
        var randomGraph=new Random(3701);
        for(int test=0;test<100;test++){
            var g=new IdealGraph(12);
            var costs=new float[g.End+1,g.End+1];
            for(int i=0;i<=g.End;i++)for(int j=0;j<=g.End;j++){
                costs[i,j]=i==j?0:float.PositiveInfinity;
                if(i==j||randomGraph.Next(6)!=0)continue;
                float cost=costs[i,j]=randomGraph.Next(40);
                g.Add(i,j,cost,IdealGraph.Kind.Ride);
            }
            for(int k=0;k<=g.End;k++)for(int i=0;i<=g.End;i++)for(int j=0;j<=g.End;j++)
                costs[i,j]=Math.Min(costs[i,j],costs[i,k]+costs[k,j]);
            var solved=g.Solve();
            Check((solved==null?float.PositiveInfinity:solved.Sum(a=>a.Cost))==costs[g.Start,g.End],"theoretical solver vs all pairs "+test);
        }
        var bus=Ride(5);bus.line.type="Bus";
        Check(TransitLogic.LegTimes(100,new float[]{40,180},new[]{Ride(2),bus}).SequenceEqual(new[]{40,180}),"never scale down timed rides");
        Check(TransitLogic.LegTimes(240,new float[]{40,0},new[]{Ride(2),bus}).SequenceEqual(new[]{40,200}),"share only untimed portion");
        Check(TransitLogic.LegTimes(5,new[]{float.NaN},new[]{bus})[0]>=63,"missing bus timings");
        var streetcar=new TransitLeg{kind="ride",meters=1440,line=new ServiceInfo{type="Tram"}};
        Check(TransitLogic.LegTimes(30,new[]{30f},new[]{streetcar})[0]>=104,"tram estimate while track is being edited");
        Check(TransitLogic.LegTimes(250,new[]{250f},new[]{streetcar})[0]==250,"preserve slower provisional tram time");
        Check(TransitLogic.BusRun(75,65,10,40,45,40,out float extra)==65 && extra==0,"avoid double counting stop or traffic");
        Check(TransitLogic.BusRun(75,86,10,40,45,40,out extra)==86 && extra==0,"retain longer observed run");
        Check(TransitLogic.BusRun(75,65,10,40,90,40,out extra)==90 && extra==25,"queue beyond historical delay");
        Check(TransitLogic.BusRun(0,float.NaN,10,40,0,0,out extra)==40 && extra==0,"untimed fallback");
        // Lornoston Bus 1 runs through a shaping waypoint before stop 1.
        float recorded=TransitLogic.BusRun(423.0475f+159.2364f,581.2838f,1,53.97395f+20.31596f,0,0,out extra);
        Check(Math.Abs(recorded-581.284f)<.01f && extra==0,"preserve delayed 9m 41s run over two segments");
        Check(TransitLogic.LaneSeconds(600,40,20,128)==120,"apply traffic to the bus speed");
        Check(TransitLogic.LaneSeconds(600,40,20,0)==60,"vehicle speed limit");
        Check(TransitLogic.LaneSeconds(600,40,40,128)==60,"lane slowdown");
        Check(TransitLogic.LaneSeconds(600,40,40,255)==300,"stationary lane cap");
        float freeBus=TransitLogic.LaneSeconds(1000,50/1.8f,0,0);
        Check(Math.Abs(freeBus-72)<.001,"surface transit respects a 50 km/h road");
        Check(TransitLogic.BusRun(100,105,10,36,freeBus,freeBus,out extra)==105&&extra==0,
            "measured bus seconds are not scaled a second time");
        Check(new TrafficScale(1,.15f,.15f,0,0).Peak==3,"slow quiet street");
        Check(new TrafficScale(2,1,1,.9f,.9f).Peak==3,"high-volume motorway");
        Check(new TrafficScale(3,1,1,.99f,.99f).Peak==0,"fast motorway stays green in Both");
        Check(new TrafficScale(3,.27f,.3f,1,1).Peak==2,"orange flow stays orange at full volume");
        Check(new TrafficScale(1,.5f,.5f,0,0).Peak==1,"moderate flow is yellow");
        Check(!new TrafficScale(0,.1f,.1f,.99f,.99f).Valid,"off");
        Check(new TrafficScale(1,float.NaN,1,0,0).Peak==0,"missing flow is not congestion");
        // Exhaust all endpoint bytes. Clipped curves must be consecutive,
        // bounded and have the same length when the drive is reversed.
        double Length(TrafficScale color,int threshold){
            int t=0,count=0,total=0;
            while(t<255){
                int previous=t;
                if(!color.Next(ref t,out int ink)||++count>4||t<=previous||t>255||
                    Math.Abs(255*TrafficScale.Start(ink)-previous)>.001||
                    Math.Abs(255*TrafficScale.End(ink)-t)>.001)throw new Exception("Traffic span gap");
                if((ink&3)>=threshold)total+=t-previous;
            }
            return total;
        }
        Check(Length(new TrafficScale(1,1,0,0,0),2)==102,"only slow 40% of the edge");
        Check(Length(new TrafficScale(3,0,1,1,1),3)==51,"only red 20% of the edge");
        Check(Length(new TrafficScale(2,0,0,.12f,.12f),2)==0,"low volume independent of speed");
        for(int x=0;x<=255;x++)for(int y=0;y<=255;y++){
            var flow=new TrafficScale(1,x/255f,y/255f,0,0);
            var both=new TrafficScale(3,x/255f,y/255f,1,1);
            var reverse=new TrafficScale(1,y/255f,x/255f,1,1);
            if(Length(flow,2)!=Length(both,2)||Math.Abs(Length(flow,2)-Length(reverse,2))>1)
                throw new Exception("Flow distance "+x+" / "+y);
        }
        Check(true,"all 65536 endpoint pairs, reversal and volume independence");
        float wrapped=35791428;
        Check(TransitLogic.BusRun(wrapped,wrapped,15,110,127,70,out extra)==127 && extra==17,
            "wrapped observation and copied route duration cannot hide current queues");
        Check(TransitLogic.BusRun(130,wrapped,15,wrapped,90,70,out extra)==115,"valid route survives bad observation and path");
        Check(TransitLogic.BusRun(wrapped,650,15,wrapped,90,70,out extra)==650,"only bad copies discarded");
        Check(TransitLogic.BusRun(wrapped,wrapped,15,wrapped,90,70,out extra)==90,"all sources stale, keep physical minimum");
        Check(TransitLogic.RunSample(wrapped/1024,70)==0,"partially decayed bad reading");
        Check(TransitLogic.RunSample(4600,490)==4600,"plausible long intercity service");
        Check(TransitLogic.LegTimes(35792880,new float[]{75,0},new[]{Ride(2),bus})[1]<100,"broken total cannot leak to missing segment");
        Check(TransitLogic.Wait(120,0)==60,"headway wait");
        Check(TransitLogic.Wait(120,117)==117,"busy platform");
        Check(TransitLogic.Wait(120,19)==19,"observed wait shorter than half the interval");
        Check(TransitLogic.Wait(0,0)==0,"no observations");
        Check(TransitLogic.Wait(float.PositiveInfinity,27)==27,"bad interval");
        Check(TransitLogic.Wait(float.NaN,17)==17,"unavailable interval");
        Check(TransitLogic.ForwardCount(4,1,6)==3,"wrap-around");
        Check(TransitLogic.ForwardCount(3,3,6)==0,"same stop");
        Check(TransitLogic.ForwardCount(4,6,6)==-1,"out of range");
        Check(TransitLogic.ForwardCount(-1,1,2)==-1,"invalid segment");
        Check(TransitLogic.ForwardCount(0,0,0)==-1,"empty line");
        Check(TransitLogic.NextArrival(1600,1000,55,30,false,false)==75,"previous departure");
        Check(TransitLogic.NextArrival(1600,1900,50,0,true,false)==0,"boarding");
        Check(TransitLogic.NextArrival(1600,1900,50,65,true,false)==70,"dwell at an earlier stop");
        Check(TransitLogic.NextArrival(1600,1000,55,30,false,true)==35,"approaching");
        Check(TransitLogic.NextArrival(1600,0,55,30,false,false)==-1,"unknown departure");
        Check(TransitLogic.NextArrival(50000,1,55,30,false,false)==-1,"stale departure");
        Check(TransitLogic.NextArrival(0,20,55,30,false,false)==-1,"future departure");
        Check(TransitLogic.NextArrival(100,20,1,float.NaN,false,false)==-1,"bad duration");
        Check(TransitLogic.Allocate(61,new float[]{2,1}).SequenceEqual(new[]{41,20}),"rounding");
        Check(TransitLogic.Allocate(90,new float[]{0,0,0}).SequenceEqual(new[]{30,30,30}),"no service times");
        Check(TransitLogic.Allocate(0,new float[]{2,1}).Sum()==0,"zero time");
        Check(TransitLogic.Allocate(8,Array.Empty<float>()).Length==0,"empty allocation");
        Check(TransitLogic.Allocate(3,new[]{float.PositiveInfinity,2,float.NaN,0}).SequenceEqual(new[]{0,3,0,0}),"non-finite durations");
        var rand=new Random(85);
        for(int i=0;i<200;i++){
            int total=rand.Next(1,60000);
            var parts=Enumerable.Range(0,rand.Next(1,260)).Select(_=>(float)rand.NextDouble()).ToList();
            var times=TransitLogic.Allocate(total,parts);
            if(times.Length!=parts.Count||times.Sum()!=total||times.Any(t=>t<0))
                throw new Exception("Allocation conservation failed");
        }
        var walk=new TransitLeg {kind="walk",from="Office",to="City Hall",meters=55,seconds=40,first=0,last=0};
        var trip=Trip(walk,Ride(1),Ride(3,0));
        Check(trip.transfers==1 && trip.boardings==2 && trip.fare==8,"fare and transfers");
        Check(trip.walkMeters==55&&trip.walkSeconds==40&&trip.rideSeconds==360&&trip.waitSeconds==100&&trip.total==500,"time breakdown");
        Check(trip.Identity(false)=="1>3"&&trip.Identity(true)=="1/14/58>3/14/58","journey keys");
        Check(Trip(Ride(1,0)).fare==0,"free fare");
        Check(Trip(Ride(1,-1),Ride(2)).fare==-1,"unknown fare");
        Check(TransitLogic.Practical(trip,1200),"sensible change");
        Check(!TransitLogic.Practical(Trip(walk),50),"walk-only result");
        Check(!TransitLogic.Practical(Trip(Ride(1),Ride(1)),1500),"same-line reboarding");
        var inactive=Ride(1);
        inactive.line.active=false;
        Check(!TransitLogic.Practical(Trip(inactive),1500),"inactive service");
        var loop=Ride(2);loop.stops[2].id=14;
        Check(!TransitLogic.Practical(Trip(loop),700),"repeat waypoint");
        Check(!TransitLogic.Practical(Trip(new TransitLeg{kind="ride"}),10),"missing stops");
        Check(!TransitLogic.Practical(Trip(Ride(1),new TransitLeg{kind="walk",meters=3000}),120),"long walk");
        Check(TransitLogic.Competitive(Trip(Ride(1,0,380)),trip),"slower free and direct ride");
        var longWait=Trip(Ride(8,0,3000));
        Check(TransitLogic.Competitive(longWait,trip),"direct bus survives a long wait");
        var slow=Trip(Ride(11,8,2400),Ride(12,8,2300),Ride(13));
        Check(!TransitLogic.Competitive(slow,trip),"long detour stays out of initial list");
        var options=new[]{trip,Trip(Ride(5,8,1),Ride(4,8,1)),Trip(Ride(3),Ride(1)),
            Trip(Ride(6,8,10),Ride(9,8,1)),longWait,Trip(Ride(8,0,3300)),slow};
        var regular=TransitLogic.SelectJourneys(options,4,false);
        var deep=TransitLogic.SelectJourneys(options,12,true);
        Check(regular[0]==1 && regular.Contains(4) && regular.Count==4,"direct choice retained under the four-route limit");
        Check(deep.Contains(6) && deep.Count==6 && !deep.Contains(5),"expanded choices distinct and include slow option");
        // Real Lornoston contrast. Same bus, different boarding stops.
        var quick=Ride(8,8,70);quick.seconds=540;
        var shorter=Ride(8,8,1035);shorter.seconds=420;shorter.stops[0].id=741;
        var duplicate=Ride(8,8,1035);duplicate.seconds=420;duplicate.stops[0].id=741;
        var trivial=Ride(8,8,400);trivial.seconds=539;trivial.stops[0].id=22;
        var contrast=new[]{Trip(quick),Trip(shorter),Trip(duplicate),Trip(trivial)};
        Check(TransitLogic.SelectJourneys(contrast,4,false).SequenceEqual(new[]{0,1}),"faster motion on same bus despite longer wait");
        Check(TransitLogic.SelectJourneys(contrast,12,true).SequenceEqual(new[]{0,1}),"no duplicate or trivial same-line variants");
        var rideShort=Ride(284,6,123);rideShort.seconds=680;
        var rideFar=Ride(284,6,123);rideFar.seconds=1490;rideFar.stops[2].id=71;
        var walkFar=Trip(rideShort,new TransitLeg{kind="walk",meters=1200,seconds=857});
        var walkShort=Trip(rideFar,new TransitLeg{kind="walk",meters=135,seconds=97});
        var sameDeparture=new[]{walkShort,walkFar};
        Check(TransitLogic.SelectJourneys(sameDeparture,4,false).SequenceEqual(new[]{1,0}),
            "keep a much shorter walk on the same departure even if the early exit is faster");
        Check(TransitLogic.SelectJourneys(sameDeparture,12,true).SequenceEqual(new[]{1,0}),
            "expanded direct journeys keep the later exit too");
        Check(longWait.moving==180 && longWait.total==3180,"keep wait in displayed total");
        Check(TransitLogic.SelectJourneys(Array.Empty<TransitJourney>(),4,true).Count==0,"empty search");
        var links=new List<SegmentInfo>{new SegmentInfo{Meters=55,Junction=true},new SegmentInfo{Meters=180},
            new SegmentInfo{Meters=325},new SegmentInfo{Meters=195},new SegmentInfo{Meters=35,Name="Green St"}};
        var last=new TransitLeg{kind="walk",first=4,last=4,at=755,meters=35,to="Park"};
        var named=Ride(1);
        named.line.name="Harbour Link";
        var steps=TransitLogic.Steps(Trip(walk,named,last),links,790,"Park");
        Check(steps[1].text=="Take Harbour Link from City Hall to Garden","custom name at boarding");
        named.line.name="Quayside Express";
        Check(TransitLogic.BoardingText(named)=="Take Quayside Express from City Hall to Garden","renamed ride");
        Check(steps.Count==5 && steps[0].text=="Walk to City Hall","entrance walk");
        Check(steps[1].kind=="board" && steps[1].at==55 && steps[1].leg==1,"precise boarding");
        Check(steps[2].kind=="stop" && steps[2].at==235 && steps[2].stop==1 && steps[2].segment==2,"intermediate stop");
        Check(steps[3].kind=="walk" && steps[3].at==755 && steps[3].meters==35,"final walk");
        Check(steps[4].text=="Arrive at Park" && steps.Sum(x=>x.meters)==790,"arrival");
        Console.WriteLine(checks+" transit logic checks plus 200 allocation cases passed");
    }
}
