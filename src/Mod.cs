using System;
using Colossal.Logging;
using Game;
using Game.Common;
using Game.Modding;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using System.Reflection;

[assembly: AssemblyTitle("City Directions")]
[assembly: AssemblyVersion("0.9.1.0")]
[assembly: AssemblyInformationalVersion("0.9.1")]

namespace CityDirections
{
    public sealed class Mod : IMod
    {
        internal static readonly ILog Log = LogManager.GetLogger("CityDirections.Mod").SetShowsErrorsInUI(false);
        public void OnLoad(UpdateSystem updates)
        {
            Log.Info("City Directions 0.9.1 loading on " + Game.Version.current.fullVersion);
            updates.UpdateAt<DirectionsPinTool>(SystemUpdatePhase.ToolUpdate);
            updates.UpdateAt<DirectionsUISystem>(SystemUpdatePhase.UIUpdate);
            updates.UpdateAt<DirectionsOverlay>(SystemUpdatePhase.ToolUpdate);
        }
        public void OnDispose()
        {
            CityCameraRange.Unload();
            Log.Info("City Directions unloaded");
        }
    }

    public partial class DirectionsPinTool : ToolBaseSystem
    {
        public override string toolID => "CityDirections.Pick";
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;
        internal Action<Entity, float3> Pick;
        internal Action Cancel;
        internal bool Hovering, Traveller;
        internal int PickMode;
        internal float3 Hover;
        bool armed;

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            armed = false;
            applyAction.shouldBeEnabled = true;
            cancelAction.shouldBeEnabled = true;
        }
        protected override void OnStopRunning()
        {
            Hovering = false;
            applyAction.shouldBeEnabled = false;
            cancelAction.shouldBeEnabled = false;
            base.OnStopRunning();
        }
        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = Traveller ? TypeMask.MovingObjects :
                PickMode==1?TypeMask.StaticObjects|TypeMask.Terrain:
                PickMode==2?TypeMask.Net|TypeMask.Terrain:TypeMask.Net|TypeMask.StaticObjects|TypeMask.Terrain;
            if(!Traveller&&PickMode!=2)
                m_ToolRaycastSystem.raycastFlags|=RaycastFlags.BuildingLots|RaycastFlags.SubBuildings;
            m_ToolRaycastSystem.netLayerMask = Layer.Road | Layer.PublicTransportRoad | Layer.Pathway;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
        }
        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            // Leave all simulation tools and entity definitions alone.
            applyMode = ApplyMode.None;
            if (m_ToolSystem.activeTool != this) return inputDeps;
            Hovering = GetRaycastResult(out Entity hit, out RaycastHit data);
            if (Hovering) Hover = data.m_HitPosition;
            if (cancelAction.WasPressedThisFrame()) Cancel?.Invoke();
            else if (armed && Hovering && applyAction.WasPressedThisFrame()) {
                Pick?.Invoke(hit, Hover);
            }
            armed = true;
            return inputDeps;
        }
    }

    public partial class DirectionsOverlay : GameSystemBase
    {
        DirectionsUISystem ui;
        protected override void OnUpdate()
        {
            if (ui == null) ui = World.GetExistingSystemManaged<DirectionsUISystem>();
            ui?.Draw();
        }
    }
}
