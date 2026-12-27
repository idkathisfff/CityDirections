using System;
using System.Collections.Generic;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;

namespace CityDirections
{
    internal sealed partial class TripQuery
    {
        struct Candidate
        {
            public float cost,moving;
            public Entity line,segment;
            public TransitData.Call board,exit;
        }
        readonly HashSet<Entity> triedVia=new HashSet<Entity>();
        readonly HashSet<(Entity,Entity)> triedDirect=new HashSet<(Entity,Entity)>();

        void RetryStationApproach()
        {
            var graph=ReadGraph();
            if(!graph.IsCreated)return;
            Targets Approach(Targets old) {
                var pin=old.Pin;
                if(pin.ExactStop || pin.Stop==Entity.Null || !network.Transit.ById.TryGetValue(pin.Stop.Index,out var stop) ||
                   !network.Valid(stop.Waypoint))return old;
                // A platform may be a dead end for a pedestrian outside the
                // gates. Use nearby walkable geometry only, never a straight link.
                return network.Resolve(new Pin{Position=stop.Point,Name=pin.Name},mode,graph)??old;
            }
            var a=Approach(start);var b=Approach(end);
            if((a==start&&b==end)||math.distance(a.Pin.Position,b.Pin.Position)<3f)return;
            start=a;end=b;
            alternatives=false;StationApproach=true;
            Notice="";
            Schedule(start,end);
        }

        // A point halfway along a directed transit segment can be reached
        // only by boarding the service. Both access walks, transfers and the
        // remainder of the ride are still routed by the game's pathfinder.
        void TransitAlternatives(bool more=false)
        {
            var from=start.Pin.Position; var to=end.Pin.Position;
            float direct=math.distance(from,to);
            if(direct<45)return;
            var graph=ReadGraph();
            if(!graph.IsCreated)return;
            var allowed=RouteUtils.GetPublicTransportMethods(time.normalizedTime);
            var options=new List<Candidate>();
            foreach(var line in network.Transit.Ordered) {
                if(!line.Info.active || line.Info.vehicles==0 || line.Calls.Count<2 || !network.Valid(line.Entity) || !filters.Allows(line.Info))continue;
                var local=new List<Candidate>();
                var picks=new List<(float d,int k)>();
                for(int i=0;i<line.Calls.Count;i++){
                    var call=line.Calls[i];
                    if(!call.Available)continue;
                    float d=math.distance(from,call.Point);
                    if(d>math.max(direct,1150))continue;
                    picks.Add((d,i));
                }
                picks.Sort((a,b)=>a.d.CompareTo(b.d));
                for(int p=0;p<math.min(more?12:5,picks.Count);p++){
                    var boarding=line.Calls[picks[p].k];
                    Entity segment=line.Segments[boarding.Index];
                    if(!network.Valid(segment) || !graph.GetEdge(segment,out var id)) continue;
                    var spec=graph.GetReadOnlyData().GetEdge(id).m_Specification;
                    if((spec.m_Methods&allowed)==0 || (spec.m_Flags&EdgeFlags.Forward)==0 || spec.m_Length<=0)continue;
                    float cost=float.MaxValue,duration=0;
                    // Keep the citywide shortlist cheap. Model the full
                    // bus path when it survives the access-walk search.
                    var clock=line.Clock!=null||line.RecoverTiming||RideTiming.Rail(line.Info.type)?network.Transit.ClockFor(line):null;
                    var choice=clock?.Choose(boarding.Index,readyOffset+(int)math.ceil(picks[p].d/1.4f));
                    TransitData.Call alight=null;
                    int previous=boarding.Index;
                    for(int j=1;j<line.Calls.Count;j++){
                        var exit=line.Calls[(picks[p].k+j)%line.Calls.Count];
                        int n=TransitLogic.ForwardCount(previous,exit.Index,line.Segments.Length);
                        var run=clock==null?default:clock.Time(previous,choice.Value.Vehicle);
                        if(run.Normal>0)duration+=run.Normal+(j>1?clock.Dwell[previous]:0);
                        else duration+=line.Duration(previous,n);
                        previous=exit.Index;
                        if(duration+picks[p].d/1.4f>=cost)break;
                        if(!exit.Available)continue;
                        float after=math.distance(exit.Point,to);
                        if(picks[p].d+after>math.max(1300,direct*1.22f))continue;
                        float score=(picks[p].d+after)/1.4f+duration;
                        if(score<cost){cost=score;alight=exit;}
                    }
                    if(alight!=null)local.Add(new Candidate{cost=cost+(choice?.Wait??network.Transit.Wait(boarding)),
                        moving=cost,line=line.Entity,segment=segment,board=boarding,exit=alight});
                }
                local.Sort((a,b)=>a.moving.CompareTo(b.moving));
                for(int i=0;i<math.min(more?5:2,local.Count);i++)options.Add(local[i]);
            }

            // Evaluate a few promising one-seat rides even if a long interval
            // puts them at the bottom of the usual wait-weighted search.
            var scheduled=new HashSet<Entity>();
            if(!primaryOnly||filters.Active){
                // Check both access walks on the pedestrian graph. Reserve
                // a small separate budget for staying on the same vehicle.
                int laterLimit=more?4:2;
                bool QueueDirect(TransitData.Call board,TransitData.Call exit){
                    if(!triedDirect.Add((board.Waypoint,exit.Waypoint))||
                       !PlanDirect(board,exit,graph,out var plan))return false;
                    if(more)pending.Enqueue(plan);
                    else{Schedule(start,plan.To,plan.Ride);Schedule(plan.From,end,plan.Ride);}
                    return true;
                }
                void TryLater(TransitData.Call board,TransitData.Call exit){
                    if(laterLimit==0)return;
                    var later=board.Service.LaterExit(board,exit,to);
                    if(later!=null&&QueueDirect(board,later))laterLimit--;
                }
                // Even the game's first path can stop short if its own
                // graph still contains a stale route duration.
                if(!more && Routes.Count>0 && Routes[0].Journey?.boardings==1){
                    var first=Routes[0].Journey.legs.Find(l=>l.line!=null);
                    if(first?.stops?.Count>=2 &&
                       network.Transit.ById.TryGetValue(first.stops[0].id,out var board) &&
                       network.Transit.ById.TryGetValue(first.stops[first.stops.Count-1].id,out var exit))
                        TryLater(board,exit);
                }
                options.Sort((a,b)=>a.moving.CompareTo(b.moving));
                int directLimit=more?14:primaryOnly?2:4;
                for(int pass=0;pass<2 && directLimit>0;pass++){
                    foreach(var option in options){
                        if(directLimit==0)break;
                        if(pass==0 && scheduled.Contains(option.line))continue;
                        if(pass==0)TryLater(option.board,option.exit);
                        if(!QueueDirect(option.board,option.exit))continue;
                        scheduled.Add(option.line);
                        directLimit--;
                    }
                }
            }

            options.Sort((a,b)=>a.cost.CompareTo(b.cost));
            int limit=primaryOnly?3:more?16:8;
            scheduled.Clear();
            for(int pass=0;pass<2;pass++)foreach(var option in options){
                if(limit==0)return;
                if(pass==0 && scheduled.Contains(option.line))continue;
                if(!triedVia.Add(option.segment))continue;
                scheduled.Add(option.line);
                limit--;
                var through=new Targets{Pin=new Pin{Position=option.board.Point}};
                through.Lanes.Add(new PathTarget(option.line,option.segment,.5f,0));
                if(more)pending.Enqueue(new ProbePlan{To=through,From=through});
                else{Schedule(start,through);Schedule(through,end);}
            }
        }

