using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using NetCurve=Game.Net.Curve;

namespace CityDirections
{
    internal sealed partial class TransitData
    {
        internal sealed partial class ServiceClock
        {
            readonly struct LaneSample
            {
                public readonly int Section,Segment;
                public readonly Entity Lane;
                public readonly float2 Delta;
                public LaneSample(Entity lane,float2 delta,int index,int segment){Lane=lane;Delta=delta;Section=index;Segment=segment;}
            }
            sealed class Run
            {
                internal readonly List<RideTiming.Section> Sections=new List<RideTiming.Section>();
                internal readonly List<LaneSample> Samples=new List<LaneSample>();
                internal float Native,Observed,Path;
                internal int Next;
                internal bool Partial;
            }
            readonly Dictionary<int,Run> spans;

            // Read the underlying service path once per service snapshot.
            // The rendered line's curves have no lane speed restrictions.
            bool ReadSegment(Run run,int index)
            {
                var segment=line.Segments[index];
                if(!network.Valid(segment))return false;
                float covered=0,expected=0;
                if(em.HasBuffer<PathElement>(segment)){
                    var path=em.GetBuffer<PathElement>(segment,true);
                    foreach(var step in path){
                        var target=step.m_Target;
                        if(!network.Valid(target)||!em.HasComponent<NetCurve>(target))continue;
                        var curve=em.GetComponentData<NetCurve>(target);
                        var t=math.saturate(step.m_TargetDelta);
                        if(t.x>t.y)t=t.yx;
                        if(t.x>=t.y||!math.all(math.isfinite(t)))continue;
                        float len=t.x==0&&t.y==1?curve.m_Length:MathUtils.Length(MathUtils.Cut(curve.m_Bezier,t));
                        if(!(len>0&&math.isfinite(len)))continue;
                        float limit=0,curvature=0;
                        byte flow=0;
                        bool highway=false;
                        if(road&&em.HasComponent<CarLane>(target)){
                            var lane=em.GetComponentData<CarLane>(target);
                            limit=DriveTiming.RoadSpeed(lane.m_SpeedLimit);
                            curvature=TransitLogic.Positive(lane.m_Curviness);
                            flow=network.BusLoss(target,step.m_TargetDelta,lane,out highway);
                        }else if(!road&&em.HasComponent<TrackLane>(target)){
                            var track=em.GetComponentData<TrackLane>(target);
                            limit=DriveTiming.RoadSpeed(track.m_SpeedLimit);
                            curvature=TransitLogic.Positive(track.m_Curviness);
                        }
                        if(limit==0)run.Partial=true;
                        run.Samples.Add(new LaneSample(target,step.m_TargetDelta,run.Sections.Count,index));
                        run.Sections.Add(new RideTiming.Section(len,limit==0&&road?11.1f:limit,curvature,flow,highway));
                        covered+=len;
                    }
                }
                if(em.HasBuffer<CurveElement>(segment)){
                    var curves=em.GetBuffer<CurveElement>(segment,true);
                    foreach(var c in curves)expected+=TransitLogic.Positive(MathUtils.Length(c.m_Curve));
                }
                float native=line.Times[index];
                if(em.HasComponent<RouteInfo>(segment)){
                    var info=em.GetComponentData<RouteInfo>(segment);
                    native=TransitLogic.Positive(info.m_Duration);
                    if(expected<=0)expected=TransitLogic.Positive(info.m_Distance);
                }
                if(em.HasComponent<PathInformation>(segment)){
                    var path=em.GetComponentData<PathInformation>(segment);
                    if(expected<=0)expected=TransitLogic.Positive(path.m_Distance);
                    if(road)run.Path+=TransitLogic.Positive(path.m_Duration);
                }
                // Some service paths are temporarily partial during edits.
                // Retain known track restrictions and cover any missing span.
                if(expected>covered+.01f){
                    if(covered<expected*.98f)run.Partial=true;
                    run.Sections.Add(new RideTiming.Section(expected-covered,road?11.1f:0));
                }
                run.Native+=native;
                if(covered<=0&&expected<=0)run.Partial=true;
                return true;
            }
            Run Span(int from)
            {
                if(spans.TryGetValue(from,out var cached))return cached;
                if(!line.At.TryGetValue(from,out var call))return null;
                var next=line.Calls[call.Ordinal%line.Calls.Count];
                var run=new Run{Next=next.Index};
                int n=line.Segments.Length,count=TransitLogic.ForwardCount(from,next.Index,n);
                if(count<1||!network.Valid(next.Waypoint))return null;
                for(int k=0;k<count;k++)if(!ReadSegment(run,(from+k)%n))return null;
                if(run.Partial||line.Info.type=="Tram"){
                    // A valid shaping segment may temporarily have no path.
                    // Keep the rest of the run and its known limits. Even
                    // without geometry it must span the two platforms.
                    float gap=math.distance(call.Point,next.Point);
                    foreach(var piece in run.Sections)gap-=piece.Meters;
                    if(gap>.01f&&math.isfinite(gap)){
                        run.Partial=true;
                        run.Sections.Add(new RideTiming.Section(gap,road?11.1f:0));
                    }
                }
                if(em.HasComponent<VehicleTiming>(next.Waypoint))
                    run.Observed=TransitLogic.Positive(em.GetComponentData<VehicleTiming>(next.Waypoint).m_AverageTravelTime);
                return spans[from]=run;
            }
            internal RideTiming.Timing Time(int from,Model model)
            {
                if(!Modeled){
                    if(!line.At.TryGetValue(from,out var call))return default;
                    int dest=line.Calls[call.Ordinal%line.Calls.Count].Index;
                    float duration=line.Duration(from,TransitLogic.ForwardCount(from,dest,line.Segments.Length));
                    if(duration>Dwell[dest])duration-=Dwell[dest];
                    return new RideTiming.Timing(duration,duration,0);
                }
                if(model.Runs.TryGetValue(from,out var time))return time;
                var span=Span(from);
                if(span==null)return default;
                time=RideTiming.Measure(span.Sections,model.Limits,span.Observed,span.Native,Dwell[span.Next],model.CurveLimit,span.Path);
                model.Runs[from]=time;
                return time;
            }

