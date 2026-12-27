using System;

namespace CityDirections
{
    // North-up, world-aligned samples. The margin covers small pans without a
    // new request. A full-screen window still has a fixed upper bound on work.
    internal sealed class ElevationGrid
    {
        public readonly float west,north,step,scale;
        public readonly int cols,rows;
        public readonly int[] heights; // decimetres relative to sea level
        readonly float sea;
        int row;

        internal ElevationGrid(float cx,float cz,float halfWidth,float halfHeight,float scale,float sea)
        {
            this.scale=scale;
            this.sea=sea;
            float w=halfWidth*1.32f,h=halfHeight*1.32f;
            float spacing=Math.Max(2f,Math.Max(3.2f/scale,Math.Max(w/136,h/100)));
            // Quantize at quarter octaves to keep the sampling grid stable
            // when zooming or dragging the resize handle a few pixels.
            step=(float)Math.Pow(2,Math.Ceiling(Math.Log(spacing,2)*4)/4);
            west=(float)Math.Floor((cx-w)/step)*step-step;
            north=(float)Math.Ceiling((cz+h)/step)*step+step;
            cols=2+(int)Math.Ceiling((cx+w-west)/step);
            rows=2+(int)Math.Ceiling((north-(cz-h))/step);
            if(cols<3||rows<3||cols>278||rows>206)throw new ArgumentException("Invalid terrain extent");
            heights=new int[cols*rows];
        }

        // Bind a fresh, read-only height snapshot per slice. No game buffer
        // or job handle is kept between UI updates.
        internal bool Fill(Func<float,float,float> sample)
        {
            int end=Math.Min(rows,row+6144/cols);
            for(;row<end;row++){
                float z=north-row*step;
                for(int x=0;x<cols;x++){
                    float y=sample(west+x*step,z)-sea;
                    if(!(y>=-50000 && y<=50000))throw new InvalidOperationException("Unavailable ground height");
                    heights[row*cols+x]=(int)Math.Round(y*10);
                }
            }
            return row==rows;
        }
    }
}
