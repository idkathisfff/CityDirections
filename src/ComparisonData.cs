using System;
using System.Collections.Generic;
using System.Text;
using Game.Pathfind;
using Game.Routes;
using Unity.Entities;
using Unity.Mathematics;

namespace CityDirections
{
    internal sealed partial class TripQuery
    {
        // The normal selection is retained by the theoretical search. Never
        // reprice it in place, as the route list and preview share that object.
        internal Itinerary PriorSelection => savedRoutes!=null && PreviousChoice>=0 &&
            PreviousChoice<savedRoutes.Count ? savedRoutes[PreviousChoice] : null;
    }

    internal sealed partial class Itinerary
    {
        // A directed sequence, not a name, unordered street set or hash of
        // the painted line. Repeated visits to a stop must remain distinct.
        internal string ComparisonIdentity(Network net)
        {
            var key=new StringBuilder();
            void AddId(Entity e)=>key.Append(e.Index).Append('.').Append(e.Version).Append('/');
            void AddPosition(float3 p)=>key.Append((int)math.round(p.x*10)).Append(',')
                .Append((int)math.round(p.y*10)).Append(',').Append((int)math.round(p.z*10)).Append('/');
            if(Source!=null)foreach(var step in Source){
                AddId(step.m_Target);
                key.Append((int)math.round(step.m_TargetDelta.x*100000)).Append(',')
                   .Append((int)math.round(step.m_TargetDelta.y*100000)).Append(';');
            }
            key.Append('|');
            foreach(var item in Links){
                AddId(item.Entity);AddId(item.Road);
                AddPosition(item.Curve.a);AddPosition(item.Curve.b);AddPosition(item.Curve.c);AddPosition(item.Curve.d);
            }
            int leg=0;
            foreach(var ride in rides){
                if(Journey==null)return null;
                while(leg<Journey.legs.Count&&Journey.legs[leg].kind!="ride")leg++;
                if(leg>=Journey.legs.Count)return null;
                var stops=Journey.legs[leg++].stops;
                int seen=0;
                key.Append('|');AddId(ride.Line);
                key.Append(ride.FirstIndex).Append(':').Append(ride.Count).Append('/');
                if(!net.Transit.Lines.TryGetValue(ride.Line,out var service)||service.Segments.Length==0)return null;
                for(int j=0;j<=ride.Count;j++){
                    int index=(ride.FirstIndex+j)%service.Segments.Length;
                    if(!service.At.TryGetValue(index,out var call))continue;
                    if(stops==null||seen>=stops.Count||stops[seen++].id!=call.Waypoint.Index)return null;
                    AddId(call.Waypoint);AddId(call.Place);
                    key.Append(call.Ordinal).Append('/');
                }
                if(stops==null||seen!=stops.Count)return null;
            }
            return key.ToString();
        }
    }

    // Everything retained by the watchlist is a detached snapshot. These
    // objects never go into a city save or survive a world change.
    internal sealed class ComparisonSample
    {
        public float seconds,simulation,clear,meters,walk,walkMeters,ride,wait;
        public int transfers;
        public uint frame;
        public int minute;
        public string label;
        public bool theoretical;
        internal string Identity;
        internal float[][] Curves;
        internal Entity[] Links;
        internal static bool Usable(Itinerary route)=>route!=null&&!route.HasGap&&route.Links.Count>0&&
            math.isfinite(route.Seconds)&&route.Seconds>0&&math.isfinite(route.Meters)&&route.Meters>0&&
            (route.Journey==null||route.Journey.complete);

        internal bool Same(ComparisonSample other)=>other!=null&&Identity!=null&&Identity==other.Identity;
        internal bool Missing(Network network)
        {
            foreach(var lane in Links)if(!network.Valid(lane))return true;
            return false;
        }

        internal static string RouteName(Itinerary r,int mode)
        {
            if(mode==RouteLogic.Transit)return r.Services.Length>0?string.Join(" → ",r.Services):GeneratedNames.Text("Transit");
            if(!string.IsNullOrWhiteSpace(r.Via))return r.Via;
            var lengths=new Dictionary<string,double>();
            double best=0;
            string name=GeneratedNames.Text(mode==RouteLogic.Drive?"Drive":mode==RouteLogic.Walk?"Walk":"Cycle");
            foreach(var part in r.Parts){
                if(string.IsNullOrEmpty(part.Name))continue;
                lengths.TryGetValue(part.Name,out double old);
                double length=lengths[part.Name]=old+part.Meters;
                if(length>best){name=part.Name;best=length;}
            }
            return name;
        }

        internal static ComparisonSample Capture(Network network,Itinerary route,int mode,uint frame,bool theoretical=false,float clearTransit=0)
        {
            if(!Usable(route))return null;
            var trip=route.Journey;
            var record=new ComparisonSample{
                seconds=route.Seconds,simulation=math.isfinite(route.SimulationSeconds)?route.SimulationSeconds:0,
                clear=theoretical?route.Seconds:mode==RouteLogic.Drive?route.ClearDriveSeconds:clearTransit,
                walk=trip?.walkSeconds??0,walkMeters=trip?.walkMeters??0,wait=trip?.waitSeconds??0,
                ride=trip?.rideSeconds??0,transfers=trip?.transfers??0,meters=route.Meters,
                label=RouteName(route,mode),frame=frame,minute=(int)(network.DayFraction*1440)%1440,
                theoretical=theoretical,Identity=route.ComparisonIdentity(network),
                Links=route.Links.ConvertAll(l=>l.Entity).ToArray(),
                Curves=route.Lines.ConvertAll(l=>(float[])l.Clone()).ToArray()
            };
            if(!math.isfinite(record.clear)||record.clear<0)record.clear=0;
            return record;
        }

