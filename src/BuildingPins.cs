using Colossal.Mathematics;
using Game.Buildings;
using Game.Net;
using Game.Pathfind;
using PrefabRef=Game.Prefabs.PrefabRef;
using Unity.Entities;
using Unity.Mathematics;
using Building=Game.Buildings.Building;
using BuildingData=Game.Prefabs.BuildingData;
using Curve=Game.Net.Curve;
using SubLane=Game.Net.SubLane;
using Transform=Game.Objects.Transform;

namespace CityDirections
{
    internal sealed partial class Network
    {
        internal bool IsStation(Entity e)=>Valid(e)&&
            (EM.HasComponent<PublicTransportStation>(e)||EM.HasComponent<TransportStation>(e));

        // Buildings can be hit through a tenant, an extension, a child
        // mesh or the station's own platform. Keep the full versioned entity.
        internal Entity BuildingOwner(Entity hit)
        {
            Entity found=Entity.Null;
            for(int i=0;i<8&&Valid(hit);i++){
                if(EM.HasComponent<Building>(hit)&&EM.HasComponent<Transform>(hit)){
                    if(IsStation(hit))return hit;
                    if(found==Entity.Null)found=hit;
                }
                var next=Entity.Null;
                if(EM.HasComponent<PropertyRenter>(hit))next=EM.GetComponentData<PropertyRenter>(hit).m_Property;
                if(!Valid(next))next=Parent(hit);
                if(!Valid(next)&&EM.HasComponent<Game.Objects.Attached>(hit))
                    next=EM.GetComponentData<Game.Objects.Attached>(hit).m_Parent;
                if(next==hit)break;
                hit=next;
            }
            return found;
        }

        internal Pin BuildingPin(Entity site,bool includeName=true)
        {
            if(!Valid(site)||!EM.HasComponent<Building>(site)||!EM.HasComponent<Transform>(site))return null;
            var building=EM.GetComponentData<Building>(site);
            var transform=EM.GetComponentData<Transform>(site);
            float3 center=transform.m_Position,front=center;
            if(!math.all(math.isfinite(center)))return null;
            if(EM.HasComponent<PrefabRef>(site)&&Parent(building.m_RoadEdge)!=site){
                var prefab=EM.GetComponentData<PrefabRef>(site).m_Prefab;
                if(Valid(prefab)&&EM.HasComponent<BuildingData>(prefab)){
                    int depth=EM.GetComponentData<BuildingData>(prefab).m_LotSize.y;
                    if(depth>0&&depth<=180)front=BuildingUtils.CalculateFrontPosition(transform,depth);
                }
            }
            if(!math.all(math.isfinite(front)))front=center;
            var pin=new Pin{Site=site,Kind=IsStation(site)?"station":"building",Center=center,Front=front,
                Position=front,Name=includeName?BuildingName(site,building):""};
            var edge=building.m_RoadEdge;
            if(Valid(edge)&&EM.HasComponent<Curve>(edge)&&math.isfinite(building.m_CurvePosition)){
                var c=EM.GetComponentData<Curve>(edge).m_Bezier;
                var access=MathUtils.Position(c,math.saturate(building.m_CurvePosition));
                if(math.all(math.isfinite(access))){pin.Edge=edge;pin.Position=access;}
            }
            return pin;
        }

        Targets ResolveBuilding(Pin input,int mode,NativePathfindData graph,bool includeName=true)
        {
            // Re-read the frontage when the mode changes or a road is rebuilt.
            // Never silently turn a demolished building into a road pin.
            var pin=BuildingPin(input.Site,includeName);
            if(pin==null)return null;
            pin.ExactEntrance=input.ExactEntrance;
            if(pin.Edge!=Entity.Null){
                var street=OnEdge(pin.Edge,pin,mode,graph,false,default);
                if(street!=null)return street;
            }
            if(VehicleMode(mode))return null;
            // Standalone stations and pedestrian campuses can use their
            // own public lanes without a conventional street connection.
            if(EM.HasBuffer<SubLane>(pin.Site)){
                var lanes=EM.GetBuffer<SubLane>(pin.Site,true);
                float best=float.MaxValue;
                var access=new Targets{Pin=pin};
                foreach(var sub in lanes){
                    var lane=sub.m_SubLane;
                    if(!Eligible(lane,mode,graph))continue;
                    var c=EM.GetComponentData<Curve>(lane).m_Bezier;
                    float gap=MathUtils.Distance(c,pin.Front,out float t);
                    if(!(gap<best)||!math.isfinite(t))continue;
                    best=gap;
                    t=math.clamp(t,.002f,.998f);
                    access.Lanes.Clear();
                    access.Lanes.Add(new PathTarget(pin.Site,lane,t,0));
                    pin.Position=MathUtils.Position(c,t);
                }
                if(access.Lanes.Count>0)return access;
            }
            if(pin.Kind!="station"||pin.ExactEntrance)return null;
            Transit.Refresh();
            Targets platform=null;
            float closest=float.MaxValue;
            foreach(var service in Transit.Ordered)foreach(var call in service.Calls){
                if(!call.Available||!service.Info.active||BuildingOwner(call.Place)!=pin.Site)continue;
                float gap=math.distancesq(call.Point,pin.Front);
                if(!(gap<closest))continue;
                var option=Transit.Access(new Pin{Stop=call.Waypoint,Name=pin.Name},graph);
                if(option==null)continue;
                closest=gap;
                platform=option;
            }
            if(platform!=null){
                pin.Position=platform.Pin.Position;
                pin.Stop=platform.Pin.Stop;
                platform.Pin=pin;
            }
            return platform;
        }

        // The ray can hit terrain between the walls and lot boundary.
        // Only the explicit building picker needs a fallback footprint test.
        Entity LotAt(float2 point)
        {
            if(!math.all(math.isfinite(point)))return Entity.Null;
            UpdateSites();
            Entity pick=Entity.Null;
            float best=float.MaxValue;
            foreach(var candidate in sites){
                float d=math.distancesq(point,candidate.Point);
                if(!(d<best)||d>1040400)continue;
                var e=candidate.Entity;
                if(!Valid(e)||!EM.HasComponent<Transform>(e)||!EM.HasComponent<PrefabRef>(e))continue;
                var p=EM.GetComponentData<PrefabRef>(e).m_Prefab;
                if(!Valid(p)||!EM.HasComponent<BuildingData>(p))continue;
                var tr=EM.GetComponentData<Transform>(e);
                var size=EM.GetComponentData<BuildingData>(p).m_LotSize;
                var delta=point-tr.m_Position.xz;
                var local=math.rotate(math.inverse(tr.m_Rotation),new float3(delta.x,0,delta.y));
                if(math.all(size>0)&&math.all(size<=180)&&math.all(math.abs(local.xz)<=(float2)size*4)){
                    pick=e;best=d;
                }
            }
            return pick;
        }

        // The map transmits only a lot id and the center it drew. Resolve the
        // address for this one click and reject stale or reused entity ids.
        internal Pin MapBuilding(float2 point,int id)
        {
            if(id<=0||!math.all(math.isfinite(point)))return null;
            if(!namedSites.TryGetValue(id,out var entity)&&sites!=null){
                foreach(var site in sites)if(site.Entity.Index==id){entity=site.Entity;break;}
            }
            if(!Valid(entity)||!EM.HasComponent<Transform>(entity))return null;
            if(math.distancesq(point,EM.GetComponentData<Transform>(entity).m_Position.xz)>.25f)return null;
            return BuildingPin(entity);
        }
    }
}
