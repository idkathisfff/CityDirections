using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Pathfind;
using Game.Routes;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using CarLane=Game.Net.CarLane;
using CarLaneFlags=Game.Vehicles.CarLaneFlags;
using Moving=Game.Objects.Moving;
using NetCurve=Game.Net.Curve;

namespace CityDirections
{
    internal sealed partial class TransitData
    {
        internal sealed partial class ServiceClock
        {
            // The vehicle's path can be on another lane of the same road,
            // unlike the line's reference path. Read the actual approach,
            // including lanes already consumed by the navigation buffer.
            const int ApproachLimit=64;
            readonly List<RideTiming.Section> approach=new List<RideTiming.Section>(12);

            bool AddApproach(Entity lane,float2 delta,float speed,ref Entity last,ref float2 previous)
            {
                if(!network.Valid(lane)||!em.HasComponent<NetCurve>(lane)||!math.all(math.isfinite(delta)))return false;
                delta=math.saturate(delta);
                if(lane==last){
                    // Only trim a contiguous overlap. A loop can revisit a lane.
                    float sign=math.sign(delta.y-delta.x);
                    if((previous.y-previous.x)*sign>0&&(delta.x-previous.x)*sign>=0&&(previous.y-delta.x)*sign>=0){
                        if((previous.y-delta.y)*sign>=0)return true;
                        delta.x=previous.y;
                    }
                }
                last=lane;previous=delta;
                if(delta.x==delta.y)return true;
                var curve=em.GetComponentData<NetCurve>(lane);
                var range=delta.x<delta.y?delta:delta.yx;
                float length=range.x==0&&range.y==1?curve.m_Length:MathUtils.Length(MathUtils.Cut(curve.m_Bezier,range));
                if(!math.isfinite(length)||length<0)return false;
                if(length<.01f)return true;
                float limit=0,curveRate=0;
                byte flow=0;
                bool highway=false;
                if(road&&em.HasComponent<CarLane>(lane)){
                    var item=em.GetComponentData<CarLane>(lane);
                    limit=DriveTiming.RoadSpeed(item.m_SpeedLimit);
                    curveRate=TransitLogic.Positive(item.m_Curviness);
                    flow=network.BusLoss(lane,delta,item,out highway);
                    // A traffic sample can still reflect a queue behind us.
                    // Use the current speed on the occupied lane if faster.
                    if(speed>0&&limit>0)flow=(byte)math.min((int)flow,(int)math.max(0,256*(1-speed/limit)));
                }else if(!road&&em.HasComponent<TrackLane>(lane)){
                    var item=em.GetComponentData<TrackLane>(lane);
                    limit=DriveTiming.RoadSpeed(item.m_SpeedLimit);
                    curveRate=TransitLogic.Positive(item.m_Curviness);
                }else{
                    // A short platform connector may only have a curve.
                    // Keep its length, using an assumed low connector speed.
                    limit=road?8.33f:11.1f;
                }
                approach.Add(new RideTiming.Section(length,limit,curveRate,flow,highway));
                return true;
            }

            // The target can be a routing point ahead of a real stop.
            // Join the live approach to the line at that exact point. Use
            // the cached suffix only if the two pieces actually meet.
            bool AppendContinuation(int via,Call target,ref Entity last,ref float2 previous)
            {
                int prior=line.Calls[(target.Ordinal+line.Calls.Count-2)%line.Calls.Count].Index;
                var span=Span(prior);
                if(span==null||span.Next!=target.Index)return false;
                int start=-1;
                for(int i=span.Samples.Count-1;i>=0&&span.Samples.Count-i<=ApproachLimit;i--){
                    if(span.Samples[i].Segment==via)start=i;
                    else if(start>=0)break;
                }
                if(start<0)return false;
                var first=span.Samples[start];
                if(start>0&&span.Samples[start-1].Segment==via||
                    span.Sections.Count-first.Section+approach.Count>ApproachLimit)return false;
                if(!network.Valid(first.Lane)||!em.HasComponent<NetCurve>(first.Lane))return false;
                var end=MathUtils.Position(em.GetComponentData<NetCurve>(last).m_Bezier,previous.y);
                var begin=MathUtils.Position(em.GetComponentData<NetCurve>(first.Lane).m_Bezier,first.Delta.x);
                if(!math.all(math.isfinite(begin))||!math.all(math.isfinite(end))||
                    math.distancesq(begin,end)>(road?22*22:12*12))return false;
                var tail=span.Samples[span.Samples.Count-1];
                if(!network.Valid(tail.Lane)||!em.HasComponent<NetCurve>(tail.Lane))return false;
                for(int i=first.Section;i<span.Sections.Count;i++)approach.Add(span.Sections[i]);
                last=tail.Lane;previous=tail.Delta;
                return true;
            }

