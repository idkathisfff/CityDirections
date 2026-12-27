using System;
using Colossal.UI.Binding;
using Game.Simulation;
using Newtonsoft.Json;
using Unity.Mathematics;
using Clock=UnityEngine.Time;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        // Independent of street/lot pages. A change of traffic, stop markers
        // or line names does not require another terrain sample.
        ValueBinding<string> terrain;
        TerrainSystem groundSystem;
        ElevationGrid sampling;
        float[] groundRequest;
        float groundDeadline;

        void CreateTerrain()
        {
            AddBinding(terrain=new ValueBinding<string>(Group,"terrain","{}"));
            AddBinding(new TriggerBinding<string>(Group,"terrainView",value=>{
                var q=ReadMapRequest(value,7);
                if(q==null || q[1]<1 || q[1]>1000000)return;
                if(q[6]==0){groundRequest=q;return;}
                if(q[6]<.0001f || math.abs(q[2])>200000 || math.abs(q[3])>200000 ||
                   q[4]<=0 || q[5]<=0 || q[4]>200000 || q[5]>200000)return;
                // A newer view supersedes an incomplete grid, even mid-slice.
                sampling=null;
                groundRequest=q;
                groundDeadline=Clock.unscaledTime+3;
            }));
        }
        void ResetTerrain()
        {
            groundRequest=null;sampling=null;
            if(terrain!=null && terrain.value!="{}")terrain.Update("{}");
        }
        void UpdateTerrain()
        {
            var q=groundRequest;
            if(q==null || q[0]!=mapVersion)return;
            if(q[6]==0){ResetTerrain();return;}
            if(search.Busy)return;
            int id=(int)q[1];
            try{
                if(groundSystem==null)groundSystem=World.GetOrCreateSystemManaged<TerrainSystem>();
                // Read the most recent completed CPU copy. Forcing a pending
                // GPU readback here would stall the game during terraforming.
                var data=groundSystem.GetHeightData(false);
                if(!data.isCreated || data.resolution.x<=2 || data.resolution.z<=2){
                    if(Clock.unscaledTime<groundDeadline)return;
                    throw new InvalidOperationException("Terrain data is still loading");
                }
                sampling??=new ElevationGrid(q[2],q[3],q[4],q[5],q[6],waterSystem.SeaLevel);
                if(!sampling.Fill((x,z)=>TerrainUtils.SampleHeight(ref data,new float3(x,0,z))))return;
                terrain.Update(JsonConvert.SerializeObject(new {mapVersion,id,grid=sampling}));
                groundRequest=null;sampling=null;
            }catch(Exception ex){
                // A missing heightmap never interrupts directions or the HUD.
                groundRequest=null;sampling=null;
                terrain.Update(JsonConvert.SerializeObject(new {mapVersion,id,unavailable=true}));
                Mod.Log.Warn("Could not sample map terrain: "+ex.Message);
            }
        }
    }
}
