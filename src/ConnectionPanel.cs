using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Game.Routes;
using Newtonsoft.Json;
using Unity.Entities;
using Unity.Mathematics;
using Clock=UnityEngine.Time;
using Boarding=CityDirections.Itinerary.Boarding;
using Plan=CityDirections.ConnectionLogic.Plan;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        sealed class ConnectionRequest
        {
            public int sequence {get;set;}
            public int choice {get;set;}
            public int revision {get;set;}
            public string action {get;set;}
            public string mode {get;set;}
            public int seconds {get;set;}
        }
        sealed class ConnectionSession
        {
            internal ConnectionRequest Request;
            internal Itinerary Route;
            internal List<Boarding> Rides;
            internal int Next=1,Tail;
            internal float Started;
            internal bool Published;
            internal uint Frame;
            internal Plan Selected;
            internal List<ConnectionWatch> Watch;
            internal RoadWatch Observed;
            internal uint LastFrame;
            internal float NextUpdate;
        }
        ConnectionRequest nextConnection;
        ConnectionSession connection,connectionOwner;
        ValueBinding<string> connectionResult,connectionTracking;
        TripQuery transferWalk;

        void CreateConnections()
        {
            transferWalk=new TripQuery(World,network);
            AddBinding(connectionResult=new ValueBinding<string>(Group,"connectionResult","{}"));
            AddBinding(connectionTracking=new ValueBinding<string>(Group,"connectionTracking","{}"));
            AddBinding(new TriggerBinding<string>(Group,"connectionRequest",s=>{
                if(!open||string.IsNullOrEmpty(s)||s.Length>500)return;
                try{
                    var request=JsonConvert.DeserializeObject<ConnectionRequest>(s);
                    if(request!=null&&request.sequence>0)nextConnection=request;
                }catch(JsonException){}
            }));
        }
        void ClearConnections()
        {
            nextConnection=null;
            connectionOwner=connection=null;
            if(connectionResult!=null&&connectionResult.value!="{}")connectionResult.Update("{}");
            if(connectionTracking!=null&&connectionTracking.value!="{}")connectionTracking.Update("{}");
        }
        void DisposeConnections()
        {
            ClearConnections();
            transferWalk?.Dispose();
        }
        void ConnectionError(string message)
        {
            int sequence=connection.Request.sequence;
            ClearConnections();
            connectionResult.Update(JsonConvert.SerializeObject(new{sequence,error=message}));
        }
        void StartConnection(ConnectionRequest q)
        {
            ClearConnections();
            connection=new ConnectionSession{Request=q,Route=Active,Started=Clock.unscaledTime};
            if(Active==null||choice!=q.choice||mapVersion!=q.revision||search.Busy||step>=0||
               (mode!=RouteLogic.Observe&&mode!=RouteLogic.Transit)){
                ConnectionError("The route changed. Return to the trip and try again.");return;
            }
            if(mode==RouteLogic.Observe){
                BeginRoadWatch();
                return;
            }
            if(q.mode!="now"&&q.mode!="later"&&q.mode!="by"||q.seconds<0||q.seconds>7200){
                ConnectionError("Choose a time within two simulation hours.");return;
            }
            network.Transit.Refresh(true);
            connection.Rides=Active.Connections(network,out connection.Tail);
            if(connection.Rides==null){
                ConnectionError("The platform sequence could not be verified. Recalculate this trip.");return;
            }
            foreach(var p in connection.Rides)
                if(!p.Entry.Service.Info.active){
                    ConnectionError(p.Entry.Service.Info.name+(p.Entry.Service.Info.offHours?" is outside its service hours.":" is inactive."));return;
                }
        }

        void UpdateConnections()
        {
            if(transferWalk==null||connection==null&&nextConnection==null&&!transferWalk.Busy)return;
            try{
                if(nextConnection!=null){
                    var q=nextConnection;nextConnection=null;
                    if(q.action=="close"){
                        if(q.sequence==connection?.Request.sequence)ClearConnections();
                    }else if(q.action=="open"){
                        if(open)StartConnection(q);
                    }else if(q.action=="track"&&q.sequence==connection?.Request.sequence&&connection.Selected!=null){
                        WatchBoardings();
                    }else if(q.action=="stop"&&q.sequence==connection?.Request.sequence){
                        connection.Watch=null;connectionTracking.Update("{}");
                    }
                }
                if(transferWalk.Busy){
                    if(!transferWalk.WalkReady)return;
                    try{
                        if(connection!=null&&connectionOwner==connection){
                            int time=transferWalk.ReadWalk(0,true,out var verified);
                            if(time<0||verified==null){
                                ConnectionError("The platforms have no verified walking route. Recalculate the trip.");return;
                            }
                            var p=connection.Rides[connection.Next++];
                            p.Walk=time;p.Meters=(int)math.round(verified.Meters);p.Path=verified;
                        }
                    }finally{transferWalk.Reset();connectionOwner=null;}
                }
                if(connection==null)return;
                if(!open||Game.SceneFlow.GameManager.instance.gameMode!=Game.GameMode.Game){ClearConnections();return;}
                if(connection.Observed!=null){UpdateRoadWatch();return;}
                if(mode!=RouteLogic.Transit||Active!=connection.Route||mapVersion!=connection.Request.revision||
                   step>=0||choice!=connection.Request.choice){
                    ConnectionError("The trip changed. Refresh the connection plan.");return;
                }
                if(connection.Published){UpdateBoardingWatch();return;}
                if(Clock.unscaledTime-connection.Started>25f){
                    ConnectionError("The pedestrian network is busy. Try again.");return;
                }
                if(search.Busy||commands.Count!=0||WalkingBusy)return;
                if(connection.Next<connection.Rides.Count){
                    if(!transferWalk.WalkGraph(out var graph))return;
                    var p=connection.Rides[connection.Next];
                    var previous=connection.Rides[connection.Next-1].Exit;
                    p.From=network.Transit.Access(new Pin{Stop=previous.Waypoint,ExactStop=true},graph);
                    p.To=network.Transit.Access(new Pin{Stop=p.Entry.Waypoint,ExactStop=true},graph);
                    if(p.From==null||p.To==null){
                        ConnectionError("A platform has no verified pedestrian access.");return;
                    }
                    if(TripQuery.SameWalkPoint(p.From,p.To)){
                        p.Walk=p.Meters=0;
                        connection.Next++;
                    }else{
                        connectionOwner=connection;
                        transferWalk.QueueWalk(p.From,p.To);
                    }
                    return;
                }
                PublishConnections();
            }catch(Exception ex){
                Mod.Log.Warn("Connection analysis stopped. "+ex.Message);
                if(connection!=null)ConnectionError("Could not verify this connection. Recalculate the trip.");
            }
        }

        static object ConnectionSummary(Plan p,Plan original=null)
        {
            if(p==null)return null;
            int changed=0;
            if(original!=null)for(int i=0;i<p.steps.Count;i++){
                var a=p.steps[i];var b=original.steps[i];
                if(!a.estimated&&!b.estimated&&a.index!=b.index)changed++;
            }
            return new{p.start,p.finish,p.seconds,p.simulation,p.estimated,p.waiting,changed,
                board=p.steps[0].leave,first=p.steps[0].index};
        }
        void PublishConnections()
        {
            var q=connection.Request;
            var logic=new ConnectionLogic{tail=connection.Tail};
            var walks=new List<object>();
            foreach(var item in connection.Rides){
                var row=network.Transit.ConnectionLeg(item);
                if(row==null){ConnectionError("A service or its running time could not be verified.");return;}
                logic.legs.Add(row);
                walks.Add(item.Path==null?null:new{steps=item.Path.Directions,lines=item.Path.Lines});
            }
            var primary=q.mode=="by"?logic.ArriveBy(q.seconds):logic.Evaluate(q.mode=="later"?q.seconds:0);
            if(primary==null){
                ConnectionError(q.mode=="by"?"No complete known departure chain meets that deadline. Try a later deadline.":
                    "No complete departure estimate for these service hours. Try another time.");return;
            }
            var details=new List<object>();
            for(int i=0;i<primary.steps.Count;i++){
                var step=primary.steps[i];
                var leg=logic.legs[i];
                var call=connection.Rides[i].Entry;
                var board=new List<object>();
                int previous=-1;
                for(int j=0;j<leg.board.Count;j++){
                    var d=leg.board[j];
                    if(leg.runsAt!=null&&!leg.runsAt(d.leaves))continue;
                    int gap=previous>=0?d.leaves-previous:-1;previous=d.leaves;
                    if(j<step.index-2||board.Count>=5)continue;
                    board.Add(new{d.arrival,d.leaves,gap,d.count,d.capacity,d.here,d.full,selected=j==step.index});
                }
                var missed=logic.Miss(primary,i);
                details.Add(new{step,board,line=call.Service.Info,waiting=network.Transit.Stop(call).waiting,
                    missed=ConnectionSummary(missed,primary),transfer=walks[i]});
            }
            var options=new List<object>();
            var first=logic.legs[0];
            for(int j=0;j<first.board.Count&&options.Count<4;j++){
                var d=first.board[j];
                int start=d.leaves-first.walk;
                if(d.full||start<0||q.mode=="later"&&start<q.seconds)continue;
                var candidate=logic.Evaluate(start,takeFirst:j);
                if(candidate==null)continue;
                options.Add(ConnectionSummary(candidate,primary));
            }
            int direct=-1;
            foreach(var r in search.Routes)
                if(!search.Theoretical&&r!=Active&&r.Journey!=null&&r.Journey.complete&&r.Journey.boardings==1&&
                    (direct<0||r.Seconds<direct))direct=(int)math.round(r.Seconds);
            connection.Selected=primary;
            connection.Frame=simulation.frameIndex;
            connection.Published=true;
            connectionResult.Update(JsonConvert.SerializeObject(new {q.sequence,q.mode,q.seconds,details,options,direct,
                plan=ConnectionSummary(primary),simulated=search.Theoretical,primary.walking,primary.riding}));
        }
    }
}
