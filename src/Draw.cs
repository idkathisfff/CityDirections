using System;
using Colossal.Mathematics;
using Game;
using Game.Rendering;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace CityDirections
{
    public partial class DirectionsUISystem
    {
        static readonly Color Selected = new Color32(37,112,246,255);
        static readonly Color Border = new Color32(18,61,158,255);
        static readonly Color Other = new Color32(181,195,217,235);
        static readonly Color OtherBorder = new Color32(79,96,124,230);
        static readonly Color StartColor = new Color32(244,249,255,255);
        static readonly Color StopColor = new Color32(225,54,43,255);
        static readonly Color Slow = new Color32(253,164,28,255);
        static readonly Color Slowest = new Color32(207,50,40,255);
        static readonly Color Rail = new Color32(87,69,207,255);
        static readonly Color Faded = new Color32(108,126,154,205);
        // The game clears its overlay buffer every frame. Keep the expensive
        // itinerary conversion outside that loop and submit a writer that can
        // wait on other overlay producers without blocking the UI thread.
        struct Stroke
        {
            public Bezier4x3 Curve;
            public Color Color;
            public float End;
        }
        struct Section
        {
            public int First,Count;
            public float3 Center,Extent;
        }
        struct Dot
        {
            public float3 Point;
            public float Size;
            public Color Fill;
            public Dot(float3 point,float size,Color fill){Point=point;Size=size;Fill=fill;}
        }
        struct ViewVolume
        {
            public float4 Left,Right,Top,Bottom,Near,Far;
            static bool Outside(float4 plane,float3 center,float3 extent)
                =>math.dot(plane.xyz,center)+plane.w+math.dot(math.abs(plane.xyz),extent)<0;
            public bool Hidden(float3 center,float3 extent)
                =>Outside(Left,center,extent)||Outside(Right,center,extent)
                ||Outside(Top,center,extent)||Outside(Bottom,center,extent)
                ||Outside(Near,center,extent)||Outside(Far,center,extent);
        }
        struct DrawRouteJob : IJob
        {
            public OverlayRenderSystem.Buffer Buffer;
            [ReadOnly] public NativeArray<Stroke> Strokes;
            [ReadOnly] public NativeArray<Section> Sections;
            [ReadOnly] public NativeArray<Dot> Stops;
            public int ActiveSection,Surroundings;
            public ViewVolume View;
            public float Width,Progress;
            public Color Casing,AltCasing,Past,Interior,Blue;
            public Dot Origin,Destination,Focus,Hover,Vehicle;
            public float3 Cursor;
            void Pass(int start,int end,bool selected,bool border)
            {
                float width=Width*(selected?(border?1:.76f):(border?.86f:.63f));
                for(int n=start;n<end;n++){
                    var section=Sections[n];
                    if(View.Hidden(section.Center,section.Extent+Width))continue;
                    for(int i=section.First,last=i+section.Count;i<last;i++){
                        var line=Strokes[i];
                        var color=border?(selected?Casing:AltCasing):
                            selected&&Progress>=line.End?Past:line.Color;
                        Buffer.DrawCurve(color,line.Curve,width);
                    }
                }
            }
            void Mark(Dot item,bool stop=false)
            {
                if(item.Size<=0)return;
                float size=item.Size*Width;
                if(!View.Hidden(item.Point,new float3(size)))
                    Buffer.DrawCircle(Casing,item.Fill,stop?Width*.2f:size*.15f,0,new float2(0,1),item.Point,size);
            }
            public void Execute()
            {
                // Separate casing and fill passes avoid dark seams at joins.
                for(int i=0;i<Surroundings;i++){
                    var street=Strokes[i];
                    var c=street.Curve;
                    var lo=math.min(math.min(c.a,c.b),math.min(c.c,c.d));
                    var hi=math.max(math.max(c.a,c.b),math.max(c.c,c.d));
                    if(!View.Hidden((lo+hi)*.5f,(hi-lo)*.5f+Width))
                        Buffer.DrawCurve(street.Color,c,math.clamp(Width*.33f,2,12));
                }
                Pass(0,ActiveSection,false,true);
                Pass(0,ActiveSection,false,false);
                Pass(ActiveSection,Sections.Length,true,true);
                Pass(ActiveSection,Sections.Length,true,false);
                for(int i=0;i<Stops.Length;i++)Mark(Stops[i],true);
                if(Progress>=0)Buffer.DrawCircle(Interior,Blue,Width*.19f,0,new float2(0,1),Cursor,Width*2.35f);
                Mark(Vehicle);Mark(Origin);Mark(Destination);Mark(Focus);Mark(Hover);
            }
        }

        NativeList<Stroke> strokes;
        NativeList<Section> sections;
        NativeList<Dot> dots;
        Itinerary painted;
        int surroundingCount,firstActive,paintedCount,paintedFocus,paintedLevel;
        bool paintedPreview,paintedTraffic,paintedService,drawFailed;
        JobHandle writer;
        readonly Plane[] planes=new Plane[6];
        Matrix4x4 lastClip;
        ViewVolume frustum;
        void ClearDrawing()
        {
            writer.Complete();
            if(strokes.IsCreated)strokes.Dispose();
            if(sections.IsCreated)sections.Dispose();
            if(dots.IsCreated)dots.Dispose();
            painted=null;paintedCount=firstActive=0;
        }
        static float4 Coefficients(Plane p)=>new float4((float3)p.normal,p.distance);
        ViewVolume VisibleArea()
        {
            var camera=cameras.activeCamera;
            if(camera==null)return default;
            var clip=camera.projectionMatrix*camera.worldToCameraMatrix;
            if(clip.Equals(lastClip))return frustum;
            GeometryUtility.CalculateFrustumPlanes(clip,planes);
            lastClip=clip;
            frustum=new ViewVolume{
                Left=Coefficients(planes[0]),Right=Coefficients(planes[1]),
                Bottom=Coefficients(planes[2]),Top=Coefficients(planes[3]),
                Near=Coefficients(planes[4]),Far=Coefficients(planes[5])
            };
            return frustum;
        }

        static bool CloseToChord(float3 p,float3 a,float3 delta,float invLengthSquared,float tolerance2)
        {
            float t=math.saturate(math.dot(p-a,delta)*invLengthSquared);
            return math.distancesq(p,a+t*delta)<=tolerance2;
        }
        // Replace only contiguous, straight pieces at city scale. Testing
        // all the control points bounds the error over the entire cubic.
        static bool Straight(Itinerary route,int start,int end,float tolerance2)
        {
            var a=route.Links[start].Curve.a;
            var delta=route.Links[end].Curve.d-a;
            float lengthSquared=math.lengthsq(delta);
            if(lengthSquared<.01f)return false;
            float inv=1f/lengthSquared;
            for(int i=start;i<=end;i++){
                var c=route.Links[i].Curve;
                if(math.dot(c.d-c.a,delta)<0 ||
                    !CloseToChord(c.a,a,delta,inv,tolerance2)||!CloseToChord(c.b,a,delta,inv,tolerance2)||
                    !CloseToChord(c.c,a,delta,inv,tolerance2)||!CloseToChord(c.d,a,delta,inv,tolerance2))return false;
            }
            return true;
        }
        Color Congestion(int band)=>trafficLayer==2
            ?(band==3?new Color32(66,39,163,255):new Color32(87,104,219,255))
            :(band==3?Slowest:Slow);
        Color Paint(Itinerary route,int i,bool selected,bool line)
        {
            if(!selected)return Other;

            if(line)return serviceColor;
            int style=route.Links[i].Style;
            if(style==4)return route.LineColors==null?Rail:route.LineColors[i];
            return Selected;
        }
        void AddShape(Itinerary route,bool selected,bool line,float tolerance)
        {
            var lo=new float3(float.MaxValue);var hi=new float3(float.MinValue);
            int begin=strokes.Length;
            for(int i=0;i<route.Links.Count;i++){
                var c=route.Links[i].Curve;
                Color fill=Paint(route,i,selected,line);
                int first=i;
                bool traffic=selected && showTraffic && route.Links[i].Traffic.Peak>=2;
                while(!traffic && tolerance>0 && i+1<route.Links.Count && i-first<9 &&
                    (!selected || !showTraffic || route.Links[i+1].Traffic.Peak<2) &&
                    math.distancesq(route.Links[i].Curve.d,route.Links[i+1].Curve.a)<.04f &&
                    fill.Equals(Paint(route,i+1,selected,line)) && Straight(route,first,i+1,tolerance*tolerance))i++;
                var last=route.Links[i];
                if(first!=i){
                    c.d=last.Curve.d;
                    c.b=math.lerp(c.a,c.d,1f/3);c.c=math.lerp(c.a,c.d,2f/3);
                }
                if(traffic){
                    int t=0;
                    while(last.Traffic.Next(ref t,out int ink)){
                        int band=ink&3;
                        strokes.Add(new Stroke{Curve=TrafficRoad.Cut(c,ink),Color=band>=2?Congestion(band):fill,
                            End=last.Offset+last.Length*TrafficScale.End(ink)});
                    }
                }else strokes.Add(new Stroke{Curve=c,Color=fill,End=last.Offset+last.Length});
                lo=math.min(lo,math.min(math.min(c.a,c.b),math.min(c.c,c.d)));
                hi=math.max(hi,math.max(math.max(c.a,c.b),math.max(c.c,c.d)));
                if(strokes.Length-begin>=12 || i==route.Links.Count-1){
                    sections.Add(new Section{First=begin,Count=strokes.Length-begin,Center=(lo+hi)*.5f,Extent=(hi-lo)*.5f});
                    lo=new float3(float.MaxValue);hi=new float3(float.MinValue);begin=strokes.Length;
                }
            }
        }
        void PrepareDrawing(Itinerary route,bool line,float zoom)
        {
            int count=route==null?0:line?1:search.Routes.Count;
            int level=zoom>6500?3:zoom>2600?2:zoom>900?1:0;
            bool preview=step>=0&&!line;
            if(strokes.IsCreated && painted==route && paintedCount==count && paintedFocus==focusedStop &&
               paintedLevel==level && paintedPreview==preview && paintedTraffic==showTraffic && paintedService==line)return;

            if(!strokes.IsCreated){
                strokes=new NativeList<Stroke>(256,Allocator.Persistent);
                sections=new NativeList<Section>(24,Allocator.Persistent);
                dots=new NativeList<Dot>(24,Allocator.Persistent);
            }else{
                writer.Complete();
                strokes.Clear();sections.Clear();dots.Clear();
            }
            firstActive=surroundingCount=0;
            if(route!=null){
                if(showTraffic)foreach(var road in highlightedRoads){
                    int t=0;
                    while(road.Color.Next(ref t,out int ink)){
                        int band=ink&3;
                        if(band<2)continue;
                        var color=Congestion(band);
                        color.a=band==3?.72f:.55f;
                        strokes.Add(new Stroke{Curve=TrafficRoad.Cut(road.Curve,ink),Color=color});
                    }
                }
                surroundingCount=strokes.Length;
                float tolerance=level==3?2.7f:level==2?1f:level==1?.35f:0;
                if(!line && !preview){
                    foreach(var alt in search.Routes)if(alt!=route)AddShape(alt,false,false,tolerance);
                }
                firstActive=sections.Length;
                AddShape(route,true,line,preview?0:tolerance);
                if(route.Journey!=null && !preview){
                    foreach(var leg in route.Journey.legs){
                        if(leg.line==null || leg.stops==null)continue;
                        for(int i=0;i<leg.stops.Count;i++){
                            var stop=leg.stops[i];
                            bool endpoint=i==0||i==leg.stops.Count-1;
                            if(stop.id==focusedStop || (!endpoint&&level==3))continue;
                            if(network.Transit.ById.TryGetValue(stop.id,out var call))
                                dots.Add(new Dot(call.Point,endpoint?1.9f:1.16f,StartColor));
                        }
                    }
                }
            }
            painted=route;paintedCount=count;paintedFocus=focusedStop;paintedLevel=level;
            paintedPreview=preview;paintedTraffic=showTraffic;paintedService=line;
        }
        internal void Draw()
        {
            if(!open || overlay==null || drawFailed || Game.SceneFlow.GameManager.instance.gameMode!=GameMode.Game)return;
            bool line=ViewingLine&&serviceShape!=null;
            var route=line?serviceShape:Active;
            if(route==null && pins[0]==null && pins[1]==null && !pinTool.Hovering && focusedStop==0)return;
            try{
                float zoom=cameras.zoom;
                if(!math.isfinite(zoom))zoom=200;
                PrepareDrawing(route,line,zoom);
                var job=new DrawRouteJob{
                    Strokes=strokes.AsArray(),Sections=sections.AsArray(),Stops=dots.AsArray(),ActiveSection=firstActive,Surroundings=surroundingCount,
                    View=VisibleArea(),Width=math.clamp(zoom*.008f,mode==RouteLogic.Observe?1.55f:3.4f,160f),
                    Casing=Border,AltCasing=OtherBorder,Past=Faded,Interior=StartColor,Blue=Selected,Progress=-1
                };
                // Entity reads stay on the main thread. The job receives points
                // and immutable geometry, never world state or managed objects.
                if(line){
                    if(network.Valid(highlighted)&&EntityManager.HasComponent<Game.Objects.Transform>(highlighted))
                        job.Vehicle=new Dot(EntityManager.GetComponentData<Game.Objects.Transform>(highlighted).m_Position,2.8f,Selected);
                }else{
                    if(route!=null && step>=0){job.Progress=distance;job.Cursor=route.PointAt(distance);}
                    if(pins[0]!=null&&!following)job.Origin=new Dot(pins[0].Kind!=null?pins[0].Marker:route?.Start??pins[0].Position,2.7f,StartColor);
                    if(pins[1]!=null)job.Destination=new Dot(pins[1].Kind!=null?pins[1].Marker:route?.End??pins[1].Position,3.1f,StopColor);
                }
                if(step<0 && focusedStop!=0 && network.Transit.ById.TryGetValue(focusedStop,out var focused))
                    job.Focus=new Dot(focused.Point,2.6f,StartColor);
                if(picking>=0&&pinTool.Hovering)
                    job.Hover=new Dot(pinTool.Hover,2.3f,picking==2?Selected:picking==0?StartColor:StopColor);
                job.Buffer=overlay.GetBuffer(out var ready);
                writer=job.Schedule(JobHandle.CombineDependencies(ready,writer));
                overlay.AddBufferWriter(writer);
            }catch(Exception e){
                drawFailed=true;
                Mod.Log.Error(e,"Street overlay unavailable");
                notice="Street overlay unavailable. The route overview is still active.";
                dirty=true;
            }
        }
    }
}
