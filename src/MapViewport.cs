using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Newtonsoft.Json;
using Unity.Mathematics;
using Clock=UnityEngine.Time;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        // A version belongs to one result set or full-line view. Ignore a
        // delayed pan, click or zoom from a view that has since been replaced.
        int mapVersion,mapViewId,detailId;
        ValueBinding<string> mapDetail,mapBatch,mapPlace,railMap;
        float[] pendingRail;
        float[] pendingPlace;
        int batchNumber;
        bool browseTraffic;
        float[] pendingView,pendingPointAction,pendingBatch;
        float nextView;
        readonly List<TrafficRoad> detailRoads=new List<TrafficRoad>();

        void CreateViewport()
        {
            CreateTerrain();
            AddBinding(railMap=new ValueBinding<string>(Group,"railMap","{}"));
            AddBinding(new TriggerBinding<string>(Group,"railways",value=>pendingRail=ReadMapRequest(value,1)??pendingRail));
            AddBinding(mapRegion=new ValueBinding<string>(Group,"mapRegion","{}"));
            AddBinding(new TriggerBinding<string>(Group,"region",value=>pendingRegion=ReadMapRequest(value,9)??pendingRegion));
            AddBinding(mapDetail=new ValueBinding<string>(Group,"mapDetail","{}"));
            AddBinding(mapBatch=new ValueBinding<string>(Group,"mapBatch","{}"));
            AddBinding(new TriggerBinding<string>(Group,"mapPage",value=>pendingBatch=ReadMapRequest(value,3)??pendingBatch));
            AddBinding(new TriggerBinding<string>(Group,"viewport",value=>pendingView=ReadMapRequest(value,8)??pendingView));
            AddBinding(new TriggerBinding<string>(Group,"mapPoint",value=>pendingPointAction=ReadMapRequest(value,5)??pendingPointAction));
            AddBinding(mapPlace=new ValueBinding<string>(Group,"mapPlace","{}"));
            AddBinding(new TriggerBinding<string>(Group,"placeInfo",value=>pendingPlace=ReadMapRequest(value,4)??pendingPlace));
        }

        float[] ReadMapRequest(string value,int count)
        {
            if(!open || value==null || value.Length>320)return null;
            try{
                var data=JsonConvert.DeserializeObject<float[]>(value);
                if(data==null || data.Length!=count || data[0]!=mapVersion)return null;
                foreach(var n in data)if(!math.isfinite(n))return null;
                return data;
            }catch(JsonException){return null;}
        }

        void ResetViewport(bool keepView=false)
        {
            ClearInspector();
            network?.ResetStationMap();
            mapVersion=mapVersion%1000000+1;
            if(!keepView)mapViewId=mapVersion;
            pendingView=pendingPointAction=pendingPlace=null;
            pendingRail=null;
            if(railMap!=null&&railMap.value!="{}")railMap.Update("{}");
            mapPlace?.Update("{}");
            ResetTerrain();
            ResetBatches();
            nextView=0;
            detailRoads.Clear();
            if(detailId!=0)mapDetail?.Update("{}");
            detailId=0;
        }

        void ResetBatches()
        {
            pendingRegion=null;nextRegion=0;
            cachedRoads.Clear();
            if(mapRegion!=null&&mapRegion.value!="{}")mapRegion.Update("{}");
            if(batchNumber>0)mapBatch?.Update("{}");
            network?.ClearGeometry();
            batchNumber=0;pendingBatch=null;browseTraffic=false;
        }

        void UpdateMapPage()
        {
            var request=pendingBatch;
            pendingBatch=null;
            if(request==null || request[0]!=mapVersion || request[1]!=detailId ||
                request[2]!=batchNumber+1 || !network.MoreGeometry)return;
            try{
                network.GeometryPage(out var streets,out var lots);
                mapBatch.Update(JsonConvert.SerializeObject(new {
                    mapVersion,id=detailId,part=++batchNumber,roads=streets,lots,more=network.MoreGeometry
                }));
            }catch(Exception ex){
                network.ClearGeometry();
                Mod.Log.Warn("Additional map detail unavailable: "+ex.Message);
            }
        }

        // Keep the full vector snapshot while changing local labels, water
        // and the roads covered by live traffic. Region requests can run
        // between pages without resetting or renumbering those pages.
        readonly List<TrafficRoad> cachedRoads=new List<TrafficRoad>();
        ValueBinding<string> mapRegion;
        float[] pendingRegion;
        float nextRegion;

        float[] MapWater(float2 center,float2 half)
        {
            if(!waterUnavailable){
                try{return network.Water(waterSystem,center-half,center+half,half);}
                catch(Exception ex){waterUnavailable=true;Mod.Log.Warn("Map water unavailable: "+ex.Message);}
            }
            return Array.Empty<float>();
        }
        void RegionRoads(float2 center,float2 half)
        {
            detailRoads.Clear();
            if(cachedRoads.Count<=1800)detailRoads.AddRange(cachedRoads);
            else foreach(var r in cachedRoads){
                var c=r.Curve;
                var lo=math.min(math.min(c.a.xz,c.b.xz),math.min(c.c.xz,c.d.xz));
                var hi=math.max(math.max(c.a.xz,c.b.xz),math.max(c.c.xz,c.d.xz));
                if(math.any(hi<center-half)||math.any(lo>center+half))continue;
                detailRoads.Add(r);
            }
            if(browseTraffic || Active!=null || ViewingLine)RestartDetailTraffic();
            else detailTrafficIndex=0;
        }
        void UpdateRegion()
        {
            var q=pendingRegion;
            if(q==null || search.Busy || Clock.unscaledTime<nextRegion)return;
            pendingRegion=null;
            if(q[0]!=mapVersion || detailId==0 || q[1]!=detailId || q[2]<1)return;
            var center=new float2(q[3],q[4]);
            var half=new float2(q[5],q[6]);
            if(math.any(math.abs(center)>200000)||math.any(half<=0)||q[7]<=0)return;
            half=math.clamp(half,new float2(32),new float2(60000));
            int flags=(int)q[8];
            bool withStops=(flags&1)!=0;
            bool before=browseTraffic;
            browseTraffic=Active==null && !ViewingLine && (flags&4)!=0;
            if(cachedRoads.Count>1800 || before!=browseTraffic)RegionRoads(center,half);
            if((flags&8)!=0)return; // returning to a cached region
            nextRegion=Clock.unscaledTime+.32f;
            float scale=math.clamp(q[7],.0001f,64);
            try{
                network.CollectPlaces(center,half,scale,true);
                network.StreetNames(detailRoads,center,half,true);
                var land=network.MapLand(center,half,scale,out _,false);
                var stops=withStops?network.MapStops(center,half,scale):Array.Empty<object>();
                var water=MapWater(center,half);
                float2 low=center-half,high=center+half;
                mapRegion.Update(JsonConvert.SerializeObject(new {mapVersion,detailId,id=(int)q[2],
                    places=network.MapPlaces,stops,land,water,scale,area=new[]{low.x,low.y,high.x,high.y},withStops}));
            }catch(Exception ex){
                Mod.Log.Warn("Local map names unavailable: "+ex.Message);
            }
        }

        void UpdateViewport()
        {
            // Rail geometry is independent of street pages and the viewport.
            // Only the opt-in layer requests it, once for the current map.
            if(pendingRail!=null&&!search.Busy){
                var rail=pendingRail;
                pendingRail=null;
                if(rail[0]==mapVersion&&railMap.value=="{}"){
                    try{
                        var lines=network.Railways();
                        railMap.Update(JsonConvert.SerializeObject(new {mapVersion,lines}));
                    }catch(Exception ex){
                        railMap.Update(JsonConvert.SerializeObject(new {mapVersion,unavailable=true}));
                        Mod.Log.Warn("Rail map unavailable: "+ex.Message);
                    }
                }
            }
            var query=pendingPlace;pendingPlace=null;
            if(query!=null&&query[0]==mapVersion&&query[1]>0){
                int site=(int)query[1];
                var target=network.MapBuilding(new float2(query[2],query[3]),site);
                string detail=target?.Kind=="station"?"Station":"Building";
                if(target!=null&&network.Address(target.Site,out string road,out int number)){
                    string address=number+" "+road;
                    if(address!=target.Name)detail+=" · "+address;
                }
                var name=target?.Kind=="station"&&detail!="Station"?network.Label(target.Site,target.Name):target?.Name;
                mapPlace.Update(JsonConvert.SerializeObject(new {mapVersion,site,name,detail,missing=target==null}));
            }
            var action=pendingPointAction;
            pendingPointAction=null;
            if(action!=null && action[0]==mapVersion && !ViewingLine && !search.LoadingTheory && step<0 &&
                mode!=RouteLogic.Observe && action[1]>=0 && action[1]<=2){
                var pin=network.MapPin(new float2(action[2],action[3]),(int)action[4]);
                if(pin==null){
                    notice=action[4]!=0?"That place changed. Select it again.":"Choose a point closer to a street or building.";
                    dirty=true;
                }else if(action[1]==2){
                    StopPreview(false);
                    Focus(pin.Marker,260);
                }else SetPin((int)action[1],pin);
            }
            var request=pendingView;
            if(request==null){UpdateMapPage();UpdateRegion();return;}
            if(Clock.unscaledTime<nextView || search.Busy)return;
            pendingView=null;
            if(request[0]!=mapVersion || (ViewingLine && serviceShape==null) || (mode==RouteLogic.Observe && Active==null))return;
            int id=(int)request[1];
            float2 center=new float2(request[2],request[3]);
            float2 half=new float2(request[4],request[5]);
            if(id<1 || math.any(math.abs(center)>200000) || math.any(half<=0) || request[6]<=0)return;
            // Reserve enough area for one normal zoom-out on short routes.
            // A whole-city request already covers all the available streets.
            var bounds=network.MapLimits;
            bool whole=bounds!=null && math.all(center-half*1.26f<=new float2(bounds[0],bounds[1])) &&
                math.all(center+half*1.26f>=new float2(bounds[2],bounds[3]));
            half=math.clamp(half*(whole?1.28f:1.76f),new float2(32),new float2(60000));
            float scale=math.clamp(request[6],.0001f,64);
            nextView=Clock.unscaledTime+.35f;
            try {
                ResetBatches();
                var low=center-half;
                int flags=(int)request[7];
                bool withStops=(flags&1)!=0,withLots=(flags&2)==0;
                browseTraffic=Active==null && !ViewingLine && (flags&4)!=0;
                var high=center+half;
                var streets=network.MapRoads(low,high,cachedRoads,half,scale);
                var land=network.MapLand(center,half,scale,out var lots,withLots);
                var stops=withStops?network.MapStops(center,half,scale):Array.Empty<object>();
                var coast=MapWater(center,half);
                var json=JsonConvert.SerializeObject(new {mapVersion,id,roads=streets,places=network.MapPlaces,
                    reusable=true,whole,localTraffic=cachedRoads.Count>1800,
                    water=coast,land,lots,stops,scale,area=new[]{low.x,low.y,high.x,high.y},withStops,withLots,browseTraffic,more=network.MoreGeometry});
                detailId=id;
                mapDetail.Update(json);
                RegionRoads(center,half);
            }catch(Exception ex){
                // A failed detail read must leave the route and base map usable.
                ResetBatches();detailId=0;
                detailRoads.Clear();
                mapDetail.Update("{}");
                ResetTraffic();
                Mod.Log.Warn("Map detail unavailable: "+ex.Message);
            }
        }
    }
}
