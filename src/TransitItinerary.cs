using System;
using System.Collections.Generic;
using Game.Routes;
using Unity.Mathematics;
using UnityEngine;

namespace CityDirections
{
    internal sealed partial class Itinerary
    {
        public TransitJourney Journey;
        public UnityEngine.Color[] LineColors;

        internal bool RefreshLineNames(Network network,Dictionary<Unity.Entities.Entity,string> names)
        {
            if(Journey==null)return false;
            int n=0;
            bool changed=false;
            foreach(var leg in Journey.legs) {
                if(leg.kind!="ride")continue;
                var ride=rides[n];
                var line=ride.Line;
                int index=n++;
                if(leg.line==null||!network.Valid(line))continue;
                if(!names.TryGetValue(line,out string label)) {
                    label=network.CurrentLineName(line,leg.line.type);
                    names[line]=label;
                }
                // The ServiceInfo object may be shared by several journeys.
                if(Services[index]==label && leg.line.name==label)continue;
                Services[index]=leg.line.name=label;
                for(int j=ride.Begin;j<=ride.End;j++)Parts[j].Vehicle=Parts[j].Name=label;
                changed=true;
            }
            if(changed)foreach(var instruction in Directions)
                if(instruction.kind=="board"){
                    var leg=Journey.legs[instruction.leg];
                    instruction.target=leg.line.name;
                    instruction.text=TransitLogic.BoardingText(leg);
                }
            return changed;
        }

        float RangeLength(int first,int last)
        {
            if(first>last)return 0;
            return Links[last].Offset+Links[last].Length-Links[first].Offset;
        }
        TransitLeg WalkLeg(int first,int last,string from,string to)
        {
            float len=RangeLength(first,last);
            if(len<.5f)return null;
            return new TransitLeg { kind="walk",first=first,last=last,at=Links[first].Offset,
                meters=math.max(1,(int)math.round(len)),from=from,to=to };
        }
        void DescribeTransit(Network network,string origin,string destination)
        {
            var data=network.Transit;
            data.Refresh();
            var legs=new List<TransitLeg>();
            var durations=new List<float>();
            var stages=new List<List<float>>();
            LineColors=new UnityEngine.Color[Links.Count];
            Journey=new TransitJourney();
            string previous=origin;
            int cursor=0;
            foreach(var ride in rides) {
                var stops=new List<StopInfo>();
                var times=new List<float>();
                float duration=0;
                ServiceInfo info=null;
                int wait=0;
                if(data.Lines.TryGetValue(ride.Line,out var line) && ride.FirstIndex>=0 &&
                    ride.LastIndex<line.Segments.Length && ride.Count<=line.Segments.Length &&
                    (ride.FirstIndex+ride.Count-1)%line.Segments.Length==ride.LastIndex){
                    info=line.Info;
                    float sinceStop=0;
                    for(int j=0;j<=ride.Count;j++) {
                        int index=(ride.FirstIndex+j)%line.Segments.Length;
                        if(line.At.TryGetValue(index,out var call)){
                            if(j==0)wait=data.Wait(call);
                            if(stops.Count>0)times.Add(sinceStop);
                            var stop=data.Stop(call);
                            stop.link=j<ride.Count ? ride.Boundaries[j] : ride.End;
                            stop.at=Links[stop.link].Offset+(j==ride.Count ? Links[ride.End].Length : 0);
                            stops.Add(stop);
                            sinceStop=0;
                        } else if(j==0 || j==ride.Count) Journey.complete=false;
                        if(j<ride.Count){
                            sinceStop+=line.Times[index];
                            duration+=line.Times[index];
                        }
                    }
                }
                if(info==null || stops.Count<2 || !Journey.complete) {
                    // A route may be rebuilt while a query is in flight. Preserve
                    // the native ride, but do not invent its missing stop order.
                    Journey.complete=false;
                    var tr=network.EM.GetComponentData<TransportLine>(ride.Line);
                    if(info==null)info=new ServiceInfo{id=ride.Line.Index,name=network.Label(ride.Line,"Transit"),
                        color="#6550C8",type="Transit",schedule="Hours unavailable",fare=tr.m_TicketPrice,interval=(int)tr.m_VehicleInterval};
                    if(wait==0)wait=TransitLogic.Wait(tr.m_VehicleInterval,0);
                }
                var board=Parts[ride.Begin];
                board.BoardAt=stops.Count>0?stops[0].name:network.StopName(FindStop(network,ride.Line,Links[ride.Begin].Curve.a));
                board.LeaveAt=stops.Count>1?stops[stops.Count-1].name:network.StopName(FindStop(network,ride.Line,Links[ride.End].Curve.d));
                var walking=WalkLeg(cursor,ride.Begin-1,previous,board.BoardAt);
                if(walking!=null) {legs.Add(walking);durations.Add(RangeLength(cursor,ride.Begin-1)/1.4f);stages.Add(null);}
                int meters=math.max(1,(int)math.round(RangeLength(ride.Begin,ride.End)));
                var leg=new TransitLeg {kind="ride",first=ride.Begin,last=ride.End,at=Links[ride.Begin].Offset,
                    meters=meters,from=board.BoardAt,to=board.LeaveAt,stops=stops,line=info,wait=wait};
                legs.Add(leg);durations.Add(duration);stages.Add(times);
                if(!ColorUtility.TryParseHtmlString(info.color,out var color))color=new Color32(99,82,200,255);
                for(int i=ride.Begin;i<=ride.End;i++)LineColors[i]=color;
                cursor=ride.End+1;
                previous=board.LeaveAt;
            }
            var tail=WalkLeg(cursor,Links.Count-1,previous,destination);
            if(tail!=null){legs.Add(tail);durations.Add(RangeLength(cursor,Links.Count-1)/1.4f);stages.Add(null);}
            var allocation=TransitLogic.LegTimes(math.max(1,(int)math.round(Seconds)),durations,legs);
            for(int i=0;i<legs.Count;i++){
                var leg=legs[i];
                leg.seconds=allocation[i];
                if(stages[i]!=null) {
                    var times=TransitLogic.Allocate(leg.seconds,stages[i]);
                    int elapsed=0;
                    for(int j=0;j<times.Length;j++){
                        elapsed+=times[j];
                        leg.stops[j+1].seconds=elapsed;
                    }
                }
                Journey.Add(leg);
            }
            Wait=Journey.waitSeconds;
            Seconds=Journey.walkSeconds+Journey.rideSeconds;
        }
    }
}
