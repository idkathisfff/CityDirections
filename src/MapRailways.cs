using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;
using SubObject=Game.Objects.SubObject;
using Site=Game.Buildings;

namespace CityDirections
{
    internal sealed partial class Network
    {
        // Building POIs come from a separate query from line stops. A bus
        // terminal must obey the zoom rule even with Transit stops turned off.
        void PlatformTypes(Entity site,ref TransportType best)
        {
            if(!Valid(site)||!EM.HasBuffer<SubObject>(site))return;
            var subs=EM.GetBuffer<SubObject>(site,true);
            for(int i=0;i<subs.Length;i++){
                Entity child=subs[i].m_SubObject;
                if(!Valid(child)||!EM.HasComponent<PrefabRef>(child))continue;
                Entity prefab=EM.GetComponentData<PrefabRef>(child).m_Prefab;
                if(!Valid(prefab)||!EM.HasComponent<TransportStopData>(prefab))continue;
                var data=EM.GetComponentData<TransportStopData>(prefab);
                if(!data.m_PassengerTransport)continue;
                var mode=data.m_TransportType;
                if(mode==TransportType.Train||mode==TransportType.Subway||
                   (mode==TransportType.Tram&&best!=TransportType.Train&&best!=TransportType.Subway)||
                   best==TransportType.None||best==TransportType.Taxi)best=mode;
            }
        }

        string StationMode(Entity site)
        {
            if(EM.HasComponent<Site.CargoTransportStation>(site)&&!EM.HasComponent<Site.PublicTransportStation>(site))return "Cargo";
            RememberStation(site.Index,new StationAnchor {Owner=site});
            var mode=TransportType.None;
            PlatformTypes(site,ref mode);
            if(EM.HasBuffer<Site.InstalledUpgrade>(site)){
                var list=EM.GetBuffer<Site.InstalledUpgrade>(site,true);
                for(int i=0;i<list.Length;i++)PlatformTypes(list[i].m_Upgrade,ref mode);
            }
            if(EM.HasComponent<Site.TransportStation>(site)){
                var station=EM.GetComponentData<Site.TransportStation>(site);
                if(station.m_TrainRefuelTypes!=0&&mode!=TransportType.Subway&&mode!=TransportType.Tram)return "Train";
                if(mode==TransportType.None&&station.m_WatercraftRefuelTypes!=0)return "Ship";
                if(mode==TransportType.None&&station.m_CarRefuelTypes!=0)return "Bus";
            }
            return mode.ToString();
        }

        object MapStop(TransitData.Call call)
        {
            var info=call.Service.Info;
            var owner=BuildingOwner(call.Place);
            int station=IsStation(owner)?owner.Index:0;
            RememberStation(-call.Waypoint.Index,new StationAnchor(call,owner));
            // Use the physical stop's name before the journey list appends
            // ordinals to distinguish repeat visits on the same line.
            string name=call.MapName??call.Name;
            return new {kind="stop",id=call.Waypoint.Index,station,x=Round(call.Point.x),z=Round(call.Point.z),
                name,info.type,info.color,line=info.id,service=info.name};
        }

        internal object[] MapStops(float2 center,float2 half,float scale)
        {
            Transit.Refresh();
            var result=new List<object>();
            var seen=new HashSet<Entity>();
            foreach(var line in Transit.Ordered){
                if(!line.Info.active&&!line.Info.offHours)continue;
                // Cached regions cover up to 2.35 times the requested scale.
                // Include buses before their markers become visible at 0.65.
                if(line.Info.type=="Bus"&&scale<.26f)continue;
                seen.Clear();
                foreach(var call in line.Calls){
                    if(math.any(math.abs(call.Point.xz-center)>half)||!seen.Add(call.Place))continue;
                    result.Add(MapStop(call));
                }
            }
            return result.ToArray();
        }

        static void RailCurve(List<float[]> curves,Bezier4x3 c)
        {
            if(!math.all(math.isfinite(c.a.xz))||!math.all(math.isfinite(c.b.xz))||
               !math.all(math.isfinite(c.c.xz))||!math.all(math.isfinite(c.d.xz)))return;
            curves.Add(new[]{Round(c.a.x),Round(c.a.z),Round(c.b.x),Round(c.b.z),
                Round(c.c.x),Round(c.c.z),Round(c.d.x),Round(c.d.z)});
        }

        internal List<object> Railways()
        {
            Transit.Refresh();
            var lines=new List<object>();
            foreach(var line in Transit.Ordered){
                var info=line.Info;
                if(!RideTiming.Rail(info.type)||(!info.active&&!info.offHours))continue;
                var stops=new List<object>();
                var seen=new HashSet<Entity>();
                foreach(var call in line.Calls)if(seen.Add(call.Place))stops.Add(MapStop(call));
                var curves=new List<float[]>();
                foreach(var part in line.Segments){
                    if(!Valid(part))continue;
                    int start=curves.Count;
                    if(EM.HasBuffer<CurveElement>(part)){
                        var path=EM.GetBuffer<CurveElement>(part,true);
                        for(int i=0;i<path.Length;i++)RailCurve(curves,path[i].m_Curve);
                    }
                    // Preserve shaping waypoints, tunnels and reversed lanes.
                    // Leave actual gaps open if a line is being rebuilt.
                    if(curves.Count!=start||!EM.HasBuffer<PathElement>(part))continue;
                    var lanes=EM.GetBuffer<PathElement>(part,true);
                    for(int i=0;i<lanes.Length;i++){
                        var lane=lanes[i].m_Target;
                        if(!Valid(lane)||!EM.HasComponent<Game.Net.Curve>(lane))continue;
                        var c=EM.GetComponentData<Game.Net.Curve>(lane).m_Bezier;
                        RailCurve(curves,Itinerary.Slice(c,lanes[i].m_TargetDelta));
                    }
                }
                lines.Add(new {info.id,info.name,info.number,info.type,info.color,curves,stops});
            }
            return lines;
        }
    }
}