        internal static ComparisonSample Reprice(Network network,Itinerary route,int mode,NativePathfindData graph,uint frame)
        {
            if(!Usable(route))return null;
            if(mode!=RouteLogic.Transit&&mode!=RouteLogic.Drive)return Capture(network,route,mode,frame);
            if(route.Source==null||route.Source.Count==0)return null;
            foreach(var part in route.Source)if(!network.Valid(part.m_Target)||!graph.GetEdge(part.m_Target,out _))return null;
            var copy=Itinerary.Create(network,route.Source,mode,route.Meters,route.Seconds,"");
            if(!Usable(copy))return null;
            copy.Source=route.Source;copy.Via=route.Via;
            var expected=route.ComparisonIdentity(network);
            if(expected==null||copy.ComparisonIdentity(network)!=expected)return null;
            float clear=0;
            if(mode==RouteLogic.Transit){
                var times=new IdealTimes();
                var allowed=RouteUtils.GetPublicTransportMethods(network.DayFraction);
                foreach(var leg in copy.Journey.legs){
                    if(leg.kind!="ride")continue;
                    if(leg.line==null||!leg.line.active||leg.line.vehicles<=0||leg.stops==null||leg.stops.Count<2||
                       !network.Transit.ById.TryGetValue(leg.stops[0].id,out var call)||
                       call.Service.Entity.Index!=leg.line.id)return null;
                    if(times.Get(call.Service.Entity)==null)times.Add(network,call.Service,graph,allowed);
                }
                clear=copy.IdealTransit(times,false);
            }
            return Capture(network,copy,mode,frame,false,clear);
        }
    }

    internal sealed class SavedAccess
    {
        internal readonly Pin Point;
        readonly Entity place,line,service,next,nextPlace;
        readonly int ordinal;
        static TransitData.Call Next(TransitData.Call call)
        {
            var calls=call.Service.Calls;
            for(int i=1;i<calls.Count;i++){
                var candidate=calls[(call.Ordinal-1+i)%calls.Count];
                if(candidate.Place!=call.Place)return candidate;
            }
            return null;
        }
        internal SavedAccess(Network network,Pin input)
        {
            Point=new Pin{Edge=input.Edge,Stop=input.Stop,Site=input.Site,Position=input.Position,Center=input.Center,
                Front=input.Front,Name=input.Name,Kind=input.Kind,ExactEntrance=input.ExactEntrance,ExactStop=input.ExactStop};
            if(Point.Stop!=Entity.Null&&Point.Site==Entity.Null&&Point.Edge==Entity.Null){
                Point.ExactStop=true;
                if(network.EM.HasComponent<Connected>(Point.Stop))
                    place=network.EM.GetComponentData<Connected>(Point.Stop).m_Connected;
                line=network.Parent(Point.Stop);
                if(network.Transit.ById.TryGetValue(Point.Stop.Index,out var call)&&call.Waypoint==Point.Stop){
                    service=call.Service.Entity;ordinal=call.Ordinal;
                    var following=Next(call);
                    next=following?.Waypoint??Entity.Null;nextPlace=following?.Place??Entity.Null;
                }
            }
            // An ordinary station approach that used a nearby street is a
            // street pin. Never upgrade it to a different platform on rerun.
            if(Point.Edge!=Entity.Null&&Point.Site==Entity.Null&&!Point.ExactStop)Point.Stop=Entity.Null;
        }
        internal string Kind=>Point.Site!=Entity.Null?(Point.Kind=="station"?"Station":"Building"):
            Point.ExactStop?"Platform":"Street";
        internal bool Matches(Pin live)
        {
            if(live==null)return false;
            if(Point.Site!=Entity.Null)return live.Site==Point.Site&&live.Stop==Point.Stop&&
                math.distancesq(Point.Center,live.Center)<1f;
            if(Point.ExactStop)return live.Stop==Point.Stop&&live.Edge==Entity.Null&&
                math.distancesq(live.Position,Point.Position)<1;
            return live.Edge==Point.Edge&&math.distancesq(live.Position,Point.Position)<4;
        }
        internal bool Valid(Network network)
        {
            if(Point.Site!=Entity.Null)return network.Valid(Point.Site);
            if(Point.ExactStop)return network.Valid(Point.Stop)&&network.Valid(place)&&
                network.EM.HasComponent<Connected>(Point.Stop)&&
                network.EM.GetComponentData<Connected>(Point.Stop).m_Connected==place&&network.Parent(Point.Stop)==line;
            return network.Valid(Point.Edge);
        }
        internal bool Check(Network network,int mode,NativePathfindData graph)
        {
            if(!Valid(network))return false;
            if(Point.ExactStop&&mode!=RouteLogic.Transit&&mode!=RouteLogic.Walk)return false;
            if(service!=Entity.Null){
                network.Transit.Refresh(true);
                if(!network.Transit.ById.TryGetValue(Point.Stop.Index,out var call)||call.Waypoint!=Point.Stop||
                   call.Service.Entity!=service||call.Ordinal!=ordinal||!call.Available)return false;
                var following=Next(call);
                if((following?.Waypoint??Entity.Null)!=next||(following?.Place??Entity.Null)!=nextPlace)return false;
            }
            return Matches(network.Resolve(Point,mode,graph)?.Pin);
        }
    }
}
