using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Newtonsoft.Json;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Parking=Game.Buildings.ParkingFacility;
using Transform=Game.Objects.Transform;
using static CityDirections.RouteLogic;

namespace CityDirections
{
    internal sealed partial class Network
    {
        internal bool ActiveParking(Entity e)=>Valid(e)&&EM.HasComponent<Parking>(e)&&
            !EM.HasComponent<Game.Buildings.Abandoned>(e)&&!EM.HasComponent<Game.Buildings.Condemned>(e)&&
            (EM.GetComponentData<Parking>(e).m_Flags&Game.Buildings.ParkingFacilityFlags.ParkingSpacesActive)!=0;

        // A dedicated on-demand list is independent of visible POI limits.
        // Retain versioned entities separately from the compact map payload.
        internal void FindParking(List<object> output,Dictionary<int,Entity> known)
        {
            output.Clear();
            known.Clear();
            using(var entities=landmarks.ToEntityArray(Allocator.TempJob)){
                foreach(var site in entities){
                    if(!Valid(site)||!EM.HasComponent<Parking>(site))continue;
                    var pin=BuildingPin(site);
                    if(pin==null)continue;
                    known[site.Index]=site;
                    output.Add(new{id=site.Index,x=Round(pin.Center.x),z=Round(pin.Center.z),
                        name=Label(site,pin.Name),active=ActiveParking(site)});
                }
            }
        }
        internal Pin VisitPoint(float2 point,int id,Dictionary<int,Entity> parking)
        {
            if(id>0&&parking.TryGetValue(id,out var site)){
                if(!WalkLocation(site,point))return null;
                var facility=BuildingPin(site);
                if(facility!=null)facility.Name=Label(site,facility.Name);
                return facility;
            }
            if(id>0&&sites==null&&!namedSites.ContainsKey(id))UpdateSites();
            var pin=MapPin(point,id);
            if(id==0 && pin!=null&&math.distancesq(pin.Position.xz,point)>65*65)return null;
            if(id<0&&pin!=null){
                if(math.distancesq(pin.Position.xz,point)>1)return null;
                pin.ExactStop=true;
            }
            return pin;
        }
    }

    public partial class DirectionsUISystem
    {
        sealed class EditorPoint
        {
            public float x {get;set;}
            public float z {get;set;}
            public int id {get;set;}
            public int dwell {get;set;}
        }
        sealed class EditorRequest
        {
            public string action {get;set;}
            public int sequence {get;set;}
            public int version {get;set;}
            public string kind {get;set;}
            public int mode {get;set;}
            public int onward {get;set;}=Transit;
            public EditorPoint[] points {get;set;}
            public TransitPreferences preferences {get;set;}
        }
        sealed class EditorPlan
        {
            internal EditorRequest Request;
            internal readonly List<Pin> Pins=new List<Pin>();
            internal readonly List<object> Points=new List<object>(),Legs=new List<object>();
            internal readonly List<Itinerary> Trips=new List<Itinerary>();
            internal int Seconds,Simulation,Meters;
            internal bool Running=true;
            internal string Notice="";
            internal int CurrentMode=>Request.kind=="via"?Drive:Request.kind=="visits"?Request.mode:
                Legs.Count==0?Drive:Request.onward;
        }

        TransitPreferences transitPreferences=new TransitPreferences();
        readonly List<object> editorLines=new List<object>(),editorParking=new List<object>();
        readonly Dictionary<int,Entity> editorSites=new Dictionary<int,Entity>();
        ValueBinding<string> editor;
        EditorRequest nextEditor;
        EditorPlan editing;
        TripQuery editorQuery;
        bool editorCatalog,drainingEditor;
        internal bool EditorBusy=>editing?.Running==true||drainingEditor||nextEditor!=null;

