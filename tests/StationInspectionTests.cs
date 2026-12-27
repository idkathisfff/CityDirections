// Compile only with StationInspection.cs. A small fake map exercises selection
// identities, ownership and line order without starting Unity or reading a city.
using System;
using System.Collections.Generic;
using Unity.Entities;

namespace Unity.Entities
{
    struct Entity
    {
        public int Index,Version;
        public static Entity Null=>default;
        public static bool operator ==(Entity a,Entity b)=>a.Index==b.Index&&a.Version==b.Version;
        public static bool operator !=(Entity a,Entity b)=>!(a==b);
        public override bool Equals(object obj)=>obj is Entity other&&this==other;
        public override int GetHashCode()=>Index^Version;
    }
}

namespace CityDirections
{
    sealed class Pin
    {
        public Entity Stop,Site;
        public (float x,float z) Position,Center;
        public string Name;
    }
    sealed class TransitData
    {
        public sealed class Call
        {
            public Service Service;
            public Entity Waypoint,Place;
            public int Ordinal;
            public string Name,MapName;
            public (float x,float z) Point;
            public bool Available=true;
        }
        public sealed class Service
        {
            public Entity Entity;
            public (int id,string name,string type,string color,bool active,bool offHours) Info;
            public List<Call> Calls=new List<Call>();
        }
        public Dictionary<int,Call> ById=new Dictionary<int,Call>();
        public List<Service> Ordered=new List<Service>();
        public void Refresh(bool force){if(!force)throw new Exception("Expected fresh service data");}
    }
    internal sealed partial class Network
    {
        readonly TransitData Transit=new TransitData();
        readonly Dictionary<Entity,Entity> owners=new Dictionary<Entity,Entity>();
        static Entity E(int index,int version=1)=>new Entity{Index=index,Version=version};
        static float Round(float p)=>p;
        static bool Valid(Entity e)=>e!=Entity.Null;
        static bool IsStation(Entity e)=>e==E(1);
        static string Label(Entity e,string fallback)=>fallback;
        static Pin BuildingPin(Entity e)=>new Pin{Site=e,Center=(5,7),Name="Central"};
        Entity BuildingOwner(Entity place)=>owners.TryGetValue(place,out var e)?e:Entity.Null;
        static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
        TransitData.Call Add(TransitData.Service service,int id,int place,string name)
        {
            var c=new TransitData.Call{Service=service,Waypoint=E(id),Place=E(place),
                Name=name,MapName=name,Point=(id,10),Ordinal=service.Calls.Count+1};
            service.Calls.Add(c);
            Transit.ById[id]=c;
            return c;
        }
        static void Main(){new Network().Run();}
        void Run()
        {
            owners[E(2)]=owners[E(3)]=E(1);
            var rail=new TransitData.Service{Entity=E(11),Info=(11,"Express","Train","#00f",true,false)};
            var bus=new TransitData.Service{Entity=E(12),Info=(12,"Local","Bus","#f00",false,true)};
            Transit.Ordered.Add(rail);Transit.Ordered.Add(bus);
            var seed=Add(rail,21,2,"Central");
            Add(rail,22,4,"East");
            var repeat=Add(rail,23,2,"Central");
            var west=Add(rail,24,5,"West");
            Add(bus,25,3,"Bus bay");
            var independent=Add(bus,26,6,"Corner");
            Add(bus,27,2,"Central");
            RememberStation(1,new StationAnchor{Owner=E(1)});
            RememberStation(-21,new StationAnchor(seed,E(1)));
            RememberStation(-26,new StationAnchor(independent,Entity.Null));
            dynamic result=InspectStation(new[]{1},1);
            Check(result.platforms.Count==2&&result.entrances.Count==1,"Building-only expansion");
            int entrance=result.entrances[0].token;
            Check(StationPin(entrance,out _)?.Site==E(1),"Entrance");
            result=InspectStation(new[]{-21,-26,1,-21},2);
            Check(StationPin(entrance,out _)==null,"Old token");
            Check(result.platforms.Count==3&&result.platforms[2].nearby,"Independent nearby stop");
            dynamic calls=result.platforms[0].calls;
            Check(calls.Count==3&&calls[0].next=="East"&&calls[1].next=="West","Repeated visits");
            Check(calls[2].offHours&&calls[2].next=="Bus bay","Shared platform and loop wrap");
            int token=calls[1].token;
            Check(StationPin(token,out _)?.Stop==E(23),"Exact second visit");
            west.Place=E(5,2);
            Check(StationPin(token,out _)==null,"Next stop moved under a retained waypoint");
            west.Place=E(5);
            repeat.Available=false;
            Check(StationPin(token,out _)==null,"Inactive platform");
            repeat.Available=true;
            owners[E(2)]=E(7);
            Check(StationPin(token,out _)==null,"Owner changed");
            owners[E(2)]=E(1);
            repeat.Waypoint=E(23,2);
            Check(StationPin(token,out _)==null,"Waypoint version changed");
            RememberStation(-21,new StationAnchor(seed,E(8)));
            result=InspectStation(new[]{-21,-26},3);
            Check(result.stale&&result.platforms.Count==1,"Ambiguous map index");
            int last=result.platforms[0].calls[0].token;
            ResetStationMap();
            result=InspectStation(new[]{1},4);
            Check(result.error!=""&&StationPin(last,out _)==null,"Old map revision");
            Console.WriteLine("Station inspection checks passed.");
        }
    }
}
