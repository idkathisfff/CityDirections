using System;
using System.Reflection;
using Game;
using Game.UI.InGame;
using Unity.Mathematics;
using Range = Colossal.Mathematics.Bounds1;

namespace CityDirections
{
    // The normal controller clamps the native scroll-wheel input to a
    // read-only property. Only touch its instance field, on attachment and
    // opt-in range changes. Tile view uses a separate field and lens.
    internal sealed class CityCameraRange
    {
        static readonly FieldInfo field=typeof(CameraController).GetField("m_ZoomRange",
            BindingFlags.Instance|BindingFlags.NonPublic);
        static CityCameraRange owner;
        CameraController camera;
        Range original;
        float assigned,oldClip,assignedClip;
        int applied;
        bool failed,otherOwner;
        internal int Multiplier {get; private set;} = 3;
        internal bool Available=>!failed&&!otherOwner;

        internal static void Unload()
        {
            if(owner==null)return;
            owner.Release();
            owner=null;
        }
        internal void Select(int multiplier)
        {
            if(multiplier>=1&&multiplier<=3)Multiplier=multiplier;
        }
        internal void Release()
        {
            try {
                if(camera!=null){
                    RestoreLens();
                    if(assigned>0 && field.GetValue(camera) is Range current && current.max==assigned){
                        current.max=original.max;
                        field.SetValue(camera,current);
                        if(!MapTilesUISystem.mapTileViewActive && camera.zoom>current.max)camera.zoom=current.max;
                    }
                }
            } catch(Exception e){
                Mod.Log.Warn("Could not restore camera range: "+e.Message);
            }
            if(owner==this)owner=null;
            camera=null;assigned=assignedClip=0;applied=0;otherOwner=false;
        }
        void RestoreLens()
        {
            if(assignedClip>0 && camera.lens.FarClipPlane==assignedClip)
                camera.lens.FarClipPlane=oldClip;
            assignedClip=0;
        }
        internal void Update(CameraController active)
        {
            if(failed)return;
            try {
                if(camera!=active){
                    Release();
                    if(active==null)return;
                    if(field==null||field.FieldType!=typeof(Range)||field.IsInitOnly)
                        throw new MissingFieldException("Normal city zoom range is unavailable");
                    if(owner!=null && owner!=this)owner.Release();
                    camera=active;owner=this;
                    original=(Range)field.GetValue(camera);
                    if(!math.isfinite(original.max)||original.max<100||original.max<=original.min)
                        throw new InvalidOperationException("Unrecognized camera bounds");
                }
                if(camera==null||otherOwner||MapTilesUISystem.mapTileViewActive)return;
                var range=camera.zoomRange;
                if(range.max!=(assigned>0?assigned:original.max)){
                    // A separate camera mod changed its value. Do not fight it.
                    RestoreLens();otherOwner=true;assigned=0;return;
                }
                if(applied!=Multiplier){
                    float limit=math.max(original.max,math.min(original.max*Multiplier,36000f));
                    if(range.max!=limit){
                        range.max=limit;
                        field.SetValue(camera,range);
                        if(camera.zoom>limit)camera.zoom=limit;
                    }
                    assigned=limit==original.max?0:limit;
                    applied=Multiplier;
                }
                // Extra drawing distance is needed only above the regular
                // limit. Preserve normal close-up culling and depth precision.
                if(assigned==0 || camera.zoom<=original.max){RestoreLens();return;}
                float currentClip=camera.lens.FarClipPlane;
                if(assignedClip>0 && currentClip==assignedClip)return;
                assignedClip=0;
                float needed=assigned*1.55f;
                if(currentClip>0&&currentClip<needed){
                    oldClip=currentClip;
                    camera.lens.FarClipPlane=assignedClip=needed;
                }
            }catch(Exception e){
                failed=true;
                Mod.Log.Warn("Extended city zoom unavailable: "+e.Message);
                Release();
            }
        }
    }
}
