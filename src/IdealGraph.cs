using System;
using System.Collections.Generic;

namespace CityDirections
{
    // A transfer changes the ranking only. Arc.Cost always holds physical
    // seconds, including real walks and intermediate stops, with zero waiting.
    internal sealed class IdealGraph
    {
        internal enum Kind { Walk, Ride, Dwell }
        internal sealed class Arc
        {
            public int From,To;
            public float Cost;
            public Kind Type;
            public bool Checked,Transfer;
        }

        // Each extra change has to save more than 2, 3, 5, then 8 minutes.
        // Beyond four, preserve connectivity on sparse networks by minimizing
        // changes first. The same ordering compares cached and new journeys.
        internal const int PreferredLimit=4;
        static readonly int[] allowance={0,120,300,600,1080};
        internal readonly struct Rank : IComparable<Rank>
        {
            internal readonly float Seconds;
            internal readonly int Changes;
            internal Rank(float seconds,int changes){Seconds=seconds;Changes=changes;}
            public int CompareTo(Rank other)
            {
                if(Changes>PreferredLimit || other.Changes>PreferredLimit){
                    int count=Changes.CompareTo(other.Changes);
                    return count!=0?count:Seconds.CompareTo(other.Seconds);
                }
                int score=(Seconds+allowance[Changes]).CompareTo(other.Seconds+allowance[other.Changes]);
                return score!=0?score:Changes.CompareTo(other.Changes);
            }
        }

        // A later change costs more, so a single predecessor per platform
        // can discard the best through service. Keep separate arrivals for
        // 0..4 changes and one fallback for the fewest changes beyond four.
        const int Levels=PreferredLimit+2;
        struct Arrival
        {
            public Rank Value;
            public Arc Via;
            public int Previous,Search;
        }
        internal readonly int Start,End;
        readonly List<Arc>[] edges;
        readonly Arrival[] arrivals;
        readonly List<(int state,Rank value)> heap=new List<(int,Rank)>();
        int search;
        internal IdealGraph(int calls)
        {
            Start=2*calls;End=Start+1;
            edges=new List<Arc>[End+1];
            arrivals=new Arrival[(End+1)*Levels];
        }
        internal static int Board(int call)=>call*2;
        internal static int Arrive(int call)=>call*2+1;
        internal Arc Add(int from,int to,float cost,Kind type)
        {
            if(!(cost>=0) || float.IsInfinity(cost))return null;
            // The only interior walks link different services. A change on
            // the same platform counts even if its confirmed length is zero.
            var arc=new Arc{From=from,To=to,Type=type,Cost=cost,Checked=type!=Kind.Walk,
                Transfer=type==Kind.Walk&&from!=Start&&to!=End};
            (edges[from]??=new List<Arc>()).Add(arc);
            return arc;
        }
        internal static void Walked(Arc arc,float meters)
        {
            arc.Checked=true;
            arc.Cost=meters>=0?meters/1.4f:float.PositiveInfinity;
        }
        void Push(int state,Rank value)
        {
            int i=heap.Count;
            heap.Add(default);
            while(i>0){
                int parent=(i-1)/2;
                if(heap[parent].value.CompareTo(value)<=0)break;
                heap[i]=heap[parent];i=parent;
            }
            heap[i]=(state,value);
        }
        (int state,Rank value) Pop()
        {
            int n=heap.Count-1;
            var result=heap[0];var tail=heap[n];
            heap.RemoveAt(n);
            if(n==0)return result;
            int i=0;
            while(2*i+1<n){
                int child=2*i+1;
                if(child+1<n&&heap[child+1].value.CompareTo(heap[child].value)<0)child++;
                if(tail.value.CompareTo(heap[child].value)<=0)break;
                heap[i]=heap[child];i=child;
            }
            heap[i]=tail;
            return result;
        }

        // An equal or better arrival with fewer changes wins every possible
        // continuation. Skip it here instead of expanding all six levels.
        bool Dominated(int first,int last,Rank candidate)
        {
            for(int i=last;i>=first;i--)
                if(arrivals[i].Search==search && arrivals[i].Value.CompareTo(candidate)<=0)return true;
            return false;
        }

        // A new search reuses the same storage as pedestrian checks finish.
        // Never charge a change on the access walk, exit or through dwell.
        internal List<Arc> Solve()
        {
            heap.Clear();search++;
            int start=Start*Levels;
            arrivals[start]=new Arrival{Search=search};
            Push(start,default);
            while(heap.Count>0){
                var p=Pop();
                int node=p.state/Levels;
                if(p.value.CompareTo(arrivals[p.state].Value)!=0 ||
                    Dominated(node*Levels,p.state-1,p.value))continue;
                if(node==End){
                    var path=new List<Arc>();
                    for(int k=p.state;k!=start;k=arrivals[k].Previous)path.Add(arrivals[k].Via);
                    path.Reverse();
                    return path;
                }
                if(edges[node]==null)continue;
                foreach(var a in edges[node]){
                    float elapsed=p.value.Seconds+a.Cost;
                    if(float.IsInfinity(elapsed))continue;
                    int changes=p.value.Changes+(a.Transfer?1:0);
                    var next=new Rank(elapsed,changes);
                    int first=a.To*Levels,state=first+Math.Min(changes,Levels-1);
                    if(Dominated(first,state,next))continue;
                    arrivals[state]=new Arrival{Value=next,Via=a,Previous=p.state,Search=search};
                    Push(state,next);
                }
            }
            return null;
        }
    }
}
