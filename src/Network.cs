using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.UI;
using CarTypes = Game.Vehicles.CarTypes;
using CarLane = Game.Net.CarLane;
using PedestrianLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Edge = Game.Net.Edge;
using Lane = Game.Net.Lane;
using NetCurve = Game.Net.Curve;
using Road = Game.Net.Road;

namespace CityDirections
{
    internal sealed class Pin
    {
        public Entity Edge, Stop, Site;
        public bool ExactStop,ExactEntrance;
        public float3 Position, Center, Front;
        public string Name, Kind;
        public float3 Marker=>Site!=Entity.Null?Center:Position;
    }

    internal sealed class Targets
    {
        public Pin Pin;
        public List<PathTarget> Lanes = new List<PathTarget>();
    }

    // Only the game's main thread reads entities. The inexpensive flat index is
    // refreshed for each new search, never rebuilt on every rendered frame.
    internal sealed partial class Network
    {
        internal readonly EntityManager EM;
        readonly Game.Simulation.TimeSystem timeSystem;
        internal float DayFraction=>timeSystem.normalizedTime;
        public readonly TransitData Transit;
        readonly EntityQuery query;
        readonly NameSystem names;
        readonly Dictionary<Entity,string> labels = new Dictionary<Entity,string>();
        RoadShape[] roads = Array.Empty<RoadShape>();
        int snapshotFrame = -1;

        struct RoadShape
        {
            public Entity Edge;
            public Bezier4x3 Curve;
            public float2 Min, Max;
        }

        public Network(EntityManager em, EntityQuery query, NameSystem names, EntityQuery lineQuery, Game.Simulation.TimeSystem time)
        {
            EM = em;
            timeSystem=time;
            this.query = query;
            this.names = names;
            Transit = new TransitData(this,lineQuery,time);
        }
        public void Reset()
        {
            roads = Array.Empty<RoadShape>();
            snapshotFrame = -1;
            trafficCache.Clear();
            labels.Clear();
            MapPlaces.Clear();
            ClearMapSites();
            Transit.Clear();
        }
        public void Refresh()
        {
            if (snapshotFrame == UnityEngine.Time.frameCount) return;
            trafficCache.Clear();
            labels.Clear();
            using (var entities = query.ToEntityArray(Allocator.TempJob))
            using (var curves = query.ToComponentDataArray<NetCurve>(Allocator.TempJob)) {
                roads = new RoadShape[entities.Length];
                var low=new float2(float.MaxValue);var high=-low;
                for (int i = 0; i < roads.Length; i++) {
                    var c = curves[i].m_Bezier;
                    roads[i] = new RoadShape {
                        Edge = entities[i], Curve = c,
                        Min = math.min(math.min(c.a.xz, c.b.xz), math.min(c.c.xz, c.d.xz)),
                        Max = math.max(math.max(c.a.xz, c.b.xz), math.max(c.c.xz, c.d.xz))
                    };
                    if(math.all(math.isfinite(roads[i].Min)) && math.all(math.isfinite(roads[i].Max))){
                        low=math.min(low,roads[i].Min);
                        high=math.max(high,roads[i].Max);
                    }
                }
                MapLimits=math.all(low<high)?new[]{low.x-500,low.y-500,high.x+500,high.y+500}:null;
            }
            snapshotFrame = UnityEngine.Time.frameCount;
        }
        public bool Valid(Entity e) => e != Entity.Null && EM.Exists(e)
            && !EM.HasComponent<Deleted>(e) && !EM.HasComponent<Game.Tools.Temp>(e);

        public Entity Parent(Entity e)
        {
            return Valid(e) && EM.HasComponent<Owner>(e) ? EM.GetComponentData<Owner>(e).m_Owner : Entity.Null;
        }
        public Entity Street(Entity edge)
        {
            if (Valid(edge) && EM.HasComponent<Aggregated>(edge)) {
                Entity aggregate = EM.GetComponentData<Aggregated>(edge).m_Aggregate;
                if (Valid(aggregate)) return aggregate;
            }
            return edge;
        }
        internal void RefreshNames()=>labels.Clear();