        void CreateEditor()
        {
            editorQuery=new TripQuery(World,network);
            AddBinding(editor=new ValueBinding<string>(Group,"editor","{}"));
            AddBinding(new TriggerBinding<string>(Group,"editorRequest",ReceiveEditor));
            PublishEditor();
        }
        void ReceiveEditor(string data)
        {
            if(!open||string.IsNullOrEmpty(data)||data.Length>4096)return;
            try{
                var request=JsonConvert.DeserializeObject<EditorRequest>(data);
                if(request==null)return;
                if(request.action=="catalog")editorCatalog=true;
                else nextEditor=request;
            }catch(JsonException){}
        }
        void PublishEditor()
        {
            var p=editing;
            editor?.Update(JsonConvert.SerializeObject(new {
                preferences=transitPreferences,lines=editorLines,parking=editorParking,
                sequence=p?.Request.sequence??0,kind=p?.Request.kind??"",running=p?.Running??false,
                notice=p?.Notice??"",points=p?.Points??new List<object>(),legs=p?.Legs??new List<object>(),
                seconds=p?.Seconds??0,simulationSeconds=p?.Simulation??0,meters=p?.Meters??0
            }));
        }
        void RetireEditor()
        {
            editing=null;
            if(editorQuery==null)return;
            if(editorQuery.Busy)drainingEditor=true;
            else editorQuery.Reset();
        }
        void CloseEditor()
        {
            bool changed=editing!=null||nextEditor!=null;
            RetireEditor();
            nextEditor=null;
            editorCatalog=false;
            if(changed)PublishEditor();
        }
        void ResetEditor()
        {
            CloseEditor();
            editorQuery?.Reset();
            drainingEditor=false;
            editorLines.Clear();editorParking.Clear();editorSites.Clear();
            SetPreferences(null);
        }
        void DisposeEditor(){CloseEditor();editorQuery?.Dispose();editorQuery=null;}
        void SetPreferences(TransitPreferences options)
        {
            transitPreferences=options?.Copy()??new TransitPreferences();
            PublishEditor();
        }
        void LoadEditorCatalog()
        {
            editorCatalog=false;
            editorLines.Clear();
            network.Transit.Refresh(true);
            foreach(var service in network.Transit.Ordered){
                var info=service.Info;
                editorLines.Add(new{info.id,info.name,info.type,info.color});
            }
            network.FindParking(editorParking,editorSites);
            PublishEditor();
        }

        void EditorError(string message)
        {
            var request=editing?.Request??nextEditor??new EditorRequest();
            nextEditor=null;
            var points=editing?.Points;
            RetireEditor();
            editing=new EditorPlan{Request=request,Running=false,Notice=message};
            if(points!=null)editing.Points.AddRange(points);
            PublishEditor();
        }
        void BeginEditor(EditorRequest q)
        {
            editing=new EditorPlan{Request=q};
            if(q.version!=mapVersion||pins[0]==null||pins[1]==null||mode==Observe||ViewingLine||step>=0){
                EditorError("Choose both endpoints on the current map before planning.");return;
            }
            if(q.points==null||!EditorRules.Count(q.kind,q.points.Length)||
                q.kind=="visits"&&(q.mode<Drive||q.mode>Cycle)||
                q.kind=="park"&&q.onward!=Walk&&q.onward!=Transit){
                EditorError("Choose a through point, one to three visits or one parking facility.");return;
            }
            network.Refresh();
            editing.Pins.Add(pins[0]);
            for(int i=0;i<q.points.Length;i++){
                var item=q.points[i];
                if(item==null||!math.isfinite(item.x)||!math.isfinite(item.z)||math.abs(item.x)>200000||
                    math.abs(item.z)>200000||item.dwell<0||item.dwell>86400||q.kind=="via"&&item.id!=0){
                    EditorError("Invalid point or stop duration.");return;
                }
                var p=network.VisitPoint(new float2(item.x,item.z),item.id,editorSites);
                if(p==null){
                    EditorError("Point "+(i+1)+" is unavailable. Pick a building or a nearby street again.");return;
                }
                if(q.kind=="park"&&!network.ActiveParking(p.Site)){
                    EditorError("Select an active public parking facility.");return;
                }
                if(p.ExactStop&&q.mode!=Transit&&q.mode!=Walk){
                    EditorError("Choose a building entrance or road for this visit.");return;
                }
                if(string.IsNullOrEmpty(p.Name))p.Name=network.Label(network.Street(p.Edge),GeneratedNames.Text("Road point"));
                if(q.kind=="via")item.dwell=0;
                editing.Pins.Add(p);
                editing.Points.Add(new{x=Network.Round(p.Marker.x),z=Network.Round(p.Marker.z),
                    item.id,name=p.Name,item.dwell});
            }
            editing.Pins.Add(pins[1]);
            PublishEditor();
        }
        bool CurrentEditorPins()
        {
            if(editing.Request.version!=mapVersion||pins[0]!=editing.Pins[0]||
               pins[1]!=editing.Pins[editing.Pins.Count-1])return false;
            foreach(var pin in editing.Pins){
                if(pin.Site!=Entity.Null&&!network.WalkLocation(pin.Site,pin.Center.xz)||
                   pin.Stop!=Entity.Null&&!network.Valid(pin.Stop)||pin.Edge!=Entity.Null&&!network.Valid(pin.Edge))
                    return false;
            }
            return editing.Request.kind!="park"||network.ActiveParking(editing.Pins[1].Site);
        }

