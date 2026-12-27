using System;
using System.Collections.Generic;

namespace CityDirections
{
    // One immutable departure board for each ride. All moments are seconds
    // since capture on the simulation clock. Never feed headline times back
    // into a connection decision.
    internal sealed class ConnectionLogic
    {
        internal sealed class Departure
        {
            internal int arrival,leaves,ride,run,vehicle,version,count,capacity;
            internal bool here,full;
        }
        internal sealed class Leg
        {
            internal int walk,meters,leg,change;
            internal string from,to,service,hours;
            internal readonly List<Departure> board=new List<Departure>();
            internal Func<int,Departure> interval;
            internal Func<int,bool> runsAt;
        }
        internal sealed class Step
        {
            public int ready,wait,leave,ride,run,walk,meters,leg,change;
            public int earlier=-1,full=-1,following=-1,index=-1;
            public string from,to,service,hours;
            public bool estimated;
            internal Departure chosen;
        }
        internal sealed class Plan
        {
            public int start,finish,seconds,waiting,riding,walking,simulation;
            public bool estimated;
            public readonly List<Step> steps=new List<Step>();
        }

        internal readonly List<Leg> legs=new List<Leg>();
        internal int tail;

        internal Plan Evaluate(int start,int skip=-1,int skipDeparture=-1,int takeFirst=-1)
        {
            if(start<0||legs.Count==0||tail<0)return null;
            var plan=new Plan{start=start,finish=start};
            for(int i=0;i<legs.Count;i++){
                var leg=legs[i];
                if(leg.walk<0||leg.walk>86400)return null;
                int ready=plan.finish+leg.walk;
                var step=new Step{ready=ready,walk=leg.walk,meters=leg.meters,from=leg.from,to=leg.to,
                    service=leg.service,hours=leg.hours,leg=leg.leg,change=leg.change};
                for(int j=0;j<leg.board.Count;j++){
                    var row=leg.board[j];
                    if(row.leaves<0||row.arrival>row.leaves||leg.runsAt!=null&&!leg.runsAt(row.leaves))continue;
                    if(row.full){if(row.leaves>=ready&&step.chosen==null)step.full=row.leaves;continue;}
                    if(row.leaves<ready){step.earlier=row.leaves;continue;}
                    if(i==skip&&j<=skipDeparture||i==0&&takeFirst>=0&&j<takeFirst)continue;
                    if(step.chosen==null){
                        if(i==0&&takeFirst>=0&&j!=takeFirst)return null;
                        step.chosen=row;step.index=j;
                    }else{
                        step.following=row.leaves;
                        break;
                    }
                }
                if(step.chosen==null){
                    // Missing a specific vehicle requires a *different* vehicle.
                    // A frequency forecast cannot establish which one that is.
                    if(i==skip||i==0&&takeFirst>=0)return null;
                    step.chosen=leg.interval?.Invoke(ready);
                    if(step.chosen==null||step.chosen.full||step.chosen.leaves<ready||
                       leg.runsAt!=null&&!leg.runsAt(step.chosen.leaves))return null;
                    step.estimated=plan.estimated=true;
                }
                var d=step.chosen;
                if(d.ride<=0||d.run<=0||d.ride>86400||d.run>86400||d.leaves>86400)return null;
                step.wait=d.leaves-ready;
                step.leave=d.leaves;
                step.ride=d.ride;
                step.run=d.run;
                plan.steps.Add(step);
                plan.waiting+=step.wait;
                plan.walking+=step.walk;
                plan.riding+=step.ride;
                plan.finish=step.leave+step.run;
            }
            plan.walking+=tail;
            plan.finish+=tail;
            plan.simulation=plan.finish-start;
            plan.seconds=plan.walking+plan.waiting+plan.riding;
            return plan;
        }

        internal Plan Miss(Plan plan,int which)
        {
            if(plan==null||which<0||which>=plan.steps.Count||plan.steps[which].estimated)return null;
            return Evaluate(plan.start,which,plan.steps[which].index,plan.steps[0].estimated||which==0?-1:plan.steps[0].index);
        }

        // Search backward over the known first departures, checking each
        // downstream ride forward. On an exact tie the doors are still open.
        internal Plan ArriveBy(int deadline)
        {
            if(legs.Count==0)return null;
            var first=legs[0];
            for(int i=first.board.Count-1;i>=0;i--){
                var d=first.board[i];
                if(d.leaves>deadline||d.full||d.leaves<first.walk)continue;
                var choice=Evaluate(d.leaves-first.walk,takeFirst:i);
                if(choice!=null&&choice.finish<=deadline&&!choice.estimated)return choice;
            }
            return null;
        }
    }
}