            float ActiveApproach(Vehicle v,Model model,Call target)
            {
                // A route-shaping waypoint is not a passenger platform.
                // A stale path must not make a vehicle on a nearby street
                // appear to be stopping here.
                if(!Modeled||!network.Valid(v.Entity))return -1;
                bool via=v.Target!=target.Index;
                if(via&&line.At.ContainsKey(v.Target))return -1;
                Entity front=network.Valid(v.Front)?v.Front:v.Entity;
                var source=em.HasComponent<PathOwner>(v.Entity)?v.Entity:front;
                int unread=0,first=0;
                bool pathKnown=false;
                if(em.HasComponent<PathOwner>(source)){
                    var owner=em.GetComponentData<PathOwner>(source);
                    if((owner.m_State&(PathFlags.Pending|PathFlags.Failed|PathFlags.Obsolete|PathFlags.DivertObsolete))!=0)return -1;
                    if(em.HasBuffer<PathElement>(source)){
                        pathKnown=true;
                        first=owner.m_ElementIndex;
                        unread=em.GetBuffer<PathElement>(source,true).Length-first;
                        if(first<0||unread<0||unread>ApproachLimit)return -1;
                    }
                }
                float speed=em.HasComponent<Moving>(front)?
                    DriveTiming.RoadSpeed(math.length(em.GetComponentData<Moving>(front).m_Velocity)):0;
                approach.Clear();
                Entity last=Entity.Null;
                float2 previous=default;
                bool complete=false;
                if(road&&em.HasComponent<CarCurrentLane>(front)){
                    var current=em.GetComponentData<CarCurrentLane>(front);
                    if((current.m_LaneFlags&CarLaneFlags.Obsolete)!=0)return -1;
                    if(!AddApproach(current.m_Lane,current.m_CurvePosition.xz,speed,ref last,ref previous))return -1;
                    complete=(current.m_LaneFlags&CarLaneFlags.EndOfPath)!=0;
                    if(!complete&&em.HasBuffer<CarNavigationLane>(front)){
                        var nav=em.GetBuffer<CarNavigationLane>(front,true);
                        if(nav.Length+unread>ApproachLimit)return -1;
                        foreach(var lane in nav){
                            if((lane.m_Flags&CarLaneFlags.Obsolete)!=0||
                                !AddApproach(lane.m_Lane,lane.m_CurvePosition,0,ref last,ref previous))return -1;
                            if((lane.m_Flags&CarLaneFlags.EndOfPath)!=0){complete=true;break;}
                        }
                    }
                }else if(!road&&em.HasComponent<TrainCurrentLane>(front)){
                    var current=em.GetComponentData<TrainCurrentLane>(front).m_Front;
                    if((current.m_LaneFlags&TrainLaneFlags.Obsolete)!=0)return -1;
                    // The navigation job advances y along a train lane.
                    // x is the entry position and w is the end.
                    if(!AddApproach(current.m_Lane,current.m_CurvePosition.yw,speed,ref last,ref previous))return -1;
                    complete=(current.m_LaneFlags&TrainLaneFlags.EndOfPath)!=0;
                    var owner=em.HasBuffer<TrainNavigationLane>(v.Entity)?v.Entity:front;
                    if(!complete&&em.HasBuffer<TrainNavigationLane>(owner)){
                        var nav=em.GetBuffer<TrainNavigationLane>(owner,true);
                        if(nav.Length+unread>ApproachLimit)return -1;
                        foreach(var lane in nav){
                            if((lane.m_Flags&TrainLaneFlags.Obsolete)!=0||
                                !AddApproach(lane.m_Lane,lane.m_CurvePosition,0,ref last,ref previous))return -1;
                            if((lane.m_Flags&TrainLaneFlags.EndOfPath)!=0){complete=true;break;}
                        }
                    }
                }else return -1;

                if(!complete&&unread>0){
                    var path=em.GetBuffer<PathElement>(source,true);
                    for(int i=first;i<path.Length;i++){
                        var step=path[i];
                        if(i==path.Length-1&&step.m_Target!=Entity.Null&&(step.m_Target==line.Waypoints[v.Target]||
                            !via&&step.m_Target==target.Place)){
                            complete=true;break;
                        }
                        if(!AddApproach(step.m_Target,step.m_TargetDelta,0,ref last,ref previous))return -1;
                    }
                }
                if(via){
                    if(!pathKnown&&!complete||!AppendContinuation(v.Target,target,ref last,ref previous))return -1;
                    complete=false;
                }
                if(!complete){
                    // Before the vehicle switches to Arriving, the last
                    // navigation lane often has no EndOfPath flag yet.
                    // Check the destination or actual platform geometry.
                    if(!network.Valid(target.Waypoint))return -1;
                    bool platform=false,matched=via;
                    if(!via&&pathKnown&&em.HasComponent<PathInformation>(source)){
                        var dest=em.GetComponentData<PathInformation>(source).m_Destination;
                        matched=dest==target.Waypoint||dest!=Entity.Null&&dest==target.Place;
                        if(!matched&&network.Valid(dest)&&em.HasComponent<Waypoint>(dest))return -1;
                    }
                    if(em.HasComponent<RouteLane>(target.Waypoint)){
                        var lane=em.GetComponentData<RouteLane>(target.Waypoint);
                        platform=lane.m_EndLane==last&&math.abs(lane.m_EndCurvePos-previous.y)<.02f||
                            lane.m_StartLane==last&&math.abs(lane.m_StartCurvePos-previous.y)<.02f;
                    }
                    if(!platform){
                        if(!via&&!pathKnown&&!v.Approaching)return -1;
                        var point=MathUtils.Position(em.GetComponentData<NetCurve>(last).m_Bezier,previous.y);
                        // A destination can outlive a truncated lane buffer.
                        // Even a named platform needs a plausible endpoint.
                        float radius=matched?(road?90:250):(road?22:95);
                        if(!math.all(math.isfinite(point))||!math.all(math.isfinite(target.Point))||
                            math.distancesq(point,target.Point)>radius*radius)return -1;
                    }
                }
                if(approach.Count==0)return complete||v.Approaching?1:-1;
                var run=RideTiming.Measure(approach,model.Limits,0,0,0,model.CurveLimit,0,speed);
                // Live offsets are on the running vehicle's simulation clock.
                // The measured lane velocity is twice the planning velocity.
                // Convert only this predicted movement, never a wait or hold.
                return run.Normal>0?math.max(1,run.Normal*.5f+.5f):-1;
            }
        }
    }
}
