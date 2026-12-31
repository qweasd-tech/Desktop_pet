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
    double tuck, reach, fan, extension, brake, compression;
    // Flight state is evaluated from elapsed seconds, not the desktop's FPS.
    public int Flared {get;private set;}
    public int Gathered {get;private set;}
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
        double leg=Ease((y-270)/62)*Ease((x-97)/28);
        // Toe-down push, then tuck behind the breast. During approach the
        // feet come forward while the primaries are still spread.
        x+=leg*(63*reach-9*tuck);
        y-=leg*(40*tuck+8*reach);
        y+=compression*Ease((325-sy)/139)*17;
        x+=compression*Ease((320-sy)/200)*10;
        double tail=Ease((123-sx)/59)*Ease((sy-196)/68);
        double tx=x-105,ty=y-237;
        x+=tail*((tailC-1)*tx-tailS*ty);
        y+=tail*(tailS*tx+(tailC-1)*ty);
        // Spread rectrices about the shaft without moving the tail base.
        double spread=(ty+.69*tx)*tail*fan;
        x+=.35*spread-12*fan*tail;y+=.58*spread+5*tail*fan;
        double head=Ease((166-y)/87);
        double nx=x-222,ny=y-93;
        x+=head*((hc-1)*nx-hs*ny);
        y+=head*(hs*nx+(hc-1)*ny);
        double px=x-182,py=y-165;
        double X=-14+ca*px-sa*py+13*power*head;
        double Y=165-baseline+bob*(1-head*.65)+(sa*px+ca*py)*(1-.096*power*(1-head));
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
        double horiz=0,up=0,depth=0,fold=Ease((Math.Cos(flap)+.2)*.94)*(1-.63*brake);
        double cp=Math.Cos(pitch),sp=Math.Sin(pitch);
        int k=0;
        for(int j=0;j<=Ribs;j++){
            double s=(double)j/Ribs;
            double wrist=Ease((s-.26)/.47);
            // On recovery the wrist leads, the hand-wing folds and the tips
            // trail the upper arm. The following downstroke opens the fan.
            double delay=.13+.47*s+.31*wrist;
            double angle=.14+(.99+.145*brake)*Math.Sin(flap-delay)
                +side*bank-.10*s+.083*Math.Sin(2*flap-delay)-.49*fold*wrist;
            double flex=fold*(.11+.64*wrist);
            double sweep=s<.23?-.38:s<.46?.53:s<.67?-.03:-.65;
            sweep-=flex+.10*Math.Cos(flap-.53*s);
            double span=274.0/Ribs/Math.Sqrt(1+sweep*sweep);
            if(j!=0){
                up+=span*Math.Sin(angle);
                depth+=span*Math.Cos(angle);
                horiz+=span*sweep;
            }
            double chord=76+61*Math.Sin(2.3*s)-45*Ease((s-.55)/.33);
            chord*=(1-.32*fold*wrist)*(1+.27*brake*wrist+.1*(1-fold)*s);
            double tip=Ease((s-.73)/.27);
            chord*=1-.89*tip;
            double light=(side<0?.82:.975)+.065*Math.Sin(angle+.35)-.05*s;
            double twist=Math.Cos(flap-.8*s)*.21+.12*Math.Sin(3.8*s);
            double rim=.22+.19*bank+.045*brake;
            for(int i=0;i<=Vanes;i++,k++){
                double v=(double)i/Vanes;
                // Each pair of ribs terminates in one overlapping primary.
                double quill=(i&1)==0?0:1;
                double notch=quill*tip*(4.2+6.8*v)*(1+.55*brake);
                double x=horiz+25-v*chord-.17*depth*side-20*tip+notch*.65;
                double y=-up+(depth+24)*side*rim+(v-.4)*chord*twist+notch*Math.Sin(angle);
                double fx=-s*129+9-v*58*(1-s);
                double fy=s*53+(v-.5)*30*(1-s);
                double X=ax+Mix(fx,cp*x+sp*y,extension);
                double Y=ay+Mix(fy,cp*y-sp*x,extension);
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
    public void Paint(Graphics g,float cx,float foot,float size,bool right,double time,double elapsed,double duration,double slope){
        if(size<1)return;
        double f=Sat(elapsed/duration),remain=duration-elapsed;
        double launch=Ease(elapsed/.136),finish=Ease(remain/.158);
        double flare=Ease((.31-remain)/.21);
        brake=flare*Ease(remain/.092);
        compression=elapsed<0?Math.Sin(Math.PI*Sat((elapsed+.135)/.135)):0;
        power=launch*finish;
        tuck=Ease((elapsed-.047)/.108)*Ease((remain-.145)/.146);
        reach=Ease((.254-remain)/.144)*Ease(remain/.109);
        fan=brake*(.76+.18*Math.Sin(6*f));
        // One short gathered interval in a longer crossing. Trunk pitch
        // and wing extension stay independent until the feet touch down.
        double gather=duration<.97?0:Ease((f-.34)/.074)*Ease((.55-f)/.094);
        extension=Ease((elapsed+.014)/.085)*Ease(remain/.084)*(1-.953*gather);
        if(reach>.37&&extension>.6)Flared++;
        if(gather>.72&&power>.90)Gathered++;
        double climb=Math.Max(-.32,Math.Min(.32,slope));
        pitch=power*(climb*(1-flare)+.16*Math.Cos(Math.PI*f)+.53*flare);
        double turns=Math.Max(4,Math.Round(duration*(gray?7.5:7.15)));
        double tempo=f+.022*Math.Sin(2*Math.PI*f);
        flap=2*Math.PI*turns*tempo-.8+.19*Math.Sin(11*f);
        bank=.106*Math.Sin(2*Math.PI*f)+(gray?-.038:.038)*Math.Cos(flap)*power;
        double lean=.693*power-pitch;
        ca=Math.Cos(lean);sa=Math.Sin(lean);
        double neck=-.674*power+.76*pitch+.095*brake;
        hc=Math.Cos(neck);hs=Math.Sin(neck);
        double tail=power*(.079*Math.Sin(flap-1.1)-.12*climb)-.30*brake;
        tailC=Math.Cos(tail);tailS=Math.Sin(tail);
        bob=power*(3.9*Math.Sin(flap-.42)*(1-gather)+1.9*Math.Sin(7*time));
        Array.Clear(rgba,0,rgba.Length);
        if(extension>.061)Wing(-1);
        Torso();
        if(extension>.061)Wing(1);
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
