using System;
using System.Collections.Generic;
using CityDirections;

class RouteLogicTests
{
    static int count;
    static void Check(bool value, string reason)
    {
        if (!value) throw new Exception("FAIL " + reason);
        count++;
    }
    static SegmentInfo Street(int index, string name, double length, double x=0, double z=1)
    {
        return new SegmentInfo {Edge=index,Street=index,Name=name,Meters=length,
            EnterX=x,EnterZ=z,LeaveX=x,LeaveZ=z};
    }
    static void Main(string[] args)
    {
        if(args.Length==8 && args[0]=="--elevation"){ElevationTests.Replay(args);return;}
        if(args.Length==1 && args[0]=="--drive"){DriveTimingTests.Replay();return;}
        if(args.Length==1 && args[0]=="--recorded"){DriveTimingTests.Recorded();return;}
        if(args.Length>8&&args[0]=="--ride"){RideTimingTests.Replay(args);return;}
        EditorTests.Run();
        RideTimingTests.Run();
        ElevationTests.Run();
        DriveTimingTests.Run();
        Check(RouteLogic.AddressNumber("  48  Elm Street ",out var street)==48 && street=="Elm Street","house number");
        Check(RouteLogic.AddressNumber("12th Street",out street)==0 && street=="12th Street","ordinal name");
        Check(RouteLogic.AddressNumber("Highway 6",out street)==0,"road with number");
        Check(RouteLogic.AddressNumber("12",out street)==0,"number without street");
        Check(RouteLogic.AddressNumber("9999999999999 Test",out street)==0,"oversized number");
        Check(RouteLogic.Turn(0,1,1,0,0)=="right","north to east");
        Check(RouteLogic.Turn(0,1,-1,0,0)=="left","north to west");
        Check(RouteLogic.Turn(1,0,0,1,0)=="left","east to north");
        Check(RouteLogic.Turn(0,1,0,-1,0)=="uturn","reverse");
        Check(RouteLogic.Turn(0,1,.04,.95,0)=="straight","curve noise");
        Check(RouteLogic.Turn(0,1,-1,1,0)=="slight-left","diagonal split");
        Check(RouteLogic.Turn(0,1,1,0,-1)=="left","explicit junction rule");
        var a=Street(1,"Port Road",105);
        var b=Street(2,"Port Road",60);
        var corner=new SegmentInfo{Junction=true,Turn=1,Meters=10};
        var c=Street(3,"Elm Street",240,1,0);
        var main=new[]{a,b,corner,c};
        var steps=RouteLogic.Steps(main,"Library",0);
        Check(steps.Count==3,"merge road fragments");
        Check(steps[0].meters==165,"turn distance at intersection entrance");
        Check(steps[1].at==165 && steps[1].segment==2 && steps[1].kind=="right","right-turn event");
        Check(steps[1].meters==250 && steps[2].at==415,"preserve connector length");
        Check(steps[2].text=="Arrive at Library","target label");
        Check(RouteLogic.Steps(new[]{a},"Station",2)[0].kind=="walk","walk");
        Check(RouteLogic.Steps(new SegmentInfo[0],"",0).Count==0,"empty geometry");
        var circle=new SegmentInfo{Junction=true,Roundabout=true,Meters=40};
        Check(RouteLogic.Steps(new[]{a,circle,c},"Station",0)[1].kind=="roundabout","roundabout");
        var highway=Street(9,"North Freeway",500);
        highway.Ramp=true;
        Check(RouteLogic.Steps(new[]{highway,c},"Station",0)[1].kind=="exit","highway exit");
        var bus=Street(4,"Local",1200);
        bus.Vehicle="Bus 6";
        var transit=RouteLogic.Steps(new[]{a,bus,bus,c},"Park",1);
        Check(transit.Count==4 && transit[1].kind=="board" && transit[2].kind=="walk",
            "boarding, ride and alight");
        bus.BoardAt="Union";bus.LeaveAt="Central";
        var rail=RouteLogic.Steps(new[]{Street(8,"Station",.2),bus,bus,c},"Park",1);
        Check(rail[0].text=="Take Bus 6 from Union to Central","include boarding and exit stops");
        Check(rail[0].at==0 && rail[0].meters>2400,"merge zero-length platform walk");
        Check(!RouteLogic.Backtracks(main),"no backtrack");
        Check(!RouteLogic.Backtracks(new[]{a,a,c}),"two halves of same via");
        Check(RouteLogic.Backtracks(new[]{a,b,c,a}),"loop rejection");
        var fp=RouteLogic.Footprint(main);
        Check(!RouteLogic.Different(fp,RouteLogic.Footprint(new[]{a,b,c})),"skip lane-only alternate");
        Check(RouteLogic.Different(fp,RouteLogic.Footprint(new[]{a,b,bus})),"different roads");
        Check(!RouteLogic.Different(fp,RouteLogic.Footprint(new[]{a,b,c,bus})),"detour containing original");
        Check(RouteLogic.Via(main,new HashSet<int>())=="Elm Street","primary label");
        Check(RouteLogic.Via(main,new HashSet<int>{3})=="Port Road","distinctive label");
        Check(RouteLogic.Via(main,new HashSet<int>(),new HashSet<string>{"Elm Street"})=="Port Road","avoid repeated title");
        Check(RouteLogic.Via(main,new HashSet<int>(),new HashSet<string>{"Elm Street","Port Road"})=="","fallback numbered route");
        Check(RouteLogic.SensibleAlternate(1250,160,1000,120),"reasonable alternative");
        Check(!RouteLogic.SensibleAlternate(2300,120,1000,120),"long detour");
        Check(!RouteLogic.SensibleAlternate(1050,700,1000,120),"excessive delay");
        Console.WriteLine(count+" route logic checks passed");
        TransitLogicTests.Run();
    }
}
