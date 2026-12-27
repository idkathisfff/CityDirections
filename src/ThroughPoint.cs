using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Pathfind;
using Unity.Mathematics;
using Curve=Game.Net.Curve;

namespace CityDirections
{
    internal sealed partial class TripQuery
    {
        List<PathTarget> through;
        // The ordinary alternative search filters out large deviations. A
        // deliberate through point can be far off that route. Instead verify
        // the exact directed lane and retime the joined path in one pass.
        internal void StartThrough(Pin a,Pin b,Pin point)
        {
            Reset();
            mode=RouteLogic.Drive;
            var graph=ReadGraph();
            if(!graph.IsCreated||graph.Size==0){Notice="The road network is still loading.";return;}
            start=network.Resolve(a,mode,graph);
            end=network.Resolve(b,mode,graph);
            var middle=network.Resolve(point,mode,graph);
            if(start==null||end==null||middle==null||middle.Pin.Edge!=point.Edge){
                Notice="Choose a through point on an accessible road.";return;
            }
            var targets=new List<PathTarget>(middle.Lanes);
            var heading=math.normalizesafe(end.Pin.Position.xz-start.Pin.Position.xz);
            float Score(PathTarget p){
                var c=network.EM.GetComponentData<Curve>(p.m_Entity).m_Bezier;
                return math.dot(heading,math.normalizesafe(MathUtils.Tangent(c,p.m_Delta).xz));
            }
            targets.Sort((x,y)=>Score(y).CompareTo(Score(x)));
            // Try the two outer choices first so a two-way road remains
            // usable when only one side connects to the destination.
            through=new List<PathTarget>();
            for(int i=0;i<Math.Min(4,targets.Count);i++){
                var target=targets[(i&1)==0?i/2:targets.Count-1-i/2];
                through.Add(target);
                var one=new Targets{Pin=middle.Pin};
                one.Lanes.Add(target);
                Schedule(start,one);
                Schedule(one,end);
            }
        }

        bool FinishThrough()
        {
            try{
                Itinerary best=null;
                for(int i=0;i<through.Count;i++){
                    var path=new List<PathfindPath>();
                    float meters=0,seconds=0;
                    PathMethod methods=0;
                    if(!Read(batch[2*i],path,ref meters,ref seconds,ref methods)||path.Count==0)continue;
                    int split=path.Count;
                    if(!Read(batch[2*i+1],path,ref meters,ref seconds,ref methods)||path.Count<=split)continue;
                    var x=path[split-1];var y=path[split];
                    if(!EditorRules.Joins(x.m_Target==y.m_Target&&x.m_Target==through[i].m_Entity&&network.Valid(x.m_Target),
                        x.m_TargetDelta.x,x.m_TargetDelta.y,y.m_TargetDelta.x,y.m_TargetDelta.y,through[i].m_Delta))continue;
                    x.m_TargetDelta.y=y.m_TargetDelta.y;
                    path[split-1]=x;
                    path.RemoveAt(split);
                    var trip=Itinerary.Create(network,path,mode,meters,seconds,end.Pin.Name,start.Pin.Name);
                    if(trip==null||trip.HasGap||!(trip.Seconds>0)||!math.isfinite(trip.Seconds))continue;
                    // Reject a forced out-and-back immediately beside the
                    // through point while allowing legitimate distant detours.
                    int pivot=trip.Links.FindIndex(l=>l.Entity==x.m_Target);
                    if(pivot<0||Reverses(trip,pivot,-1)||Reverses(trip,pivot,1))continue;
                    if(best==null||trip.Seconds<best.Seconds){
                        trip.Source=path;
                        best=trip;
                    }
                }
                if(best==null)Notice="No continuous drive through this point was verified. Try the next street or the other side of the road.";
                else Routes.Add(best);
                return true;
            }finally{through=null;ClearJobs();}
        }

        static bool Reverses(Itinerary t,int pivot,int step)
        {
            float d=0;
            var lane=t.Parts[pivot];
            for(int i=pivot+step;i>=0&&i<t.Parts.Count&&d<45;i+=step){
                var item=t.Parts[i];
                if(item.Turn==2||item.Edge!=0&&item.Edge==lane.Edge&&
                   item.EnterX*lane.EnterX+item.EnterZ*lane.EnterZ<-.8)return true;
                d+=t.Links[i].Length;
            }
            return false;
        }
    }
}
