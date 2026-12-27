using System;
using System.Collections.Generic;
using Game.Common;
using Game.Routes;
using Game.Vehicles;
using Newtonsoft.Json;
using Unity.Entities;
using Unity.Mathematics;
using Clock=UnityEngine.Time;
using Transform=Game.Objects.Transform;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        sealed class ConnectionWatch
        {
            internal Entity Vehicle;
            internal int Expected,Alight;
            internal int Open=-1,Leave=-1,Arrive=-1;
            internal string State;
            internal bool End;
        }
        sealed class RoadWatch
        {
            internal Entity Subject,Owner;
            internal Itinerary Original;
            internal int Position;
            internal float Missing;
            internal bool Done;
            internal int Expected;
        }

        void WatchBoardings()
        {
            if(connection.Watch!=null)return;
            connection.Watch=new List<ConnectionWatch>();
            foreach(var step in connection.Selected.steps){
                var row=step.chosen;
                connection.Watch.Add(new ConnectionWatch{
                    Vehicle=new Entity{Index=row.vehicle,Version=row.version},Expected=step.leave,
                    Alight=step.leave+step.run,State=step.estimated?"Interval only":"Watching vehicle",End=step.estimated});
            }
            connection.LastFrame=uint.MaxValue;
            connection.NextUpdate=0;
        }
        bool AtConnectionStop(Entity v,TransitData.Call call)
        {
            if(!network.Valid(call.Place)||!EntityManager.HasComponent<BoardingVehicle>(call.Place)||
               EntityManager.GetComponentData<BoardingVehicle>(call.Place).m_Vehicle!=v)return false;
            if(EntityManager.HasComponent<Target>(v)&&EntityManager.GetComponentData<Target>(v).m_Target==call.Waypoint)return true;
            // While boarding, some transport types temporarily drop their
            // waypoint. A loop calling at this platform twice is ambiguous.
            foreach(var item in call.Service.Calls)
                if(item!=call&&item.Place==call.Place)return false;
            return true;
        }
        bool TrackFrame(out int elapsed)
        {
            uint frame=simulation.frameIndex;
            elapsed=0;
            if(frame<connection.Frame){ConnectionError("Simulation restarted. Reopen the trip.");return false;}
            if(frame==connection.LastFrame||Clock.unscaledTime<connection.NextUpdate)return false;
            connection.LastFrame=frame;
            connection.NextUpdate=Clock.unscaledTime+.35f;
            elapsed=(int)((frame-connection.Frame)/60);
            return true;
        }
        void UpdateBoardingWatch()
        {
            if(connection.Watch==null||connection.NextUpdate==float.PositiveInfinity||!TrackFrame(out int now))return;
            var states=new List<object>();
            bool done=true;
            for(int i=0;i<connection.Watch.Count;i++){
                var w=connection.Watch[i];
                var b=connection.Rides[i];
                var v=w.Vehicle;
                if(!w.End){
                    if(!network.Valid(v)||!network.Valid(b.Entry.Waypoint)||!network.Valid(b.Exit.Waypoint)||
                       !network.Valid(b.Entry.Place)||!network.Valid(b.Exit.Place)||
                       EntityManager.HasComponent<CurrentRoute>(v)&&EntityManager.GetComponentData<CurrentRoute>(v).m_Route!=b.Entry.Service.Entity){
                        w.State="Service or vehicle changed";w.End=true;
                    }else if(now>w.Alight+900){
                        w.State="Observation incomplete";w.End=true;
                    }else if(w.Leave<0&&AtConnectionStop(v,b.Entry)){
                        if(w.Open<0)w.Open=now;
                        w.State="At boarding stop";
                    }else{
                        if(w.Open>=0&&w.Leave<0){w.Leave=now;w.State="In service";}
                        if(w.Leave>=0&&AtConnectionStop(v,b.Exit)){
                            w.Arrive=now;w.State="At exit stop";w.End=true;
                        }else if(w.Open<0&&now>w.Expected+180){w.State="Departure not observed";w.End=true;}
                    }
                }
                if(w.End)w.Vehicle=Entity.Null;
                done&=w.End;
                states.Add(new {state=w.State,open=w.Open,leave=w.Leave,arrive=w.Arrive,expected=w.Expected,alight=w.Alight});
            }
            if(done)connection.NextUpdate=float.PositiveInfinity;
            connectionTracking.Update(JsonConvert.SerializeObject(new{connection.Request.sequence,now,states,done}));
        }

        void BeginRoadWatch()
        {
            var r=connection.Route;
            if(r.HasGap||r.Links.Count==0||!network.Valid(watched)){
                ConnectionError("This traveller has no complete remaining path.");return;
            }
            connection.Frame=simulation.frameIndex;
            connection.LastFrame=uint.MaxValue;
            connection.Observed=new RoadWatch{Subject=watched,Owner=Transport(watched),Original=r,
                Expected=(int)math.round(r.ObservationTiming(network))};
            connectionResult.Update(JsonConvert.SerializeObject(new{connection.Request.sequence,observed=true,
                name=pins[0]?.Name,to=pins[1]?.Name,meters=(int)math.round(r.DrawLength),expected=connection.Observed.Expected}));
        }
        void UpdateRoadWatch()
        {
            var w=connection.Observed;
            if(w.Done||!TrackFrame(out int now))return;
            var route=w.Original;
            var owner=w.Owner;
            string state="Following remaining path";
            bool ended=false,complete=false;
            float left=route.DrawLength;
            if(mode!=RouteLogic.Observe||watched!=w.Subject||!network.Valid(owner)||!network.Valid(w.Subject)){
                ended=true;state="Traveller unavailable";
            }else if(Transport(w.Subject)!=owner){
                ended=true;state="Changed vehicle";
            }else if(EntityManager.HasComponent<Transform>(owner)&&
                     math.distancesq(EntityManager.GetComponentData<Transform>(owner).m_Position,route.End)<=10*10&&
                     (route.Links.Count==1||w.Position>=route.Links.Count-2||Active?.DrawLength<35)){
                ended=complete=true;state="Reached endpoint";left=0;
            }else if(Active==null){
                ended=true;state="Path ended without confirmed arrival";
            }else if(math.distancesq(Active.End,route.End)>25*25){
                ended=true;state="Destination changed";
            }else{
                // Match the directed lane and stay in order. Unseen portions
                // are reported separately and never counted as confirmed.
                var head=Active.Links[0];
                int next=w.Position;
                for(;next<route.Links.Count;next++){
                    var link=route.Links[next];
                    if(head.Entity==link.Entity&&math.dot(link.Curve.d-link.Curve.a,head.Curve.d-head.Curve.a)>=0)break;
                }
                if(next==route.Links.Count){ended=true;state="Rerouted or incomplete path";}
                else{
                    if(next>w.Position+1)w.Missing+=route.Links[next].Offset-route.Links[w.Position+1].Offset;
                    w.Position=next;
                    left=Active.DrawLength;
                }
            }
            var missing=(int)math.round(w.Missing);
            if(complete&&w.Missing>.06f*route.DrawLength)state="Reached endpoint with gaps";
            bool comparable=complete&&w.Expected>0&&w.Missing<=.06f*route.DrawLength;
            connectionTracking.Update(JsonConvert.SerializeObject(new{connection.Request.sequence,now,state,
                done=ended,complete,comparable,missing,left=(int)math.round(left)}));
            if(ended){
                w.Done=true;w.Subject=w.Owner=Entity.Null;w.Original=null;connection.Route=null;
            }
        }
    }
}
