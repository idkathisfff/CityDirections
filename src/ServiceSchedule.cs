using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Routes;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using NetCurve=Game.Net.Curve;
using Transform=Game.Objects.Transform;

namespace CityDirections
{
    internal sealed partial class TransitData
    {
        internal sealed partial class ServiceClock
        {
            internal struct Departure
            {
                internal Entity Entity;
                internal Model Model;
                internal int Arrival,Leaves;
                internal bool Here,Full,Confirmed;
            }
            readonly Dictionary<int,List<Departure>> boards=new Dictionary<int,List<Departure>>();

            // Match an actual lane in the incoming run. Never project a bus
            // onto an adjacent street or a train onto the opposite track.
            float Remaining(Entity owner,int from,RideTiming.Timing timing)
            {
                if(!Modeled||!network.Valid(owner))return -1;
                Entity lane;
                float t;
                if(road&&em.HasComponent<CarCurrentLane>(owner)){
                    var current=em.GetComponentData<CarCurrentLane>(owner);
                    lane=current.m_Lane;t=current.m_CurvePosition.x;
                }else if(!road&&em.HasComponent<TrainCurrentLane>(owner)){
                    var current=em.GetComponentData<TrainCurrentLane>(owner).m_Front;
                    lane=current.m_Lane;t=current.m_CurvePosition.x;
                }else return -1;
                if(!network.Valid(lane))return -1;
                var span=Span(from);
                if(span==null)return -1;
                if(em.HasComponent<Transform>(owner)&&em.HasComponent<NetCurve>(lane)){
                    var curve=em.GetComponentData<NetCurve>(lane).m_Bezier;
                    var position=em.GetComponentData<Transform>(owner).m_Position;
                    if(math.all(math.isfinite(position))&&MathUtils.Distance(curve,position,out float match)<18)t=match;
                }
                if(!math.isfinite(t))return -1;
                float remaining=-1;
                foreach(var sample in span.Samples){
                    if(sample.Lane!=lane)continue;
                    float fraction=(t-sample.Delta.x)/(sample.Delta.y-sample.Delta.x);
                    if(fraction<-.02f||fraction>1.02f)continue;
                    float estimate=timing.Remaining(sample.Section,fraction);
                    // Repeated sections are ambiguous on a loop.
                    if(remaining>=0&&math.abs(estimate-remaining)>2)return -1;
                    remaining=estimate;
                }
                return remaining;
            }

            // Live stop-to-stop samples are already in simulation seconds.
            // Use them for onward arrivals, subject to a feasible run on
            // the live clock. Keep the passenger ride profile independent.
            static float ForecastRun(RideTiming.Timing run)=>
                run.Observed>0?math.max(run.Observed,run.Clear*.5f):run.FallbackSeconds;

            int Forecast(Vehicle v,Model model,int boarding,out bool here)
            {
                int size=line.Segments.Length, count=line.Calls.Count;
                int station=v.Target;
                for(int k=0;k<size&&!line.At.ContainsKey(station);k++)station=(station+1)%size;
                here=false;
                if(!line.At.TryGetValue(station,out var target))return -1;
                bool atStop=station==v.Target&&(v.Here||IsBoarding(target,v.Entity));
                here=atStop&&station==boarding;
                if(here)return 0;
                int previous=line.Calls[(target.Ordinal+count-2)%count].Index;
                float remaining=0;
                if(!atStop){
                    if(float.IsNaN(v.Incoming)){
                        float eta=ActiveApproach(v,model,target);
                        if(eta<0){
                            var run=Time(previous,model);
                            eta=Remaining(v.Front,previous,run);
                            if(eta<0&&v.Front!=v.Entity)eta=Remaining(v.Entity,previous,run);
                            float expected=ForecastRun(run);
                            if(eta<0)eta=TransitLogic.NextArrival(Frame,v.Departure,expected,0,false,station==v.Target&&v.Approaching);
                            else if(run.Normal>0)eta*=expected/run.Normal;
                        }
                        v.Incoming=eta;
                    }
                    if(v.Incoming<0)return -1;
                    remaining=math.max(1,v.Incoming);
                }
                for(int j=0;station!=boarding&&j<count;j++){
                    float travel=ForecastRun(Time(station,model));
                    if(!(travel>0))return -1;
                    remaining+=travel+(j==0&&atStop?OpenSeconds(v.Departure):Dwell[station]);
                    station=line.Calls[(target.Ordinal+j)%count].Index;
                }
                return station==boarding&&math.isfinite(remaining)?(int)math.ceil(remaining):-1;
            }