        void StartEditorLeg()
        {
            var p=editing;
            var index=p.Legs.Count;
            if(p.Request.kind=="via")editorQuery.StartThrough(p.Pins[0],p.Pins[2],p.Pins[1]);
            else{
                int kind=p.CurrentMode;
                // The normal transit shortlist is rebuilt at arrival time.
                // Driving, cycling and walks need only the ordinary first path.
                editorQuery.StartSearch(p.Pins[index],p.Pins[index+1],kind,kind!=Transit,transitPreferences,p.Simulation);
            }
            if(!editorQuery.Busy)EditorError("Leg "+(index+1)+". "+editorQuery.Notice);
        }

        void FinishEditorLeg()
        {
            var p=editing;
            int i=p.Legs.Count;
            bool via=p.Request.kind=="via";
            var from=p.Pins[i];
            var to=p.Pins[via?2:i+1];
            var route=editorQuery.Routes.Find(t=>!t.HasGap&&t.Journey?.complete!=false&&!t.HasMissingLane(network));
            if(route==null){
                EditorError("Leg "+(i+1)+". "+(string.IsNullOrWhiteSpace(editorQuery.Notice)?
                    "No continuous route was verified. Move this point and retry.":editorQuery.Notice));return;
            }
            if(!via&&i>0){
                // A visit permits braking and a fresh departure. Parking is
                // stricter. Both the road frontage and public pedestrian exit
                // must belong to this same facility, with no long gap.
                var last=p.Trips[i-1];
                bool park=p.Request.kind=="park";
                if(park&&(editorQuery.Start?.Site!=from.Site||editorQuery.Start.Edge!=from.Edge)||
                    math.distance(last.End,route.Start)>(park?40:60)){
                    EditorError("No verified connection at "+from.Name+". Choose another entrance.");return;
                }
            }
            if(p.Request.kind=="park"&&i==0&&(editorQuery.End?.Site!=to.Site||editorQuery.End.Edge!=to.Edge)){
                EditorError("No public driving access to that parking facility.");return;
            }
            int dwell=!via&&i<p.Request.points.Length?p.Request.points[i].dwell:0;
            int seconds=EditorRules.Elapsed(route.Seconds,0);
            int simulationSeconds=EditorRules.Elapsed(route.SimulationSeconds>0?route.SimulationSeconds:route.Seconds,0);
            int meters=(int)math.round(route.Meters);
            p.Seconds=checked(p.Seconds+seconds+dwell);
            p.Simulation=checked(p.Simulation+simulationSeconds+dwell);
            p.Meters=checked(p.Meters+meters);
            int legMode=p.CurrentMode;
            p.Legs.Add(new{mode=legMode,from=from.Name,to=to.Name,meters,seconds,simulationSeconds,dwell,
                lines=route.Lines,journey=route.Journey,steps=route.Directions});
            p.Trips.Add(route);
            p.Running=!via&&p.Legs.Count<p.Pins.Count-1;
            if(!p.Running&&p.Trips.Exists(t=>t.HasMissingLane(network))){
                EditorError("The route changed while planning. Try again.");return;
            }
            if(!p.Running&&p.Request.kind=="park")
                p.Notice="Includes your parking allowance. Spaces, fees and internal walking access are unverified.";
            editorQuery.Reset();
            PublishEditor();
        }

        // A cancelled query still owns native readers. Stop scheduling
        // immediately and retire them without waiting in the input callback.
        void UpdateEditor()
        {
            if(editorQuery==null||!EditorBusy&&!editorCatalog)return;
            try{
                if(nextEditor!=null&&editing!=null)RetireEditor();
                if(drainingEditor){
                    if(!editorQuery.WalkReady)return;
                    editorQuery.Reset();
                    drainingEditor=false;
                }
                if(!open||Game.SceneFlow.GameManager.instance.gameMode!=Game.GameMode.Game)return;
                if(nextEditor?.action=="clear"){CloseEditor();return;}
                if(commands.Count>0||pendingSlot>=0||search.Busy||WalkingBusy)return;
                if(editorCatalog)LoadEditorCatalog();
                if(nextEditor!=null){
                    var request=nextEditor;
                    nextEditor=null;
                    if(request.action=="reset"||request.action=="preferences"){
                        SetPreferences(request.action=="reset"?null:request.preferences);
                        if(mode!=Observe)Recalculate();
                        return;
                    }
                    if(request.action!="plan")return;
                    BeginEditor(request);
                    return;
                }
                if(editing?.Running!=true||comparing)return;
                if(!CurrentEditorPins()){
                    EditorError("These points changed. Reopen route options and try again.");return;
                }
                if(!editorQuery.Busy){StartEditorLeg();return;}
                if(editorQuery.Poll()&&!editorQuery.Busy)FinishEditorLeg();
            }catch(Exception ex){
                Mod.Log.Warn("Route editor unavailable: "+ex.Message);
                editorCatalog=false;
                EditorError("Unable to verify this route. Check the points and retry.");
            }
        }
    }
}
