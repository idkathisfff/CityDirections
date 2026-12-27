using System;
using System.Collections.Generic;

namespace CityDirections
{
    // Lane flow describes movement relative to the road. Estimate a stream
    // speed first, then intersect it with the car/bus and corner limits.
    internal static class RoadPace
    {
        internal static double Speed(double road,double vehicle,byte loss)
            =>Math.Min(vehicle,road*Math.Max(.10,1-loss/256.0));

        // Green readings still include normal variation between vehicles.
        // Keep a small margin there. Blend continuously through the moderate
        // band and use the full measured slowdown for a supported queue.
        internal static byte Loss(byte offset,float demand)
        {
            if(offset==0)return 0;
            double slow=Math.Min(1,Math.Max(0,(offset/256.0-.42)/.18));
            double weight=.125+.875*slow*slow*(3-2*slow);
            // A fresh full traversal contributes 1/8 to a history slot.
            // Duration counts time spent stationary too, unlike distance.
            // Negative demand means there is no independent sample.
            if(demand>=0)weight*=Math.Min(1,demand*8);
            return (byte)Math.Round(offset*weight);
        }

        // Lane history is directional, while the game's flow view pools
        // lanes. A slow turn lane alone cannot establish a motorway queue.
        // Require progressively stronger evidence for larger speed losses.
        // Keep a small allowance for variation even when the road is green.
        const int Mild=14;
        static double Supported(double severity)
        {
            if(severity<=TrafficScale.Moderate)return Mild;
            if(severity<=TrafficScale.Slow)
                return Mild+(43-Mild)*(severity-TrafficScale.Moderate)/(TrafficScale.Slow-TrafficScale.Moderate);
            if(severity<=TrafficScale.VerySlow)
                return 43+(205-43)*(severity-TrafficScale.Slow)/(TrafficScale.VerySlow-TrafficScale.Slow);
            return severity*256/255;
        }

        internal static byte Confirm(byte lane,float first,float last)
        {
            if(lane<=Mild||!(first>=0&&first<=1&&last>=0&&last<=1))return lane;
            double low=(1.0-Math.Max(first,last))*255,high=(1.0-Math.Min(first,last))*255;
            if(high<=TrafficScale.Moderate)return Mild;
            if(Supported(low)>=lane)return lane;
            if(high-low<1)return (byte)Math.Min(lane,Math.Round(Supported((low+high)*.5)));
            // A red end must not slow the entire edge. Average travel time
            // over the clipped span, in either direction, rather than speed.
            double pace=0;
            const int samples=8;
            for(int i=0;i<samples;i++){
                double allowed=Supported(low+(high-low)*(i+.5)/samples);
                pace+=1/Math.Max(.10,1-Math.Min(lane,allowed)/256);
            }
            return (byte)Math.Min(lane,Math.Round(256*(1-samples/pace)));
        }

        internal static bool NeedsRoad(byte loss)=>loss>Mild;
    }

    // Times for a passenger-car trip. Distances are in metres. The simulation
    // expresses road speed in twice m/s, including the pathfinder's speed cap.
    internal sealed class DriveTiming
    {
        internal const float MaxGameSpeed=50; // existing 90 km/h routing cap
        internal static float RoadSpeed(float gameSpeed)=>
            gameSpeed>0 && !float.IsInfinity(gameSpeed)?gameSpeed*.5f:0;

        // A planning model, independent of the player's vehicle or simulation
        // speed. Traffic slows cruising. It never changes the clear-road pass.
        const double Acceleration=2.4,Braking=3.2,Lateral=2.4;
        [Flags] internal enum Control { None=0, Turn=1, UTurn=2, Circle=4, Stop=8, Yield=16, Signal=32, JunctionTurn=64 }
        struct Section
        {
            public double Length,CurveLimit,Clear,Usual;
            public bool Stop;
        }
        readonly List<Section> sections=new List<Section>();
        double[] boundary;
        int signals,junctionTurns;
        bool lastSignal;
        internal int Count=>sections.Count;

