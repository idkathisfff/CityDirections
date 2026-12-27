using System;
using System.Globalization;
using CityDirections;

static class ElevationTests
{
    static int checks;
    static void Check(bool value,string message)
    {
        if(!value)throw new Exception("Terrain check failed for "+message);
        checks++;
    }

    public static void Run()
    {
        var r=new Random(17017);
        for(int i=0;i<250;i++){
            int w=r.Next(300,4150),h=r.Next(160,2400);
            float x=r.Next(-15000,15000),z=r.Next(-15000,15000);
            float scale=(float)Math.Pow(2,r.Next(-30,14)/4.0);
            float hw=Math.Min(90000,w*.5f/scale),hh=Math.Min(90000,h*.5f/scale);
            var g=new ElevationGrid(x,z,hw,hh,scale,511.7f);
            Check(g.west+g.step<=x-hw && g.north-g.step>=z+hh &&
                g.west+g.step*(g.cols-2)>=x+hw && g.north-g.step*(g.rows-2)<=z-hh,"sample margins");
            Check(g.cols<=278 && g.rows<=206 && g.heights.Length==g.cols*g.rows,"bounded grid");
            int work=0,previous=0,passes=0;
            float Ground(float u,float v){work++;return 511.7f+u*.017f-v*.008f;}
            bool done=false;
            while(!done){
                done=g.Fill(Ground);
                if(work-previous>6144 || work==previous || ++passes>10)throw new Exception("Work budget exceeded");
                previous=work;
            }
            Check(work==g.heights.Length && g.Fill(Ground) && work==g.heights.Length,"single sample per vertex");
            for(int j=0;j<g.heights.Length;j+=313){
                float expected=(g.west+g.step*(j%g.cols))*.017f-(g.north-g.step*(j/g.cols))*.008f;
                if(Math.Abs(g.heights[j]*.1f-expected)>.052)throw new Exception("Terrain axis or altitude error");
            }
        }
        var flat=new ElevationGrid(0,0,110,55,1.5f,400);
        while(!flat.Fill((x,z)=>375.6f)){}
        Check(Array.TrueForAll(flat.heights,n=>n==-244),"below sea level");
        bool rejected=false;
        try{new ElevationGrid(100,100,90,90,1,0).Fill((x,z)=>float.NaN);}
        catch(InvalidOperationException){rejected=true;}
        Check(rejected,"missing elevation");
        Console.WriteLine(checks+" elevation checks passed");
    }

    // Only the offline replay uses this deterministic surface. The production
    // reader obtains each ground elevation from TerrainUtils.SampleHeight.
    // Use irregular valleys and slopes at several scales for the lighting
    // and contour tests. A regular wave surface can hide sampling artifacts.
    static double Noise(double x,double z)
    {
        double Dot(int i,int j){
            uint h=unchecked((uint)i*0x1f1f1f1fu+(uint)j*0xa273f477u);
            h=unchecked((h^(h>>15))*0x85ebca6bu);
            h^=h>>13;
            double a=x-i,b=z-j;
            if((h&1)!=0)a=-a;
            if((h&2)!=0)b=-b;
            return (h&4)!=0?a+.45*b:b+.45*a;
        }
        double Blend(double s)=>s*s*s*(s*(s*6-15)+10);
        int u=(int)Math.Floor(x),v=(int)Math.Floor(z);
        double p=Blend(x-u),q=Blend(z-v);
        return ((1-p)*Dot(u,v)+p*Dot(u+1,v))*(1-q)+((1-p)*Dot(u,v+1)+p*Dot(u+1,v+1))*q;
    }

    static float Fixture(float x,float z)
    {
        double u=x+460*Noise(z/1440.0,x/1770.0)+115*Noise(x/470.0,z/350.0);
        double v=z+540*Noise(x/1230.0,z/1310.0)+135*Noise(z/425.0,x/490.0);
        double R(double a,double b)=>Math.Exp(-a*a-b*b);
        double ridge=570*R((u+5400)/2050,(v-180)/3600)
            +340*R((u+3990)/1230,(v+1360)/1400)
            +410*R((u-3350)/1690,(v-2350)/1750)
            +295*R((u-6950)/1390,(v+2700)/2050)
            +150*R((u+350)/2200,(v-3000)/970);
        double texture=1.16,a=u/1490,b=v/1260,gain=.63;
        for(int k=0;k<6;k++){
            texture-=gain*Math.Abs(Noise(a+5.4,b-17.2));
            double t=a;
            a=1.59*a-1.3*b;
            b=1.3*t+1.59*b;
            gain*=.57;
        }
        return 512+(float)(19+ridge*Math.Max(.28,texture)+16*Noise(u/690,v/420)+14*Noise(u/320,v/285));
    }

    public static void Replay(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        float Arg(int i)=>float.Parse(args[i],CultureInfo.InvariantCulture);
        var g=new ElevationGrid(Arg(3),Arg(4),Arg(5),Arg(6),Arg(7),512);
        while(!g.Fill(Fixture)){}
        Console.Write("{\"mapVersion\":"+Arg(1)+",\"id\":"+Arg(2)+",\"grid\":{\"west\":"+g.west.ToString("R")+
            ",\"north\":"+g.north.ToString("R")+",\"step\":"+g.step.ToString("R")+",\"cols\":"+g.cols+
            ",\"rows\":"+g.rows+",\"scale\":"+g.scale.ToString("R")+",\"heights\":["+string.Join(",",g.heights)+"]}}");
    }
}
