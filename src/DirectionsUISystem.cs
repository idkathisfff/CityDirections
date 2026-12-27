using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Colossal.UI.Binding;
using Game;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Rendering;
using Game.Tools;
using Game.UI;
using Game.UI.InGame;
using Newtonsoft.Json;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Edge = Game.Net.Edge;
using NetCurve = Game.Net.Curve;
using Clock = UnityEngine.Time;

namespace CityDirections
{
    public partial class DirectionsUISystem : UISystemBase
    {
        const string Group = "CityDirections";
        // UISystemBase.gameMode is an allowed-modes mask, not the running mode.
        public override GameMode gameMode => GameMode.Game;
        readonly Queue<KeyValuePair<string,int>> commands = new Queue<KeyValuePair<string,int>>();
        ValueBinding<string> state, movement, cartography, language;
        string lastLanguage;
        Network network;
        TripQuery search;
        ToolSystem tools;
        DirectionsPinTool pinTool;
        DefaultToolSystem defaultTool;
        SelectedInfoUISystem selected;
        CameraUpdateSystem cameras;
        readonly CityCameraRange cityCamera=new CityCameraRange();
        OverlayRenderSystem overlay;
        Game.Simulation.WaterSystem waterSystem;
        float[] water = Array.Empty<float>();
        bool waterUnavailable;
        readonly Pin[] pins = new Pin[2];
        int mode, picking = -1, choice, step = -1;
        string notice = "";
        bool open, dirty, showTraffic = true, playing;
        float distance, nextFrame, nextCheck;
        List<float[]> roads = new List<float[]>();
        Itinerary Active => search != null && !(mode==RouteLogic.Transit && search.Busy && !search.LoadingMore && !search.LoadingTheory)
            && choice >= 0 && choice < search.Routes.Count ? search.Routes[choice] : null;

        protected override void OnCreate()
        {
            base.OnCreate();
            var edges = GetEntityQuery(new EntityQueryDesc {
                All = new [] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<NetCurve>(), ComponentType.ReadOnly<SubLane>() },
                None = new [] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });
            var lines = GetEntityQuery(new EntityQueryDesc {
                All = new [] { ComponentType.ReadOnly<Game.Routes.TransportLine>(),
                    ComponentType.ReadOnly<Game.Routes.RouteWaypoint>(), ComponentType.ReadOnly<Game.Routes.RouteSegment>(),
                    ComponentType.ReadOnly<Game.Routes.Route>(), ComponentType.ReadOnly<Game.Prefabs.PrefabRef>() },
                None = new [] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });
            network = new Network(EntityManager, edges, World.GetOrCreateSystemManaged<NameSystem>(), lines,
                World.GetOrCreateSystemManaged<Game.Simulation.TimeSystem>());
            CreateMapLayers();
            CreateViewport();
            AddBinding(nearbyTraffic=new ValueBinding<string>(Group,"nearbyTraffic","{}"));
            search = new TripQuery(World, network);
            comparison = new TripQuery(World, network);
            CreateInspector();
            CreateWalkingAccess();
            CreateEditor();
            CreateConnections();
            CreateComparisons();
            CreateToolbarAudit();
            tools = World.GetOrCreateSystemManaged<ToolSystem>();
            pinTool = World.GetOrCreateSystemManaged<DirectionsPinTool>();
            defaultTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            pinTool.Pick = (e,p) => { pendingPick = e; pendingPoint = p; pendingSlot = picking; };
            pinTool.Cancel = () => Queue("cancel", 0);
            selected = World.GetOrCreateSystemManaged<SelectedInfoUISystem>();
            cameras = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            waterSystem = World.GetOrCreateSystemManaged<Game.Simulation.WaterSystem>();
            AddBinding(language = new ValueBinding<string>(Group, "language", "en-US"));
            AddBinding(state = new ValueBinding<string>(Group, "state", "{}"));
            AddBinding(movement = new ValueBinding<string>(Group, "motion", "{}"));
            AddBinding(cartography = new ValueBinding<string>(Group, "cartography", "{}"));
            AddBinding(new TriggerBinding<string,int>(Group, "command", Queue));
            CreateStreetSearch();
            CreateTransitPanel();
            Mod.Log.Info("Directions systems and UI bindings ready");
        }
        Entity pendingPick;
        float3 pendingPoint;
        int pendingSlot = -1;
        partial void CheckLoadedCity();
        partial void CreateToolbarAudit();
        partial void CheckResults();
        partial void MeasureAccess(bool start);
        void Queue(string key, int arg)
        {
            if (commands.Count < 48) commands.Enqueue(new KeyValuePair<string,int>(key, arg));
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            cityCamera.Release();
            Close(false);
            ClearComparisons(true);
            ResetEditor();
            DisposeWalkingAccess();
            base.OnGamePreload(purpose, mode);
        }
        protected override void OnDestroy()
        {
            ClearDrawing();
            cityCamera.Release();
            if (pinTool != null) { pinTool.Pick = null; pinTool.Cancel = null; }
            DisposeConnections();
            DisposeComparisons();
            DisposeEditor();
            search?.Dispose();
            DisposeWalkingAccess();
            comparison?.Dispose();
            base.OnDestroy();
        }

