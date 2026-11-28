using System;

namespace QibaiDesktop
{
    // The two painted wing membranes are behind a separate, registered copy
    // of the frontal figure. Both hinge at the shoulder; their tips follow the
    // stroke a little later. Nothing is flipped when the pointer changes course.
    sealed class FlightPose
    {
        static readonly int[] wingX = { 0, 70, 145, 212, 272, 330, 384 };
        static readonly int[] wingY = { 228, 282, 350, 427, 490, 568 };
        static readonly int[] bodyX = { 108, 171, 212, 245, 280, 320, 341, 363, 380, 384, 389, 403, 421, 447, 490, 550, 611, 658 };
        static readonly int[] bodyY = { 12, 148, 270, 366, 450, 521, 565, 605, 640, 664, 696, 718, 754, 797, 820 };
        const double Tau = 2 * Math.PI;

        struct Vertex { public double X, Y, U, V; }
        readonly Vertex[] wingGrid = new Vertex[wingX.Length*wingY.Length];
        readonly Vertex[] bodyGrid = new Vertex[bodyX.Length*bodyY.Length];
        Pixels wing, body, neutral, temporary, lastSource, output;
        double sx, sy, amount, sinBank, cosBank, lift, sway, phase;

        public void SetLayers(Pixels wings, Pixels figure, Pixels neutralPose = null)
        {
            wing=wings; body=figure; neutral=neutralPose;
            sx=body.Width/768.0; sy=body.Height/832.0;
            lastSource=null; temporary=null;
            output=new Pixels(new byte[body.Bgra.Length],body.Width,body.Height);
        }

        public Pixels Render(Pixels source, double airborne, double turns)
        {
            if(airborne<=0 || wing==null || source.Width!=wing.Width || source.Height!=wing.Height) return source;
            amount=Math.Min(1,airborne);
            phase=Tau*(turns-Math.Floor(turns));
            double bank=amount*(4.75+0.65*Math.Sin(phase-0.94))*Math.PI/180;
            sinBank=Math.Sin(bank); cosBank=Math.Cos(bank);
            // Start the rise on the power stroke, then float through the return.
            lift=amount*(-11.5+6.4*Math.Sin(phase-0.95));
            sway=amount*Math.Sin(phase-1.05);
            Array.Clear(output.Bgra,0,output.Bgra.Length);
            DrawWing(false); DrawWing(true);
            int i=0;
            foreach(int y in bodyY) foreach(int x in bodyX)
            {
                double lower=Smooth((y-526)/215.0);
                // Each shoe has a flat-weight band over its toe and decoration.
                // Tighten one knee, leaving the other foot hanging under the hip.
                double knee=Smooth((x-380)/9.0)*Smooth((479-x)/58.0)*Smooth((y-640)/78.0);
                double skirt=Smooth((Math.Abs(x-386)-58)/90.0)*lower;
                double tail=Smooth((265-x)/45.0)*Smooth((y-532)/55.0)*Smooth((723-y)/70.0);
                double dx=amount*lower*(5.8*knee-2.1) + skirt*amount*(2.5+2.8*sway)
                         + tail*amount*(1.8+2.5*Math.Sin(phase-1.42));
                double dy=amount*(3.0*lower-23.5*knee)-skirt*amount*(7.0+1.7*sway)
                         + tail*amount*(4.0+2.4*Math.Sin(phase-1.35));
                bodyGrid[i++]=Register(x,y,x+dx,y+dy);
            }
            DrawGrid(bodyGrid,bodyX.Length,bodyY.Length,Front(source));
            return output;
        }

        static double Smooth(double t)
        {
            if(t<=0) return 0;
            if(t>=1) return 1;
            return t*t*(3-2*t);
        }

        Vertex Register(double u,double v,double x,double y)
        {
            double dx=x-387, dy=y-411;
            return new Vertex { X=(387+dx*cosBank-dy*sinBank)*sx,
                Y=(411+dx*sinBank+dy*cosBank+lift)*sy, U=u*sx,V=v*sy };
        }

        void DrawWing(bool right)
        {
            int i=0;
            foreach(int y in wingY) foreach(int localX in wingX)
            {
                double span=(384-localX)/384.0;
                // The outer membrane lags the bone through a change in direction.
                double beat=Math.Sin(phase-0.23*span-0.09*Smooth((y-360)/160.0));
                double angle=amount*(2.2+8.6*beat)*Math.PI/180.0;
                double depth=1-amount*(0.027+0.030*(1-beat));
                double dx=localX-384, dy=y-454;
                double x=384+depth*(dx*Math.Cos(angle)-dy*Math.Sin(angle));
                double wy=454+dx*Math.Sin(angle)+dy*Math.Cos(angle);
                double u=right?768-localX:localX;
                wingGrid[i++]=Register(u,y,right?768-x:x,wy);
            }
            DrawGrid(wingGrid,wingX.Length,wingY.Length,wing);
        }

