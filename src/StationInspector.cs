using System;
using Colossal.UI.Binding;
using Newtonsoft.Json;
using Unity.Entities;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        ValueBinding<string> stationSheet;
        int sheetSequence;
        int[] pendingSheet;

        void CreateInspector()
        {
            AddBinding(stationSheet=new ValueBinding<string>(Group,"stationSheet","{}"));
            AddBinding(new TriggerBinding<string>(Group,"stationRequest",StationRequest));
        }

        // [mapVersion, sequence, operation, ...]. Only the last click is relevant.
        // Use integer IDs throughout, including platform IDs with a negative sign.
        void StationRequest(string value)
        {
            if(!open || string.IsNullOrEmpty(value) || value.Length>16384)return;
            try {
                var q=JsonConvert.DeserializeObject<int[]>(value);
                if(q!=null && q.Length>=3 && q[0]==mapVersion && q[1]>0)
                    pendingSheet=q;
            } catch(JsonException){}
        }

        void ClearInspector()
        {
            pendingSheet=null;
            sheetSequence=0;
            network?.ClearStationSelection();
            if(stationSheet!=null && stationSheet.value!="{}")stationSheet.Update("{}");
            CloseWalkingAccess();
        }

        void UpdateInspector()
        {
            var q=pendingSheet;
            pendingSheet=null;
            if(q==null || q[0]!=mapVersion)return;
            int sequence=q[1];
            void Fail(string error)=>stationSheet.Update(JsonConvert.SerializeObject(new {sequence,error}));
            try {
                if(q[2]==-1){
                    if(sheetSequence==sequence)ClearInspector();
                    return;
                }
                if(mode==RouteLogic.Observe || ViewingLine || step>=0 || pinTool.PickMode==2){
                    Fail("Return to the route map to inspect a station.");return;
                }
                if(q[2]==0 && q.Length>3){
                    ClearInspector();
                    sheetSequence=sequence;
                    var members=new int[q.Length-3];
                    Array.Copy(q,3,members,0,members.Length);
                    stationSheet.Update(JsonConvert.SerializeObject(network.InspectStation(members,sequence)));
                    return;
                }
                if(q.Length!=5 || sequence!=sheetSequence || q[2]!=1 || q[4]<0 || q[4]>1)return;
                if(search.Busy){Fail("Finish the current search, then retry.");return;}
                var pin=network.StationPin(q[3],out var error);
                if(pin==null){Fail(error);return;}
                bool platform=pin.Stop!=Entity.Null && pin.Site==Entity.Null;
                pin.ExactEntrance=pin.Site!=Entity.Null;
                if(platform && pinTool.PickMode==1){Fail("Choose a building entrance.");return;}
                // Choosing a platform from Drive or Cycle explicitly starts a
                // transit trip. Check it before changing tabs or existing pins.
                if(platform){
                    pin.ExactStop=true;
                    var graph=search.ReadGraph();
                    if(!graph.IsCreated || network.Transit.Access(pin,graph)==null){
                        Fail("No verified walking access to this platform. Try the station entrance.");return;
                    }
                    if(mode!=RouteLogic.Transit && mode!=RouteLogic.Walk) {
                        mode=RouteLogic.Transit;
                        // Reset any drive result even when replacing a lone pin.
                        if(pins[1-q[4]]==null)Recalculate();
                    }
                }
                SetPin(q[4],pin);
                if(notice!="" && sheetSequence==sequence){Fail(notice);return;}
                ClearInspector();
                stationSheet.Update(JsonConvert.SerializeObject(new {sequence,applied=true}));
            } catch(Exception ex){
                Mod.Log.Warn("Station details unavailable: "+ex.Message);
                Fail("Station details changed. Please select the station again.");
            }
        }
    }
}