        public string Label(Entity entity, string fallback)
        {
            if (!Valid(entity)) return fallback;
            if (!labels.TryGetValue(entity, out string label)) {
                try {
                    if (names.TryGetCustomName(entity, out string custom) && !string.IsNullOrWhiteSpace(custom)) label = custom.Trim();
                    else if (EM.HasComponent<Game.Routes.TransportLine>(entity)) label = ServiceName(entity);
                    else label = names.GetRenderedLabelName(entity);
                    if (label != null && label.StartsWith("Assets.NAME[",StringComparison.Ordinal)) label = "";
                }
                catch (Exception) { label = null; }
                if (labels.Count > 6000) labels.Clear();
                labels[entity] = label ?? "";
            }
            return string.IsNullOrWhiteSpace(label) ? fallback : label;
        }

        // A line can be renamed without its path or entity changing. Refresh
        // just its name instead of rebuilding the street and building index.
        public string CurrentLineName(Entity line,string fallback)
        {
            labels.Remove(line);
            return Label(line,fallback);
        }

        string ServiceName(Entity line)
        {
            string kind = "Line";
            if (EM.HasComponent<PrefabRef>(line)) {
                Entity prefab = EM.GetComponentData<PrefabRef>(line).m_Prefab;
                if (Valid(prefab) && EM.HasComponent<TransportLineData>(prefab))
                    kind = EM.GetComponentData<TransportLineData>(prefab).m_TransportType.ToString();
            }
            kind=GeneratedNames.Text(kind);
            return EM.HasComponent<Game.Routes.RouteNumber>(line) ?
                kind + " " + EM.GetComponentData<Game.Routes.RouteNumber>(line).m_Number : kind;
        }

        public bool Address(Entity entity, out string street, out int number)
        {
            street = "";
            number = 0;
            if (!Valid(entity) || !EM.HasComponent<Building>(entity)) return false;
            var b = EM.GetComponentData<Building>(entity);
            if (!Valid(b.m_RoadEdge) || !BuildingUtils.GetAddress(EM, entity, b.m_RoadEdge,
                b.m_CurvePosition, out var road, out number) || number <= 0) return false;
            street = Label(road, "");
            return street.Length > 0;
        }

        string BuildingName(Entity entity, Building building)
        {
            if (names.TryGetCustomName(entity, out string custom) && !string.IsNullOrWhiteSpace(custom)) return custom;
            if(IsStation(entity)){
                var station=Label(entity,GeneratedNames.Text("Transport station"));
                string access=Label(Street(building.m_RoadEdge),"");
                if(access.Length>0&&station.IndexOf(access,StringComparison.OrdinalIgnoreCase)<0)
                    return station+" · "+access;
                return station;
            }
            if(!EM.HasComponent<ResidentialProperty>(entity)){
                var label=Label(entity,"");
                if(!string.IsNullOrWhiteSpace(label))return label;
            }
            if (Address(entity,out var street,out var number)) return number + " " + street;
            return Label(entity,Label(Street(building.m_RoadEdge),GeneratedNames.Text("Building")));
        }

        public string DestinationName(Entity target)
        {
            const string fallback = "End of current path";
            if (!Valid(target)) return fallback;
            if (EM.HasComponent<PropertyRenter>(target)) {
                var property = EM.GetComponentData<PropertyRenter>(target).m_Property;
                if (Valid(property)) target = property;
            }
            if (EM.HasComponent<Building>(target)) {
                var b = EM.GetComponentData<Building>(target);
                if (Valid(b.m_RoadEdge)) return BuildingName(target, b);
            }
            return Label(target, fallback);
        }

