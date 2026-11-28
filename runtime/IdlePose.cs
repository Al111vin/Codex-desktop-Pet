using System;
using System.Drawing;

namespace QibaiDesktop
{
    // Small displacements are applied to the actual authored cel, including a
    // partially closed eyelid, a tilted head, or an already curved tail.
    sealed class IdlePose
    {
        const int BreathSteps = 24, TailSteps = 16;
        const int Fraction = 256, Unit = 4096;
        static readonly int[] kernel = CubicKernel();
        static readonly int[] liftY = {0,327,379,408,444,480,513};
        static readonly double[] liftPx = {3.1,3.1,5.8,6.15,4.2,1.4,0};
        // Measured left edge of the foreground skirt on the registered canvas.
        static readonly int[] skirtY = {541,554,570,594,610,625,645,670,687,701};
        static readonly double[] skirtX = {276,272,266,257,251,246,240,235,233,233};

        struct Map
        {
            public Rectangle Bounds;
            public short[] Peak;
        }
        Map chest, tail;
        Pixels result;

        public static int BreathLevel(double value) { return (int)Math.Round(Math.Max(0,Math.Min(1,value))*BreathSteps); }
        public static int TailLevel(double value) { return (int)Math.Round(Math.Max(-1,Math.Min(1,value))*TailSteps); }

        public Pixels Render(Pixels source, int breathLevel, int tailLevel)
        {
            if (breathLevel==0 && tailLevel==0) return source;
            if (result==null || result.Width!=source.Width || result.Height!=source.Height)
                Prepare(source.Width,source.Height);
            Buffer.BlockCopy(source.Bgra,0,result.Bgra,0,source.Bgra.Length);
            if (breathLevel!=0) Warp(source,chest,breathLevel,BreathSteps,source.Width*4);
            if (tailLevel!=0) Warp(source,tail,tailLevel,TailSteps,4);
            return result;
        }

        void Prepare(int width,int height)
        {
            result=new Pixels(new byte[width*height*4],width,height);
            chest=BuildMap(width,height,169,10,615,515,true);
            tail=BuildMap(width,height,163,536,280,694,false);
        }
        static Map BuildMap(int width,int height,int x0,int y0,int x1,int y1,bool upper)
        {
            double sx=width/768.0, sy=height/832.0;
            var rect=Rectangle.FromLTRB(Math.Max(1,(int)(x0*sx)),Math.Max(1,(int)(y0*sy)),
                Math.Min(width-2,(int)Math.Ceiling(x1*sx)),Math.Min(height-2,(int)Math.Ceiling(y1*sy)));
            var map=new Map { Bounds=rect, Peak=new short[Math.Max(0,rect.Width)*Math.Max(0,rect.Height)] };
            int i=0;
            for (int y=rect.Top;y<rect.Bottom;y++)
            {
                double py=(y+.5)/sy-.5;
                double lift=Profile(py,liftY,liftPx);
                // Face and horns translate together; the hair edges and the
                // shoulders taper toward their stationary attachment to the wings.
                double radius=210-34*Ease((py-256)/58)-34*Ease((py-362)/94);
                double edge=Profile(py,skirtY,skirtX)-2.2/sx;
                double flex=Ease((py-536)/19)*(1-Ease((py-567)/126));
                for (int x=rect.Left;x<rect.Right;x++,i++)
                {
                    double px=(x+.5)/sx-.5;
                    double displacement=upper
                        ? sy*lift*Ease((radius-Math.Abs(px-389))/38)
                        : sx*14.5*flex*Ease((edge-px)/28);
                    map.Peak[i]=(short)Math.Round(displacement*Fraction);
                }
            }
            return map;
        }
        static double Ease(double t)
        {
            if(t<=0) return 0;
            if(t>=1) return 1;
            return t*t*(3-2*t);
        }
        static double Profile(double y,int[] rows,double[] values)
        {
            for(int i=1;i<rows.Length;i++)
                if(y<rows[i]) return values[i-1]+(values[i]-values[i-1])*Ease((y-rows[i-1])/(rows[i]-rows[i-1]));
            return values[values.Length-1];
        }
        static int[] CubicKernel()
        {
            // Four-tap Catmull-Rom interpolation. At integer coordinates the
            // source pixel is copied exactly. The four weights sum to unity.
            var table=new int[Fraction*4];
            for(int f=0;f<Fraction;f++)
            {
                double t=f/(double)Fraction, t2=t*t, t3=t2*t;
                int i=4*f;
                table[i]=(int)Math.Round(Unit*(-.5*t+t2-.5*t3));
                table[i+1]=(int)Math.Round(Unit*(1-2.5*t2+1.5*t3));
                table[i+3]=(int)Math.Round(Unit*(-.5*t2+.5*t3));
                table[i+2]=Unit-table[i]-table[i+1]-table[i+3];
            }
            return table;
        }
        void Warp(Pixels source,Map map,int level,int levels,int stride)
        {
            byte[] src=source.Bgra, dst=result.Bgra;
            Rectangle r=map.Bounds;
            int cell=0;
            for(int y=r.Top;y<r.Bottom;y++)
            {
                int dest=(y*source.Width+r.Left)*4;
                for(int x=r.Left;x<r.Right;x++,cell++,dest+=4)
                {
                    int delta=map.Peak[cell]*level/levels;
                    if(delta==0) continue;
                    int p=dest+(delta>>8)*stride;
                    int k=(delta&255)*4;
                    if(k==0)
                    {
                        dst[dest]=src[p]; dst[dest+1]=src[p+1];
                        dst[dest+2]=src[p+2]; dst[dest+3]=src[p+3];
                        continue;
                    }
                    int a=p-stride,b=p,c=p+stride,d=c+stride;
                    int ca=kernel[k],cb=kernel[k+1],cc=kernel[k+2],cd=kernel[k+3];
                    int alphaLimit=255;
                    for(int channel=3;channel>=0;channel--)
                    {
                        int interpolated=(src[a+channel]*ca+src[b+channel]*cb+
                            src[c+channel]*cc+src[d+channel]*cd+Unit/2)>>12;
                        int value=Math.Max(0,Math.Min(alphaLimit,interpolated));
                        dst[dest+channel]=(byte)value;
                        if(channel==3) alphaLimit=value;
                    }
                }
            }
        }
    }
}