            // A zero-wait passenger can catch an earlier departure. Keep
            // the ordinary vehicle as an option too if it remains reachable.
            // Compare whole rides, never cherry-pick individual sections.
            internal bool ClearRide(TransitLeg leg,int first,int ready,bool apply,out int seconds,out int elapsed)
            {
                var choice=Choose(first,ready,true);
                if(leg.vehicleIndex!=0&&(choice.Departure.Index!=leg.vehicleIndex||
                    choice.Departure.Version!=leg.vehicleVersion)){
                    foreach(var d in Board(first)){
                        if(d.Entity.Index!=leg.vehicleIndex||d.Entity.Version!=leg.vehicleVersion||
                            d.Model==null||d.Model==choice.Vehicle||!RideTiming.Reachable(ready,d.Arrival,d.Leaves,d.Full))continue;
                        var original=new Choice(d.Model,d.Here?"boarding":"expected");
                        if(Ride(leg,first,original,true,false,out var normalVehicle,out _)&&
                            (!Ride(leg,first,choice,true,false,out var earlierVehicle,out _)||normalVehicle<earlierVehicle))
                            choice=original;
                        break;
                    }
                }
                return Ride(leg,first,choice,true,apply,out seconds,out _,out elapsed);
            }

            // Select once at the platform. A through passenger cannot switch
            // to a faster vehicle at an intermediate stop without transferring.
            internal bool Ride(TransitLeg leg,int first,Choice choice,bool ideal,bool apply,out int seconds,out bool changed)
                =>Ride(leg,first,choice,ideal,apply,out seconds,out changed,out _);
            internal bool Ride(TransitLeg leg,int first,Choice choice,bool ideal,bool apply,out int seconds,out bool changed,out int simSeconds)
            {
                seconds=simSeconds=0;changed=false;
                var stops=leg.stops;
                if(stops==null||stops.Count<2)return false;
                var model=choice.Vehicle;
                if(!Modeled||model==null)return false;
                int index=first;
                var arrivals=apply?new int[stops.Count]:null;
                var timeline=new RideTiming.Timeline();
                float peak=0,extra=0,simulation=0;
                int measured=0;
                bool partial=false;
                for(int i=1;i<stops.Count;i++){
                    if(!line.At.TryGetValue(index,out var call)||call.Waypoint.Index!=stops[i-1].id)return false;
                    var span=Span(index);
                    if(span==null || line.At[span.Next].Waypoint.Index!=stops[i].id)return false;
                    var run=Time(index,model);
                    if(!(run.Clear>0))return false;
                    partial|=span.Partial;
                    if(!ideal){
                        if(run.Observed>0)measured++;
                        extra+=run.Traffic;
                    }
                    peak=math.max(peak,run.Peak);
                    simulation+=run.Simulation(ideal,i==1,line.Info.type);
                    index=span.Next;
                    if(i+1<stops.Count)simulation+=Dwell[index];
                    seconds=timeline.Arrive(run,ideal,Dwell[index]);
                    if(apply)arrivals[i]=seconds;
                }
                simSeconds=math.max(stops.Count-1,(int)math.ceil(simulation));
                if(!apply)return true;

                // Publish atomically. If a line is being edited, keep the
                // existing complete journey instead of updating half its stops.
                int top=(int)math.round(model.Limits.Speed*3.6f);
                int possible=(int)math.round(peak*3.6f);
                int delay=(int)math.round(extra);
                changed|=leg.simulationSeconds!=simSeconds;
                leg.simulationSeconds=simSeconds;
                changed|=leg.measuredStops!=measured||leg.trafficSeconds!=delay;
                leg.measuredStops=measured;
                leg.trafficSeconds=delay;
                var old=leg.speeds;
                if(old==null||old.limit!=top||old.peak!=possible||old.basis!=choice.Basis||
                    old.partial!=partial||old.assumedRates!=model.Limits.AssumedRates){
                    leg.speeds=new SpeedInfo{limit=top,peak=possible,basis=choice.Basis,
                        partial=partial,assumedRates=model.Limits.AssumedRates};
                    changed=true;
                }
                for(int i=0;i<arrivals.Length;i++){
                    changed|=stops[i].seconds!=arrivals[i];
                    stops[i].seconds=arrivals[i];
                }
                changed|=leg.seconds!=seconds;
                leg.seconds=seconds;
                return true;
            }
        }
    }
}