        public string StopName(Entity waypoint)
        {
            if (!Valid(waypoint) || !EM.HasComponent<Game.Routes.Connected>(waypoint)) return "";
            Entity stop=EM.GetComponentData<Game.Routes.Connected>(waypoint).m_Connected;
            if (!Valid(stop)) return "";
            Entity e=stop;
            for (int i=0;i<4 && Valid(e);i++) {
                if (names.TryGetCustomName(e,out string custom) && !string.IsNullOrWhiteSpace(custom)) return custom;
                if (EM.HasComponent<Building>(e)) {
                    var building=EM.GetComponentData<Building>(e);
                    if (Valid(building.m_RoadEdge)) {
                        var name=Label(Street(building.m_RoadEdge),"");
                        if (name.Length>0) return name;
                    }
                    return Label(e,"");
                }
                if (EM.HasComponent<Game.Objects.Attached>(e)) {
                    Entity road=EM.GetComponentData<Game.Objects.Attached>(e).m_Parent;
                    if (Valid(road) && EM.HasComponent<Road>(road)) return Label(Street(road),"");
                }
                e=Parent(e);
            }
            return Label(stop,"");
        }

        public Pin At(Entity entity,float3 point,int filter=0)
        {
            if(filter!=2){
                var site=BuildingOwner(entity);
                if(site==Entity.Null&&filter==1)site=LotAt(point.xz);
                if(site!=Entity.Null)return BuildingPin(site);
                if(filter==1)return null;
            }
            for(int level=0;level<4&&Valid(entity);level++){
                if(EM.HasComponent<Edge>(entity)&&EM.HasComponent<NetCurve>(entity)){
                    var c=EM.GetComponentData<NetCurve>(entity).m_Bezier;
                    MathUtils.Distance(c,point,out float t);
                    return new Pin{Position=MathUtils.Position(c,math.saturate(t)),Edge=entity};
                }
                entity=Parent(entity);
            }
            return new Pin{Position=point};
        }

        static bool VehicleMode(int mode) => mode == RouteLogic.Drive || mode == RouteLogic.Cycle;

        bool Eligible(Entity entity, int mode, NativePathfindData graph)
        {
            if (!Valid(entity) || !EM.HasComponent<NetCurve>(entity) || !EM.HasComponent<Lane>(entity)) return false;
            bool cycle = mode == RouteLogic.Cycle;
            if (EM.HasComponent<CarLane>(entity) && VehicleMode(mode)) {
                var car = EM.GetComponentData<CarLane>(entity);
                var avoid = CarLaneFlags.Runway | CarLaneFlags.Forbidden | CarLaneFlags.SideConnection;
                if (cycle) avoid |= CarLaneFlags.ForbidBicycles;
                else avoid |= CarLaneFlags.PublicOnly;
                if ((car.m_Flags & avoid) != 0) return false;
                if (EM.HasComponent<PrefabRef>(entity)) {
                    Entity prefab = EM.GetComponentData<PrefabRef>(entity).m_Prefab;
                    if (EM.HasComponent<CarLaneData>(prefab)) {
                        var data = EM.GetComponentData<CarLaneData>(prefab);
                        if ((data.m_RoadTypes & (RoadTypes.Car | RoadTypes.Bicycle)) == 0) return false;
                        if (!cycle && ((data.m_RoadTypes & RoadTypes.Car) == 0 ||
                            (data.m_RestrictedCarTypes & CarTypes.PersonalCar) != 0)) return false;
                    }
                }
            } else if (mode != RouteLogic.Drive && EM.HasComponent<PedestrianLane>(entity)) {
                var f = EM.GetComponentData<PedestrianLane>(entity).m_Flags;
                if ((f & (PedestrianLaneFlags.SideConnection | PedestrianLaneFlags.OnWater)) != 0) return false;
                if (cycle && (f & PedestrianLaneFlags.AllowBicycle) == 0) return false;
            } else return false;
            if (!graph.GetEdge(entity, out EdgeID edge)) return false;
            var read = graph.GetReadOnlyData();
            var spec = read.GetEdge(edge).m_Specification;
            PathMethod methods = cycle ? PathMethod.Bicycle :
                mode == RouteLogic.Drive ? PathMethod.Road | PathMethod.MediumRoad : PathMethod.Pedestrian;
            if ((spec.m_Methods & methods) == 0 ||
                (spec.m_Flags & (EdgeFlags.Forward | EdgeFlags.Backward)) == 0) return false;
            if (mode == RouteLogic.Drive && ((spec.m_RestrictedVehicles & CarTypes.PersonalCar) != 0
                || (spec.m_Rules & RuleFlags.ForbidPrivateTraffic) != 0)) return false;
            return true;
        }