        // During pickup or landing the greeting can still be closing/opening.
        // Remove its original static background before drawing its live arms.
        // The full-flight rest uses the original lossless foreground directly.
        Pixels Front(Pixels cel)
        {
            if(cel==neutral) return body;
            if(cel==lastSource) return temporary;
            lastSource=cel;
            if(temporary==null) temporary=new Pixels(new byte[body.Bgra.Length],body.Width,body.Height);
            byte[] dst=temporary.Bgra, front=body.Bgra, back=wing.Bgra, src=cel.Bgra;
            for(int p=0;p<src.Length;p+=4)
            {
                int a=front[p+3], wa=back[p+3];
                if(wa==0) { Copy(src,dst,p); continue; }
                int difference=0, uncovered=0;
                for(int c=0;c<4;c++)
                {
                    difference=Math.Max(difference,Math.Abs(src[p+c]-(front[p+c]+(back[p+c]*(255-a)+127)/255)));
                    uncovered=Math.Max(uncovered,Math.Abs(src[p+c]-back[p+c]));
                }
                if(difference<=3) { Copy(front,dst,p); continue; }
                if(uncovered<=2) { dst[p]=dst[p+1]=dst[p+2]=dst[p+3]=0; continue; }
                int coverage=Math.Min(255,(uncovered-2)*18);
                int newAlpha=src[p+3]-((255-coverage)*wa+127)/255;
                dst[p+3]=(byte)Math.Max(0,newAlpha);
                for(int c=0;c<3;c++)
                    dst[p+c]=(byte)Math.Max(0,Math.Min(newAlpha,src[p+c]-((255-coverage)*back[p+c]+127)/255));
            }
            return temporary;
        }

        static void Copy(byte[] src,byte[] dst,int p)
        { dst[p]=src[p]; dst[p+1]=src[p+1]; dst[p+2]=src[p+2]; dst[p+3]=src[p+3]; }

        void DrawGrid(Vertex[] grid,int columns,int rows,Pixels tex)
        {
            for(int row=1;row<rows;row++)
                for(int col=1;col<columns;col++)
                {
                    int i=row*columns+col;
                    Vertex a=grid[i-columns-1], b=grid[i-columns], c=grid[i-1], d=grid[i];
                    Triangle(a,b,d,tex); Triangle(a,d,c,tex);
                }
        }

        // Subpixel scan conversion with half-open shared edges. Work directly in
        // premultiplied colour so the fine pale outlines keep clean transparency.
        void Triangle(Vertex a,Vertex b,Vertex c,Pixels tex)
        {
            Vertex t;
            if(a.Y>b.Y) { t=a; a=b; b=t; }
            if(a.Y>c.Y) { t=a; a=c; c=t; }
            if(b.Y>c.Y) { t=b; b=c; c=t; }
            double dx1=b.X-a.X,dy1=b.Y-a.Y,dx2=c.X-a.X,dy2=c.Y-a.Y;
            double det=dx1*dy2-dx2*dy1;
            if(Math.Abs(det)<0.0001) return;
            double dux=((b.U-a.U)*dy2-(c.U-a.U)*dy1)/det;
            double dvx=((b.V-a.V)*dy2-(c.V-a.V)*dy1)/det;
            double duy=(dx1*(c.U-a.U)-dx2*(b.U-a.U))/det;
            double dvy=(dx1*(c.V-a.V)-dx2*(b.V-a.V))/det;
            int su=(int)Math.Round(dux*65536),sv=(int)Math.Round(dvx*65536);
            int first=Math.Max(0,(int)Math.Ceiling(a.Y-.5));
            int last=Math.Min(output.Height,(int)Math.Ceiling(c.Y-.5));
            double edgeSlope=dx2/dy2;
            for(int y=first;y<last;y++)
            {
                double cy=y+.5, h=cy-a.Y;
                double x0=a.X+h*edgeSlope;
                double x1=cy<b.Y ? a.X+(cy-a.Y)*(b.X-a.X)/(b.Y-a.Y) :
                    b.X+(cy-b.Y)*(c.X-b.X)/(c.Y-b.Y);
                int left=Math.Max(0,(int)Math.Ceiling(Math.Min(x0,x1)-.5));
                int right=Math.Min(output.Width,(int)Math.Ceiling(Math.Max(x0,x1)-.5));
                if(left>=right) continue;
                double w=left+.5-a.X;
                int u=(int)Math.Round((a.U+w*dux+h*duy-.5)*65536);
                int v=(int)Math.Round((a.V+w*dvx+h*dvy-.5)*65536);
                Span(tex,y,left,right,u,v,su,sv);
            }
        }

        void Span(Pixels tex,int y,int x0,int x1,int u,int v,int su,int sv)
        {
            byte[] src=tex.Bgra, dst=output.Bgra;
            int stride=tex.Width*4;
            int d=(y*output.Width+x0)*4;
            for(int x=x0;x<x1;x++,u+=su,v+=sv,d+=4)
            {
                int px=u>>16, py=v>>16;
                if((uint)px>=(uint)(tex.Width-1) || (uint)py>=(uint)(tex.Height-1)) continue;
                int p=(py*tex.Width+px)*4, q=p+stride;
                if((src[p+3]|src[p+7]|src[q+3]|src[q+7])==0) continue;
                int fx=(u>>8)&255, fy=(v>>8)&255;
                int wa=(256-fx)*(256-fy), wb=fx*(256-fy), wc=(256-fx)*fy, wd=fx*fy;
                int alpha=(src[p+3]*wa+src[p+7]*wb+src[q+3]*wc+src[q+7]*wd+32768)>>16;
                int keep=255-alpha;
                for(int k=0;k<3;k++)
                {
                    int color=(src[p+k]*wa+src[p+4+k]*wb+src[q+k]*wc+src[q+4+k]*wd+32768)>>16;
                    dst[d+k]=(byte)(color+(dst[d+k]*keep+127)/255);
                }
                dst[d+3]=(byte)(alpha+(dst[d+3]*keep+127)/255);
            }
        }
    }
}
