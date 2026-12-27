using System;
using System.Collections.Generic;
using System.Linq;
using CityDirections;
using Kind=CityDirections.IdealGraph.Kind;
using Arc=CityDirections.IdealGraph.Arc;

static class TransferTests
{
    static int checks;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception("Theoretical transit check failed for "+label);
        checks++;
    }
    static (int changes,float seconds) Choose(params (int changes,int seconds)[] options)
    {
        var g=new IdealGraph(2*options.Sum(o=>o.changes+1));
        int call=0;
        foreach(var o in options){
            int last=g.Start;
            for(int j=0;j<=o.changes;j++){
                int board=IdealGraph.Board(call++),next=IdealGraph.Arrive(call++);
                var walk=g.Add(last,board,0,Kind.Walk);
                IdealGraph.Walked(walk,0);
                g.Add(board,next,j==0?o.seconds-o.changes:1,Kind.Ride);
                last=next;
            }
            IdealGraph.Walked(g.Add(last,g.End,0,Kind.Walk),0);
        }
        var path=g.Solve();
        return (path.Count(a=>a.Transfer),path.Sum(a=>a.Cost));
    }
    public static void Run()
    {
        var margin=new[]{120,180,300,480};
        for(int n=1;n<=margin.Length;n++){
            int time=2400-margin[n-1];
            Check(Choose((n,time),(n-1,2400))==(n-1,2400),"exact tie favors simpler "+n);
            Check(Choose((n-1,2400),(n,time+1))==(n-1,2400),"tiny improvement "+n);
            Check(Choose((n-1,2400),(n,time-1))==(n,time-1),"sufficient saving and no phantom wait "+n);
        }
        Check(Choose((10,360),(0,870),(1,790))==(0,870),"ten fast hops lose to direct");
        Check(Choose((10,360),(0,1200),(1,800))==(1,800),"one useful change still wins");
        Check(Choose((10,360),(5,500),(4,2200))==(4,2200),"limit avoids long chains");
        Check(Choose((10,360),(6,500),(5,960),(5,840))==(5,840),"fewest changes on a sparse network");
        Check(Choose((10,360))==(10,360),"preserve only connected route");
        Check(Choose((1,310),(1,220))==(1,220),"same number of transfers favors speed");
        Check(new IdealGraph.Rank(300,10).CompareTo(new IdealGraph.Rank(970,0))>0,"previously saved candidates use the same rule");

        // The earlier arrival at the shared platform already used a transfer.
        // Only the later arrival can afford to change to the final train.
        var g=new IdealGraph(6);
        g.Add(g.Start,0,0,Kind.Walk);
        g.Add(0,3,50,Kind.Ride);
        var swap=g.Add(3,4,0,Kind.Walk);
        var stay=g.Add(g.Start,4,200,Kind.Walk);
        g.Add(4,7,20,Kind.Ride);
        var change=g.Add(7,8,0,Kind.Walk);
        g.Add(8,11,20,Kind.Ride);
        var end=g.Add(11,g.End,0,Kind.Walk);
        var path=g.Solve();
        Check(!stay.Transfer&&!end.Transfer&&swap.Transfer&&change.Transfer,"count only actual changes");
        Check(path.Contains(stay)&&path.Contains(change)&&!path.Contains(swap),"distinct arrival states at same platform");
        IdealGraph.Walked(stay,-1);
        Check(g.Solve().Contains(swap),"inaccessible walk reopens alternative");
        IdealGraph.Walked(change,-1);
        Check(g.Solve()==null,"never fabricate a disconnected path");
        RandomNetworks();
        Console.WriteLine(checks+" transfer checks passed");
    }

    // Independent reference. Keep the fastest elapsed time for every exact
    // transfer count in a small acyclic timetable, then compare at the exit.
    static void RandomNetworks()
    {
        var rng=new Random(73001);
        for(int trial=0;trial<350;trial++){
            int n=rng.Next(3,25);
            var g=new IdealGraph(n);
            var arcs=new List<Arc>();
            for(int i=0;i<n;i++){
                if(i==0||rng.Next(9)==0)arcs.Add(g.Add(g.Start,2*i,rng.Next(901),Kind.Walk));
                if(i>0&&(rng.Next(7)==0||i==n-1))arcs.Add(g.Add(2*i+1,g.End,rng.Next(901),Kind.Walk));
                if(rng.Next(2)==0)arcs.Add(g.Add(2*i+1,2*i,rng.Next(50),Kind.Dwell));
                for(int j=i+1;j<n;j++){
                    if(j==i+1||rng.Next(12)==0)arcs.Add(g.Add(2*i,2*j+1,rng.Next(1,1500),Kind.Ride));
                    if(j==i+1||rng.Next(8)==0)arcs.Add(g.Add(2*i+1,2*j,rng.Next(251),Kind.Walk));
                }
            }
            for(int pass=0;pass<2;pass++){
                if(pass>0)foreach(var a in arcs)if(a.Type==Kind.Walk && rng.Next(3)==0)
                    IdealGraph.Walked(a,rng.Next(3)==0?-1:7*rng.Next(80));
                var times=new float[g.End+1,n+1];
                for(int i=0;i<=g.End;i++)for(int k=0;k<=n;k++)times[i,k]=float.PositiveInfinity;
                times[g.Start,0]=0;
                var order=new List<int>{g.Start};
                for(int i=0;i<n;i++){order.Add(2*i+1);order.Add(2*i);}
                foreach(int v in order)foreach(var a in arcs)if(a.From==v){
                    int extra=a.Type==Kind.Walk&&a.From!=g.Start&&a.To!=g.End?1:0;
                    for(int k=0;k<=n-extra;k++)
                        times[a.To,k+extra]=Math.Min(times[a.To,k+extra],times[v,k]+a.Cost);
                }
                var expected=Enumerable.Range(0,n+1).Where(k=>!float.IsInfinity(times[g.End,k]))
                    .OrderBy(k=>Math.Max(k-4,0))
                    .ThenBy(k=>times[g.End,k]+(k==0?0:k==1?120:k==2?300:k==3?600:1080))
                    .ThenBy(k=>k).DefaultIfEmpty(-1).First();
                var path=g.Solve();
                Check(expected<0?path==null:path!=null && path.Count(a=>a.Transfer)==expected &&
                    Math.Abs(path.Sum(a=>a.Cost)-times[g.End,expected])<.01f,"independent timetable "+trial+" pass "+pass);
            }
        }
    }
}
