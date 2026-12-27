using System.Collections.Generic;
using Unity.Entities;
using Call=CityDirections.TransitData.Call;

namespace CityDirections
{
    internal sealed partial class Network
    {
        // Map IDs are compact signed indices. Keep the actual versioned
        // entities outside the payload, scoped to this map revision.
        struct StationAnchor
        {
            public Entity Owner,Place,Waypoint,Line;
            public StationAnchor(Call call,Entity owner)
            {
                Owner=owner;Place=call.Place;Waypoint=call.Waypoint;Line=call.Service.Entity;
            }
            public bool Matches(StationAnchor other)=>Owner==other.Owner&&Place==other.Place&&
                Waypoint==other.Waypoint&&Line==other.Line;
        }
        readonly Dictionary<int,StationAnchor> drawnStations=new Dictionary<int,StationAnchor>();
        readonly Dictionary<int,(StationAnchor anchor,int ordinal,Entity next,Entity nextPlace)> stationChoices=
            new Dictionary<int,(StationAnchor,int,Entity,Entity)>();
        int stationSerial;

        void RememberStation(int id,StationAnchor anchor)
        {
            // Old and newly panned regions can coexist. Reject an ambiguous
            // index until the next map revision instead of changing its target.
            if(drawnStations.TryGetValue(id,out var old)&&!old.Matches(anchor))anchor=default;
            drawnStations[id]=anchor;
        }

        internal void ClearStationSelection()=>stationChoices.Clear();
        internal void ResetStationMap()
        {
            ClearStationSelection();
            drawnStations.Clear();
        }

        static Call NextPlatform(Call call)
        {
            var calls=call.Service.Calls;
            for(int i=1;i<calls.Count;i++){
                var next=calls[(call.Ordinal-1+i)%calls.Count];
                if(next.Place!=call.Place)return next;
            }
            return null;
        }

        int StationToken(StationAnchor anchor,int ordinal=0,Call next=null)
        {
            stationSerial=stationSerial==int.MaxValue?1:stationSerial+1;
            stationChoices[stationSerial]=(anchor,ordinal,next?.Waypoint??Entity.Null,next?.Place??Entity.Null);
            return stationSerial;
        }

        Call CurrentCall(StationAnchor anchor)
        {
            if(!Valid(anchor.Waypoint)||!Valid(anchor.Place)||!Valid(anchor.Line)||
                !Transit.ById.TryGetValue(anchor.Waypoint.Index,out var call))return null;
            return anchor.Matches(new StationAnchor(call,BuildingOwner(call.Place)))?call:null;
        }

        // Only an explicit inspector request expands a marker. The map may
        // show just one call per line and omit bus icons at this zoom.
        internal object InspectStation(int[] members,int sequence)
        {
            ClearStationSelection();
            var entrances=new List<object>();
            var platforms=new List<object>();
            string name="",error="";
            bool stale=false;
            object Result()=>new {sequence,name,error,stale,entrances,platforms};
            if(members==null||members.Length==0){
                error="Choose a station on the map.";
                return Result();
            }
            Transit.Refresh(true);
            var owners=new HashSet<Entity>();
            var stops=new HashSet<Entity>();
            var mainOwner=Entity.Null;
            var mainStop=Entity.Null;
            foreach(int id in members){
                if(!drawnStations.TryGetValue(id,out var anchor)){stale=true;continue;}
                if(id<0){
                    var call=CurrentCall(anchor);
                    if(call==null){stale=true;continue;}
                    stops.Add(call.Place);
                    if(mainStop==Entity.Null){mainStop=call.Place;name=call.MapName??call.Name;}
                    if(!IsStation(anchor.Owner))continue;
                }
                var site=anchor.Owner;
                if(owners.Contains(site))continue;
                var entrance=IsStation(site)?BuildingPin(site):null;
                if(entrance==null){stale=true;continue;}
                owners.Add(site);
                string title=Label(site,entrance.Name);
                if(mainOwner==Entity.Null){mainOwner=site;name=title;}
                entrances.Add(new {token=StationToken(new StationAnchor{Owner=site}),id=site.Index,
                    name=title,x=Round(entrance.Center.x),z=Round(entrance.Center.z),nearby=site!=mainOwner});
            }
            if(stops.Count==0&&owners.Count==0){
                error="That station changed. Refresh the map and choose it again.";
                return Result();
            }

            // Expand shared physical platforms and all owned platforms, not
            // merely the rendered service. Proximity never implies ownership.
            var groups=new Dictionary<Entity,List<object>>();
            var ownerOf=new Dictionary<Entity,Entity>();
            var primary=new List<object>();
            foreach(var service in Transit.Ordered)foreach(var call in service.Calls){
                var place=call.Place;
                if(owners.Count==0&&!stops.Contains(place))continue;
                if(!ownerOf.TryGetValue(place,out var owner))ownerOf[place]=owner=BuildingOwner(place);
                bool owned=owners.Contains(owner);
                if(!owned&&!stops.Contains(place))continue;
                if(!groups.TryGetValue(place,out var calls)){
                    groups.Add(place,calls=new List<object>());
                    bool nearby=mainOwner!=Entity.Null?owner!=mainOwner:place!=mainStop;
                    (nearby?platforms:primary).Add(new {id=place.Index,name=call.MapName??call.Name,
                        station=owned?owner.Index:0,nearby,x=Round(call.Point.x),z=Round(call.Point.z),calls});
                }
                var next=NextPlatform(call);
                var info=service.Info;
                calls.Add(new {token=StationToken(new StationAnchor(call,owner),call.Ordinal,next),
                    id=call.Waypoint.Index,line=info.id,service=info.name,info.type,info.color,
                    name=call.Name,next=next?.Name??"",ordinal=call.Ordinal,x=Round(call.Point.x),z=Round(call.Point.z),
                    info.active,info.offHours,available=call.Available});
            }
            platforms.InsertRange(0,primary);
            return Result();
        }

        // Preserve the physical choice even when a service is off hours.
        // The caller checks mode and lane access before changing either pin.
        internal Pin StationPin(int token,out string error)
        {
            error="That station changed. Reopen its lines and platforms.";
            if(!stationChoices.TryGetValue(token,out var choice))return null;
            var anchor=choice.anchor;
            if(anchor.Waypoint==Entity.Null){
                if(!IsStation(anchor.Owner))return null;
                var entrance=BuildingPin(anchor.Owner);
                if(entrance!=null)error="";
                return entrance;
            }
            Transit.Refresh(true);
            var call=CurrentCall(anchor);
            if(call==null||call.Ordinal!=choice.ordinal)return null;
            var next=NextPlatform(call);
            if((next?.Waypoint??Entity.Null)!=choice.next||(next?.Place??Entity.Null)!=choice.nextPlace)return null;
            if(!call.Available){
                error="This stop is unavailable. Choose another stop or the station entrance.";
                return null;
            }
            error="";
            return new Pin{Stop=call.Waypoint,Position=call.Point,Name=call.Name};
        }
    }
}
