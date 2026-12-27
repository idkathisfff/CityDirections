using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Pathfind;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using Clock = UnityEngine.Time;
using Transform = Game.Objects.Transform;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        Entity watched;
        bool following;
        float nextWatch, nextMap;
        readonly Pin[] planned = new Pin[2];
        int plannedMode;

        void ClearObservation()
        {
            watched = Entity.Null; following = false;
            nextMap = nextWatch = 0;
            planned[0] = planned[1] = null;
        }
        void LeaveObserver()
        {
            StopPreview(true);
            mode = plannedMode;
            pins[0] = planned[0]; pins[1] = planned[1];
            ClearObservation(); search.Reset(); ClearMap();
            notice = ""; choice = 0; dirty = true;
        }
        void InspectOrPick()
        {
            var e = selected.selectedEntity;
            if (picking == 2) { Pick(-1); notice=""; return; }
            if (mode == RouteLogic.Observe || !network.Valid(e) || !EntityManager.HasComponent<PathOwner>(Transport(e))) {
                Pick(2); notice=""; return;
            }
            BeginObservation(e);
        }
        void BeginObservation(Entity e)
        {
            StopPreview(true); Pick(-1);
            ResetComparison();
            if (mode != RouteLogic.Observe) {
                planned[0] = pins[0]; planned[1] = pins[1]; plannedMode = mode;
            }
            watched = e;
            mode = RouteLogic.Observe; following = false;
            choice = 0; search.Reset(); ClearMap();
            pins[0] = pins[1] = null;
            notice = ""; nextMap = nextWatch = 0;
            if (network.Valid(watched)) network.Refresh();
            dirty = true;
        }
        Entity Transport(Entity e)
        {
            for (int i = 0; i < 5 && network.Valid(e); i++) {
                Entity next = Entity.Null;
                if (EntityManager.HasComponent<CurrentTransport>(e))
                    next = EntityManager.GetComponentData<CurrentTransport>(e).m_CurrentTransport;
                else if (EntityManager.HasComponent<CurrentVehicle>(e))
                    next = EntityManager.GetComponentData<CurrentVehicle>(e).m_Vehicle;
                else if (EntityManager.HasComponent<Controller>(e))
                    next = EntityManager.GetComponentData<Controller>(e).m_Controller;
                if (!network.Valid(next) || next == e) break;
                e = next;
            }
            return e;
        }
        void NoObservedPath(string message)
        {
            if (following) { following=false; StopPreview(true); }
            if (message == notice && Active == null) return;
            notice = message; dirty = true; search.Routes.Clear(); ClearMap();
            pins[0] = pins[1] = null;
        }
        void UpdateObservation()
        {
            if (!network.Valid(watched)) {
                NoObservedPath(watched == Entity.Null ? "Use Inspect traveller and click a moving vehicle or resident."
                    : "This traveller has left the city or finished the trip.");
                return;
            }
            var owner = Transport(watched);
            var em = EntityManager;
            bool moving = em.HasComponent<Transform>(owner);
            var position = moving ? em.GetComponentData<Transform>(owner).m_Position : default;
            if (following && moving) {
                // Simulation transforms often lead the rendered vehicle by a few
                // frames. Follow the visible body while it has a render transform.
                float3 cameraPoint = position;
                if (em.HasComponent<Game.Rendering.InterpolatedTransform>(owner)) {
                    var rendered = em.GetComponentData<Game.Rendering.InterpolatedTransform>(owner).m_Position;
                    if (math.distancesq(rendered, position) < 75 * 75) cameraPoint = rendered;
                }
                Focus(cameraPoint, 0);
            }
            if (Clock.unscaledTime < nextWatch) return;
            nextWatch = Clock.unscaledTime + (following ? .6f : .9f);
            if (!em.HasBuffer<PathElement>(owner) || !em.HasComponent<PathOwner>(owner)) {
                NoObservedPath("This selection has no active path. Select a travelling resident or vehicle, then inspect again.");
                return;
            }
            var info = em.GetComponentData<PathOwner>(owner);
            if ((info.m_State & (PathFlags.Pending | PathFlags.Failed | PathFlags.Obsolete)) != 0) {
                NoObservedPath("Waiting for a valid path from the simulation.");
                return;
            }
            var path = new List<PathfindPath>();
            var used = new HashSet<Entity>();
            // The car may already have consumed the next few PathElements to
            // populate its short-range navigation buffer.
            if (em.HasComponent<CarCurrentLane>(owner)) {
                var current = em.GetComponentData<CarCurrentLane>(owner);
                var lane = current.m_Lane;
                if (network.Valid(lane) && em.HasComponent<Curve>(lane)) {
                    var c = em.GetComponentData<Curve>(lane).m_Bezier;
                    float t = current.m_CurvePosition.x;
                    if (moving) MathUtils.Distance(c, position, out t);
                    // x is the current progress and z is the navigation limit.
                    // y may be an intermediate target on a long lane.
                    var end = current.m_CurvePosition.z;
                    path.Add(new PathfindPath { m_Target = lane, m_TargetDelta = new float2(t, end) });
                    used.Add(lane);
                }
                if (em.HasBuffer<CarNavigationLane>(owner)) {
                    var nav = em.GetBuffer<CarNavigationLane>(owner, true);
                    for (int j = 0; j < nav.Length; j++) {
                        if (!used.Add(nav[j].m_Lane)) continue;
                        path.Add(new PathfindPath { m_Target = nav[j].m_Lane, m_TargetDelta = nav[j].m_CurvePosition });
                    }
                }
            }
            var elements = em.GetBuffer<PathElement>(owner, true);
            for (int i = math.max(0, info.m_ElementIndex); i < elements.Length; i++) {
                var item = elements[i];
                if (used.Contains(item.m_Target) && i - info.m_ElementIndex < used.Count) continue;
                float2 delta = item.m_TargetDelta;
                if (path.Count == 0 && moving && network.Valid(item.m_Target) && em.HasComponent<Curve>(item.m_Target)) {
                    var c = em.GetComponentData<Curve>(item.m_Target).m_Bezier;
                    if (MathUtils.Distance(c, position, out float t) < 14)
                        delta.x = math.clamp(t, math.min(delta.x,delta.y), math.max(delta.x,delta.y));
                }
                path.Add(new PathfindPath { m_Target = item.m_Target, m_TargetDelta = delta, m_Flags = item.m_Flags });
            }
            var target = em.HasComponent<Target>(owner) ? em.GetComponentData<Target>(owner).m_Target : Entity.Null;
            string destination = network.DestinationName(target);
            var route = Itinerary.Create(network, path, RouteLogic.Observe, 0, 0, destination);
            if (route == null) { NoObservedPath("No remaining street geometry for this trip."); return; }
            search.Routes.Clear(); search.Routes.Add(route);
            pins[0] = new Pin { Name = network.Label(watched, GeneratedNames.Text("Selected traveller")), Position = route.Start };
            pins[1] = new Pin { Name = destination, Position = route.End };
            if (Clock.unscaledTime >= nextMap) {
                UpdateMap(); nextMap = Clock.unscaledTime + 8;
            } else route.Via = RouteLogic.Via(route.Parts, new HashSet<int>());
            notice = route.HasGap ? "Some parts of this traveller’s path are unavailable." :
                owner == watched ? "" : "Showing the current vehicle’s remaining path.";
            dirty = true;
        }
    }
}
