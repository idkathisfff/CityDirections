using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Game.Simulation;
using Newtonsoft.Json;
using Unity.Mathematics;
using Clock = UnityEngine.Time;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        ValueBinding<string> directory,conditions,departures;
        SimulationSystem simulation;
        int focusedStop, transitPicker=-1, station;
        float nextConditions, nextDirectory, nextStation, nextNames;
        bool hasDirectory, hasConditions, hasStation;
        void CreateTransitPanel()
        {
            simulation=World.GetOrCreateSystemManaged<SimulationSystem>();
            CreateLineView();
            AddBinding(directory=new ValueBinding<string>(Group,"directory","{}"));
            AddBinding(conditions=new ValueBinding<string>(Group,"conditions","[]"));
            AddBinding(departures=new ValueBinding<string>(Group,"departures","{}"));
        }

        void InvalidateTransitPanel()
        {
            ClearLine();
            transitPicker=-1;focusedStop=station=0;
            nextDirectory=nextConditions=nextStation=nextNames=0;
        }
        void CloseTransitPanel()
        {
            InvalidateTransitPanel();
            if(hasDirectory)directory?.Update("{}");
            if(hasConditions)conditions?.Update("[]");
            if(hasStation)departures?.Update("{}");
            hasDirectory=hasConditions=hasStation=false;
        }
        void UpdateTransitPanel()
        {
            if(mode!=RouteLogic.Transit) {
                if(hasDirectory||hasConditions||hasStation||transitPicker>=0||focusedStop!=0)CloseTransitPanel();
                return;
            }
            if(Active?.Journey!=null && Clock.unscaledTime>=nextNames) {
                nextNames=Clock.unscaledTime+4;
                var labels=new Dictionary<Unity.Entities.Entity,string>();
                foreach(var route in search.Routes)
                    if(route.RefreshLineNames(network,labels)){dirty=true;routeSnapshot=null;}
            }
            if(station>0) {
                if(!hasStation || Clock.unscaledTime>=nextStation) {
                    nextStation=Clock.unscaledTime+2;
                    PublishStation();
                }
            } else if(hasStation) {
                hasStation=false;
                departures.Update("{}");
            }
            if(transitPicker>=0 || (Active==null&&!search.Busy)) {
                if(!hasDirectory || Clock.unscaledTime>=nextDirectory) {
                    nextDirectory=Clock.unscaledTime+10;
                    PublishDirectory();
                }
            } else if(hasDirectory) {
                hasDirectory=false;directory.Update("{}");
            }
            UpdateFleet();
            if(Active?.Journey!=null && transitPicker<0 && station==0) {
                if(!hasConditions || Clock.unscaledTime>=nextConditions) {
                    nextConditions=Clock.unscaledTime+2;
                    // Update the selected itinerary and the highlighted
                    // departure together, using the same cached roster.
                    // A wait change does not invalidate the map geometry.
                    if(!search.Theoretical&&Active.RefreshTransitTimes(network)){
                        dirty=true;routeSnapshot=null;
                    }
                    var lines=new List<object>();
                    foreach(var leg in Active.Journey.legs) {
                        if(leg.stops==null || leg.stops.Count==0)continue;
                        if(!network.Transit.ById.TryGetValue(leg.stops[0].id,out var call))continue;
                        var info=network.Transit.Conditions(call,simulation.frameIndex,leg.stops,leg);
                        if(info!=null)lines.Add(info);
                    }
                    conditions.Update(JsonConvert.SerializeObject(lines));
                    hasConditions=true;
                }
            } else if(hasConditions) {
                conditions.Update("[]");hasConditions=false;
            }
        }
        void PublishStation()
        {
            var data=network.Transit;
            data.Refresh();
            hasStation=true;
            if(!data.ById.TryGetValue(station,out var here) || !network.Valid(here.Waypoint)){
                departures.Update(JsonConvert.SerializeObject(new {id=station,removed=true}));
                return;
            }
            // A station can have several platforms. Keep exact shared stops
            // separate from nearby boarding points. Straight-line proximity
            // does not imply an accessible pedestrian connection.
            var nearby=new List<(float distance,TransitData.Call call)>();
            foreach(var item in data.ById.Values) {
                if(item==here || !network.Valid(item.Waypoint))continue;
                float d=item.Place==here.Place ? -1 : math.distance(here.Point.xz,item.Point.xz);
                if(d<=125)nearby.Add((d,item));
            }
            nearby.Sort((a,b)=>{
                int order=a.distance.CompareTo(b.distance);
                return order!=0 ? order : a.call.Waypoint.Index.CompareTo(b.call.Waypoint.Index);
            });
            var others=new List<object>();
            string Next(TransitData.Call c)=>c.Service.Calls[c.Ordinal%c.Service.Calls.Count].Name;
            foreach(var pair in nearby) {
                var call=pair.call;
                others.Add(new {line=call.Service.Info,stop=data.Stop(call),next=Next(call),
                    same=pair.distance<0,distance=(int)math.max(0,math.round(pair.distance)),available=call.Available});
            }
            departures.Update(JsonConvert.SerializeObject(new {id=station,stop=data.Stop(here),line=here.Service.Info,
                available=here.Available,next=Next(here),live=data.Conditions(here,simulation.frameIndex),others}));
        }
        void PublishDirectory()
        {
            network.Transit.Refresh();
            float3 centre=cameras.activeCameraController==null?float3.zero:(float3)cameras.activeCameraController.pivot;
            bool nearOrigin=transitPicker!=0 && (transitPicker>=0 || picking!=0) && pins[0]!=null;
            if(nearOrigin)centre=pins[0].Position;
            var items=new List<object>();
            foreach(var line in network.Transit.Ordered){
                var data=new List<object>();
                foreach(var call in line.Calls){
                    var s=network.Transit.Stop(call);
                    data.Add(new{ s.id,s.name,s.number,s.waiting,active=call.Available,
                        distance=(int)math.round(math.distance(centre.xz,call.Point.xz))});
                }
                items.Add(new {line=line.Info,stops=data});
            }
            directory.Update(JsonConvert.SerializeObject(new {nearOrigin,items}));
            hasDirectory=true;
        }
        bool TransitCommand(string key,int arg)
        {
            if(mode!=RouteLogic.Transit)return false;
            switch(key){
                case "line":
                    OpenLine(arg);
                    return true;
                case "showVehicle":
                    LocateVehicle(arg);return true;
                case "fitLine":
                    if(ViewingLine && serviceShape!=null) {
                        focusedStop=0;highlighted=Unity.Entities.Entity.Null;
                        SaveView();Frame(serviceShape,serviceShape.Low,serviceShape.High);
                    }
                    return true;
                case "browse":
                    Pick(-1); StopPreview(true); notice="";station=0;
                    transitPicker=math.clamp(arg,0,1);
                    nextDirectory=0;return true;
                case "departures":
                    if(arg<0)return true;
                    if(arg!=0 && Active==null && transitPicker<0){
                        transitPicker=picking==0||pins[0]==null?0:1;
                        Pick(-1);
                    }
                    station=arg;nextStation=0;notice="";
                    return true;
                case "back":
                    ClearLine();
                    transitPicker=-1; notice=""; focusedStop=station=0;StopPreview(true);
                    if(Active==null && (pins[0]==null||pins[1]==null))Pick(pins[0]==null?0:1);
                    return true;
                case "locateStop":
                case "useStop":
                    if(!network.Transit.ById.TryGetValue(arg,out var call) ||
                       !network.Valid(call.Waypoint) || !network.Valid(call.Place)) {
                        notice="This stop has changed. Recalculate the trip."; return true;
                    }
                    if(key=="locateStop") {
                        highlighted=Unity.Entities.Entity.Null;
                        Pick(-1);
                        if(step>=0)StopPreview(true);
                        SaveView();
                        // Face down into the street canyon so the selected
                        // stop remains visible along streets with tall towers.
                        if(cameras.activeCameraController is Game.CameraController city) {
                            var rotation=city.rotation;
                            rotation.x=math.max(84,rotation.x);
                            city.rotation=rotation;
                        }
                        Focus(call.Point,225);focusedStop=arg;
                        return true;
                    }
                    int slot=transitPicker;
                    if(slot<0)slot=picking==0||pins[0]==null?0:1;
                    var pin=new Pin{Position=call.Point,Name=call.Name,Stop=call.Waypoint};
                    StopPreview(true);focusedStop=0;
                    var old=pins[slot];
                    SetPin(slot,pin);
                    if(pins[slot]!=old) {transitPicker=-1;nextDirectory=0;station=0;}
                    return true;
                case "walkLocation":
                    var r=Active;
                    if(r==null || r.Journey==null || arg<0 || arg>=r.Journey.legs.Count)return true;
                    var leg=r.Journey.legs[arg];
                    Pick(-1);SaveView();focusedStop=0;
                    Focus(r.PointAt(leg.at+.5f*leg.meters),math.clamp(leg.meters*2,170,1800));
                    return true;
                case "fit":
                    focusedStop=0;break;
                case "cancel":
                    transitPicker=-1;break;
            }
            if(key=="cancel"||key=="route"||key=="play"||key=="step"||key=="inspect")station=0;
            if(key=="play"||key=="step"||key=="pick"||key=="cancel")focusedStop=0;
            return false;
        }
    }
}
