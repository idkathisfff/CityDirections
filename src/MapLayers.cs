using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Transform=Game.Objects.Transform;
using SubLane=Game.Net.SubLane;
using Site=Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        void CreateMapLayers()
        {
            var areas=GetEntityQuery(new EntityQueryDesc {
                All=new[]{ComponentType.ReadOnly<Game.Areas.District>(),ComponentType.ReadOnly<Game.Areas.Geometry>()},
                None=new[]{ComponentType.ReadOnly<Deleted>(),ComponentType.ReadOnly<Temp>()}
            });
            var sites=GetEntityQuery(new EntityQueryDesc {
                All=new[]{ComponentType.ReadOnly<Game.Buildings.Building>(),ComponentType.ReadOnly<Game.Objects.Transform>()},
                Any=new[]{ComponentType.ReadOnly<Game.Buildings.Park>(),ComponentType.ReadOnly<Game.Buildings.TransportStation>(),
                    ComponentType.ReadOnly<Site.PublicTransportStation>(),
                    ComponentType.ReadOnly<Site.Hospital>(),ComponentType.ReadOnly<Site.School>(),
                    ComponentType.ReadOnly<Site.PoliceStation>(),ComponentType.ReadOnly<Site.FireStation>(),
                    ComponentType.ReadOnly<Site.Signature>(),ComponentType.ReadOnly<Site.PostFacility>(),
                    ComponentType.ReadOnly<Site.ParkingFacility>()},
                None=new[]{ComponentType.ReadOnly<Deleted>(),ComponentType.ReadOnly<Temp>()}
            });
            var buildings=GetEntityQuery(new EntityQueryDesc {
                All=new[]{ComponentType.ReadOnly<Site.Building>(),ComponentType.ReadOnly<Transform>(),ComponentType.ReadOnly<PrefabRef>()},
                None=new[]{ComponentType.ReadOnly<Deleted>(),ComponentType.ReadOnly<Temp>()}
            });
            network.SetMapLayers(areas,sites,buildings);
        }
    }

    internal sealed partial class Network
    {
        EntityQuery districts,landmarks,buildings;
        internal float[] MapLimits;
        internal readonly List<object> MapPlaces=new List<object>(260);
        readonly Dictionary<int,Entity> namedSites=new Dictionary<int,Entity>();
        internal void SetMapLayers(EntityQuery areas,EntityQuery sites,EntityQuery buildingQuery)
        {
            districts=areas;landmarks=sites;buildings=buildingQuery;
        }

        bool IsFootpath(Entity edge)
        {
            if(EM.HasComponent<Owner>(edge)||!EM.HasBuffer<SubLane>(edge))return false;
            var lanes=EM.GetBuffer<SubLane>(edge,true);
            for(int j=0;j<lanes.Length;j++){
                var lane=lanes[j].m_SubLane;
                if(!EM.HasComponent<Game.Net.PedestrianLane>(lane))continue;
                var flags=EM.GetComponentData<Game.Net.PedestrianLane>(lane).m_Flags;
                if((flags & (PedestrianLaneFlags.SideConnection|PedestrianLaneFlags.OnWater))==0)return true;
            }
            return false;
        }

        string SiteKind(Entity e)
        {
            if(EM.HasComponent<Site.TransportStation>(e)){
                var station=EM.GetComponentData<Site.TransportStation>(e);
                return station.m_AircraftRefuelTypes!=0?"airport":"station";
            }
            if(EM.HasComponent<Site.PublicTransportStation>(e))return "station";
            if(EM.HasComponent<Site.Park>(e))return "park";
            if(EM.HasComponent<Site.Hospital>(e))return "hospital";
            if(EM.HasComponent<Site.School>(e))return "school";
            if(EM.HasComponent<Site.PoliceStation>(e))return "police";
            if(EM.HasComponent<Site.FireStation>(e))return "fire";
            if(EM.HasComponent<Site.PostFacility>(e))return "post";
            if(EM.HasComponent<Site.ParkingFacility>(e))return "parking";
            if(EM.HasComponent<Site.CommercialProperty>(e))return "shop";
            return "landmark";
        }

        float[] Lot(Entity e,Transform transform)
        {
            if(!EM.HasComponent<PrefabRef>(e))return null;
            var prefab=EM.GetComponentData<PrefabRef>(e).m_Prefab;
            if(!Valid(prefab)||!EM.HasComponent<BuildingData>(prefab))return null;
            var size=EM.GetComponentData<BuildingData>(prefab).m_LotSize;
            if(!math.all(size>0)||!math.all(size<=180))return null;
            var a=math.rotate(transform.m_Rotation,new float3(size.x*4,0,0));
            var b=math.rotate(transform.m_Rotation,new float3(0,0,size.y*4));
            return new[]{Round(a.x),Round(a.z),Round(b.x),Round(b.z)};
        }

        internal void CollectPlaces(float2 center,float2 half,float scale,bool keepNames=false)
        {
            if(!keepNames)namedSites.Clear();
            MapPlaces.Clear();
            using(var areas=districts.ToEntityArray(Allocator.TempJob)){
                foreach(var e in areas){
                    var point=EM.GetComponentData<Game.Areas.Geometry>(e).m_CenterPosition.xz;
                    if(!math.all(math.isfinite(point))||math.any(math.abs(point-center)>half))continue;
                    string name=Label(e,"");
                    if(name.Length>0)MapPlaces.Add(new {name,x=Round(point.x),z=Round(point.y),kind="district"});
                    if(MapPlaces.Count>=48)break;
                }
            }
            var nearby=new List<(Entity site,float score,string kind)>();
            using(var sites=landmarks.ToEntityArray(Allocator.TempJob))
            using(var transforms=landmarks.ToComponentDataArray<Transform>(Allocator.TempJob)){
                for(int i=0;i<sites.Length;i++){
                    var point=transforms[i].m_Position.xz;
                    if(!math.all(math.isfinite(point)) || math.any(math.abs(point-center)>half))continue;
                    var e=sites[i];
                    string kind=SiteKind(e);
                    float penalty=kind=="station" || kind=="airport"?0:kind=="park"?.08f:kind=="parking"?.54f:.2f;
                    nearby.Add((e,math.lengthsq((point-center)/half)+penalty,kind));
                }
            }
            nearby.Sort((a,b)=>a.score.CompareTo(b.score));
            for(int i=0;i<nearby.Count;i++){
                // Stations at the edge of the city should not disappear
                // because the centre is full of shops, schools and parks.
                if(i>=(scale>0?220:128)&&nearby[i].kind!="station")continue;
                var e=nearby[i].site;
                var transform=EM.GetComponentData<Transform>(e);
                var p=transform.m_Position;
                string name=Label(e,"");
                namedSites[e.Index]=e;
                string type=nearby[i].kind=="station"?StationMode(e):null;
                MapPlaces.Add(new {id=e.Index,name,x=Round(p.x),z=Round(p.z),kind=nearby[i].kind,type,lot=Lot(e,transform)});
            }
        }

        // Cache the city positions once, then only fetch prefab and property
        // records at street scale. No addresses or household data are queried.
        struct Location
        {
            public Entity Entity;
            public float2 Point;
        }
        Location[] sites;
        int siteFrame=-1;
        void ClearMapSites(){sites=null;siteFrame=-1;namedSites.Clear();MapLimits=null;}
        void UpdateSites()
        {
            if(sites!=null && siteFrame==snapshotFrame)return;
            using(var entities=buildings.ToEntityArray(Allocator.TempJob))
            using(var positions=buildings.ToComponentDataArray<Transform>(Allocator.TempJob)){
                sites=new Location[entities.Length];
                for(int i=0;i<sites.Length;i++)
                    sites[i]=new Location{Entity=entities[i],Point=positions[i].m_Position.xz};
            }
            siteFrame=snapshotFrame;
        }

        // The UI consumes the rest of a large view a page at a time.
        // Retain only identities for the unprocessed lots. Fetch their
        // footprints on demand, never by rebuilding the city every frame.
        readonly List<(Bezier4x3 curve,int weight)> remainingRoads=new List<(Bezier4x3,int)>();
        readonly List<Entity> remainingLots=new List<Entity>();
        int nextRoad,nextLot;
        internal bool MoreGeometry=>nextRoad<remainingRoads.Count||nextLot<remainingLots.Count;
        internal void ClearGeometry()
        {
            nextRoad=nextLot=0;
            remainingRoads.Clear();remainingLots.Clear();
        }
        void AppendLot(Entity e,List<float[]> lots)
        {
            if(!Valid(e)||!EM.HasComponent<Transform>(e))return;
            var tr=EM.GetComponentData<Transform>(e);
            var box=Lot(e,tr);
            if(box==null)return;
            int kind=EM.HasComponent<Site.CommercialProperty>(e)?1:EM.HasComponent<Site.IndustrialProperty>(e)?2:
                EM.HasComponent<Site.OfficeProperty>(e)?3:0;
            lots.Add(new[]{Round(tr.m_Position.x),Round(tr.m_Position.z),box[0],box[1],box[2],box[3],(float)kind,(float)e.Index});
        }
        internal void GeometryPage(out List<float[]> streets,out List<float[]> lots)
        {
            streets=new List<float[]>();lots=new List<float[]>();
            int budget=1800;
            while(nextRoad<remainingRoads.Count && budget>0){
                var item=remainingRoads[nextRoad++];var c=item.curve;
                streets.Add(new[]{Round(c.a.x),Round(c.a.z),Round(c.b.x),Round(c.b.z),
                    Round(c.c.x),Round(c.c.z),Round(c.d.x),Round(c.d.z),(float)item.weight});
                budget--;
            }
            while(nextLot<remainingLots.Count && budget>0){
                AppendLot(remainingLots[nextLot++],lots);budget--;
            }
        }

        // A small coverage grid distinguishes built-up neighbourhoods from
        // open ground. Individual lots are available at every map scale.
        internal float[] MapLand(float2 center,float2 half,float scale,out List<float[]> lots,bool includeLots=true)
        {
            UpdateSites();
            lots=new List<float[]>();
            float cell=math.max(38,math.max(half.x/130,half.y/100));
            int2 size=(int2)math.ceil(half*2/cell)+4;
            float2 start=center-half-2*cell;
            var grid=new bool[size.x*size.y];
            int initial=scale>=.155f?1600:640;
            foreach(var site in sites){
                if(!math.all(math.isfinite(site.Point)) || math.any(math.abs(site.Point-center)>half+cell))continue;
                int2 p=(int2)math.floor((site.Point-start)/cell);
                int slot=p.y*size.x+p.x;
                if(p.x<1 || p.x>=size.x-1 || p.y<1 || p.y>=size.y-1)continue;
                grid[slot]=grid[slot+1]=grid[slot-1]=grid[slot+size.x]=grid[slot-size.x]=true;
                if(includeLots&&!namedSites.ContainsKey(site.Entity.Index)){
                    if(initial>0){AppendLot(site.Entity,lots);initial--;}
                    else remainingLots.Add(site.Entity);
                }
            }
            // Suppress isolated, diamond-shaped noise from lone utilities
            // at city scale. Do not erase genuine small lots at close zoom.
            if(scale<.155f){
                var density=new int[grid.Length];
                for(int row=1;row<size.y-1;row++)for(int col=1;col<size.x-1;col++){
                    int p=row*size.x+col;
                    if(grid[p])for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)density[p+dy*size.x+dx]++;
                }
                for(int p=0;p<grid.Length;p++)grid[p]=density[p]>=6;
            }
            var runs=new List<float>{cell};
            for(int row=0;row<size.y;row++){
                int left=-1;
                for(int col=0;col<=size.x;col++){
                    if(col<size.x && grid[row*size.x+col]){if(left<0)left=col;}
                    else if(left>=0){
                        runs.Add(Round(start.x+left*cell));runs.Add(Round(start.y+row*cell));runs.Add(col-left);
                        left=-1;
                    }
                }
            }
            return runs.ToArray();
        }

        internal Pin MapPin(float2 point,int site)
        {
            if(site<0 && Transit.ById.TryGetValue(-site,out var stop) && Valid(stop.Waypoint))
                return new Pin{Position=stop.Point,Stop=stop.Waypoint,Name=stop.Name};
            if(site>0)return MapBuilding(point,site);
            if(site<0)return null;
            // Resolve surface elevation on the actual street. A fixed y of zero
            // can put a pin below a bridge or well beneath a hillside.
            float best=160;
            Pin result=null;
            foreach(var road in roads){
                if(math.any(point<road.Min-best)||math.any(point>road.Max+best) ||
                    !Valid(road.Edge)||!EM.HasComponent<Game.Net.Road>(road.Edge))continue;
                float distance=MathUtils.Distance(road.Curve.xz,point,out float t);
                if(!(distance<best))continue;
                best=distance;
                result=new Pin{Edge=road.Edge,Position=MathUtils.Position(road.Curve,math.saturate(t))};
            }
            return result;
        }
    }
}