        Targets OnEdge(Entity edge, Pin input, int mode, NativePathfindData graph, bool via, float2 heading)
        {
            if (!Valid(edge) || !EM.HasBuffer<SubLane>(edge) || !EM.HasComponent<NetCurve>(edge)) return null;
            if (mode == RouteLogic.Drive && !EM.HasComponent<Road>(edge)) return null;
            bool entrance=input.Site!=Entity.Null&&!VehicleMode(mode);
            var point=input.Front;
            if(!entrance){
                var curve = EM.GetComponentData<NetCurve>(edge).m_Bezier;
                MathUtils.Distance(curve, input.Position, out var edgeT);
                edgeT = math.clamp(edgeT, via ? .15f : .01f, via ? .85f : .99f);
                point = MathUtils.Position(curve, edgeT);
            }
            var lanes = EM.GetBuffer<SubLane>(edge, true);
            var result = new Targets();
            float best = float.PositiveInfinity;
            for (int i = 0; i < lanes.Length; i++) {
                Entity e = lanes[i].m_SubLane;
                if(mode==RouteLogic.Walk&&!EM.HasComponent<PedestrianLane>(e))continue;
                if (!Eligible(e, mode, graph)) continue;
                var c = EM.GetComponentData<NetCurve>(e).m_Bezier;
                float dist = MathUtils.Distance(c, entrance?input.Front:point, out float t);
                if (!math.isfinite(dist) || dist > 60 || !math.isfinite(t)) continue;
                t = math.clamp(t, .002f, .998f);
                if(entrance){
                    // Use the sidewalk on the entrance side of a divided road.
                    if(dist>=best)continue;
                    best=dist;
                    result.Lanes.Clear();
                    point=MathUtils.Position(c,t);
                }
                var target = new PathTarget(input.Site!=Entity.Null?input.Site:edge, e, t, 0f);
                // Force both halves of an alternate through exactly the same
                // point on exactly the same lane. Do not teleport across medians.
                if (via) {
                    var tangent = math.normalizesafe(MathUtils.Tangent(c, t).xz);
                    float score = dist - 35 * math.dot(heading, tangent);
                    if (score >= best) continue;
                    best = score;
                    result.Lanes.Clear();
                }
                result.Lanes.Add(target);
            }
            if (result.Lanes.Count == 0) return null;
            result.Pin = new Pin {
                ExactEntrance=input.ExactEntrance,
                Edge = edge, Position = point, Site=input.Site, Center=input.Center, Front=input.Front, Kind=input.Kind,
                Name = input.Name ?? Label(Street(edge), GeneratedNames.Text(VehicleMode(mode) ? "Road pin" : "Path pin"))
            };
            return result;
        }

