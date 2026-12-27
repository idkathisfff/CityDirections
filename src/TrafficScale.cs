using System;

namespace CityDirections
{
    // A road has two independent readings. The map, route, distance counter
    // and 3D renderer must all put colour boundaries at the same positions.
    internal readonly struct TrafficScale
    {
        readonly int a,b,load;
        readonly bool volume;
        public readonly bool Valid;
        public int Key=>Valid?1+a+(b<<8)+(load<<16)+(volume?1<<18:0):0;
        public int Peak=>Valid?Band(Math.Max(a,b)):0;

        // Severity runs from 0 to 255. Flow is fast, moderate, slow,
        // very slow. Volume uses an independent low-to-high blue scale.
        internal const int Moderate=107,Slow=153,VerySlow=204;
        int First=>volume?77:Moderate;
        int Second=>volume?140:Slow;
        int Third=>volume?199:VerySlow;
        int Band(int value)=>value>=Third?3:value>=Second?2:value>=First?1:0;
        static int Byte(float v)=>!(v>0)?0:v>=1?255:(int)Math.Round(v*255);

        public TrafficScale(int layer,float flow0,float flow1,float volume0,float volume1)
        {
            Valid=layer>=1&&layer<=3;
            volume=layer==2;
            load=layer==3?Math.Min(3,Byte((volume0+volume1)*.5f)/64):0;
            a=Byte(volume?volume0:1-flow0);
            b=Byte(volume?volume1:1-flow1);
            // A steady colour doesn't need a repaint for small speed changes.
            if(Band(a)==Band(b))a=b=Band(a)==0?0:Band(a)==1?First:Band(a)==2?Second:Third;
        }

        int Crossing(int threshold,int start,int end)
        {
            int pos=(int)Math.Round(255.0*(threshold-a)/(b-a));
            return pos>start&&pos<end?pos:end;
        }

        // The UI receives pairs of (curve index, ink). Two bits for colour,
        // two for line weight and two bytes for the trimmed ends of the cubic.
        // Most roads need one small integer in addition to the existing index.
        public bool Next(ref int cursor,out int ink)
        {
            ink=0;
            if(!Valid||cursor>=255)return false;
            int end=255;
            if(a!=b){
                end=Crossing(First,cursor,end);
                end=Crossing(Second,cursor,end);
                end=Crossing(Third,cursor,end);
            }
            int value=(int)(a+(b-a)*((cursor+end)/510.0));
            ink=Band(value)|(load<<2)|(cursor<<4)|((255-end)<<12);
            cursor=end;
            return true;
        }

        public static float Start(int ink)=>((ink>>4)&255)/255f;
        public static float End(int ink)=>1-(ink>>12)/255f;
    }
}
