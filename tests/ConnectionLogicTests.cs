using System;
using CityDirections;
using Leg=CityDirections.ConnectionLogic.Leg;
using Departure=CityDirections.ConnectionLogic.Departure;

class ConnectionLogicTests
{
    static int count;
    static void Check(bool condition,string reason)
    {
        if(!condition)throw new Exception(reason);
        count++;
    }
    static Leg Ride(int walk,int ride,int run,params int[] leaves)
    {
        var l=new Leg{walk=walk};
        foreach(int t in leaves)l.board.Add(new Departure{ride=ride,run=run,leaves=t,arrival=Math.Max(0,t-8)});
        return l;
    }
    static void Main()
    {
        var flow=new ConnectionLogic{tail=7};
        var a=Ride(0,100,50,0,40,130);
        var b=Ride(20,70,35,40,70,110,205);
        var c=Ride(5,80,40,110,200,280);
        a.board[0].here=true;
        flow.legs.Add(a);flow.legs.Add(b);flow.legs.Add(c);
        var p=flow.Evaluate(0);
        Check(p.finish==157&&p.simulation==157&&p.seconds==282,"Use simulation runs, include exit walk once");
        Check(p.waiting==0&&p.steps[1].earlier==40&&p.steps[1].following==110,"Exact tie and earlier departure");
        var delayed=flow.Miss(p,0);
        Check(delayed.steps[0].leave==40&&delayed.steps[1].leave==110&&delayed.steps[2].leave==200,"Two downstream changes");
        Check(delayed.finish-p.finish==90&&delayed.steps[2].wait==50,"Miss propagated through final transfer");
        Check(flow.Miss(p,1).finish==247&&flow.Miss(p,2).finish==247,"Replan last two independently");
        Check(p.steps[0].leave==0&&p.seconds==282&&p.finish==157,"Detached original");
        Check(flow.Evaluate(1).finish==247&&flow.Evaluate(1).simulation==246,"Leave delay counted outside trip");
        Check(flow.ArriveBy(156)==null&&flow.ArriveBy(157).start==0,"Deadline includes exit walk");
        Check(flow.ArriveBy(247).start==40,"Backward selection validated forward");
        b.board[1].full=true;
        Check(flow.Evaluate(0).steps[1].full==70&&flow.Evaluate(0).finish==247,"No boarding full vehicle");
        b.board[1].full=false;
        c.board.RemoveRange(1,2);
        c.interval=t=>new Departure{leaves=t+33,ride=80,run=40};
        Check(flow.Miss(p,2)==null,"No fabricated next known departure");
        Check(flow.Evaluate(30).estimated&&flow.Miss(p,1).estimated,"Downstream fallback labelled");
        Check(flow.ArriveBy(999).start==0,"Uncertain interval cannot guarantee deadline");
        b.runsAt=t=>false;
        Check(flow.Evaluate(0)==null,"Off hours");
        b.runsAt=null;
        b.walk=-1;Check(flow.Evaluate(0)==null,"Deleted platform or unresolved walk");
        b.walk=20;
        a.board[0].run=51;Check(flow.Evaluate(0).steps[1].leave==110,"Delayed first ride changes train");
        var midnight=new ConnectionLogic();
        midnight.legs.Add(Ride(0,200,88,4210,4380));
        Check(midnight.ArriveBy(4470).start==4380,"Relative time survives stock day wrap");
        var parking=new ConnectionLogic();
        parking.legs.Add(Ride(5,240,110,125,235));
        Check(parking.Evaluate(100+20).steps[0].leave==125&&parking.Evaluate(100+90).steps[0].leave==235,"Parking allowance");
        Console.WriteLine(count+" departure, connection and arrival checks passed");
    }
}
