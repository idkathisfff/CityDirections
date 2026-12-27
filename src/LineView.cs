using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Game.Routes;
using Game.Vehicles;
using Newtonsoft.Json;
using Unity.Entities;
using Unity.Mathematics;
using Clock=UnityEngine.Time;
using Transform=Game.Objects.Transform;

namespace CityDirections
{
    internal sealed partial class Itinerary
    {
        // Render the route exactly as the service is laid out, including its
        // return direction. This view does not submit any passenger path jobs.
        public static Itinerary WholeLine(Network network, TransitData.Service service)
        {
            var result=new Itinerary();
            var names=new List<string>();
            Entity previous=Entity.Null;
            foreach(var part in service.Segments) {
                if(!network.Valid(part) || !network.EM.HasComponent<Segment>(part) ||
                   !result.AddTransit(network,part,names,ref previous))result.HasGap=true;
            }
            if(result.Links.Count==0)return null;
            var stops=new List<StopInfo>();
            foreach(var call in service.Calls)stops.Add(network.Transit.Stop(call));
            result.Journey=new TransitJourney();
            result.Journey.Add(new TransitLeg {kind="ride",first=0,last=result.Links.Count-1,
                meters=(int)math.round(result.DrawLength),line=service.Info,stops=stops});
            return result;
        }
    }