        public Targets Resolve(Pin input, int mode, NativePathfindData graph,
            HashSet<int> excluded = null, float2 heading = default, float radius = 105)
        {
            bool via = excluded != null;
            if(input==null)return null;
            if(!via&&input.Site!=Entity.Null)return ResolveBuilding(input,mode,graph);
            // A deliberate platform choice must not migrate to the opposite
            // side of a fence when its access is no longer present.
            if(!via && input.ExactStop && (mode==RouteLogic.Walk || mode==RouteLogic.Transit))
                return Transit.Access(input,graph);
            if (!via && Valid(input.Stop) && (mode == RouteLogic.Transit || mode == RouteLogic.Walk)) {
                var access=Transit.Access(input, graph);
                if(access!=null)return access;
            }
            if (!via && Valid(input.Edge)) {
                var exact = OnEdge(input.Edge, input, mode, graph, false, default);
                if (exact != null) return exact;
                // Driving must not silently jump from a restricted street to an adjacent road.
                if (mode == RouteLogic.Drive && EM.HasComponent<Road>(input.Edge)) return null;
            }
            Targets best = null;
            float limit = radius;
            foreach (var road in roads) {
                var p = input.Position.xz;
                if (math.any(p < road.Min - limit) || math.any(p > road.Max + limit)) continue;
                if (via && excluded.Contains(road.Edge.Index)) continue;
                float distance = MathUtils.Distance(road.Curve, input.Position, out var t);
                if (!math.isfinite(distance) || distance >= limit) continue;
                if (via) {
                    var direction = math.normalizesafe(MathUtils.Tangent(road.Curve, t).xz);
                    distance += (1f - math.abs(math.dot(direction, heading))) * radius * .45f;
                    if (distance >= limit) continue;
                }
                var candidate = OnEdge(road.Edge, input, mode, graph, via, heading);
                if (candidate == null) continue;
                best = candidate;
                limit = distance;
            }
            if (best!=null && !via) best.Pin.Stop=input.Stop;
            return best;
        }

        static float2 MapHalfSize(float2 low, float2 high)
        {
            var span = math.max(high - low, new float2(15));
            float inset = math.max(span.x / 288,span.y / 112);
            float expanded = math.max(span.x / 478,span.y / 333);
            return math.max(new float2(182,91) * inset,new float2(277,202) * expanded);
        }
        // Sample the game's water surface only when an overview is built. Encode
        // contiguous runs instead of serializing one value for every sample.
        public float[] Water(Game.Simulation.WaterSystem water, float2 low, float2 high,float2? viewport=null)
        {
            var surface = water.GetSurfaceData(out var deps);
            deps.Complete();
            if (!surface.isCreated) return Array.Empty<float>();
            var half = viewport??MapHalfSize(low, high);
            var start = (low + high) * .5f - half;
            float cell = math.max(1.5f,viewport.HasValue?math.max(half.x/204,half.y/146):
                math.max(half.x / 140f,half.y / 96f));
            var size = (int2)math.ceil(half * 2 / cell);
            var runs = new List<float> { cell };
            for(int z=0; z<size.y; z++) {
                float y = start.y + z * cell;
                int left = -1;
                for(int x=0; x<=size.x; x++) {
                    var point = new float3(start.x + (x+.5f)*cell,0,y+.5f*cell);
                    if (x<size.x && Game.Simulation.WaterUtils.SampleDepth(ref surface,point) > .30f) {
                        if (left < 0) left=x;
                    } else if (left>=0) {
                        runs.Add(Round(start.x+left*cell)); runs.Add(Round(y)); runs.Add(x-left);
                        left=-1;
                    }
                }
            }
            return runs.ToArray();
        }