        // Predicted elapsed simulation seconds (60 ticks), separate from
        // the speed-sign estimate. Lornoston calibration, see TESTING.md.
        // The observed queue and crossing penalties partly overlap.
        internal float Simulation(float clear,float usual,bool ideal=false)
            =>ideal?clear*.5f:clear*.5f+(usual-clear)*.25f+2.75f*junctionTurns+2*signals;

        // Sum both halves so an S bend isn't mistaken for a straight lane.
        internal static double Bend(double ax,double az,double bx,double bz,double cx,double cz)
        {
            double Angle(double x,double z,double u,double v)=>Math.Atan2(Math.Abs(x*v-z*u),x*u+z*v);
            return Angle(ax,az,bx,bz)+Angle(bx,bz,cx,cz);
        }

        internal void Add(float length,float gameSpeed,byte offset,double radians,Control control)
        {
            if(!(length>0)||float.IsInfinity(length))throw new ArgumentOutOfRangeException(nameof(length));
            double cap=RoadSpeed(MaxGameSpeed);
            if(radians>.075 && !double.IsInfinity(radians) && length>=1)
                cap=Math.Min(cap,Math.Max(3.0,Math.Sqrt(Lateral*length/radians)));
            if((control&Control.UTurn)!=0)cap=Math.Min(cap,15/3.6);
            if((control&Control.Circle)!=0)cap=Math.Min(cap,30/3.6);
            if((control&Control.Turn)!=0)cap=Math.Min(cap,32/3.6);
            if((control&Control.Yield)!=0)cap=Math.Min(cap,35/3.6);
            bool signal=(control&Control.Signal)!=0;
            if(signal&&!lastSignal)signals++;
            lastSignal=signal;
            if((control&Control.JunctionTurn)!=0)junctionTurns++;
            sections.Add(new Section{Length=length,CurveLimit=cap,Stop=(control&Control.Stop)!=0});
            Update(Count-1,gameSpeed,offset);
        }

        internal bool Update(int i,float gameSpeed,byte offset)
        {
            var s=sections[i];
            double speed=RoadSpeed(gameSpeed);
            if(speed<=0)speed=30/3.6; // small connecting curves without a lane speed
            double clear=Math.Min(s.CurveLimit,speed);
            // Flow already reflects actual slow movement. Never charge for a
            // tight bend twice if it is itself the reason for reduced flow.
            double usual=RoadPace.Speed(speed,clear,offset);
            if(clear==s.Clear && usual==s.Usual)return false;
            s.Clear=clear;s.Usual=usual;
            sections[i]=s;
            return true;
        }

        internal bool Measure(out float free,out float usual)
        {
            free=usual=0;
            if(Count==0)return false;
            if(boundary==null||boundary.Length<Count+1)boundary=new double[Count+1];
            free=(float)Seconds(false);
            usual=Math.Max(free,(float)Seconds(true));
            return free>0 && usual>0 && !float.IsInfinity(usual);
        }

        // Work in squared speeds. Forward acceleration and reverse braking
        // constraints propagate across lane boundaries, including short
        // pieces at junctions. A lane split never introduces a new start.
        double Seconds(bool traffic)
        {
            boundary[0]=0;
            for(int i=0;i<Count;i++){
                var s=sections[i];
                double v=traffic?s.Usual:s.Clear;
                boundary[i]=s.Stop?0:Math.Min(v*v,boundary[i]);
                boundary[i+1]=Math.Min(v*v,boundary[i]+2*Acceleration*s.Length);
            }
            boundary[Count]=0;
            double total=0;
            for(int i=Count-1;i>=0;i--){
                var s=sections[i];
                double end=boundary[i+1];
                double begin=boundary[i]=Math.Min(boundary[i],end+2*Braking*s.Length);
                double limit=traffic?s.Usual:s.Clear;
                double peak2=(2*Acceleration*Braking*s.Length+Braking*begin+Acceleration*end)/(Acceleration+Braking);
                peak2=Math.Min(peak2,limit*limit);
                double peak=Math.Sqrt(peak2);
                double cruise=s.Length-(peak2-begin)/(2*Acceleration)-(peak2-end)/(2*Braking);
                total+=(peak-Math.Sqrt(begin))/Acceleration+(peak-Math.Sqrt(end))/Braking+
                    Math.Max(0,cruise)/peak;
            }
            return total;
        }
    }
}