        void Close(bool release = true)
        {
            ClearConnections();
            ClearComparisons(false);
            CloseEditor();
            ClearInspector();
            ClearDrawing();
            if (release && pinTool != null && tools.activeTool == pinTool) tools.activeTool = defaultTool;
            commands.Clear();
            search?.Reset(); ResetComparison(); network?.Reset();
            ForgetStreets();
            pins[0] = pins[1] = null;
            open = playing = drawFailed = false;
            if(pinTool!=null)pinTool.PickMode=0;
            savedController = null;
            mode = choice = 0; pendingSlot = picking = step = -1;
            distance = 0; ClearMap(); notice = "";
            waterUnavailable = false;
            ClearObservation();
            CloseTransitPanel();
            state?.Update("{}"); movement?.Update("{}");
            dirty = false;
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            // Separate from the route snapshot so switching languages keeps the trip.
            var locale=Game.SceneFlow.GameManager.instance.localizationManager?.activeLocaleId??"en-US";
            if(locale!=lastLanguage){
                GeneratedNames.SetLanguage(locale);
                network.RefreshNames();
                language.Update(lastLanguage=locale);
            }
            MeasureAccess(true);
            UpdateWalkingAccess();
            MeasureAccess(false);
            // Drain cancelled native work even when the panels are closed.
            UpdateConnections();
            UpdateEditor();
            UpdateComparisons();
            if (search == null || Game.SceneFlow.GameManager.instance.gameMode != GameMode.Game) return;
            cityCamera.Update(cameras.activeCameraController as CameraController);
            CheckLoadedCity();
            if (!open && commands.Count == 0) return;
            try {
                while (commands.Count != 0) {
                    var cmd = commands.Dequeue();
                    Command(cmd.Key, cmd.Value);
                }
                if (!open) return;
                UpdateStreetSearch();
                if (picking >= 0 && tools.activeTool != pinTool) { picking = -1; pinTool.PickMode=0; dirty = true; }
                if (pendingSlot >= 0) {
                    int slot = pendingSlot; pendingSlot = -1;
                    if (picking == slot) {
                        if (slot == 2) BeginObservation(pendingPick);
                        else{
                            var pin=network.At(pendingPick,pendingPoint,pinTool.PickMode);
                            if(pin==null){notice="Click a building or station inside its lot.";dirty=true;}
                            else SetPin(slot,pin);
                        }
                    }
                }
                bool expanding=search.LoadingMore;
                bool comparingTheory=search.LoadingTheory;
                if (search.Poll()) {
                    if(comparingTheory && search.Theoretical)choice=0;
                    notice = search.Notice;
                    if (mode==RouteLogic.Transit) {
                        nextConditions=0;
                        if (search.Busy)notice="";
                    }
                    UpdateMap(expanding);
                    CheckResults();
                }
                if (comparing && !search.Busy) UpdateComparison();
                if (mode == RouteLogic.Observe) UpdateObservation();
                else if(Active!=null && !search.Busy && Clock.unscaledTime>nextCheck)ValidateLanes();
                UpdatePreview();
                UpdateTransitPanel();
                UpdateInspector();
                UpdateViewport();
                UpdateTerrain();
                UpdateTraffic();
                if (dirty) Publish();
            } catch (Exception ex) {
                Mod.Log.Error(ex, "Route update failed");
                StopPreview(true);
                CloseTransitPanel();
                ResetComparison();
                search.Reset();
                ClearMap();
                if (mode == RouteLogic.Observe) LeaveObserver();
                else ClearObservation();
                Pick(-1);
                notice = "Could not read this trip. Pick another street or refresh.";
                Publish();
            }
        }
        int checkedRoute,checkedLink;
        void ValidateLanes()
        {
            // Spread validation over a few frames on a long intercity route.
            int budget=128;
            while(checkedRoute<search.Routes.Count){
                var links=search.Routes[checkedRoute].Links;
                while(checkedLink<links.Count){
                    if(!network.Valid(links[checkedLink++].Entity)){Recalculate();return;}
                    if(--budget==0)return;
                }
                checkedLink=0;checkedRoute++;
            }
            checkedRoute=0;
            nextCheck=Clock.unscaledTime+1.5f;
        }
    }
}
