using System;
using System.Collections.Generic;
using Game;
using Game.Net;
using Game.Rendering;
using Newtonsoft.Json;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Clock = UnityEngine.Time;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        void Pick(int slot)
        {
            pendingSlot = -1;
            picking = slot;
            pinTool.Traveller = slot == 2;
            if(slot<0||slot==2)pinTool.PickMode=0;
            if (slot < 0) {
                if (tools.activeTool == pinTool) tools.activeTool = defaultTool;
            } else {
                following = false;
                StopPreview(true);
                tools.activeTool = pinTool;
            }
            dirty = true;
        }

        void SetPin(int slot, Pin candidate)
        {
            if (slot < 0 || slot > 1 || candidate == null || !math.all(math.isfinite(candidate.Position))) return;
            if (mode == RouteLogic.Observe) LeaveObserver();
            network.Refresh();
            var graph = search.ReadGraph();
            var snap = graph.IsCreated ? network.Resolve(candidate, mode, graph) : null;
            if (snap == null) {
                notice = candidate.Site!=Entity.Null?(mode==RouteLogic.Drive?"This building has no public road access. Choose a nearby street.":
                    mode==RouteLogic.Cycle?"No cycle access at this building. Choose a nearby path.":
                    "No walkable entrance here. Choose a nearby path or platform."):
                    mode == RouteLogic.Drive ? "No drivable street here. Pick a nearby public road." :
                    mode == RouteLogic.Cycle ? "Pick a street or path open to bicycles." :
                    "Pick a sidewalk or a pedestrian path.";
                dirty = true;
                return;
            }
            pins[slot] = snap.Pin;
            notice = "";
            if (pins[1 - slot] == null) Pick(1 - slot);
            else { Pick(-1); Recalculate(); }
        }

        void Recalculate()
        {
            CloseEditor();
            ClearConnections();
            InvalidateTransitPanel();
            StopPreview(true);
            ResetComparison();
            choice = 0; notice = ""; dirty = true;
            ClearMap();
            search.Reset();
            if (pins[0] == null || pins[1] == null) { network.Refresh();return; }
            search.StartSearch(pins[0], pins[1], mode,false,transitPreferences);
            comparing = true;
            notice = search.Notice;
            nextCheck = Clock.unscaledTime + 1.5f;
        }

        // The selected mode has priority. Reuse its road index for a single
        // first-choice search per other mode, with only one outstanding at once.
        TripQuery comparison;
        readonly int[] estimates = new int[4];
        bool comparing;
        int compareIndex = -1;
        void ResetComparison()
        {
            comparing = false; compareIndex = -1;
            comparison?.Reset();
            Array.Clear(estimates, 0, estimates.Length);
        }
        partial void CheckComparison();
        void UpdateComparison()
        {
            if (mode == RouteLogic.Observe || pins[0] == null || pins[1] == null) { ResetComparison();return; }
            try {
                if (comparison.Busy && !comparison.Poll()) return;
                if (compareIndex >= 0) {
                    estimates[compareIndex] = comparison.Routes.Count > 0 ?
                        math.max(1,(int)math.round(comparison.Routes[0].Seconds)) : -1;
                    comparison.Reset();
                }
                while (++compareIndex < estimates.Length) {
                    if (mode == compareIndex) {
                        estimates[compareIndex] = Active == null ? -1 : math.max(1,(int)math.round(Active.Seconds));
                        continue;
                    }
                    comparison.StartSearch(pins[0], pins[1], compareIndex, true,transitPreferences);
                    if (comparison.Busy) return;
                    estimates[compareIndex] = -1;
                }
                comparing = false;
                dirty = true;
                CheckComparison();
            } catch (Exception ex) {
                Mod.Log.Warn("Could not compare modes: " + ex.Message);
                ResetComparison(); dirty = true;
            }
        }

        void Command(string key, int arg)
        {
            if(key=="cameraRange"){
                cityCamera.Select(arg);
                cityCamera.Update(cameras.activeCameraController as CameraController);
                if(open)dirty=true;
                return;
            }
            if (key == "open") {
                if(!open){
                    network.Refresh();
                    ResetViewport();ResetTraffic();
                }
                open = true; dirty = true;
                if (pins[0] == null && tools.activeTool == defaultTool && selected.selectedEntity == Entity.Null) Pick(0);
                return;
            }
            if (!open) return;
            dirty = true;
            if(key=="theory"){
                if(mode!=RouteLogic.Drive && mode!=RouteLogic.Transit)return;
                if(arg==0 && (search.Theoretical||search.LoadingTheory)){
                    Pick(-1);StopPreview(true);InvalidateTransitPanel();
                    choice=search.EndTheory();notice=search.Notice;UpdateMap();
                }else if(arg==1&&search.CanCompare&&!search.Theoretical){
                    Pick(-1);StopPreview(true);InvalidateTransitPanel();
                    notice="";search.BeginTheory(choice);
                }
                return;
            }
            if(search.LoadingTheory&&(key=="play"||key=="step"||key=="route"||key=="more"||key=="browse"))return;
            if(TransitCommand(key,arg))return;
            switch (key) {
                case "close": StopPreview(true); Close(); return;
                case "cancel": Pick(-1); notice = ""; break;
                case "clear":
                    StopPreview(true); Pick(-1); ClearObservation();
                    if (mode == RouteLogic.Observe) mode = RouteLogic.Drive;
                    pins[0] = pins[1] = null; Recalculate(); Pick(0); break;
                case "pick":
                    if (arg != 0 && arg != 1) return;
                    if (mode == RouteLogic.Observe) LeaveObserver();
                    notice = ""; Pick(picking == arg ? -1 : arg); break;
                case "pickMode":
                    if(picking<0||picking>1||arg<0||arg>2)return;
                    pinTool.PickMode=arg;notice="";dirty=true;break;
                case "selected":
                    if (arg < 0 || arg > 1) return;
                    if (selected.selectedEntity == Entity.Null || !network.Valid(selected.selectedEntity)) {
                        notice = "Select a building, street or vehicle in the city first."; Pick(-1); break;
                    }
                    SetPin(arg, network.At(selected.selectedEntity, selected.selectedPosition)); break;
                case "street": ChooseStreet(arg); break;
                case "swap":
                    if (mode == RouteLogic.Observe) return;
                    var swap = pins[0]; pins[0] = pins[1]; pins[1] = swap;
                    Pick(-1);
                    Recalculate();
                    if (pins[0] == null || pins[1] == null) Pick(pins[0] == null ? 0 : 1);
                    break;
                case "mode":
                    if (arg < 0 || arg > RouteLogic.Cycle) return;
                    if (mode == RouteLogic.Observe) LeaveObserver();
                    mode = arg; Recalculate(); break;
                case "route":
                    if (arg < 0 || arg >= search.Routes.Count) return;
                    StopPreview(true); Pick(-1);
                    choice = arg; focusedStop=0; nextConditions=0; break;
                case "more":
                    if(mode==RouteLogic.Observe || search.Busy || step>=0 || !search.CanExpand)return;
                    var keep=Active;
                    search.SetExpanded(arg!=0,keep);
                    if(!search.Busy){
                        choice=math.max(0,search.Routes.IndexOf(keep));
                        notice=search.Notice;
                        UpdateMap(true);
                    }
                    break;
                case "refresh":
                    ForgetStreets();
                    Pick(-1);
                    if (mode == RouteLogic.Observe) BeginObservation(watched);
                    else Recalculate();
                    break;
                case "traffic":
                    trafficLayer=math.clamp(arg,0,3);
                    showTraffic=trafficLayer!=0;
                    ResetTraffic();
                    break;
                case "fit": following = false; StopPreview(false); Fit(); break;
                case "step":
                    if (Active == null || mode == RouteLogic.Observe) return;
                    Pick(-1); SaveView();
                    step = math.clamp(arg, 0, Active.Directions.Count - 1);
                    distance = (float)Active.Directions[step].at;
                    playing = false;
                    FocusPreview(Active, true);
                    break;
                case "play":
                    if (Active == null || mode == RouteLogic.Observe) return;
                    Pick(-1); SaveView();
                    if (step < 0 || distance >= Active.DrawLength - .1f) {
                        step = 0; distance = 0; FocusPreview(Active, true);
                    }
                    playing = !playing;
                    break;
                case "exit": StopPreview(true); break;
                case "inspect": InspectOrPick(); break;
                case "follow":
                    if (mode != RouteLogic.Observe || Active == null) return;
                    if (following) { following = false; StopPreview(true); }
                    else { Pick(-1); SaveView(); Focus(Active.Start,180); following=true; }
                    break;
            }
        }

        void ClearMap()
        {
            checkedLink=checkedRoute=0;
            roads.Clear(); water=Array.Empty<float>();
            tripRoads.Clear();
            if(!ViewingLine){ResetViewport();ResetTraffic();}
            cartography?.Update("{}");
            routeSnapshot=null;
        }
        void UpdateMap(bool keepView=false)
        {
            dirty = true;
            checkedLink=checkedRoute=0;
            routeSnapshot=null;
            var previous = new HashSet<int>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            float2 low = new float2(float.MaxValue), high = new float2(float.MinValue);
            foreach (var trip in search.Routes) {
                trip.Via = RouteLogic.Via(trip.Parts, previous, names);
                names.Add(trip.Via);
                foreach (var part in trip.Parts) previous.Add(part.Street);
                low = math.min(low, trip.Low);
                high = math.max(high, trip.High);
            }
            // The provisional route still renders immediately. Wait for the
            // alternative paths before sampling the complete map extent once.
            if(search.Busy)return;
            water = Array.Empty<float>();
            if (search.Routes.Count > 0) {
                roads = network.MapRoads(low, high,tripRoads);
                if(!ViewingLine){ResetViewport(keepView);ResetTraffic();}
                if (!waterUnavailable) {
                    try { water = network.Water(waterSystem,low,high); }
                    catch(Exception ex) {
                        waterUnavailable=true;
                        Mod.Log.Warn("Water unavailable in the overview: " + ex.Message);
                    }
                }
                cartography.Update(JsonConvert.SerializeObject(new { roads,water,places=network.MapPlaces }));
            } else ClearMap();
        }

        IGameCameraController savedController;
        Vector3 savedPivot, savedRotation;
        float savedZoom;
        void SaveView()
        {
            var ctrl = cameras.activeCameraController;
            if (savedController != null || ctrl == null || ctrl is Game.OrbitCameraController) return;
            savedController = ctrl; savedPivot = ctrl.pivot; savedZoom = ctrl.zoom; savedRotation = ctrl.rotation;
        }
        void StopPreview(bool restore)
        {
            playing = false; step = -1; distance = 0;
            var original = savedController;
            savedController = null;
            if (restore && original != null && original == cameras.activeCameraController) {
                original.pivot = savedPivot; original.zoom = savedZoom; original.rotation = savedRotation;
            }
            dirty = true;
        }
        void Focus(float3 position, float zoom)
        {
            var ctrl = cameras.activeCameraController;
            if (ctrl == null || ctrl is Game.OrbitCameraController || !math.all(math.isfinite(position))) return;
            ctrl.pivot = position;
            if (zoom > 0) ctrl.zoom = math.clamp(zoom, 40, ctrl is CameraController camera?camera.zoomRange.max:9500);
        }
        void FocusPreview(Itinerary route, bool snap)
        {
            var here = route.PointAt(distance);
            // Look along the incoming road when inspecting a manoeuvre. While
            // travelling, ease through turns and avoid rotating on tiny lane changes.
            var before = route.PointAt(distance - (snap ? 30 : 12));
            var ahead = route.PointAt(distance + (snap && distance > 2 ? 0 : 38));
            var heading = ahead.xz - before.xz;
            var ctrl = cameras.activeCameraController;
            if (ctrl is Game.CameraController && math.lengthsq(heading) > .1f) {
                var rot = ctrl.rotation;
                float bearing = math.degrees(math.atan2(heading.x, heading.y));
                rot.x = 51;
                rot.y = snap ? bearing : Mathf.MoveTowardsAngle(rot.y, bearing, 105f * math.min(.1f, Clock.unscaledDeltaTime));
                ctrl.rotation = rot;
            }
            Focus(math.lerp(here, ahead, .27f), 185f);
        }
        void Fit()
        {
            var route = Active;
            if (route == null) return;
            var low = route.Low; var high = route.High;
            foreach (var other in search.Routes) {
                low = math.min(low, other.Low); high = math.max(high, other.High);
            }
            Frame(route,low,high);
        }
        void Frame(Itinerary route,float2 low,float2 high)
        {
            var center = (low + high) * .5f;
            var extent = high - low;
            float span = math.length(extent);
            var ctrl = cameras.activeCameraController;
            var camera = cameras.activeCamera;
            if (ctrl is Game.CameraController && camera != null) {
                var rot = ctrl.rotation;
                rot.x = math.max(rot.x, 65);
                ctrl.rotation = rot;
                float angle = math.radians(rot.y);
                var right = new float2(math.cos(angle), -math.sin(angle));
                float width = math.dot(math.abs(right), extent);
                float depth = math.dot(math.abs(right.yx), extent);
                float aspect = math.max(1f, camera.aspect);
                float fov = math.tan(math.radians(math.clamp(camera.fieldOfView, 25, 85)) * .5f);
                // Reserve room for the panel on the left and the HUD below.
                span = math.max(width / (aspect * .66f), depth / .72f) / (2 * fov) + depth * .22f;
                center -= right * (.18f * aspect * fov * span);
            }
            Focus(new float3(center.x, (route.Start.y + route.End.y) * .5f, center.y), math.max(145, span));
        }

        static float[] Ground(float3 pos) => new [] { Network.Round(pos.x), Network.Round(pos.z) };
        static float[] Project(Camera camera, float3 pos)
        {
            if (camera == null) return null;
            Vector3 p = camera.WorldToViewportPoint(pos);
            if (!math.all(math.isfinite((float3)p)) || p.z <= 0 || p.x < 0 || p.x > 1 || p.y < 0 || p.y > 1) return null;
            return new [] { math.round(p.x * 10000) / 100, math.round((1 - p.y) * 10000) / 100 };
        }

        static bool Near(float[] p, float[] q, float x, float y)
        {
            return q != null && math.abs(p[0] - q[0]) < x && math.abs(p[1] - q[1]) < y;
        }
        static readonly float[] TagOffsets = { .5f,.38f,.62f,.26f,.74f,.44f,.56f,.32f,.68f,.2f,.8f,.14f,.86f };
        float[][] ProjectTags(Camera camera, float[] a, float[] b)
        {
            if (Active == null || camera == null || step >= 0 || picking >= 0) return null;
            var routes = search.Routes;
            var used = new float[routes.Count][];
            float pad = 14 / math.max(1f, camera.aspect);
            for (int j = 0; j < routes.Count; ++j) {
                int index = (choice + j) % routes.Count;
                var route = routes[index];
                float[] fallback = null;
                foreach (float fraction in TagOffsets) {
                    var link = route.LinkAt(route.DrawLength * fraction);
                    int id = route.Parts[link].Edge;
                    bool shared = false;
                    if (routes.Count > 1) {
                        shared = id == 0;
                        foreach (var other in routes)
                            if (other != route && other.Footprint.ContainsKey(id)) shared = true;
                    }
                    if (shared && (j > 0 || fallback != null)) continue;
                    var p = Project(camera, route.PointAt(route.DrawLength * fraction));
                    if (p == null || p[0] < pad * .55f || p[0] > 100 - pad * .55f ||
                        p[1] < 7 || p[1] > 93 || Near(p,a,pad*.7f,6) || Near(p,b,pad*.7f,6)) continue;
                    bool overlap = false;
                    foreach (var q in used) if (Near(p,q,pad,5)) overlap = true;
                    if (overlap) continue;
                    fallback = p;
                    if (!shared) break;
                }
                used[index] = fallback;
            }
            return used;
        }

        Matrix4x4 lastView;
        Camera projectedBy;
        void UpdatePreview()
        {
            var trip = Active;
            if (playing && trip != null) {
                float speed = math.clamp(trip.DrawLength / 45f, 16f, 130f);
                if(trip.Journey!=null && step>=0 && step<trip.Directions.Count) {
                    var instruction=trip.Directions[step];
                    // Leave enough real time to read short transfers. A
                    // cross-city train trip can start with a 20 m walk.
                    bool onboard=instruction.kind=="board"||instruction.kind=="stop";
                    speed=math.min(speed,math.clamp((float)instruction.meters/(onboard?3.1f:2.6f),
                        onboard?9f:4f,onboard?130f:42f));
                }
                distance = math.min(trip.DrawLength, distance + math.min(.12f, Clock.unscaledDeltaTime) * speed);
                while (step + 1 < trip.Directions.Count && distance >= trip.Directions[step + 1].at - .01) step++;
                if (distance >= trip.DrawLength) { playing = false; dirty = true; }
                FocusPreview(trip, false);
            }
            if (!dirty && Clock.unscaledTime < nextFrame) return;
            nextFrame = Clock.unscaledTime + .065f;
            var camera = cameras.activeCamera;
            // Motion is its own small binding. A stationary camera has no
            // changing screen anchors. Ignore TAA's subpixel sampling jitter.
            var view=camera==null?default:camera.nonJitteredProjectionMatrix*camera.worldToCameraMatrix;
            if(!dirty&&!playing && projectedBy==camera && lastView.Equals(view))return;
            projectedBy=camera;lastView=view;
            float3? a = trip?.Start ?? pins[0]?.Position;
            float3? b = trip?.End ?? pins[1]?.Position;
            var progress = trip != null && step >= 0 ? Ground(trip.PointAt(distance)) : null;
            var first = a.HasValue ? Project(camera, a.Value) : null;
            var last = b.HasValue ? Project(camera, b.Value) : null;
            object stopLabel=null;
            if(mode==RouteLogic.Transit && step<0 && focusedStop>0 &&
               network.Transit.ById.TryGetValue(focusedStop,out var focus) && network.Valid(focus.Waypoint)){
                var xy=Project(camera,focus.Point);
                if(xy!=null)stopLabel=new {xy,name=focus.Name,type=focus.Service.Info.type,color=focus.Service.Info.color};
            }
            movement.Update(JsonConvert.SerializeObject(new {
                distance = math.round(distance), step, cursor = progress, stopLabel, tags = stopLabel==null&&!ViewingLine?ProjectTags(camera,first,last):null,
                a = first, b = last
            }));
        }

        Newtonsoft.Json.Linq.JRaw routeSnapshot;
        Itinerary snapshotFirst;
        int snapshotCount;
        Newtonsoft.Json.Linq.JRaw RouteSnapshot()
        {
            int count=mode==RouteLogic.Transit&&search.Busy&&!search.LoadingMore&&!search.LoadingTheory?0:search.Routes.Count;
            var first=count==0?null:search.Routes[0];
            if(routeSnapshot!=null && snapshotCount==count && first==snapshotFirst)return routeSnapshot;
            var routes = new List<object>();
            foreach (var r in search.Routes) {
                if(mode==RouteLogic.Transit && search.Busy && !search.LoadingMore && !search.LoadingTheory)break;
                routes.Add(new {
                    via = r.Via, meters = math.round(r.Meters), seconds = math.round(r.Seconds),
                    clearSeconds=math.round(r.ClearDriveSeconds),
                    normalSeconds=math.round(r.NormalSeconds),normalWait=math.round(r.NormalWait),
                    simulationSeconds=math.round(r.SimulationSeconds),normalSimulationSeconds=math.round(r.NormalSimulationSeconds),
                    delayed = math.round(r.Delayed), wait = math.round(r.Wait), services = r.Services,
                    length = math.round(r.DrawLength), gap = r.HasGap, steps = r.Directions, lines = r.Lines, trafficParts=r.TrafficParts,
                    start = Ground(r.Start), end = Ground(r.End), labels = r.Labels(), transit=r.Journey
                });
            }
            snapshotCount=count;snapshotFirst=first;
            return routeSnapshot=new Newtonsoft.Json.Linq.JRaw(JsonConvert.SerializeObject(routes));
        }
        void Publish()
        {
            var model = new {
                open, mode, picking, choice, notice, playing, following, estimates, comparing,
                cameraRange=cityCamera.Multiplier,cameraAvailable=cityCamera.Available,
                mapVersion,mapViewId,limits=network.MapLimits??new float[]{-7168,-7168,7168,7168},
                pickMode=pinTool.PickMode,originKind=pins[0]?.Kind,destinationKind=pins[1]?.Kind,
                originPin=pins[0]!=null?Ground(pins[0].Marker):null,
                destinationPin=pins[1]!=null?Ground(pins[1].Marker):null,
                start = pins[0]?.Name, end = pins[1]?.Name, routes=RouteSnapshot(), traffic = showTraffic && (!search.Theoretical||ViewingLine), trafficLayer,
                busy = search.Busy && !search.LoadingMore && !search.LoadingTheory, loadingMore=search.LoadingMore,
                canCompare=search.CanCompare, theoretical=search.Theoretical, loadingTheory=search.LoadingTheory,
                canExpand=mode!=RouteLogic.Observe && search.CanExpand, expanded=search.Expanded,
                searchedMore=search.MoreSearched,extraCount=search.MoreSearched?search.ExtraCount:0,
                preview = step >= 0, focusedStop, transitPicker, station, approach=search.StationApproach,
                lineView=ViewingLine?mapped.Info.id:0,shownVehicle=ViewingLine?highlighted.Index:0
            };
            state.Update(JsonConvert.SerializeObject(model));
            dirty = false;
        }
    }
}