            bool IsBoarding(Call stop,Entity v)=>network.Valid(stop.Place)&&em.HasComponent<BoardingVehicle>(stop.Place)&&
                em.GetComponentData<BoardingVehicle>(stop.Place).m_Vehicle==v;

            int OpenSeconds(uint departure)=>departure>Frame?(int)Math.Ceiling((departure-Frame)/60.0):0;
            uint Last(Call call)=>network.Valid(call.Waypoint)&&em.HasComponent<VehicleTiming>(call.Waypoint)?
                em.GetComponentData<VehicleTiming>(call.Waypoint).m_LastDepartureFrame:0;

            // The game schedules a departure when boarding starts. Use that
            // exact frame for open doors and its own spacing rule for later
            // arrivals. Never write a prediction back to the service.
            internal List<Departure> Board(int from)
            {
                if(boards.TryGetValue(from,out var cached))return cached;
                var list=new List<Departure>();
                boards[from]=list;
                if(!line.At.TryGetValue(from,out var stop)||!network.Valid(line.Entity))return list;
                foreach(var v in roster){
                    int arrival=Forecast(v,v.Model??Typical.Vehicle,from,out bool here);
                    if(arrival<0)continue;
                    list.Add(new Departure{Entity=v.Entity,Model=v.Model,Arrival=arrival,
                        Leaves=here?OpenSeconds(v.Departure):0,Here=here,Full=here&&v.Full,
                        Confirmed=here&&IsBoarding(stop,v.Entity)});
                }
                list.Sort((a,b)=>{
                    int c=a.Arrival.CompareTo(b.Arrival);
                    if(c==0)c=b.Confirmed.CompareTo(a.Confirmed);
                    if(c==0)c=b.Here.CompareTo(a.Here);
                    if(c==0)c=a.Entity.Index.CompareTo(b.Entity.Index);
                    return c;
                });
                if(list.Count==0)return list;
                uint last=Last(stop);
                bool spacing=em.HasBuffer<RouteModifier>(line.Entity)&&em.HasComponent<TransportLine>(line.Entity);
                var settings=spacing?em.GetComponentData<TransportLine>(line.Entity):default;
                var modifiers=spacing?em.GetBuffer<RouteModifier>(line.Entity,true):default;
                int occupied=0;
                for(int i=0;i<list.Count;i++){
                    var d=list[i];
                    if(!d.Here){
                        d.Arrival=math.max(d.Arrival,occupied);
                        d.Leaves=d.Arrival+(int)math.ceil(Dwell[from]);
                        if(spacing&&settings.m_VehicleInterval>0&&math.isfinite(settings.m_VehicleInterval)){
                            uint moment=Frame+(uint)d.Arrival*60;
                            uint leaves=RouteUtils.CalculateDepartureFrame(settings,line.Definition,modifiers,ServingCount,
                                Dwell[from],last,moment);
                            if(leaves>=moment)d.Leaves=OpenSeconds(leaves);
                        }
                    }
                    list[i]=d;
                    occupied=math.max(occupied,d.Leaves);
                    last=Frame+(uint)occupied*60;
                }
                return list;
            }

            internal Choice Choose(int from,int ready,bool snapshot=false)
            {
                if(!line.At.TryGetValue(from,out var stop))return Typical;
                int elapsed=!snapshot&&data.Frame>Frame?(int)((data.Frame-Frame)/60):0;
                ready+=elapsed;
                int? previous=null;
                string skipped=null;
                foreach(var d in Board(from)){
                    if(RideTiming.Reachable(ready,d.Arrival,d.Leaves,d.Full))
                        return new Choice(d.Model??Typical.Vehicle,d.Model==null?Typical.Basis:d.Here?"boarding":"expected",
                            d.Leaves-ready,d.Here?"boarding":"live",math.max(0,d.Arrival-ready),d.Entity,skipped);
                    if(d.Leaves>=elapsed&&skipped==null)
                        skipped=d.Full&&d.Leaves>=ready?"full":"early";
                    if(d.Leaves<ready)previous=d.Leaves;
                }
                uint last=Last(stop);
                if(!previous.HasValue&&ServingCount>0&&last!=0&&last<=Frame)
                    previous=-(int)math.round((Frame-last)/60f);
                int fallback=RideTiming.Fallback(ready,line.Interval,data.ObservedWait(stop),previous,out var basis);
                return new Choice(Typical.Vehicle,Typical.Basis,fallback,basis,skipped:skipped);
            }
        }
    }
}
