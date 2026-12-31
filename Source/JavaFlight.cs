using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// The white and grey birds use their own side view and preening plumage.
// All measurements are in the standing bird's 453-unit local frame.
internal sealed class JavaFlight : IDisposable {
    const int Cell=362, W=464, H=432, BodyN=38, Ribs=38, Vanes=24;
    const double K=W/792.0;
    readonly int[] bird, plume, restful, dozing;
    readonly int[] landing=new int[W*H];
    double loaf;
    public int RestFrames {get;private set;}
    public double WingReach {get;private set;}
    public int PalmLeaks {get;private set;}
    readonly int[] rgba=new int[W*H];
    readonly Bitmap layer=new Bitmap(W,H,PixelFormat.Format32bppPArgb);
    readonly bool gray;
    readonly int baseline;
    readonly Vertex[] body=new Vertex[(BodyN+1)*(BodyN+1)];
    readonly Vertex[] wing=new Vertex[(Ribs+1)*(Vanes+1)];
    double power, ca,sa, hc,hs, tailC,tailS, bob, flap, bank, pitch;
    double tuck, reach, fan, extension, brake, compression, push, settle;
    public int Descents {get;private set;}
    public int Ascents {get;private set;}
    public int Cushion {get;private set;}
    public int Hops {get;private set;}
    public const double Contact=.135;
    public static double Drop(double height,double width) {
        return Ease((height/Math.Max(1,width)-.14)/.82);
    }
    // Flight state is evaluated from elapsed seconds, not the desktop's FPS.
    public int Flared {get;private set;}
    public int Gathered {get;private set;}
    struct Vertex {
        public double X,Y,U,V,L,A;
        public Vertex(double x,double y,double u,double v,double light) {
            X=x*K+W*.5; Y=y*K+340; U=u;V=v;L=light;A=1;
        }
    }
    public JavaFlight(bool gray,Bitmap sheet) {
        this.gray=gray; baseline=gray?333:336;
        bird=Crop(sheet,gray?2:0,1);
        plume=Crop(sheet,gray?3:1,2);
        restful=RestCell(0);dozing=RestCell(1);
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
                if(src==plume){
                    double cover=t*a.A+u*b.A+v*c.A;
                    if(cover<.999)pix=Lerp(0,pix,(int)(256*Sat(cover)));
                }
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
        double leg=Sat((y-264)/66)*Ease((x-107)/31);
        double ankle=Ease((y-263)/41)*Ease((x-104)/26);
        // Toe-down push, then tuck behind the breast. During approach the
        // feet come forward while the primaries are still spread.
        x+=leg*(44*reach+12*tuck-17*push);
        y-=leg*(63*tuck+6*reach)+ankle*15*tuck;
        double flex=Ease((baseline-sy)/129);
        // When the toes grip, let the breast carry on for a moment.
        y+=flex*(compression*24+settle*27-14*push);
        x+=flex*(compression*17+12*settle+23*push);
        double tail=Ease((123-sx)/59)*Ease((sy-196)/68);
        double tx=x-105,ty=y-237;
        x+=tail*((tailC-1)*tx-tailS*ty);
        y+=tail*(tailS*tx+(tailC-1)*ty);
        // Spread rectrices about the shaft without moving the tail base.
        double spread=(ty+.69*tx)*tail*fan;
        x+=.35*spread-12*fan*tail;y+=.77*spread+6*tail*fan-tail*(compression*15+settle*20);
        double head=Ease((166-y)/87);
        double nx=x-222,ny=y-93;
        x+=head*((hc-1)*nx-hs*ny);
        y+=head*(hs*nx+(hc-1)*ny);
        double px=x-182,py=y-165;
        double X=-14+ca*px-sa*py+power*(18*head-5*tail);
        double Y=165-baseline+bob*(1-head*.65)+(sa*px+ca*py)*(1-.122*power*(1-head));
        double shade=1-.075*power*Ease((sy-105)/80)*Ease((212-sx)/110);
        if(loaf>0){
            // Fold at the ankle first. The head is translated intact and
            // rests against the mantle while the breast reaches the palm.
            double face=Ease((148-sy)/65),rump=Ease((131-sx)/80);
            double cx=(sx-191)*1.24+face*34-rump*6;
            double cy=Mix((sy-282)*.65,sy-178,face);
            cy=Mix(cy,-22+(sy-301)*.43,rump*Ease((sy-213)/70));
            cy-=ankle*71;
            X=Mix(X,cx,loaf);Y=Mix(Y,cy,loaf);
        }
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
    // Primary and secondary feather envelopes share a continuous wrist.
    // The wing is built as span stations in 3D, then rotated about the
    // shoulder. During recovery the elbow folds and the wrist leads the
    // tips. No piecewise changes of direction or zigzag feather tips.
    void Wing(int side) {
        Vertex attach=Joint(186,137);
        double ax=(attach.X-W*.5)/K,ay=(attach.Y-340)/K;
        double cp=Math.Cos(pitch),sp=Math.Sin(pitch);
        double fold=Ease((Math.Cos(flap-.27)+.2)/1.11)*(1-.65*brake);
        double dy=0,dz=0;
        double span=(gray?222:218)*(1-.15*fold);
        double shoulder=.18+(1.03+.09*brake)*Math.Sin(flap-.12)+side*bank;
        int k=0;
        for(int j=0;j<=Ribs;j++){
            double s=(double)j/Ribs,wrist=Ease((s-.33)/.56);
            double angle=shoulder-.32*s*Math.Cos(flap-.37)-.36*wrist*fold-.13*s;
            if(j>0){
                dy+=span/Ribs*Math.Sin(angle);
                dz+=span/Ribs*Math.Cos(angle);
            }
            // Rounded hand-wing. The longest primary is just behind the
            // leading edge. Secondary feathers terminate closer to the tail.
            double arc=Math.Sin(Math.PI*s);
            double sweep=33+25*Math.Sin(Math.PI*s*.97)-75*s*s*s-fold*(13*s+57*wrist);
            double chord=(91+54*arc-15*s)*Math.Sqrt(Math.Max(.0002,1-Math.Pow(s,4.8)));
            chord*=1-.25*fold*wrist+.074*brake;
            double feather=Ease((s-.44)/.47);
            double tipRoll=.13*Math.Cos(flap-.32-.47*s)+.068*Math.Sin(s*Math.PI);
            double ex=side*(.232*dz+8*s),ey=side*.237*dz;
            double light=(side<0?.87:.995)+.056*Math.Sin(angle+.35)-.027*s;
            if(j==Ribs&&extension>.9)WingReach=Math.Max(WingReach,Math.Sqrt(dy*dy+dz*dz+sweep*sweep));
            for(int i=0;i<=Vanes;i++,k++){
                double v=(double)i/Vanes;
                double scallop=1.35*feather*v*v*Math.Cos(12*Math.PI*s+v);
                double x=sweep-v*chord-ex+scallop;
                double y=-dy+ey+(v-.36)*chord*tipRoll-5*arc*Math.Sin(Math.PI*v);
                double fx=18-141*s-85*v*(1-s);
                double fy=22*s+(v-.48)*(1-s)*57;
                double X=ax+Mix(fx,cp*x+sp*y,extension);
                double Y=ay+Mix(fy,cp*y-sp*x,extension);
                // Stay on the feathered area of the atlas along the whole
                // chord, including at maximum wrist extension.
                double U=Mix(230+62*s+14*arc,178+112*s-9*arc,v);
                double V=Mix(146+135*s-7*arc,167+117*s+8*arc,v);
                double lit=light+.059*(.5-v)+.017*feather*Math.Cos(14*Math.PI*v);
                wing[k]=new Vertex(X,Y,U,V,lit);
                wing[k].A=Ease(s/.17)*Ease((extension-.06)/.25);
                if(i>0&&j>0)Patch(wing,k-Vanes-2,Vanes+1,plume);
            }
        }
    }
    // Evaluate a leap, a descending glide or a powered crossing. The same
    // pose at t=0 and after contact joins each manoeuvre to the perched rig.
    public void Paint(Graphics g,float cx,float foot,float size,bool right,double time,double elapsed,double duration,double slope,double down,double climb,bool hop){
        if(size<1)return;
        loaf=0;
        double f=Sat(elapsed/duration),remain=duration-elapsed;
        double contact=Sat(-remain/Contact);
        settle=Math.Sin(Math.PI*contact)*(1.18-.61*contact);
        compression=elapsed<0?Math.Sin(Math.PI*Sat((elapsed+.135)/.135)):0;
        push=Ease((elapsed+.076)/.076)*Ease(1-elapsed/.098);
        double launch=Ease(elapsed/(hop?.064:.115)),finish=Ease(remain/(hop?.086:.142));
        double approach=Math.Min(.32,duration*.39);
        double flare=Ease((approach-remain)/(approach*.677));
        brake=flare*Ease(remain/.092);
        power=launch*finish;
        // Flex the tarsus after leaving the support, bring the toes forward
        // before contact, then keep the toes stationary during compression.
        tuck=Ease((elapsed-.036)/.115)*Ease((remain-.14)/.128);
        reach=Ease((.252-remain)/.151)*Ease(remain/.108);
        fan=brake*(.87+.16*Math.Sin(6*f));
        double startBeat=Math.Min(.37*duration,.395)*down+.027*(1-climb);
        double flying=Ease((elapsed-startBeat)/.077);
        double bound=duration<.96?0:(1-down)*(1-climb)*Ease((f-.33)/.082)*Ease((.56-f)/.09);
        extension=flying*Ease((remain+.08)/.142)*(1-bound);
        double gather=Math.Max(bound,down*(1-flying));
        double tilt=Math.Max(-.34,Math.Min(.34,slope));
        pitch=power*((tilt+.117*Math.Cos(Math.PI*f))*(1-flare)+.455*flare);
        double hz=(gray?8.4:8.15)+climb*.88;
        double cycles=(duration-startBeat)*hz;
        // End each approach in a closing stroke without resetting phase.
        double turns=Math.Max(2,Math.Round(cycles));
        double t=Sat((elapsed-startBeat)/(duration-startBeat));
        double tempo=t+.017*Math.Sin(2*Math.PI*t)+.005*Math.Sin(4*Math.PI*t);
        flap=2*Math.PI*turns*tempo+.18+.75*contact;
        bank=.101*Math.Sin(2*Math.PI*f)+(gray?-.04:.04)*Math.Cos(flap)*power;
        if(hop){
            extension=brake=fan=bank=0;
            reach=.51*Ease((f-.16)/.32)*Ease((1-f)/.31);
            tuck=.095*Math.Sin(Math.PI*f);
            power*=.29;pitch=0;
            if(f>0&&f<1)Hops++;
        }
        if(reach>.37&&extension>.60)Flared++;
        if(gather>.70&&power>.87)Gathered++;
        if(down>.60&&power>.76&&extension<.10)Descents++;
        if(climb>.60&&elapsed>.08&&elapsed<.21&&extension>.67)Ascents++;
        if(contact>0&&contact<1&&settle>.35)Cushion++;
        double lean=.652*power-pitch;
        ca=Math.Cos(lean);sa=Math.Sin(lean);
        double neck=-.646*power+.80*pitch+.080*brake+.085*compression+.044*settle;
        hc=Math.Cos(neck);hs=Math.Sin(neck);
        double tail=power*(.055*Math.Sin(flap-1.1)*extension-.075*tilt)-.36*brake;
        tailC=Math.Cos(tail);tailS=Math.Sin(tail);
        bob=power*(3.0*Math.Sin(flap-.42)*extension+1.16*Math.Sin(7*time));
        Array.Clear(rgba,0,rgba.Length);
        if(extension>.061)Wing(-1);
        Torso();
        if(extension>.061)Wing(1);
        Present(g,cx,foot,size,right);
    }
    // Each row is a separate species. The open and sleeping exposures
    // share a fixed breast contact, so breathing never lifts the belly.
    int[] RestCell(int column) {
        Bitmap sheet=Media.Photos["nest"];
        int width=sheet.Width/2,height=sheet.Height/2;
        using(var tile=new Bitmap(Cell,Cell,PixelFormat.Format32bppPArgb)){
            using(var g=Graphics.FromImage(tile)){
                g.CompositingMode=CompositingMode.SourceCopy;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(sheet,new Rectangle(0,0,Cell,256),new Rectangle(column*width+width*22/768,gray?height:0,width*724/768,height),GraphicsUnit.Pixel);
            }
            return Crop(tile,0,0);
        }
    }
    void RestSurface(double time,double closed,bool sleeping) {
        double breath=Math.Sin(time*(gray?4.12:3.84));
        int[] src=sleeping?dozing:restful;
        int n=BodyN;
        for(int j=0,k=0;j<=n;j++){
            double v=52+181.0*j/n;
            for(int i=0;i<=n;i++,k++){
                double u=4+354.0*i/n;
                double head=Ease((u-200)/60)*Ease((186-v)/49);
                double breast=Ease((219-v)/71);
                double eyeShift=(closed-(sleeping?1:0))*head;
                double x=(u-194)*1.08+eyeShift*1.6+breast*breath*.84;
                double y=(v-219)*1.10+eyeShift*7.25-breast*(breath*1.8+head*1.05);
                body[k]=new Vertex(x,y,u,v,1);
                if(i>0&&j>0)Patch(body,k-n-2,n+1,src);
            }
        }
    }
    void SavePass(){
        Array.Copy(rgba,landing,rgba.Length);
        Array.Clear(rgba,0,rgba.Length);
    }
    void Join(double q){
        int f=(int)(256*Sat(q));
        for(int i=0;i<rgba.Length;i++)if(landing[i]!=0||rgba[i]!=0)rgba[i]=Lerp(landing[i],rgba[i],f);
    }
    public void Rest(Graphics g,float cx,float foot,float size,bool right,double time,double age,double wake){
        double rise=Ease((wake-.096)/.278);
        loaf=Ease(age/.57)*(1-rise);
        double closed=Ease((age-.62)/.24)*(1-Ease(wake/.115));
        double bed=Ease((loaf-.63)/.35);
        Array.Clear(rgba,0,rgba.Length);
        if(bed<1){
            ca=hc=tailC=1;sa=hs=tailS=0;
            bob=power=fan=reach=push=compression=settle=tuck=0;
            Torso();
            if(bed>0)SavePass();
        }
        if(bed>0){
            if(closed>0&&closed<1){
                // During a blink, align the two eye lines before blending.
                RestSurface(time,closed,false);SavePass();
                RestSurface(time,closed,true);Join(closed);
            }else RestSurface(time,closed,closed>=1);
            if(bed<1)Join(bed);
        }
        if(bed>=1&&closed>=1){
            RestFrames++;
            // The prone atlas must not contain a projecting leg or toe.
            for(int i=W*344;i<rgba.Length;i++)if(((uint)rgba[i]>>24)>96){PalmLeaks++;break;}
        }
        Present(g,cx,foot,size,right);
    }
    void Present(Graphics g,float cx,float foot,float size,bool right){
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