    internal sealed partial class TransitData
    {
        public object Fleet(Service service, int selected, out Entity shown)
        {
            shown=Entity.Null;
            var vehicles=new List<object>();
            int riders=0,capacity=0;
            if(network.Valid(service.Entity)&&em.HasBuffer<RouteVehicle>(service.Entity)) {
                var list=em.GetBuffer<RouteVehicle>(service.Entity,true);
                for(int i=0;i<list.Length;i++) {
                    Entity v=list[i].m_Vehicle;
                    if(!network.Valid(v)||!em.HasComponent<PublicTransport>(v)||!em.HasComponent<Transform>(v))continue;
                    var state=em.GetComponentData<PublicTransport>(v).m_State;
                    if(!Serving(state))continue;
                    var tr=em.GetComponentData<Transform>(v);
                    var point=tr.m_Position;
                    if(!math.all(math.isfinite(point)))continue;
                    var heading=math.forward(tr.m_Rotation).xz;
                    if(!math.all(math.isfinite(heading)))heading=new float2(0,1);
                    Onboard(v,out var onboard,out var seats);
                    if(v.Index==selected)shown=v;
                    string next="";
                    if(em.HasComponent<Game.Common.Target>(v)){
                        Entity target=em.GetComponentData<Game.Common.Target>(v).m_Target;
                        if(network.Valid(target)&&em.HasComponent<Waypoint>(target)) {
                            int idx=em.GetComponentData<Waypoint>(target).m_Index;
                            if(idx>=0 && idx<service.Segments.Length){
                                for(int k=0;k<service.Segments.Length;k++) {
                                    if(service.At.TryGetValue((idx+k)%service.Segments.Length,out var call)) {
                                        next=call.Name;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    riders+=onboard;capacity+=seats;
                    vehicles.Add(new {id=v.Index,x=Network.Round(point.x),z=Network.Round(point.z),
                        dx=heading.x,dz=heading.y,onboard,seats,next,boarding=(state&PublicTransportFlags.Boarding)!=0});
                }
            }
            return new {line=service.Entity.Index,vehicles,riders,capacity};
        }
    }

    public partial class DirectionsUISystem
    {
        ValueBinding<string> lineMap,fleet;
        Action publishLine;
        Itinerary serviceShape;
        TransitData.Service mapped;
        float nextFleet;
        Entity highlighted;
        UnityEngine.Color serviceColor;
        bool ViewingLine=>mode==RouteLogic.Transit && transitPicker>=0 && mapped!=null;
        void CreateLineView()
        {
            AddBinding(lineMap=new ValueBinding<string>(Group,"lineMap","{}"));
            AddBinding(fleet=new ValueBinding<string>(Group,"fleet","{}"));
        }
        void ClearLine()
        {
            if(mapped!=null){
                lineRoads.Clear();
                publishLine=null;
                ResetViewport();ResetTraffic();
                lineMap?.Update("{}");
                fleet?.Update("{}");
            }
            mapped=null;
            serviceShape=null;
            highlighted=Entity.Null;
            nextFleet=0;
        }
        void OpenLine(int id)
        {
            ClearLine();
            focusedStop=0;
            notice="";
            if(id<=0||transitPicker<0)return;
            mapped=network.Transit.Ordered.Find(item=>item.Entity.Index==id && network.Valid(item.Entity));
            if(mapped==null){notice="This line has changed. Choose another service.";return;}
            serviceShape=Itinerary.WholeLine(network,mapped);
            if(serviceShape==null){notice="Line geometry is unavailable. You can still choose a stop.";return;}
            if(!UnityEngine.ColorUtility.TryParseHtmlString(mapped.Info.color,out serviceColor))serviceColor=Rail;
            var view=serviceShape;
            network.Refresh();
            var background=network.MapRoads(view.Low,view.High,lineRoads);
            ResetViewport();ResetTraffic();
            float[] coast=Array.Empty<float>();
            if(!waterUnavailable) {
                try{coast=network.Water(waterSystem,view.Low,view.High);}
                catch(Exception ex){waterUnavailable=true;Mod.Log.Warn("Line water unavailable: "+ex.Message);}
            }
            var route=new {lines=view.Lines,trafficParts=view.TrafficParts,transit=view.Journey,start=Ground(view.Start),end=Ground(view.End),
                meters=math.round(view.DrawLength),gap=view.HasGap};
            var places=new Newtonsoft.Json.Linq.JRaw(JsonConvert.SerializeObject(network.MapPlaces));
            view.RefreshTraffic(network,trafficLayer);
            publishLine=()=>lineMap.Update(JsonConvert.SerializeObject(new {id,roads=background,water=coast,places,routes=new[]{route},
                mode=RouteLogic.Transit,choice=0,network=true}));
            publishLine();
        }
        void UpdateFleet()
        {
            if(!ViewingLine){if(mapped!=null)ClearLine();return;}
            if(Clock.unscaledTime<nextFleet)return;
            if(!network.Valid(mapped.Entity)){
                ClearLine();notice="The selected service was removed.";nextDirectory=0;dirty=true;return;
            }
            // Refresh the static geometry only if the service actually changed.
            if(network.Transit.Lines.TryGetValue(mapped.Entity,out var current) && current!=mapped) {
                bool changed=current.Segments.Length!=mapped.Segments.Length||current.Calls.Count!=mapped.Calls.Count||
                    current.Info.color!=mapped.Info.color || current.Info.name!=mapped.Info.name;
                for(int i=0;!changed&&i<current.Segments.Length;i++)changed=current.Segments[i]!=mapped.Segments[i];
                for(int i=0;!changed&&i<current.Calls.Count;i++)changed=current.Calls[i].Waypoint!=mapped.Calls[i].Waypoint ||
                    current.Calls[i].Name!=mapped.Calls[i].Name || math.distancesq(current.Calls[i].Point,mapped.Calls[i].Point)>1;
                if(changed||serviceShape==null||serviceShape.HasMissingLane(network)){
                    OpenLine(current.Entity.Index);
                    dirty=true;
                    if(mapped==null)return;
                }else mapped=current;
            } else if(current==null) {
                ClearLine();nextDirectory=0;dirty=true;return;
            }
            nextFleet=Clock.unscaledTime+1.25f;
            var stats=network.Transit.Fleet(mapped,highlighted.Index,out var tracked);
            if(tracked!=highlighted){highlighted=Entity.Null;dirty=true;}
            fleet.Update(JsonConvert.SerializeObject(stats));
        }
        void LocateVehicle(int id)
        {
            if(!ViewingLine)return;
            highlighted=Entity.Null;
            if(id<=0)return;
            network.Transit.Fleet(mapped,id,out var found);
            if(found==Entity.Null){notice="This vehicle has left the line.";return;}
            highlighted=found;focusedStop=0;notice="";
            SaveView();
            Focus(EntityManager.GetComponentData<Transform>(highlighted).m_Position,185);
        }
    }
}