        public List<float[]> MapRoads(float2 low, float2 high, List<TrafficRoad> watch,float2? viewport=null,float scale=0)
        {
            var output = new List<float[]>();
            var center=(low+high)*.5f;
            var half=viewport??MapHalfSize(low,high);
            CollectPlaces(center,half,scale);
            var inside=new List<(int index,float score,int weight)>();
            var widths=new Dictionary<Entity,int>();
            for (int i=0;i<roads.Length;i++){
                var r=roads[i];
                if(math.any(r.Max<center-half)||math.any(r.Min>center+half)||!Valid(r.Edge))continue;
                bool street=EM.HasComponent<Road>(r.Edge);
                int weight=street?0:3;
                if(!street && !EM.HasComponent<Game.Net.TrainTrack>(r.Edge)){
                    if(!viewport.HasValue || !IsFootpath(r.Edge))continue;
                    weight=5;
                }
                if(street&&EM.HasComponent<PrefabRef>(r.Edge)){
                    var prefab=EM.GetComponentData<PrefabRef>(r.Edge).m_Prefab;
                    if(!widths.TryGetValue(prefab,out weight)){
                        float meters=Valid(prefab)&&EM.HasComponent<NetGeometryData>(prefab)
                            ?EM.GetComponentData<NetGeometryData>(prefab).m_DefaultWidth:16;
                        bool highway=Valid(prefab)&&EM.HasComponent<RoadData>(prefab) &&
                            (EM.GetComponentData<RoadData>(prefab).m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules)!=0;
                        widths[prefab]=weight=highway?4:meters>=28?2:meters>=20?1:0;
                    }
                }
                var offset=(r.Min+r.Max)*.5f-center;
                float importance=weight==5?0:weight==4?2.45f:math.min(weight,2);
                inside.Add((i,importance*1.15f-math.lengthsq(offset/half),weight));
            }
            // Keep complete major corridors, add local streets closer to the
            // route, then choose a few representative real names per map cell.
            int count=Math.Min(inside.Count,viewport.HasValue?4200:2700);
            inside.Sort((a,b)=>b.score.CompareTo(a.score));
            watch.Clear();
            for(int i=0;i<inside.Count;i++){
                var item=inside[i];
                var road=roads[item.index];var c=road.Curve;
                // GeometryPage appends the remaining roads in this same order.
                // Every page can reuse a traffic index without resending geometry.
                if(item.weight!=3 && item.weight!=5)watch.Add(new TrafficRoad{Edge=road.Edge,Curve=c,Weight=item.weight,MapIndex=viewport.HasValue||i<count?i:-1});
                if(i>=count){
                    if(viewport.HasValue)remainingRoads.Add((c,item.weight));
                    continue;
                }
                output.Add(new[]{Round(c.a.x),Round(c.a.z),Round(c.b.x),Round(c.b.z),
                    Round(c.c.x),Round(c.c.z),Round(c.d.x),Round(c.d.z),(float)item.weight});
            }
            StreetNames(watch,center,half,viewport.HasValue);
            return output;
        }

        // Reuse the sorted road index at neighbourhood scale. No entity
        // enumeration, curve extraction or road sorting on a zoom-in.
        internal void StreetNames(List<TrafficRoad> streets,float2 center,float2 half,bool detail)
        {
            var namesUsed=new HashSet<Entity>();
            var cells=new HashSet<int>();
            foreach(var road in streets){
                if(cells.Count>=(detail?160:52)||namesUsed.Count>=256)break;
                var c=road.Curve;
                var p=(c.a.xz+3*c.b.xz+3*c.c.xz+c.d.xz)*.125f;
                if(math.any(math.abs(p-center)>half))continue;
                var grid=detail?new float2(12,9):new float2(6,5);
                int2 cell=(int2)math.floor((p-center+half)/half*grid);
                int key=cell.x+cell.y*32;
                if(cells.Contains(key))continue;
                if(!Valid(road.Edge))continue;
                var street=Street(road.Edge);
                if(!namesUsed.Add(street))continue;
                string name=Label(street,"");
                if(name.Length==0)continue;
                cells.Add(key);
                float2 direction=c.d.xz-c.a.xz;
                float angle=math.degrees(math.atan2(-direction.y,direction.x));
                if(angle>90)angle-=180;else if(angle< -90)angle+=180;
                MapPlaces.Add(new {name,x=Round(p.x),z=Round(p.y),kind="street",
                    angle=(int)math.round(angle),weight=road.Weight});
            }
        }
        public static float Round(float v) => math.round(v * 10) / 10;
    }
}
