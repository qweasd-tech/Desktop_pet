using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// The white and grey birds use their own side view and preening plumage.
// All measurements are in the standing bird's 453-unit local frame.
internal sealed class JavaFlight : IDisposable {
    const int Cell=362, W=464, H=432, BodyN=29, Ribs=28, Vanes=32;
    const double K=W/792.0;
    readonly int[] bird, plume;
    readonly int[] rgba=new int[W*H];
    readonly Bitmap layer=new Bitmap(W,H,PixelFormat.Format32bppPArgb);
    readonly bool gray;
    readonly int baseline;
    readonly Vertex[] body=new Vertex[(BodyN+1)*(BodyN+1)];
    readonly Vertex[] wing=new Vertex[(Ribs+1)*(Vanes+1)];
    double power, ca,sa, hc,hs, tailC,tailS, bob, flap, bank, pitch;
    struct Vertex {
        public double X,Y,U,V,L;
        public Vertex(double x,double y,double u,double v,double light) {
            X=x*K+W*.5; Y=y*K+340; U=u;V=v;L=light;
        }
    }
    public JavaFlight(bool gray,Bitmap sheet) {
        this.gray=gray; baseline=gray?333:336;
        bird=Crop(sheet,gray?2:0,1);
        plume=Crop(sheet,gray?3:1,2);
    }
    static int[] Crop(Bitmap sheet,int x,int y) {
        var a=new int[Cell*Cell];
        using(var b=new Bitmap(Cell,Cell,PixelFormat.Format32bppPArgb)){
            using(var g=Graphics.FromImage(b)) {
                g.CompositingMode=CompositingMode.SourceCopy;
                g.DrawImage(sheet,new Rectangle(0,0,Cell,Cell),new Rectangle(x*Cell,y*Cell,Cell,Cell),GraphicsUnit.Pixel);
            }
            var d=b.LockBits(new Rectangle(0,0,Cell,Cell),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(d.Scan0,a,0,a.Length); } finally { b.UnlockBits(d); }
            for(int i=0;i<a.Length;i++)if(((uint)a[i]>>24)<12)a[i]=0;
        }
        return a;
    }
    static double Sat(double f){return f<0?0:f>1?1:f;}
    static double Ease(double f){f=Sat(f);return f*f*(3-2*f);}
    static double Mix(double a,double b,double f){return a+(b-a)*f;}
    static int Lerp(int a,int b,int f) {
        unchecked {
            int k=256-f;
            return ((((a&0xff00ff)*k+(b&0xff00ff)*f)>>8)&0xff00ff) |
                ((((a>>8)&0xff00ff)*k+((b>>8)&0xff00ff)*f)&(int)0xff00ff00);
        }
    }
    void Face(Vertex a,Vertex b,Vertex c,int[] src) {
        double x1=b.X-a.X,y1=b.Y-a.Y,x2=c.X-a.X,y2=c.Y-a.Y;
        double det=x1*y2-x2*y1;
        if(Math.Abs(det)<.015)return;
        int left=Math.Max(0,(int)Math.Ceiling(Math.Min(a.X,Math.Min(b.X,c.X))));
        int right=Math.Min(W-1,(int)Math.Max(a.X,Math.Max(b.X,c.X)));
        int top=Math.Max(0,(int)Math.Ceiling(Math.Min(a.Y,Math.Min(b.Y,c.Y))));
        int bottom=Math.Min(H-1,(int)Math.Max(a.Y,Math.Max(b.Y,c.Y)));
        double du=y2/det,dv=-y1/det;
        for(int y=top;y<=bottom;y++){
            double u=(left-a.X)*du-(y-a.Y)*x2/det;
            double v=(left-a.X)*dv+(y-a.Y)*x1/det;
            bool entered=false;
            for(int x=left;x<=right;x++,u+=du,v+=dv){
                if(u<-.000001 || v<-.000001 || u+v>1.000001){if(entered)break;continue;}
                entered=true;
                double t=1-u-v;
                double tu=t*a.U+u*b.U+v*c.U,tv=t*a.V+u*b.V+v*c.V;
                int i=(int)tu,j=(int)tv,idx=j*Cell+i;
                if(i<0||j<0||i>=Cell-1||j>=Cell-1)continue;
                int fx=(int)((tu-i)*256),fy=(int)((tv-j)*256);
                int pix=Lerp(Lerp(src[idx],src[idx+1],fx),Lerp(src[idx+Cell],src[idx+Cell+1],fx),fy);
                int alpha=(int)((uint)pix>>24);
                if(alpha<5)continue;
                double lit=t*a.L+u*b.L+v*c.L;
                int r=Math.Min(alpha,(int)(((pix>>16)&255)*lit+.5));
                int g=Math.Min(alpha,(int)(((pix>>8)&255)*lit+.5));
                int blue=Math.Min(alpha,(int)((pix&255)*lit+.5));
                int n=y*W+x, old=rgba[n];
                if(alpha<255 && old!=0){
                    int rem=255-alpha;
                    r+=((old>>16)&255)*rem/255;
                    g+=((old>>8)&255)*rem/255;
                    blue+=(old&255)*rem/255;
                    alpha+=(int)((uint)old>>24)*rem/255;
                }
                rgba[n]=(alpha<<24)|(r<<16)|(g<<8)|blue;
            }
        }
    }
    void Patch(Vertex[] p,int i,int w,int[] source){
        Face(p[i],p[i+1],p[i+w],source);
        Face(p[i+1],p[i+w+1],p[i+w],source);
    }
    // Torso pitches into flight. The neck compensates at the skull base;
    // tail and ankle hinges retract independently of the shoulders.
    Vertex Joint(double x,double y) {
        double sx=x,sy=y;
        double leg=Sat((y-272)/62)*Ease((x-89)/25)*power;
        x-=leg*37;y-=leg*61;
        double tail=Ease((123-sx)/59)*Ease((sy-196)/68);
        double tx=x-105,ty=y-237;
        x+=tail*((tailC-1)*tx-tailS*ty);
        y+=tail*(tailS*tx+(tailC-1)*ty);
        double head=Ease((166-y)/87);
        double nx=x-222,ny=y-93;
        x+=head*((hc-1)*nx-hs*ny);
        y+=head*(hs*nx+(hc-1)*ny);
        double px=x-182,py=y-165;
        double X=-14+ca*px-sa*py;
        double Y=165-baseline+bob+(sa*px+ca*py)*(1-.10*power*(1-head));
        double shade=1-.075*power*Ease((sy-105)/80)*Ease((212-sx)/110);
        return new Vertex(X,Y,gray?361-sx:sx,sy,shade);
    }
    void Torso(){
        for(int j=0,k=0;j<=BodyN;j++){
            double y=18+j*330.0/BodyN;
            for(int i=0;i<=BodyN;i++,k++){
                body[k]=Joint(17+i*314.0/BodyN,y);
                if(i>0&&j>0)Patch(body,k-BodyN-2,BodyN+1,bird);
            }
        }
    }
    // Integrate the local span tangent from shoulder to elbow, wrist and
    // primary tips. The near and far wing share a beat, but not a projection.
    void Wing(int side) {
        Vertex attach=Joint(177,140);
        double ax=(attach.X-W*.5)/K,ay=(attach.Y-340)/K;
        double horiz=0,up=0,depth=0,fold=Sat(-Math.Cos(flap));
        double cp=Math.Cos(pitch),sp=Math.Sin(pitch);
        int k=0;
        for(int j=0;j<=Ribs;j++){
            double s=(double)j/Ribs;
            double wrist=Ease((s-.26)/.47);
            double angle=.12+1.09*Math.Sin(flap-.12-.62*s-.34*wrist)
                +side*bank-.16*s+.11*Math.Sin(flap*2+s);
            double flex=fold*(.08+.35*wrist);
            double sweep=s<.23?-.38:s<.46?.53:s<.67?-.03:-.65;
            sweep-=flex+.10*Math.Cos(flap-.53*s);
            double span=260.0/Ribs/Math.Sqrt(1+sweep*sweep);
            if(j!=0){
                up+=span*Math.Sin(angle);
                depth+=span*Math.Cos(angle);
                horiz+=span*sweep;
            }
            double chord=76+61*Math.Sin(2.3*s)-45*Ease((s-.55)/.33);
            chord*=1-.20*fold*wrist;
            double tip=Ease((s-.73)/.27);
            chord*=1-.89*tip;
            double light=(side<0?.82:.975)+.065*Math.Sin(angle+.35)-.05*s;
            double twist=Math.Cos(flap-.8*s)*.21+.12*Math.Sin(3.8*s);
            double rim=.17+.18*bank;
            for(int i=0;i<=Vanes;i++,k++){
                double v=(double)i/Vanes;
                // Each pair of ribs terminates in one overlapping primary.
                double quill=(i&1)==0?0:1;
                double notch=quill*tip*(3.2+3.7*v);
                double x=horiz+25-v*chord-.17*depth*side-20*tip+notch*.65;
                double y=-up+(depth+24)*side*rim+(v-.4)*chord*twist+notch*Math.Sin(angle);
                double fx=-s*103+9-v*55*(1-s);
                double fy=s*86+(v-.5)*31*(1-s);
                double X=ax+Mix(fx,cp*x+sp*y,power);
                double Y=ay+Mix(fy,cp*y-sp*x,power);
                // Sample each bird's real flight feathers from its open wing.
                double bulge=Math.Sin(Math.PI*s);
                double U=Mix(229+69*s+13*bulge,176+117*s-6*bulge,v);
                double V=Mix(148+128*s-11*bulge,158+122*s+8*bulge,v);
                if(gray){U-=1.5;V+=1;}
                double lit=light+.062*(.5-v)+.04*quill*Ease((s-.29)/.4);
                wing[k]=new Vertex(X,Y,U,V,lit);
                if(i>0&&j>0)Patch(wing,k-Vanes-2,Vanes+1,plume);
            }
        }
    }
    public void Paint(Graphics g,float cx,float foot,float size,bool right,double time,double strength,double pitch) {
        if(size<1)return;
        power=Ease(strength);
        this.pitch=Math.Max(-.49,Math.Min(.49,pitch))*power;
        flap=time*35.65+.48*Math.Sin(time*5.1)+(gray?1.64:0);
        bank=.073*Math.Sin(5*time)+.055*Math.Cos(flap);
        double lean=.632*power-this.pitch;
        ca=Math.Cos(lean);sa=Math.Sin(lean);
        double neck=-.638*power+.38*this.pitch;
        hc=Math.Cos(neck);hs=Math.Sin(neck);
        double tail=power*(.087*Math.Sin(flap-1.1)+.19*this.pitch);
        tailC=Math.Cos(tail);tailS=Math.Sin(tail);
        bob=power*(3.4*Math.Sin(flap-.4)+2*Math.Sin(7*time));
        Array.Clear(rgba,0,rgba.Length);
        if(power>.002)Wing(-1);
        Torso();
        if(power>.002)Wing(1);
        var d=layer.LockBits(new Rectangle(0,0,W,H),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try{Marshal.Copy(rgba,0,d.Scan0,rgba.Length);}finally{layer.UnlockBits(d);}
        var restore=g.Save();
        try{
            float scale=(float)(size/453.0/K);
            g.TranslateTransform(cx,foot);
            g.ScaleTransform(right?scale:-scale,scale);
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            g.DrawImage(layer,new Rectangle(-W/2,-340,W,H),0,0,W,H,GraphicsUnit.Pixel);
        }finally{g.Restore(restore);}
    }
    public void Dispose(){layer.Dispose();}
}