        bool JoinSegment(List<PathfindPath> path,int split)
        {
            if(split<1 || split>=path.Count)return false;
            var a=path[split-1]; var b=path[split];
            if(a.m_Target!=b.m_Target || !network.Valid(a.m_Target) ||
               !network.EM.HasComponent<Segment>(a.m_Target) ||
               math.abs(a.m_TargetDelta.y-b.m_TargetDelta.x)>.001f ||
               a.m_TargetDelta.x>.001f || b.m_TargetDelta.y<.999f)return false;
            a.m_TargetDelta.y=b.m_TargetDelta.y;
            path[split-1]=a;
            path.RemoveAt(split);
            return true;
        }
        void TransitNotice()
        {
            var services=network.Transit.Ordered;
            Notice=services.Count==0?"No passenger lines found in this city.":
                !services.Exists(s=>s.Info.active)?"All passenger lines are inactive or outside service hours.":
                !services.Exists(s=>s.Info.active&&s.Info.vehicles>0)?"No vehicles are assigned to active passenger lines yet.":
                filters.Active?"No matching candidate found"+(filteredReason==null?"":" ("+filteredReason+")")+
                    (MoreSearched?". Relax a route option and retry.":". Try More routes or relax a route option."):
                "No suitable ride connects these pins right now. Check nearby stops or try Walk.";
        }
        void RankJourneys()
        {
            if(Routes.Count==0){TransitNotice();return;}
            var order=filters.Select(Routes.ConvertAll(r=>r.Journey),4,false);
            var picked=order.ConvertAll(i=>Routes[i]);
            foreach(var route in Routes)if(!picked.Contains(route))extra.Add(route);
            Routes.Clear();
            Routes.AddRange(picked);
            Notice="";
        }
    }
}
