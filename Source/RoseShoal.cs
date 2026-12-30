using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Diagnostics;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Linq;
using System.Globalization;

static class Media {
 public static readonly Dictionary<string,Bitmap> Photos=new Dictionary<string,Bitmap>();
 public static void Load(){
  var assembly=Assembly.GetExecutingAssembly();
  foreach(string name in new[]{"scene","cat","birds","dog","ocean","skin"}){
   using(var file=assembly.GetManifestResourceStream(name+".png")){
    if(file==null)throw new InvalidDataException("Missing asset "+name);
    using(var original=new Bitmap(file))Photos[name]=new Bitmap(original);
   }
  }
 }
 public static void Close(){foreach(var image in Photos.Values)image.Dispose();Photos.Clear();}
}
internal sealed class FishRig : IDisposable {
 const int N=192,U=192,V=128;
 static readonly double[] knots={0,.25,.38,.51,.62,.72,.81,.9,1};
 struct Rest {
  public double u,v,y,z,blend,ny,nz,flex;
  public int joint,wing;
 }
 struct P { public double x,y,z,u,v,l; }
 sealed class Model {
  public Rest[] rest;
  public int[] indices,tex;
  public bool reef;
  public double ratio;
 }
 readonly Dictionary<string,Model> models=new Dictionary<string,Model>();
 readonly double[] cs=new double[8],sn=new double[8],tx=new double[8],tz=new double[8],depths=new double[N*N];
 readonly int[] frame=new int[N*N];
 readonly Bitmap surface=new Bitmap(N,N,PixelFormat.Format32bppPArgb);
 readonly P[] pts=new P[1024];
 static double Sat(double x){return x<0?0:x>1?1:x;}
 static double S(double x){return Math.Sin(x);}
 static double C(double x){return Math.Cos(x);}
 static Rest Node(double u,double v,double y,double z,double ny,double nz,double flex,int wing){
  int j=0;
  while(j<6&&u>(knots[j+1]+knots[j+2])*.5)j++;
  double f=Sat((2*u-knots[j]-knots[j+1])/(knots[j+2]-knots[j]));
  return new Rest{u=u,v=v,y=y,z=z,joint=j,blend=f,ny=ny,nz=nz,flex=flex,wing=wing};
 }
 static void Quad(List<int> t,int a,int b){
  t.Add(a);t.Add(b);t.Add(a+1);t.Add(a+1);t.Add(b);t.Add(b+1);
 }
 void Load(string key,Bitmap atlas,int x,int y,int w,int h,double girth,bool reef){
  Model m=new Model{reef=reef,ratio=(double)h/w,tex=new int[U*V]};
  if(!reef){
   for(int j=0;j<V;j++)for(int i=0;i<U;i++)
    m.tex[j*U+i]=Tetra(key,1-i/(U-1.0),(j/(V-1.0)-.5)*m.ratio);
  }else using(var temp=new Bitmap(U,V,PixelFormat.Format32bppArgb)){
   using(var c=Graphics.FromImage(temp)){
    c.PixelOffsetMode=PixelOffsetMode.Half;c.InterpolationMode=InterpolationMode.HighQualityBicubic;
    c.DrawImage(atlas,new Rectangle(0,0,U,V),x,y,w,h,GraphicsUnit.Pixel);
   }
   var raw=temp.LockBits(new Rectangle(0,0,U,V),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
   try{Marshal.Copy(raw.Scan0,m.tex,0,U*V);}finally{temp.UnlockBits(raw);}
  }
  var mesh=new List<Rest>();var faces=new List<int>();
  double mid=.5;
  for(int i=0;i<=26;i++){
   double u=.008+.77*i/26,shape=Math.Sqrt(Sat(u/.28))*Math.Sqrt(Sat((.78-u)/.37));
   int col=(int)((1-u)*(U-1)),a=0,b=V-1;
   int cutoff=reef?118:222;
   while(a<V&&((uint)m.tex[a*U+col]>>24)<cutoff)a++;
   while(b>0&&((uint)m.tex[b*U+col]>>24)<cutoff)b--;
   double top=a<b?(a+.5)/V:.48,bot=a<b?(b+.5)/V:.52;
   double center=Math.Max(top,Math.Min(bot,.5)),radius=Math.Min((bot-top)*.5,.34*shape+.055);
   center=Math.Max(top+radius,Math.Min(bot-radius,center));
   if(i==11)mid=center;
   double fat=girth*(.05+.95*shape)*Math.Sqrt(Sat((bot-top)*2.6));
   for(int k=0;k<=12;k++){
    double angle=Math.PI*k/6,q=S(angle),r=C(angle),v=center+q*radius;
    if(i>0&&k<12)Quad(faces,mesh.Count-13,mesh.Count);
    mesh.Add(Node(u,v,(v-.5)*m.ratio,fat*r,q,r,0,0));
   }
  }
  // Median fin rays have moving tips but the edges attached to the spine stay fixed.
  for(int i=0;i<=32;i++)for(int j=0;j<=4;j++){
   double u=i/32.0,v=j*.25;
   if(i>0&&j<4)Quad(faces,mesh.Count-5,mesh.Count);
   mesh.Add(Node(u,v,(v-.5)*m.ratio,0,(v-.5)*.63,0,(v-.5)*(v-.5)*.085,0));
  }
  // Paired pectoral fin fans, hinged on each flank.
  for(int side=-1;side<=1;side+=2)for(int i=0;i<=4;i++)for(int j=0;j<=4;j++){
   double t=i*.25,u=.32+t*(.138-.027*Math.Abs(j-2)),v=mid+.046+t*(.051+(j-2)*.054);
   if(i>0&&j<4)Quad(faces,mesh.Count-5,mesh.Count);
   mesh.Add(Node(u,v,(v-.5)*m.ratio,side*girth*.91,.17,side,t,side));
  }
  m.rest=mesh.ToArray();m.indices=faces.ToArray();models[key]=m;
 }
 static int Coat(double a,double r,double g,double b){
  return ((int)(255*Sat(a))<<24)|((int)(255*Sat(r/255))<<16)|((int)(255*Sat(g/255))<<8)|(int)(255*Sat(b/255));
 }
 static int Tetra(string key,double u,double y){
  bool blue=key=="cardinal",orange=key=="ember",silver=key=="diamond",red=key=="rummy";
  double radius=silver ? .155 : orange ? .126 : .106;
  double line=-.009+.015*S(4*u),q=y-line;
  double half=radius*Math.Sqrt(Sat(1-Math.Pow((u-.33)/(u<.33 ? .33 : .43),2)))+.004;
  half=Math.Max(half*(1-.50*Sat((u-.48)/.26)),u>.49 ? .026 : 0);
  if(u>=.775||Math.Abs(q)>half){
   double tail=u-.72,ray=Math.Atan2(q,tail);
   bool caudal=tail>0&&Math.Abs(q)<.023+tail*.52&&tail<.152+.83*Math.Abs(q);
   bool dorsal=y<0&&u>.31&&u<.55&&-y<Math.Min((u-.31)*1.74,.20-(u-.43)*.88);
   bool anal=y>0&&u>.43&&u<.68&&y<Math.Min((u-.43)*2,.164-(u-.52)*.7);
   if(!caudal&&!dorsal&&!anal)return 0;
   double rib=caudal?C(ray*46):C((u-y*.37)*238);
   if(caudal&&red&&C(ray*14)>.06)return Coat(.87,24,33,35);
   if(orange)return Coat(.65+.21*rib,228,93,32);
   return Coat((caudal&&red ? .8 : .49)+.17*rib,199,220,209);
  }
  double stripe=q+.013+.013*S(4.5*u),band=Math.Abs(stripe),f=q/half;
  double scales=C(227*u+1.14*S(186*q))*C(q*192),gleam=1-.43*f*f+.14*f+.066*scales;
  double r=187,g=206,b=199;
  if(silver){r=194+32*S(15*u);b=221-32*S(15*u);g=207;gleam+=.17*C(48*u+3*f)*C(q*128);}
  if(orange){r=249;g=123+32*f;b=34;}
  if(red&&u<.19+.016*S(f*3)){r=226;g=39;b=28;}
  if(red&&u>.66&&band<.015)return Coat(.92,23,36,40);
  if(blue){
   if(u>.14&&stripe>.011){r=250;g=25;b=32;}
   if(u>.084&&u<.745&&band<.032){
    double glint=1-band/.032;
    r=11+19*glint;g=68+164*glint;b=217+38*glint;
   }
   else if(f<0){r=44;g=74;b=91;}
  }
  double a=u-.091,d=q+.017,e=a*a+d*d;
  if(e<.00126){
   if((a+.009)*(a+.009)+(d+.012)*(d+.012)<.000046)return Coat(1,247,255,255);
   if(e<.00051)return Coat(1,11,18,24);
   if(e<.00095)return Coat(1,223,192,107);
   return Coat(1,45,52,51);
  }
  if(u<.054&&Math.Abs(q-.008-.32*u)<.003)gleam*=.46;
  if(Math.Abs(u-.169+.04*f*f)<.005&&q>-.05)gleam*=.66;
  return Coat(.98,r*gleam,g*gleam,b*gleam);
 }
 public FishRig(Bitmap marineAtlas,Bitmap freshAtlas){
  Load("cardinal",null,0,0,100,42,.057,false);
  Load("diamond",null,0,0,100,42,.076,false);
  Load("ember",null,0,0,100,42,.065,false);
  Load("rummy",null,0,0,100,42,.057,false);
  Load("clown",marineAtlas,10,113,498,310,.105,true);
  Load("tang",marineAtlas,519,100,502,320,.081,true);
  Load("yellow",marineAtlas,1033,65,497,381,.079,true);
  Load("gramma",marineAtlas,19,626,491,299,.084,true);
  Load("chromis",marineAtlas,514,622,507,291,.082,true);
 }
 void Triangle(Model m,P a,P b,P c,bool wing,double haze){
  double bx=b.x-a.x,by=b.y-a.y,cx=c.x-a.x,cy=c.y-a.y,d=bx*cy-cx*by;
  if(Math.Abs(d)<.0001)return;
  int l=Math.Max(0,(int)Math.Ceiling(Math.Min(a.x,Math.Min(b.x,c.x)))),r=Math.Min(N-1,(int)Math.Max(a.x,Math.Max(b.x,c.x)));
  int top=Math.Max(0,(int)Math.Ceiling(Math.Min(a.y,Math.Min(b.y,c.y)))),bot=Math.Min(N-1,(int)Math.Max(a.y,Math.Max(b.y,c.y)));
  double ds=cy/d,dt=-by/d;
  for(int y=top;y<=bot;y++){
   double s=(l-a.x)*ds-(y-a.y)*cx/d,t=(l-a.x)*dt+(y-a.y)*bx/d;
   for(int x=l;x<=r;x++,s+=ds,t+=dt){
    if(s<-.00001||t<-.00001||s+t>1.00001)continue;
    int p=y*N+x;
    double k=1-s-t,z=1+k*a.z+s*b.z+t*c.z;
    if(z<=depths[p])continue;
    int u=(int)(k*a.u+s*b.u+t*c.u+.5),v=(int)(k*a.v+s*b.v+t*c.v+.5);
    if((uint)u>=U||(uint)v>=V)continue;
    int col=m.tex[v*U+u],alpha=(int)((uint)col>>24);
    if(alpha<19)continue;
    double L=k*a.l+s*b.l+t*c.l;
    double fog=haze*(1.02-z*.12);
    double light=L*(1-fog);
    int R=Math.Min(255,(int)(((col>>16)&255)*light+fog*(m.reef?46:116)));
    int G=Math.Min(255,(int)(((col>>8)&255)*light+fog*(m.reef?155:167)));
    int B=Math.Min(255,(int)((col&255)*light+fog*(m.reef?183:166)));
    if(wing){alpha=alpha*82/255;R=(R*4+220)/5;G=(G*4+235)/5;B=(B*4+225)/5;}
    int old=frame[p],inv=255-alpha;
    R=(R*alpha+((old>>16)&255)*inv)/255;
    G=(G*alpha+((old>>8)&255)*inv)/255;
    B=(B*alpha+(old&255)*inv)/255;
    alpha+=((int)((uint)old>>24))*inv/255;
    frame[p]=(alpha<<24)|(R<<16)|(G<<8)|B;depths[p]=z;
   }
  }
 }
 public void Draw(Graphics g,string species,float x,float y,float len,double yaw,double pitch,double phase,double depth){
  Model m;if(len<=1||!models.TryGetValue(species,out m))return;
  double scale=Math.Max(49,Math.Min(156,len*1.83)),haze=.051+Sat(depth)*(m.reef ? .32 : .23);
  double ca=C(yaw),sa=S(yaw),cp=C(pitch),sp=S(pitch);
  // Forward kinematics. Parent orientation and transformed joint position determine each child.
  double angle=-.042*S(phase),ox=.25+.25*C(angle),oz=.25*S(angle);
  for(int i=0;i<8;i++){
   if(i>0)angle+=(.019+.019*i)*S(phase-i*.63);
   cs[i]=C(angle);sn[i]=S(angle);
   tx[i]=ox+knots[i]*cs[i];tz[i]=oz+knots[i]*sn[i];
   double span=knots[i+1]-knots[i];ox-=span*cs[i];oz-=span*sn[i];
  }
  for(int i=0;i<m.rest.Length;i++){
   Rest a=m.rest[i];int j=a.joint;
   double b=a.blend,k=1-b,co=cs[j]*k+cs[j+1]*b,si=sn[j]*k+sn[j+1]*b;
   double u=a.u,Y=a.y,Z=a.z;
   if(a.wing!=0){
    double beta=.52+.37*S(phase*1.31+.3*a.wing);
    Z+=a.wing*a.flex*.115*S(beta);u-=a.flex*.115*(1-C(beta));
    Y+=.022*a.flex*C(phase*1.31+.3*a.wing);
   }else if(a.flex>0)Z+=a.flex*S(phase-5*u+2*a.v);
   double X=k*tx[j]+b*tx[j+1]-co*u-si*Z;
   Z=k*tz[j]+b*tz[j+1]-si*u+co*Z;
   double H=cp*X-sp*Y;
   Y=sp*X+cp*Y;
   double z=sa*H+ca*Z,zoom=scale/(1-.16*z);
   double edge=Math.Abs(a.nz*(ca*co-sa*si));
   double l=1.018-.143*a.ny+.047*edge+.02*S(phase*.46+a.u*6);
   if(!m.reef)l+=.12*Math.Pow(.5+.5*C(12*a.u+phase*.57+2*yaw),6);
   pts[i]=new P{x=N*.5+(ca*H-sa*Z)*zoom,y=N*.5+Y*zoom,z=z,u=(1-a.u)*(U-1),v=a.v*(V-1),l=l};
  }
  Array.Clear(frame,0,frame.Length);Array.Clear(depths,0,depths.Length);
  for(int t=0;t<m.indices.Length;t+=3){
   int a=m.indices[t],b=m.indices[t+1],c=m.indices[t+2];
   Triangle(m,pts[a],pts[b],pts[c],m.rest[a].wing!=0,haze);
  }
  var pixels=surface.LockBits(new Rectangle(0,0,N,N),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
  try{Marshal.Copy(frame,0,pixels.Scan0,frame.Length);}finally{surface.UnlockBits(pixels);}
  float w=(float)(N*len/scale);var state=g.Save();
  try{
   g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.PixelOffsetMode=PixelOffsetMode.Half;
   g.DrawImage(surface,x-w*.5f,y-w*.5f,w,w);
  }finally{g.Restore(state);}
 }
 public void Dispose(){surface.Dispose();}
}
sealed class Companion : IDisposable {
    sealed class Beat {
        public int pose;
        public double span,hold,hop,end;
    }
    readonly Queue<Beat> plan=new Queue<Beat>();
    readonly Random rng=new Random(Guid.NewGuid().GetHashCode());
    readonly bool bird,dog;
    readonly int cell;
    readonly int[][] tex=new int[6][];
    readonly double[] feet,ground,eyes,level,tilt;
    Bitmap buffer,tail;
    int[] pixels;
    int old,last=-1;
    Beat act;
    double elapsed,t,origin,shift,excited;
    bool attention;
    public Companion(string kind,Bitmap sheet) {
        dog=kind=="dog";bird=kind=="white"||kind=="gray";
        bool gray=kind=="gray";cell=bird?362:512;
        if(bird){
            feet=gray?new double[]{180,179,165,159,181,159}:new double[]{193,181,196,175,193,147};
            ground=gray?new double[]{342,342,333,326,332,332}:new double[]{343,343,336,332,333,333};
            eyes=gray?new double[]{182,213,112,79,183,184}:new double[]{193,212,241,251,196,181};
            level=gray?new double[]{67,76,60,253,74,104}:new double[]{66,75,63,260,69,98};
            tilt=gray?new double[]{0,38,0,-63,0,29}:new double[]{0,40,0,63,0,29};
        }else if(dog){
            feet=new double[]{199,177,201,199,148,146};
            ground=new double[]{489,489,490,484,449,445};
            eyes=new double[]{199,201,211,198,146,146};
            level=new double[]{136,127,151,130,224,367};
            tilt=new double[]{0,0,28,0,0,0};
        }else{
            feet=new double[]{258,247,256,258,174,272};
            ground=new double[]{495,495,495,494,420,423};
            eyes=new double[]{264,216,260,264,179,321};
            level=new double[]{117,117,115,117,208,309};
            tilt=new double[]{0,0,-33,0,0,14};
        }
        for(int k=0;k<6;k++){
            int col=bird?(gray?2:0)+k%2:k%3,row=bird?k/2:k/3;
            using(Bitmap pic=new Bitmap(cell,cell,PixelFormat.Format32bppPArgb)){
                using(Graphics g=Graphics.FromImage(pic)){
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImage(sheet,new Rectangle(0,0,cell,cell),new Rectangle(col*cell,row*cell,cell,cell),GraphicsUnit.Pixel);
                }
                int[] a=tex[k]=new int[cell*cell];
                var d=pic.LockBits(new Rectangle(0,0,cell,cell),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try{Marshal.Copy(d.Scan0,a,0,a.Length);}finally{pic.UnlockBits(d);}
                for(int i=0;i<a.Length;i++)if(((uint)a[i]>>24)<11)a[i]=0;
                if(dog&&k==1)tail=pic.Clone(new Rectangle(321,257,185,216),PixelFormat.Format32bppPArgb);
                if(dog&&k<4){
                    int edge=k==1?325:k==2?333:337;
                    for(int y=181;y<cell;y++)for(int x=edge;x<cell;x++){
                        if(y>345||x>edge+Math.Max(0,(348-y)/11))a[y*cell+x]=0;
                    }
                }
            }
        }
        t=rng.NextDouble()*6;
        Add(0,.03,1+rng.NextDouble()*2);
        Next();
    }
    void Add(int pose,double span,double hold,double hop=0,double target=0){
        plan.Enqueue(new Beat{pose=pose,span=span,hold=hold,hop=hop,end=target});
    }
    void Plan(){
        bool play=attention;attention=false;
        int pick;
        do{pick=rng.Next(play?4:7);}while(pick==last);
        last=pick;
        double wait=.62+rng.NextDouble()*.64;
        if(bird){
            if(old!=0)Add(0,.18,.14);
            if(pick==0||pick==3){
                double x=(rng.Next(2)==0?1:-1)*(17+rng.Next(12));
                Add(1,.22,.37);Add(0,.23,.08);
                Add(2,.31,.22,play?47:34,x);
                if(pick==3)Add(2,.22,.17,22,x*.46);
                Add(0,.32,.26,35,0);
            }else if(pick==1){
                Add(2,.25,.36);int n=rng.Next(2,5);
                for(int i=0;i<n;i++){Add(3,.15,.077);Add(2,.18,.16+rng.NextDouble()*.25);}
                Add(0,.25,.18);
            }else if(pick==2){
                Add(1,.23,.51);Add(0,.22,.19);Add(1,.25,wait);Add(0,.21,.2);
            }else if(pick==4){
                Add(5,.29,1.7+wait);Add(0,.26,.43);Add(5,.27,1.4);Add(0,.29,.19);
            }else{
                Add(4,.12,pick==5 ? .11:2.7+wait);Add(0,.16,.23);
            }
        }else{
            if(old==5)Add(4,.49,.65);
            if(old>=4)Add(0,.52,.32);
            if(pick==0||pick==2){
                Add(1,.31,wait);Add(0,.27,.22);
                Add(2,.37,play?1.35:wait);Add(0,.34,.17);
            }else if(pick==1){
                Add(2,.36,.81);Add(0,.31,.21);
                Add(3,.088,dog ? .08:.39);Add(0,.13,.32);
            }else if(pick==3){
                Add(1,.31,.44);Add(0,.26,.21);Add(3,.08,.09);Add(0,.11,.22);
            }else if(pick==4||pick==5){
                Add(3,.11,.18);Add(0,.13,.26);Add(4,.57,1.8+wait);
                if(pick==5){Add(5,.59,5+rng.NextDouble()*6);Add(4,.51,1.62);}
                Add(0,.55,.26);
            }else{
                Add(3,.12,dog ? .11:.74);Add(0,.16,.38);
            }
        }
        Add(0,.04,play ? .6:1.18+rng.NextDouble()*3.1);
    }
    void Next(){
        if(act!=null){old=act.pose;shift=act.end;}
        if(plan.Count==0)Plan();
        origin=shift;act=plan.Dequeue();elapsed=0;
    }
    public void React(){
        attention=true;plan.Clear();excited=3.3;
        if(act!=null)act.hold=0;
    }
    static double Clamp(double x){return x<0?0:x>1?1:x;}
    static double Ease(double x){x=Clamp(x);return x*x*(3-2*x);}
    static double Mix(double a,double b,double f){return a+(b-a)*f;}
    static int Blend(int a,int b,int f){
        unchecked{
            int k=256-f;
            int rb=(((a&0xff00ff)*k+(b&0xff00ff)*f)>>8)&0xff00ff;
            int ag=((((a>>8)&0xff00ff)*k+((b>>8)&0xff00ff)*f)&(int)0xff00ff00);
            return rb|ag;
        }
    }
    int Sample(int[] a,double x,double y){
        if(x<0||y<0||x>=cell-1||y>=cell-1)return 0;
        int u=(int)x,v=(int)y,n=v*cell+u,f=(int)((x-u)*256);
        return Blend(Blend(a[n],a[n+1],f),Blend(a[n+cell],a[n+cell+1],f),(int)((y-v)*256));
    }
    public void Paint(Graphics g,int width,int height,double dt){
        if(width<1||height<1)return;
        dt=Math.Max(0,Math.Min(dt,.14));elapsed+=dt;t+=dt;
        excited=Math.Max(0,excited-dt);
        if(elapsed>=act.span+act.hold)Next();
        double f=Clamp(elapsed/act.span),u=Ease(f);
        shift=Mix(origin,act.end,u);
        double hop=act.hop*4*f*(1-f);
        int p=act.pose,k=u<.5?old:p;
        double span=bird?453:604,center=(bird?226:dog?218:260)+shift;
        if(!bird)center+=Mix(Math.Max(0,220-feet[old])*.10,Math.Max(0,220-feet[p])*.10,u);
        double baseY=span-(bird?23:19)-hop;
        double relax=elapsed-act.span;
        double settle=relax<0?0:Math.Exp(-relax*13)*Math.Sin(relax*22);
        double breath=Math.Sin(t*(bird?4.42:dog?2.96:2.26)+.23*Math.Sin(t*1.7));
        double nod=bird?Math.Sin(t*3.35)*1.4:Math.Sin(t*1.33)*1.6;
        if(bird&&k==5)nod+=Math.Sin(t*10)*5;
        double tip=Mix(tilt[old],tilt[p],u);
        double ax=Mix(eyes[old]-feet[old],eyes[p]-feet[p],u);
        double ay=Mix(level[old]-ground[old],level[p]-ground[p],u);
        double dx=ax-eyes[k]+feet[k];
        double dy=ay-level[k]+ground[k]+nod+settle*(bird?8:4);
        double angle=((tip-tilt[k])*.86+nod*.33)*Math.PI/180;
        double cs=Math.Cos(angle),sn=Math.Sin(angle);
        int side=Math.Min(396,Math.Max(144,Math.Max(width,height)*3/2));
        if(buffer==null||buffer.Width!=side){
            if(buffer!=null)buffer.Dispose();
            buffer=new Bitmap(side,side,PixelFormat.Format32bppPArgb);pixels=new int[side*side];
        }
        int[] a=tex[k];
        double sc=span/side;
        int other=k==old?p:old;
        double theta2=((tip-tilt[other])*.86+nod*.33)*Math.PI/180;
        double cs2=Math.Cos(theta2),sn2=Math.Sin(theta2),dx2=ax-eyes[other]+feet[other],dy2=ay-level[other]+ground[other]+nod+settle*(bird?8:4);
        double softWidth=bird ? .24 : .32;
        int weight=other==k?0:(int)(128*Ease(1-Math.Abs(u-.5)/softWidth));
        for(int j=0,n=0;j<side;j++){
            double py=(j+.5)*sc-baseY,sy=py+ground[k];
            double head=Ease((-py-26)/(Math.Max(43,-ay-26)*.76));
            double chest=Math.Exp(-Math.Pow((py-ay*.55)/(bird?65:98),2));
            double stretch=1-chest*breath*(bird ? .012:.009);
            double yy=sy-head*dy+breath*(bird?1.2:2.2)*head;
            double rotX=sn*head*(yy-level[k]);
            double rotY=(cs-1)*head*(yy-level[k]);
            for(int i=0;i<side;i++,n++){
                double xx=((i+.5)*sc-center)*stretch+feet[k]-head*dx;
                double x=xx+(cs-1)*head*(xx-eyes[k])+rotX;
                double y=yy-sn*head*(xx-eyes[k])+rotY;
                if(dog&&k==0&&x>177&&x<219&&y>196&&y<243)
                    y-=Math.Sin(t*11)*3*Ease((y-196)/27);
                pixels[n]=Sample(a,x,y);
                if(weight>0){
                    double xx2=xx-feet[k]+feet[other]+head*(dx-dx2);
                    double yy2=yy-ground[k]+ground[other]+head*(dy-dy2);
                    double x2=xx2+(cs2-1)*head*(xx2-eyes[other])+sn2*head*(yy2-level[other]);
                    double y2=yy2-sn2*head*(xx2-eyes[other])+(cs2-1)*head*(yy2-level[other]);
                    pixels[n]=Blend(pixels[n],Sample(tex[other],x2,y2),weight);
                }
            }
        }
        var d=buffer.LockBits(new Rectangle(0,0,side,side),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try{Marshal.Copy(pixels,0,d.Scan0,pixels.Length);}finally{buffer.UnlockBits(d);}
        var state=g.Save();
        try{
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            float scale=(float)(Math.Min(width,height)/span);
            g.TranslateTransform((width-scale*(float)span)/2,height-scale*(float)span);
            g.ScaleTransform(scale,scale);
            if(dog&&k<4){
                var ts=g.Save();
                double intensity=Ease(excited/.55);
                double freq=7.1*t+Math.Sin(t*2.1);
                double arc=12+19*intensity+6*Math.Cos(t*1.64);
                double wag=arc*Math.Sin(freq)-5-13*intensity;
                g.TranslateTransform((float)(center+126),(float)(baseY-61));
                g.RotateTransform((float)wag);
                g.DrawImage(tail,-15,-171,185,216);
                g.Restore(ts);
            }
            g.DrawImage(buffer,0,0,(float)span,(float)span);
        }finally{g.Restore(state);}
    }
    public void Dispose(){
        if(buffer!=null)buffer.Dispose();
        if(tail!=null)tail.Dispose();
    }
}
sealed class Habitat:IDisposable {
 readonly bool sea;
 readonly Bitmap original;
 public double time,animTime;
 int w,h;
 struct Field{public double dx,dy,glow;}
 Bitmap panel,tile;
 Graphics canvas;
 int[] pixels,source,stamp;
 byte[] distance;
 Field[] a,b;
 const int Side=256;
 static double S(double t){return Math.Sin(t);}
 static double C(double t){return Math.Cos(t);}
 static double Soft(double t){return t<=0?0:t>=1?1:t*t*(3-2*t);}
 public Habitat(bool ocean){
  sea=ocean;original=Media.Photos[ocean?"ocean":"scene"];
  tile=new Bitmap(Side,Side,PixelFormat.Format32bppPArgb);stamp=new int[Side*Side];
  canvas=Graphics.FromImage(tile);canvas.SmoothingMode=SmoothingMode.AntiAlias;
  canvas.InterpolationMode=InterpolationMode.HighQualityBilinear;
 }
 void Ensure(int width){
  int size=Math.Max(384,Math.Min(1280,(width+127)/128*128));
  if(w==size)return;
  w=size;h=w*9/16;
  if(panel!=null)panel.Dispose();
  panel=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
  using(var g=Graphics.FromImage(panel)){
   g.InterpolationMode=InterpolationMode.HighQualityBicubic;
   g.PixelOffsetMode=PixelOffsetMode.Half;
   g.DrawImage(original,new Rectangle(0,0,w,h),0,0,original.Width,original.Height,GraphicsUnit.Pixel);
   if(!sea){g.CompositingMode=CompositingMode.SourceCopy;g.FillRectangle(Brushes.Transparent,0,0,w/3,h/5);}
  }
  source=new int[w*h];pixels=new int[w*h];distance=new byte[w*h];a=new Field[w/8+1];b=new Field[a.Length];
  var d=panel.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
  try{Marshal.Copy(d.Scan0,source,0,w*h);}finally{panel.UnlockBits(d);}
 }
 void Row(Field[] line,int py,double t){
  double y=py*941.0/h;
  for(int k=0;k<line.Length;k++){
   double x=k*8.0*1672/w,dx=0,dy=0,l=0;
   double surf=sea?y:y-218;
   if(surf>=0&&surf<112&&(sea||(x>48&&x<1624))){
    double q=Soft(surf/17)*Soft((112-surf)/52);
    dx=q*(5*S(x*.031+t*2.54+y*.26)+7*S(x*.015-t*1.97+y*.13));
    dy=q*(2.4*C(x*.03+t*2.7+y*.14)+1.8*C(.106*x-t*3.6));
    l=q*.065*S(y*.27+x*.049+2.64*t);
   }
   if(sea){
    if(x>733&&y<815){
     double arm=Soft((1630-x)/714),ex=Soft((x-733)/108)*Soft(y/95)*Soft((815-y)/139);
     double q=1.54*t-2.42*arm+.003*y,z=.039*y+.008*x;
     dx+=arm*ex*(12*S(q)+6.6*S(q*1.71+2.5)+3.1*S(z+2.4*t));
     dy+=arm*ex*(29*C(q)+11*S(q*1.78)+7.8*S(z+1.68*t)+3.4*C(z*1.6-2.48*t));
    }
    if(x<375&&y>525){
     double arm=Soft((914-y)/251),ex=Soft((375-x)/89)*Soft((y-525)/92)*Soft(x/65);
     double q=1.54*t-1.83*arm+.005*x+.86;
     dx=ex*arm*(16*S(q)+7*S(q*1.68)+3*S(.046*x+2*t+.011*y));
     dy=ex*arm*(7*C(q)+5*C(q*1.7));
    }
   }else if(y<217&&x>690){
    double bend=Soft((217-y)/178)*Soft((1660-x)/55);
    dx=bend*(6.4*S(.93*t+x*.002)+2.5*S(1.6*t+x*.024));
    dy=bend*(2.1*C(1.17*t+x*.016)+1.4*S(1.7*t+x*.008));
   }
   if(surf>95){
    double u=x*.019,v=y*.031,z=S(v*1.06-1.12*t);
    double m=S(v+.66*S(u*1.62+t*1.08)+.66*z+.68*t)*C(u+.7*S(v*1.24+t*1.26)+.53*S(u*2.29+v-t)-t*.61)+.31*C(.75*u+.87*v+z+.78*t);
    l+=Soft((surf-95)/588)*(.06+.04*S(.2*u+.18*v+t*.64))*(1/(1+24*m*m)-.15)*(sea?1:.49);
   }
   line[k].dx=dx*w/1672;line[k].dy=dy*h/941;line[k].glow=256*l;
  }
 }
 static int Mix(int c,int d,int f){
  unchecked{
   int m=256-f;
   int rb=(((c&0xff00ff)*m+(d&0xff00ff)*f)>>8)&0xff00ff;
   int ag=(((c>>8)&0xff00ff)*m+((d>>8)&0xff00ff)*f)&(int)0xff00ff00;
   return rb|ag;
  }
 }
 byte Depth(int color,double x,double y){
  int r=(color>>16)&255,g=(color>>8)&255,blue=color&255;
  if(sea){
   if(y>810)return 32;
   if(x>765&&y>115&&y<813){
    double m=Soft((r-blue+99)/90.0)*Soft((r-g+82)/84.0);
    double edge=.23+.4*Soft((1485-x)/660)+.09*S(.026*x+.047*y);
    if(y>665&&x>1230)edge=.14;
    return (byte)(255*(1-m*(1-edge)));
   }
   if(x<773&&y>66){
    if(x<361&&y>560&&g>blue+18)return 48;
    return (byte)(255-Soft((r-blue+94)/82.0)*Soft((r-g+73)/69.0)*(y>518?169:95));
   }
  }else if(y>=295){
   if(x<756||y>485){
    double m=Soft((g-blue+13)/53.0);
    return (byte)(255-m*(55+136*Soft((y-350)/420)));
   }
  }
  return 255;
 }
 void Raster(){
  Row(a,0,time);
  for(int y=0;y<h;y+=8){
   Row(b,y+8,time);
   for(int j=0;j<8;j++){
    double f=j*.125,Y=(y+j)*941.0/h;
    for(int x=0;x<w;x+=8){
     int k=x/8,pos=(y+j)*w+x;
     double dx=a[k].dx+f*(b[k].dx-a[k].dx),dy=a[k].dy+f*(b[k].dy-a[k].dy),lit=a[k].glow+f*(b[k].glow-a[k].glow);k++;
     double sx=(a[k].dx+f*(b[k].dx-a[k].dx)-dx)*.125,sy=(a[k].dy+f*(b[k].dy-a[k].dy)-dy)*.125;
     double sl=(a[k].glow+f*(b[k].glow-a[k].glow)-lit)*.125;
     bool warp=dx!=0||dy!=0||sx!=0||sy!=0;
     for(int i=0;i<8;i++,pos++,dx+=sx,dy+=sy,lit+=sl){
      int c=source[pos];
      if(warp){
       double u=Math.Max(0,Math.Min(w-1.001,x+i+dx)),v=Math.Max(0,Math.Min(h-1.001,y+j+dy));
       int p=(int)u+(int)v*w,fu=(int)((u-(int)u)*256),fv=(int)((v-(int)v)*256);
       c=Mix(Mix(source[p],source[p+1],fu),Mix(source[p+w],source[p+w+1],fu),fv);
      }
      distance[pos]=Depth(c,(x+i)*1672.0/w,Y);
      if((uint)c>>24==255){
       if(lit>1)c=Mix(c,unchecked((int)0xffccfaff),(int)lit);
       else if(lit<-1)c=Mix(c,unchecked((int)0xff062c42),(int)(-lit));
      }
      pixels[pos]=c;
     }
    }
   }
   var sw=a;a=b;b=sw;
  }
 }
 void Layer(FishRig rig,Swimmer fish){
  double scale=w/1672.0;
  int cx=(int)Math.Round(fish.x*scale),cy=(int)Math.Round(fish.y*h/941.0);
  float len=(float)Math.Min(172,fish.type.size*scale*(1.15-fish.z*.35)*fish.growth);
  int radius=Math.Min(126,(int)Math.Ceiling(len*.76+4)),span=radius*2;
  canvas.Clear(Color.Transparent);
  if(fish.type.art==null)rig.Draw(canvas,fish.type.skin,128,128,len,fish.yaw,fish.pitch,fish.phase,fish.z);
  else fish.type.art.Draw(canvas,fish,len,animTime);
  canvas.Flush();
  var data=tile.LockBits(new Rectangle(128-radius,128-radius,span,span),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
  try{
   for(int y=0;y<span;y++)Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),stamp,y*span,span);
  }finally{tile.UnlockBits(data);}
  int offset=(int)(fish.z*255);
  for(int j=0,k=0;j<span;j++){
   int row=cy-radius+j;
   if(row<(sea?5:h*229/941)||row>=h-4){k+=span;continue;}
   for(int i=0;i<span;i++,k++){
    int c=stamp[k];if(c==0)continue;
    int x=cx-radius+i;
    if(x<(sea?3:w*51/1672)||x>=(sea?w-3:w*1621/1672))continue;
    int n=row*w+x,diff=distance[n]-offset;
    if(diff<=-17)continue;
    int bg=pixels[n],inv=255-(int)((uint)c>>24);
    int red=((c>>16)&255)+((bg>>16)&255)*inv/255;
    int green=((c>>8)&255)+((bg>>8)&255)*inv/255;
    int blue=(c&255)+(bg&255)*inv/255;
    int result=unchecked((int)0xff000000)|(Math.Min(255,red)<<16)|(Math.Min(255,green)<<8)|Math.Min(255,blue);
    pixels[n]=diff>=17?result:Mix(bg,result,(int)(256*Soft((diff+17)/34.0)));
   }
  }
 }
 public void Paint(Graphics g,int width,int height,School school,FishRig rig){
  Ensure(width);time=school.flow;animTime=school.t;Raster();
  school.fish.Sort(delegate(Swimmer one,Swimmer two){return two.z.CompareTo(one.z);});
  foreach(var member in school.fish)Layer(rig,member);
  var data=panel.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
  try{Marshal.Copy(pixels,0,data.Scan0,pixels.Length);}finally{panel.UnlockBits(data);}
  var state=g.Save();
  try{
   g.ScaleTransform(width/1672f,height/941f);
   g.PixelOffsetMode=PixelOffsetMode.Half;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
   g.DrawImage(panel,new Rectangle(0,0,1672,941),0,0,w,h,GraphicsUnit.Pixel);
   g.SmoothingMode=SmoothingMode.AntiAlias;
   if(sea){
    using(var edge=new Pen(Color.FromArgb(155,225,255,253),4))g.DrawRectangle(edge,2,2,1667,936);
    using(var edge=new Pen(Color.FromArgb(128,37,92,116),2))g.DrawRectangle(edge,6,6,1659,928);
   }
   using(var dust=new SolidBrush(Color.White))
   for(int i=0;i<(sea?66:24);i++){
    float x=(float)(72+(i*174.32)%1520+14*S(.7*time+.2*i));
    float y=(float)(852-((time*(4+(i%7)*1.4)+i*241.7)%(sea?808:563)));
    float r=.95f+.63f*(i%4);dust.Color=Color.FromArgb(52+(int)(29*S(i+time)),235,253,255);
    g.FillEllipse(dust,x,y,r,r);
   }
   foreach(var p in school.food){
    float x=(float)p.x,y=(float)p.y;
    g.FillEllipse(Brushes.SaddleBrown,x-3.6f,y-3.6f,7.2f,7.2f);g.DrawEllipse(Pens.Wheat,x-3.6f,y-3.6f,7.2f,7.2f);
   }
   double progress=(school.t-school.fed)/1.48;
   if(progress>=0&&progress<1){
    float r=(float)(9+134*progress);
    using(var pen=new Pen(Color.FromArgb((int)(182*(1-progress)),Color.White),2))g.DrawEllipse(pen,(float)school.at-r,(sea?39:234)-r*.08f,2*r,r*.16f);
   }
  }finally{g.Restore(state);}
 }
 public void Dispose(){canvas.Dispose();tile.Dispose();if(panel!=null)panel.Dispose();}
}
public sealed class ClipInfo {
 public int cols=1,rows=1,frames=1;
 public double fps=12;
 public string[] images;
}
public sealed class Variety {
 public string name,skin;
 public int count;
 public double speed=78,size=72,depth=.45,curiosity=.9,school=.45;
 public bool left;
 public Dictionary<string,ClipInfo> clips;
 [ScriptIgnore] public SpriteArt art;
 public Variety(){}
 public Variety(string n,string k,int q,double s,double v,double level,double gather){
  name=n;skin=k;count=q;speed=v;size=s;depth=level;school=gather;
 }
}
public sealed class CollectionFile {
 public string format="RoseShoal";
 public int version=3;
 public List<Variety> species=new List<Variety>();
}
public sealed class SpriteArt:IDisposable {
 sealed class Reel{public Bitmap[] frames;public int cols,rows,n;public double fps;}
 readonly Dictionary<string,Reel> map=new Dictionary<string,Reel>();
 readonly List<Bitmap> sheets=new List<Bitmap>();
 public SpriteArt(Variety v){
  int budget=24000000;
  try{
   foreach(var pair in v.clips){
    var info=pair.Value;
    if(info==null||info.images==null||info.images.Length==0)continue;
    if(info.images.Length>160||info.cols<1||info.rows<1||info.cols>128||info.rows>128)throw new InvalidDataException("动画帧数或排列超出范围。");
    var reel=new Reel{cols=info.cols,rows=info.rows,fps=School.Clamp(info.fps,1,60)};
    var list=new List<Bitmap>();
    foreach(string url in info.images){
     if(url==null||!url.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase)||url.IndexOf(";base64,",StringComparison.OrdinalIgnoreCase)<0)throw new InvalidDataException("只接受内嵌图像。");
     byte[] bytes=Convert.FromBase64String(url.Substring(url.IndexOf(',')+1));
     using(var ms=new MemoryStream(bytes))using(var pic=Image.FromStream(ms)){
      if(pic.Width>8192||pic.Height>8192||pic.Width<reel.cols||pic.Height<reel.rows)throw new InvalidDataException("图像尺寸不合适。");
      int fc=pic.RawFormat.Guid==ImageFormat.Gif.Guid?pic.GetFrameCount(FrameDimension.Time):1;
      if(fc>200)throw new InvalidDataException("GIF 超过 200 帧。");
      for(int i=0;i<fc;i++){
       budget-=pic.Width*pic.Height;if(budget<0)throw new InvalidDataException("图像解码后超过 2400 万像素。");
       if(fc>1)pic.SelectActiveFrame(FrameDimension.Time,i);
       var img=new Bitmap(pic);sheets.Add(img);list.Add(img);
      }
     }
    }
    reel.frames=list.ToArray();int slots=reel.frames.Length*reel.cols*reel.rows;
    reel.n=info.frames>1?Math.Min(slots,info.frames):slots;map[pair.Key]=reel;
   }
   if(!map.ContainsKey("swim"))throw new InvalidDataException("请提供 swim 游动动画。");
  }catch{Dispose();throw;}
 }
 internal void Draw(Graphics g,Swimmer f,float len,double t){
  Reel r;
  string key=f.chase?"feed":Math.Abs(Math.Cos(f.yaw))<.5?"turn":Math.Abs(f.vx)+Math.Abs(f.vy)<23?"idle":"swim";
  if(!map.TryGetValue(key,out r))r=map["swim"];
  int i=(int)(((t+f.seed)*r.fps)%r.n);
  var img=r.frames[i/(r.cols*r.rows)];
  int w=img.Width/r.cols,h=img.Height/r.rows;
  var src=new Rectangle(i%r.cols*w,i/r.cols%r.rows*h,w,h);
  float wide=len*(float)(.35+.65*Math.Abs(Math.Cos(f.yaw))),high=Math.Min(len*1.3f,len*h/w);
  var state=g.Save();
  try{
   g.TranslateTransform(128,128);g.ScaleTransform(Math.Cos(f.yaw)<0?-1:1,1);
   g.RotateTransform((float)(f.pitch*57.29578));if(f.type.left)g.ScaleTransform(-1,1);
   g.DrawImage(img,new RectangleF(-wide/2,-high/2,wide,high),src,GraphicsUnit.Pixel);
  }finally{g.Restore(state);}
 }
 public void Dispose(){foreach(var sheet in sheets)sheet.Dispose();sheets.Clear();}
}
sealed class Swimmer{
 public Variety type;
 public int index;
 public double x,y,z,vx,vy,yaw,pitch,phase,seed,growth,rest;
 public bool chase;
 public Grain meal;
}
sealed class Grain{public double x,y,age,sink,seed;public bool gone,claimed;}
sealed class School:IDisposable{
 public readonly List<Swimmer> fish=new List<Swimmer>();
 public readonly List<Grain> food=new List<Grain>();
 public List<Variety> types=new List<Variety>();
 public readonly bool sea;
 public double t,flow,fed=-10,at,current=1;
 readonly Random rnd;
 int serial;
 public int eaten;
 double nextBite;
 public School(bool ocean){
  sea=ocean;rnd=new Random(sea?8137:1921);
  if(sea)types.AddRange(new[]{
   new Variety("公子小丑","clown",2,103,87,.60,.1),new Variety("蓝吊","tang",1,146,109,.32,.1),
   new Variety("黄吊","yellow",1,119,95,.45,.18),new Variety("皇家双色","gramma",1,87,67,.52,.16),
   new Variety("青绿光鳃鱼","chromis",5,69,92,.21,.86)});
  else types.AddRange(new[]{
   new Variety("宝莲灯","cardinal",13,76,93,.46,.88),new Variety("钻石灯","diamond",3,85,64,.56,.49),
   new Variety("火焰灯","ember",3,57,74,.71,.68),new Variety("红鼻剪刀","rummy",4,72,103,.29,.82)});
  Sync();
 }
 public static double Clamp(double x,double lo,double hi){return Double.IsNaN(x)?lo:Math.Max(lo,Math.Min(hi,x));}
 double Level(Variety v){return sea?140+v.depth*566:315+v.depth*346;}
 static double Dist(double x,double y){return Math.Sqrt(x*x+y*y);}
 public void Sync(){
  fish.RemoveAll(f=>!types.Contains(f.type)||f.index>=f.type.count);
  foreach(var v in types){
   int n=fish.Count(f=>f.type==v);
   while(n<v.count){
    int i=n++;double p=(++serial)*2.399963;
    bool clown=v.skin=="clown";
    double start=clown?1002+(i%2)*209:(v.skin=="gramma"?518:420+850*rnd.NextDouble());
    var f=new Swimmer{type=v,index=i,seed=p,x=start,y=Level(v)+66*Math.Sin(p),z=.11+.69*rnd.NextDouble(),
      yaw=i%3==1?Math.PI:0,vx=i%3==1?-34:34,phase=p,growth=.92+.16*rnd.NextDouble()};
    if(clown){f.y+=i%2==0?0:-93;f.z=i%2==0? .16:.5;}
    fish.Add(f);
   }
  }
 }
 public void Feed(double x){
  at=Clamp(x,124,1548);fed=t;
  for(int i=0;i<11;i++)food.Add(new Grain{x=at+94*Math.Sin(i*2.41),y=(sea?42:244)+rnd.NextDouble()*15,sink=42+rnd.NextDouble()*36,seed=i+.3});
  if(food.Count>55)food.RemoveRange(0,food.Count-55);
 }
 public void Tick(double dt){
  while(dt>0){double step=Math.Min(1.0/60,dt);Advance(step);dt-=step;}
 }
 // Each fish keeps its own target. Stagger approaches so the shoal can
 // continue cruising instead of piling onto one piece of food.
 void AssignMeals(){
  int busy=0;
  foreach(var grain in food)grain.claimed=false;
  foreach(var f in fish){
   if(f.meal==null)continue;
   if(!food.Contains(f.meal)){f.meal=null;continue;}
   f.meal.claimed=true;busy++;
  }
  if(food.Count==0||t<nextBite||busy>=(sea?3:5))return;
  Swimmer swimmer=null;Grain meal=null;double best=Double.MaxValue;
  foreach(var f in fish){
   if(f.meal!=null||f.rest>0||f.type.curiosity<=0)continue;
   foreach(var grain in food){
    if(grain.claimed||grain.age<.1+(1-f.type.curiosity)*1.38+.32*(1+Math.Sin(f.seed)))continue;
    double distance=Dist(f.x-grain.x,f.y-grain.y);
    if(distance>245+1510*f.type.curiosity)continue;
    double score=distance/(f.type.speed+1);
    foreach(var other in fish){
     if(other.meal==null)continue;
     double gap=Dist(other.meal.x-grain.x,other.meal.y-grain.y);
     score+=Math.Max(0,1-gap/(.55*(other.type.size+f.type.size)))*2.7;
    }
    if(score<best){best=score;meal=grain;swimmer=f;}
   }
  }
  if(swimmer!=null){swimmer.meal=meal;nextBite=t+.22+.07*Math.Sin(swimmer.seed);}
 }
 void Advance(double dt){
  t+=dt;flow+=dt*current;
  foreach(var p in food){p.age+=dt;p.y+=p.sink*dt;p.x+=dt*(9*Math.Sin(flow+p.seed)+1.7*(p.seed-5));}
  food.RemoveAll(p=>p.gone||p.y>(sea?799:812));
  AssignMeals();
  foreach(var f in fish){
   Variety v=f.type;
   double s=f.seed,gather=v.school,pace=v.speed;
   double amp=sea?459:505;
   double group=v.skin=="cardinal"?0:v.skin=="rummy"?2.8:v.skin=="diamond"?1.1:3.6;
   double gx=870+amp*Math.Sin(t*.173+group)+158*Math.Sin(s),gy=Level(v)+53*Math.Sin(.54*t+s)+27*Math.Sin(.89*t+group);
   double aim=840+554*Math.Sin(t*.164+s),z=.42+.293*Math.Sin(.36*t+s);
   gx=gather*gx+(1-gather)*aim;
   if(sea&&v.skin=="clown"){
    gx=1104+187*Math.Sin(.51*t+s)+41*Math.Sin(t*1.43+s);
    gy+=f.index%2==1?-106:16;z=.2+.215*(f.index%2)+.147*Math.Sin(.54*t+s);
   }else if(sea&&v.skin=="gramma"){gx=525+211*Math.Sin(.46*t+s);z=.32+.16*Math.Sin(.28*t);}
   if(v.skin=="chromis"){gx=945+263*Math.Sin(.27*t)+122*Math.Cos(s);z=.56+.17*Math.Sin(.29*t+s);}
   pace*=.94+.175*Math.Sin(1.3*t+s);f.rest-=dt;
   Grain target=f.meal;
   f.chase=target!=null;
   if(target!=null){
    // Intercept a sinking grain instead of trailing its last position.
    double reach=.42*v.size*f.growth;
    double mx=reach*Math.Cos(f.yaw)*Math.Cos(f.pitch),my=reach*Math.Sin(f.pitch);
    double mouth=Dist(f.x+mx-target.x,f.y+my-target.y);
    double lead=Clamp(mouth/(pace*1.85+1),.15,.66);
    gx=target.x-mx*.67;
    gy=target.y+target.sink*lead-my*.8;
    z=.18+.145*Math.Sin(s);pace*=1.85;
    if(mouth<18||Dist(f.x-target.x,f.y-target.y)<17){
     target.gone=true;f.meal=null;f.rest=1.35+.46*Math.Cos(s);eaten++;
    }
   }
   double ax=Clamp(gx,109,1563)-f.x,ay=(Clamp(gy,sea?73:268,757)-f.y)*.83;
   foreach(var other in fish){
    if(other==f)continue;
    double dx=f.x-other.x,dy=1.43*(f.y-other.y),dz=(f.z-other.z)*209;
    double dd=dx*dx+dy*dy+dz*dz;
    if(dd>67000)continue;
    double gap=(v.size+other.type.size)*(f.chase? .52:.57);
    if(dd<gap*gap){double d=Math.Sqrt(dd),rep=1.7*(gap-d)/(.32+d);ax+=dx*rep;ay+=dy*rep;}
    if(!f.chase&&v==other.type){ax+=.116*gather*(other.vx-f.vx);ay+=.091*gather*(other.vy-f.vy);}
   }
   ax+=Math.Max(0,149-f.x)*4-Math.Max(0,f.x-1523)*4;
   ay+=Math.Max(0,(sea?100:289)-f.y)*4-Math.Max(0,f.y-745)*4;
   double scale=Math.Min(1,pace/(Dist(ax,ay)+.001)),e=1-Math.Exp(-dt*(f.chase?4.2:2.44));
   f.vx+=(ax*scale-f.vx)*e;f.vy+=(ay*scale-f.vy)*e;
   f.x+=dt*f.vx;f.y+=dt*f.vy;
   double forward=f.yaw<Math.PI*.5?1:-1;
   if(Math.Abs(f.vx)>10)forward=Math.Sign(f.vx);
   double arc=.062+.145*(1+Math.Sin(t*.8+s));
   double heading=forward==1?arc:Math.PI-arc;
   f.yaw+=Clamp((heading-f.yaw)*(1-Math.Exp(-dt*7.3)),-dt*5.7,dt*5.7);
   f.pitch+=(Math.Atan2(f.vy,44+Math.Abs(f.vx))-f.pitch)*(1-Math.Exp(-dt*5.5));
   f.z+=(Clamp(z,.04,.91)-f.z)*(1-Math.Exp(-dt*1.7));
   f.phase+=dt*(4.33+Dist(f.vx,f.vy)*.068+Math.Cos(s)*.52);
  }
 }
 public void Dispose(){foreach(var v in types)if(v.art!=null)v.art.Dispose();}
}
public sealed class Slot {
 public int x,y,w;
 public bool show=true,pass=true;
}
public sealed class LayoutState{
 public Slot[] slots;
 public List<Variety> freshwater,marine;
 public double tide=1,breeze=1;
 public int fps=25;
}
static class Disk{
 public static string Root=AppDomain.CurrentDomain.BaseDirectory;
 public static string PathFor(string file){return Path.Combine(Root,file);}
 public static string State=PathFor("habitat.json");
 static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=84000000,RecursionLimit=40};}
 public static string Encode(object v){return Json().Serialize(v);}
 public static T Read<T>(string file) where T:class{
  if(new FileInfo(file).Length>84000000)throw new InvalidDataException("文件太大。");
  return Json().Deserialize<T>(File.ReadAllText(file,Encoding.UTF8));
 }
 public static void Store(LayoutState current){
  string temp=State+".new";
  File.WriteAllText(temp,Encode(current),new UTF8Encoding(false));
  if(File.Exists(State))File.Replace(temp,State,State+".previous");else File.Move(temp,State);
 }
 public static void Install(School s,List<Variety> incoming,bool append){
  if(incoming==null||incoming.Any(v=>v==null)||incoming.Count+(append?s.types.Count:0)>30)throw new InvalidDataException("每缸最多 30 种鱼。");
  var batch=new List<Variety>();int total=append?s.fish.Count:0;
  try{
   foreach(var v in incoming){
    v.size=School.Clamp(v.size,26,192);v.speed=School.Clamp(v.speed,20,240);
    v.depth=School.Clamp(v.depth,0,1);v.curiosity=School.Clamp(v.curiosity,0,1);v.school=School.Clamp(v.school,0,1);
    v.count=(int)School.Clamp(v.count,0,Math.Min(36,72-total));total+=v.count;
    if(String.IsNullOrWhiteSpace(v.name))v.name="新鱼种";
    if(v.name.Length>32)v.name=v.name.Substring(0,32);
    if(v.clips!=null&&v.clips.Count>0)v.art=new SpriteArt(v);
    if(!new[]{"cardinal","diamond","ember","rummy","clown","tang","yellow","gramma","chromis"}.Contains(v.skin))v.skin=s.sea?"chromis":"diamond";
    batch.Add(v);
   }
  }catch{foreach(var v in batch)if(v.art!=null)v.art.Dispose();throw;}
  if(!append){s.Dispose();s.types.Clear();s.fish.Clear();}
  s.types.AddRange(batch);s.Sync();
 }
}
sealed class Floating:Form{
 [StructLayout(LayoutKind.Sequential,Pack=1)]struct Blend{public byte op,flags,alpha,mode;}
 [DllImport("user32.dll",SetLastError=true)]static extern bool UpdateLayeredWindow(IntPtr window,IntPtr target,ref Point pos,ref Size size,IntPtr src,ref Point start,int key,ref Blend blend,int flags);
 [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr w);
 [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr w,IntPtr dc);
 [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
 [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
 [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
 [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetStyle(IntPtr w,int i);
 [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int PutStyle(IntPtr w,int i,int value);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr z,int x,int y,int w,int h,int flags);
 public readonly int id;
 readonly Station host;
 public Slot slot;
 readonly Companion animal;
 readonly Habitat water;
 public readonly School school;
 readonly FishRig rig;
 Point press,anchor;
 bool dragging,moved,locked=true;
 Bitmap image;
 public Floating(Station host,int id,Slot slot,School group,FishRig rig){
  this.host=host;this.id=id;this.slot=slot;this.rig=rig;school=group;
  Text=Station.Names[id];FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
  ShowInTaskbar=false;TopMost=true;AutoScaleMode=AutoScaleMode.None;
  if(group!=null)water=new Habitat(group.sea);else{
   string kind=new[]{"white","gray","cat","dog"}[id-2];
   animal=new Companion(kind,Media.Photos[id<4?"birds":kind]);
  }
  Position();MouseDown+=Down;MouseMove+=MovePet;MouseUp+=Up;
  MouseCaptureChanged+=delegate{if(!Capture)dragging=false;};
 }
 protected override bool ShowWithoutActivation{get{return true;}}
 protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x80000|0x80|0x08000000;if(locked)cp.ExStyle|=0x20;return cp;}}
 public void Position(){
  slot.w=Math.Max(id<2?235:65,Math.Min(id<2?1700:620,slot.w));
  int h=id<2?(int)Math.Round(slot.w*941.0/1672):slot.w;
  var r=new Rectangle(slot.x,slot.y,slot.w,h);
  if(!Screen.AllScreens.Any(s=>Rectangle.Intersect(s.WorkingArea,r).Width>40&&Rectangle.Intersect(s.WorkingArea,r).Height>35)){
   var area=Screen.PrimaryScreen.WorkingArea;r.Location=new Point(area.Left+40,area.Top+40);slot.x=r.X;slot.y=r.Y;
  }
  Bounds=r;
 }
 public void Pass(bool yes){
  if(dragging||yes==locked)return;
  locked=yes;if(!IsHandleCreated)return;
  int style=GetStyle(Handle,-20);
  PutStyle(Handle,-20,yes?style|32:style&~32);
  SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x37);
  Cursor=yes?Cursors.Default:Cursors.Hand;
 }
 void Down(object sender,MouseEventArgs e){
  if(e.Button==MouseButtons.Right){host.Open(id);return;}
  if(e.Button!=MouseButtons.Left)return;
  dragging=true;moved=false;press=Control.MousePosition;anchor=Location;Capture=true;
 }
 void MovePet(object sender,MouseEventArgs e){
  if(!dragging)return;
  Point mouse=Control.MousePosition;
  int dx=mouse.X-press.X,dy=mouse.Y-press.Y;
  if(!moved&&Math.Abs(dx)+Math.Abs(dy)<5)return;
  moved=true;slot.x=anchor.X+dx;slot.y=anchor.Y+dy;Location=new Point(slot.x,slot.y);
 }
 void Up(object sender,MouseEventArgs e){
  if(!dragging)return;
  dragging=false;Capture=false;
  if(!moved)ActionAt(e.X*1672.0/Width);else host.Dirty();
 }
 protected override void WndProc(ref Message m){
  if(m.Msg==0x20a&&!locked){
   int d=(short)(((long)m.WParam>>16)&65535);ResizeBy(d>0?1.08:.925926);m.Result=IntPtr.Zero;return;
  }
  base.WndProc(ref m);
 }
 public void ResizeBy(double ratio){
  int before=Width,height=Height;slot.w=(int)Math.Round(before*ratio);Position();
  slot.x+=(before-Width)/2;slot.y+=height-Height;Position();if(Visible)Present(0);host.Dirty();host.SizeNote();
 }
 public void ActionAt(double x){if(school!=null)school.Feed(x);else animal.React();host.ResumeAll();}
 public Bitmap Render(double dt){
  if(image==null||image.Width!=Width||image.Height!=Height){
   if(image!=null)image.Dispose();image=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
  }
  using(var g=Graphics.FromImage(image)){
   g.Clear(Color.Transparent);
   if(water!=null){school.Tick(dt);water.Paint(g,Width,Height,school,rig);}
   else animal.Paint(g,Width,Height,dt);
  }
  return image;
 }
 internal Bitmap Frame { get { return image; } }
 internal bool Passing { get { return (GetStyle(Handle,-20)&32)!=0; } }
 public void Present(double dt){
  Bitmap output=Render(dt);
  IntPtr desktop=GetDC(IntPtr.Zero),dc=CreateCompatibleDC(desktop),pic=IntPtr.Zero,old=IntPtr.Zero;
  try{
   pic=output.GetHbitmap(Color.FromArgb(0));old=SelectObject(dc,pic);
   var pt=Location;var size=Size;var start=new Point();
   var blend=new Blend{alpha=255,mode=1};
   if(!UpdateLayeredWindow(Handle,desktop,ref pt,ref size,dc,ref start,0,ref blend,2))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
  }finally{
   if(old!=IntPtr.Zero)SelectObject(dc,old);if(pic!=IntPtr.Zero)DeleteObject(pic);
   DeleteDC(dc);ReleaseDC(IntPtr.Zero,desktop);
  }
 }
 protected override void Dispose(bool disposing){
  if(disposing){if(image!=null)image.Dispose();if(animal!=null)animal.Dispose();if(water!=null)water.Dispose();}
  base.Dispose(disposing);
 }
}sealed class Station:Form {
 public static readonly string[] Names={"月季水草缸","潮间海水缸","小白 · 白文鸟","嘚嘚 · 灰文鸟","异瞳三花","长尾柯基"};
 static readonly Color Teal=Color.FromArgb(20,100,108),Ink=Color.FromArgb(33,58,64),Quiet=Color.FromArgb(84,112,117);
 readonly Floating[] pets=new Floating[6];
 readonly School[] schools={new School(false),new School(true)};
 readonly FishRig rig;
 readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
 readonly Stopwatch watch=Stopwatch.StartNew();
 readonly Button[] tabs=new Button[6];
 readonly Panel body=new Panel();
 readonly Label note=new Label();
 readonly string startup;
 NotifyIcon tray;
 LayoutState save;
 Label sizeText;
 Button pause;
 bool quitting,frozen,check,changed,started;
 double last,saveAt;
 int selected;
 [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr handle,int id,uint mods,uint vk);
 [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr handle,int id);
 static Slot[] Preset(){
  Rectangle a=Screen.PrimaryScreen.WorkingArea;
  int w=Math.Min(600,(int)(a.Width*.305)),gap=Math.Max(7,(int)(a.Width*.012)),bird=Math.Min(174,(int)(a.Width*.101)),big=Math.Min(260,(int)(a.Width*.137));
  var result=new Slot[6];
  for(int i=0;i<6;i++){
   int n=i<2?w:i<4?bird:big;
   int x=i==0?gap:i==1?a.Width-w-gap:i==2?gap:i==3?gap+bird:i==4?a.Width-gap-2*big:a.Width-gap-big;
   result[i]=new Slot{x=a.Left+x,y=i<2?a.Top+gap:a.Bottom-n,w=n};
  }
  return result;
 }
 public Station(bool verify){
  check=verify;Text="RoseShoal   /   桌面栖息地";BackColor=Color.FromArgb(240,245,244);
  Font=new Font("Microsoft YaHei UI",9f);ForeColor=Ink;
  FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
  AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(724,542);TopMost=true;
  rig=new FishRig(Media.Photos["skin"],null);
  save=new LayoutState{slots=Preset()};
  if(!verify&&File.Exists(Disk.State)){
   try{
    var s=Disk.Read<LayoutState>(Disk.State);
    if(s.slots==null||s.slots.Length!=6||s.slots.Any(x=>x==null))throw new InvalidDataException("布局信息有误");
    Disk.Install(schools[0],s.freshwater,false);Disk.Install(schools[1],s.marine,false);
    save=s;
   }catch(Exception e){startup="未能完整载入上次设置。"+e.Message;}
  }
  save.fps=Math.Max(15,Math.Min(40,save.fps));
  schools[0].current=School.Clamp(save.breeze,0,1.6);schools[1].current=School.Clamp(save.tide,0,1.6);
  for(int i=0;i<6;i++)pets[i]=new Floating(this,i,save.slots[i],i<2?schools[i]:null,rig);
  if(verify)return;
  Ui();BuildTray();SelectTab(0);
  timer.Interval=(int)Math.Round(1000.0/save.fps);timer.Tick+=TickAll;
 }
 protected override void OnShown(EventArgs e){
  base.OnShown(e);if(check||started)return;started=true;
  bool registered=RegisterHotKey(Handle,208,0x4003,0x77);
  note.Text=startup??(registered?"按住 Ctrl + Alt 可临时拖动、滚轮缩放或点击互动。Ctrl + Alt + F8 打开面板。":"Ctrl + Alt + F8 已被占用，可双击托盘图标打开。按住 Ctrl + Alt 临时互动。");
  for(int i=0;i<6;i++)SyncWindow(i);
  BringToFront();Activate();last=watch.Elapsed.TotalSeconds;timer.Start();
 }
 protected override void WndProc(ref Message m){
  if(m.Msg==0x312&&m.WParam.ToInt32()==208){Open(selected);return;}
  base.WndProc(ref m);
 }
 void SyncWindow(int i){
  var p=pets[i];if(!p.slot.show){p.Hide();return;}
  p.Pass(p.slot.pass);if(!p.Visible)p.Show();p.Present(0);
 }
 public void Open(int i){
  if(!Visible)Show();WindowState=FormWindowState.Normal;SelectTab(i);BringToFront();Activate();
 }
 public void ResumeAll(){frozen=false;if(pause!=null)pause.Text="暂停";}
 public void Dirty(){changed=true;saveAt=watch.Elapsed.TotalSeconds+.6;}
 public void SizeNote(){if(sizeText!=null)sizeText.Text=pets[selected].Width+" px";}
 void SaveNow(){
  changed=false;
  try{
   save.freshwater=schools[0].types;save.marine=schools[1].types;
   save.breeze=schools[0].current;save.tide=schools[1].current;Disk.Store(save);
  }catch(Exception e){note.Text="设置未保存，"+e.Message;}
 }
 void TickAll(object sender,EventArgs e){
  double now=watch.Elapsed.TotalSeconds,dt=Math.Max(0,Math.Min(.12,now-last));last=now;
  if(changed&&now>saveAt)SaveNow();
  bool temp=(Control.ModifierKeys&(Keys.Control|Keys.Alt))==(Keys.Control|Keys.Alt);
  foreach(var p in pets)if(p.Visible){
   p.Pass(p.slot.pass&&!temp);
   if(!frozen)p.Present(dt);
  }
 }
 void BuildTray(){
  var menu=new ContextMenuStrip();
  menu.Items.Add("打开控制台",null,delegate{Open(selected);});
  menu.Items.Add("暂停或继续",null,delegate{frozen=!frozen;pause.Text=frozen?"继续":"暂停";});
  menu.Items.Add(new ToolStripSeparator());
  for(int j=0;j<6;j++){
   int i=j;var item=new ToolStripMenuItem(Names[i]);item.Checked=pets[i].slot.show;
   item.Click+=delegate{pets[i].slot.show=!pets[i].slot.show;SyncWindow(i);Dirty();SelectTab(i);};
   menu.Items.Add(item);
  }
  menu.Opening+=delegate{for(int i=0;i<6;i++)((ToolStripMenuItem)menu.Items[i+3]).Checked=pets[i].slot.show;};
  menu.Items.Add(new ToolStripSeparator());menu.Items.Add("退出桌宠",null,delegate{Quit();});
  tray=new NotifyIcon{Icon=SystemIcons.Application,Text="RoseShoal 3 · 双击打开控制台",Visible=true,ContextMenuStrip=menu};
  tray.DoubleClick+=delegate{Open(selected);};
 }
 static Label Txt(Control parent,string text,int x,int y,int w,int h,float size,bool bold=false){
  var l=new Label{Text=text,Left=x,Top=y,Width=w,Height=h,ForeColor=bold?Ink:Quiet,Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),TextAlign=ContentAlignment.MiddleLeft};
  parent.Controls.Add(l);return l;
 }
 static Button Btn(Control parent,string text,int x,int y,int w,EventHandler clicked,bool fill=false){
  var b=new Button{Text=text,Left=x,Top=y,Width=w,Height=33,BackColor=fill?Teal:Color.FromArgb(232,241,240),
   ForeColor=fill?Color.White:Ink,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
  b.FlatAppearance.BorderSize=0;b.Click+=clicked;parent.Controls.Add(b);return b;
 }
 static CheckBox Check(Control p,string title,bool value,int x,int y,int w,EventHandler onChange){
  var b=new CheckBox{Text=title,Checked=value,Left=x,Top=y,Width=w,Height=29,ForeColor=Ink};
  b.CheckedChanged+=onChange;p.Controls.Add(b);return b;
 }
 void Ui(){
  Txt(this,"桌面栖息地",20,12,183,42,16,true);
  Txt(this,"ROSESHOAL     /     03",21,51,200,22,8);
  pause=Btn(this,"暂停",381,22,72,delegate{frozen=!frozen;pause.Text=frozen?"继续":"暂停";});
  Btn(this,"重排",460,22,72,delegate{
   var slots=Preset();
   for(int i=0;i<6;i++){var p=pets[i];slots[i].show=p.slot.show;slots[i].pass=p.slot.pass;p.slot=slots[i];p.Position();SyncWindow(i);}
   save.slots=slots;SelectTab(selected);Dirty();
  });
  Btn(this,"收起面板",539,22,92,delegate{Hide();},true);Btn(this,"退出",638,22,66,delegate{Quit();});
  for(int j=0;j<6;j++){
   int i=j;tabs[i]=Btn(this,Names[i],18,92+i*52,153,delegate{SelectTab(i);});tabs[i].Height=44;
  }
  Btn(this,"全部显示",18,421,74,delegate{ShowAll(true);});Btn(this,"全部隐藏",97,421,74,delegate{ShowAll(false);});
  body.SetBounds(185,85,520,402);body.BackColor=Color.White;Controls.Add(body);
  note.SetBounds(20,494,684,38);note.ForeColor=Quiet;note.TextAlign=ContentAlignment.MiddleLeft;Controls.Add(note);
 }
 void ShowAll(bool value){for(int i=0;i<6;i++){pets[i].slot.show=value;SyncWindow(i);}Dirty();SelectTab(selected);}
 void SelectTab(int i){
  selected=i;body.SuspendLayout();
  while(body.Controls.Count>0)body.Controls[0].Dispose();
  for(int j=0;j<6;j++){
   tabs[j].BackColor=i==j?Teal:Color.White;tabs[j].ForeColor=i==j?Color.White:Ink;
   tabs[j].Text=(pets[j].slot.show?"●   ":"○   ")+Names[j];
  }
  var pet=pets[i];var slot=pet.slot;
  Txt(body,Names[i],18,10,227,38,13,true);
  Check(body,"显示",slot.show,307,14,78,delegate(object sender,EventArgs e){slot.show=((CheckBox)sender).Checked;SyncWindow(i);tabs[i].Text=(slot.show?"●   ":"○   ")+Names[i];Dirty();});
  Check(body,"鼠标穿透",slot.pass,392,14,112,delegate(object sender,EventArgs e){slot.pass=((CheckBox)sender).Checked;pet.Pass(slot.pass);Dirty();});
  Txt(body,"宽度",19,56,49,32,9);
  Btn(body,"−",65,56,40,delegate{pet.ResizeBy(1/1.12);});
  sizeText=Txt(body,"",116,56,70,33,9,true);SizeNote();
  Btn(body,"＋",184,56,40,delegate{pet.ResizeBy(1.12);});
  Btn(body,"移到中央",267,56,108,delegate{Rectangle r=Screen.FromControl(this).WorkingArea;
    slot.x=r.Left+(r.Width-pet.Width)/2;slot.y=r.Top+(r.Height-pet.Height)/2;pet.Position();Dirty();Hide();});
  Btn(body,i<2?"投喂":"互动",385,56,115,delegate{pet.ActionAt(846);if(!slot.show){slot.show=true;SyncWindow(i);SelectTab(i);Dirty();}},true);
  if(i<2)TankControls(i);else{
   string[] texts={"歪头观察、起跳落地、啄食、理羽和小憩","侧身观察、连续小跳、低头啄食、理羽和休息","侧望、歪头、慢眨眼、趴下和蜷睡","侧望、歪头、眨眼、摇尾、趴下和休息"};
   Txt(body,"日常动作",19,110,220,28,10,true);
   Txt(body,texts[i-2],19,143,460,32,9);
   Txt(body,"按住 Ctrl + Alt 再点击桌宠即可互动。右键可回到这个页面。",19,187,480,38,9);
   Txt(body,"摆放",19,251,220,28,10,true);
   Txt(body,"按住 Ctrl + Alt，用左键拖动或滚轮缩放。每只桌宠单独记住位置、大小和鼠标穿透设置。",19,282,458,61,9);
  }
  body.ResumeLayout(true);
 }
 void TankControls(int id){
  var s=schools[id];
  Txt(body,id==0?"水面与花枝":"水流与海葵",19,99,111,33,9);
  var rate=new TrackBar{Minimum=0,Maximum=160,TickStyle=TickStyle.None,SmallChange=5,LargeChange=10,Value=(int)(100*s.current)};
  rate.SetBounds(128,101,226,37);body.Controls.Add(rate);
  var percent=Txt(body,rate.Value+"%",362,99,60,29,9,true);
  rate.ValueChanged+=delegate{s.current=rate.Value/100.0;percent.Text=rate.Value+"%";Dirty();};
  Check(body,"节能",save.fps==15,427,99,81,delegate(object sender,EventArgs e){
   save.fps=((CheckBox)sender).Checked?15:25;timer.Interval=1000/save.fps;Dirty();
  });
  var cap=Txt(body,"",19,134,140,27,9,true);
  Txt(body,"类型",158,134,56,27,9);Txt(body,"体长",228,134,56,27,9);Txt(body,"游速",300,134,56,27,9);Txt(body,"数量",373,134,56,27,9);
  var list=new Panel{AutoScroll=true};list.SetBounds(15,165,490,177);body.Controls.Add(list);
  var boxes=new List<NumericUpDown>();
  Action refresh=delegate{
   cap.Text="鱼群     "+s.fish.Count+" / 72 尾";
   foreach(var input in boxes){var row=(Variety)input.Tag;input.Maximum=Math.Min(36,row.count+72-s.fish.Count);}
  };
  for(int n=0;n<s.types.Count;n++){
   Variety spec=s.types[n];int row=n*35;
   Txt(list,spec.name,4,row,132,31,9,true);
   Txt(list,spec.art==null?"3D":"序列",143,row,53,31,8);
   NumericUpDown size=Num(list,211,row+4,26,192,(int)spec.size);
   NumericUpDown speed=Num(list,282,row+4,20,240,(int)spec.speed);
   NumericUpDown count=Num(list,355,row+4,0,36,spec.count);count.Tag=spec;boxes.Add(count);
   size.ValueChanged+=delegate{spec.size=(int)size.Value;Dirty();};
   speed.ValueChanged+=delegate{spec.speed=(int)speed.Value;Dirty();};
   count.ValueChanged+=delegate{spec.count=(int)count.Value;s.Sync();refresh();Dirty();};
   if(spec.art!=null)Btn(list,"×",427,row,32,delegate{
    if(MessageBox.Show(this,"移除本缸的 "+spec.name+" 和它的动画？","移除鱼种",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
    s.types.Remove(spec);s.Sync();spec.art.Dispose();SelectTab(id);Dirty();
   });
  }
  refresh();
  Btn(body,"导入鱼种或动画",19,354,153,delegate{Import(id);},true);
  Btn(body,"导出鱼群",183,354,129,delegate{
   using(var d=new SaveFileDialog{Filter="RoseShoal|*.fish.json",FileName=id==0?"Planted.fish.json":"Reef.fish.json"}){
    if(d.ShowDialog(this)!=DialogResult.OK)return;
    try{File.WriteAllText(d.FileName,Disk.Encode(new CollectionFile{species=s.types}),new UTF8Encoding(false));}
    catch(Exception ex){MessageBox.Show(this,ex.Message);}
   }
  });
  Btn(body,"打开数据目录",324,354,176,delegate{Process.Start(new ProcessStartInfo(Disk.Root){UseShellExecute=true});});
 }
 static NumericUpDown Num(Control parent,int x,int y,int lo,int hi,int value){
  var n=new NumericUpDown{Minimum=lo,Maximum=hi,Value=value,Left=x,Top=y,Width=63,TextAlign=HorizontalAlignment.Center};
  parent.Controls.Add(n);return n;
 }
 void Import(int id){
  School s=schools[id];
  using(var open=new OpenFileDialog{Filter="RoseShoal 或透明动画|*.json;*.gif;*.png|鱼种包|*.json|图片|*.png;*.gif"}){
   if(open.ShowDialog(this)!=DialogResult.OK)return;
   try{
    string path=open.FileName,ext=Path.GetExtension(path).ToLowerInvariant();
    if(ext==".json"){
     var incoming=Disk.Read<CollectionFile>(path);
     if(incoming==null||incoming.species==null||incoming.species.Count==0)throw new InvalidDataException("请使用 RoseShoal 鱼种包。");
     var answer=MessageBox.Show(this,"选择“是”追加鱼种，选择“否”用文件中的鱼群替换本缸。达到 72 尾后新增鱼种数量会被设为 0。","导入鱼群",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
     if(answer==DialogResult.Cancel)return;
     Disk.Install(s,incoming.species,answer==DialogResult.Yes);
    }else{
     if(new FileInfo(path).Length>12000000)throw new InvalidDataException("图片不能超过 12 MB。");
     using(var edit=new Form{Text="导入动作",StartPosition=FormStartPosition.CenterParent,Font=Font,ClientSize=new Size(448,264),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,TopMost=true}){
      Txt(edit,"鱼种名称",20,16,110,33,9,true);
      var title=new TextBox{Text=Path.GetFileNameWithoutExtension(path),Left=140,Top=21,Width=274};edit.Controls.Add(title);
      Txt(edit,"透明 PNG 可按网格拆帧。GIF 请保持 1 行 1 列。",20,59,407,33,9);
      Txt(edit,"列",20,99,34,28,9);var cols=Num(edit,55,100,1,64,1);
      Txt(edit,"行",149,99,34,28,9);var rows=Num(edit,182,100,1,64,1);
      Txt(edit,"帧率",269,99,51,28,9);var fps=Num(edit,321,100,1,60,14);
      var left=Check(edit,"原图鱼头朝左",false,20,147,348,delegate{});
      var ok=Btn(edit,"添加到本缸",269,207,151,delegate{edit.DialogResult=DialogResult.OK;},true);
      edit.AcceptButton=ok;
      if(edit.ShowDialog(this)!=DialogResult.OK)return;
      string data="data:image/"+(ext==".gif"?"gif":"png")+";base64,"+Convert.ToBase64String(File.ReadAllBytes(path));
      var addition=new Variety(title.Text,s.sea?"chromis":"diamond",2,86,74,.48,.45);
      addition.left=left.Checked;
      addition.clips=new Dictionary<string,ClipInfo>{{"swim",new ClipInfo{images=new[]{data},cols=(int)cols.Value,rows=(int)rows.Value,fps=(double)fps.Value}}};
      Disk.Install(s,new List<Variety>{addition},true);
     }
    }
    SelectTab(id);Dirty();
   }catch(Exception ex){MessageBox.Show(this,ex.Message,"导入未完成");}
  }
 }
 public void Record(){
  const int fps=20,total=12*fps;
  Ui();var controller=Handle;
  for(int tab=0;tab<6;tab++)SelectTab(tab);
  var area=Screen.PrimaryScreen.WorkingArea;
  int unit=Math.Min(88,Math.Min((area.Width-40)/16,(area.Height-86)/9));
  if(unit<36)throw new InvalidOperationException("Screen too small");
  int width=unit*16,height=unit*9;
  int[] xs={28,653,88,325,560,890},ws={599,599,208,208,316,316};
  var color=Color.FromArgb(228,238,237);
  string stage=Disk.PathFor("frames.part"),movie=Disk.PathFor("RoseShoal-Live.avi");
  using(var backdrop=new Form{Text="RoseShoal   /   运行测试与录制",ClientSize=new Size(width,height),BackColor=color,
   FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterScreen,TopMost=true,MinimizeBox=false,MaximizeBox=false})
  using(var frame=new Bitmap(width,height,PixelFormat.Format24bppRgb)){
   backdrop.Show();backdrop.Refresh();
   Point corner=backdrop.PointToScreen(Point.Empty);
   for(int j=0;j<6;j++){
    var p=pets[j];p.slot.w=ws[j]*width/1280;
    p.slot.x=corner.X+xs[j]*width/1280;
    p.slot.y=corner.Y+(j<2?height/25:height-p.slot.w-height/23);
    p.Position();SyncWindow(j);
    if(!p.IsHandleCreated||!p.Visible)throw new InvalidOperationException(Names[j]+" window");
    p.Pass(false);
    if(p.Passing)throw new InvalidOperationException("Interactive style "+j);
    p.Pass(true);
    if(!p.Passing)throw new InvalidOperationException("Click through "+j);
   }
   Application.DoEvents();
   pets[1].Hide();SyncWindow(1);
   if(!pets[1].Visible||!pets[0].Visible)throw new InvalidOperationException("Independent windows");
   File.AppendAllText(Disk.PathFor("check.txt"),"6 tabs, 6 layered windows, input styles, hide/show OK\r\n");
   int frames=0,draws=0,cue=0;double prev=0;
   double[] cues={.65,1.05,1.45,2.1,2.65,3.4,6.1,7.0,7.7,8.6,9.4,10.2};
   int[] actors={0,2,1,3,4,5,1,2,0,4,3,5};
   double[] targets={532,0,1253,0,0,0,462,0,1208,0,0,0};
   using(var recorder=new AviWriter(stage,width,height,fps)){
    var clock=Stopwatch.StartNew();
    while(frames<total){
     Application.DoEvents();
     if(backdrop.IsDisposed||!backdrop.Visible)throw new OperationCanceledException("Preview closed");
     double now=clock.Elapsed.TotalSeconds;
     if(now*fps<frames){System.Threading.Thread.Sleep(2);continue;}
     while(cue<cues.Length&&now>=cues[cue]){
      pets[actors[cue]].ActionAt(targets[cue]);cue++;
     }
     if(now-prev>1.0)throw new InvalidOperationException("Test interrupted for over 1 second");
     double dt=Math.Min(.12,now-prev);prev=now;
     corner=backdrop.PointToScreen(Point.Empty);
     using(var g=Graphics.FromImage(frame)){
      g.Clear(color);
      for(int j=0;j<6;j++){
       var p=pets[j];
       int px=xs[j]*width/1280,py=j<2?height/25:height-p.Width-height/23;
       if(p.Left!=corner.X+px||p.Top!=corner.Y+py)p.Location=new Point(corner.X+px,corner.Y+py);
       p.Present(dt);
       if(!p.Visible)throw new InvalidOperationException(Names[j]+" hidden");
       g.DrawImageUnscaled(p.Frame,px,py);
      }
     }
     int stop=Math.Min(total,(int)(now*fps)+1);
     if(frames<=62&&stop>62)frame.Save(Disk.PathFor("RoseShoal-Running.png"),ImageFormat.Png);
     if(frames<=179&&stop>179)frame.Save(Disk.PathFor("RoseShoal-Running2.png"),ImageFormat.Png);
     while(frames<stop){recorder.Add(frame);frames++;}
     draws++;
    }
   }
   foreach(var pet in pets)pet.Hide();
   backdrop.Close();
   AviWriter.Check(stage,total);
   if(draws<48||cue!=cues.Length)throw new InvalidDataException("Too few live updates");
   File.Move(stage,movie);
   File.AppendAllText(Disk.PathFor("check.txt"),"Live updates "+draws+", frames "+frames+", "+width+" x "+height+", 12 s. AVI readback OK\r\n");
   using(var receipt=new Bitmap(720,410))
   using(var g=Graphics.FromImage(receipt))
   using(var font=new Font("Consolas",12f)){
    g.Clear(Color.White);g.DrawString(File.ReadAllText(Disk.PathFor("check.txt")),font,Brushes.DarkSlateGray,new RectangleF(12,12,696,384));
    receipt.Save(Disk.PathFor("Verified.png"),ImageFormat.Png);
   }
  }
 }
 public void Verify(){
  using(var picture=new Bitmap(1380,787,PixelFormat.Format32bppPArgb))using(var g=Graphics.FromImage(picture)){
   g.Clear(Color.FromArgb(222,235,235));
   for(int i=0;i<6;i++){
    var p=pets[i];p.Size=i<2?new Size(660,372):new Size(325,325);
    if(i<2)schools[i].Tick(1.2);
    g.DrawImageUnscaled(p.Render(.03),i<2?20+680*i:22+(i-2)*336,i<2?29:424);
    p.ActionAt(956);p.Render(.06);
   }
   picture.Save(Disk.PathFor("RoseShoal-Check.png"),ImageFormat.Png);
  }
  using(var img=new Bitmap(194,194))using(var g=Graphics.FromImage(img)){
   foreach(var s in schools)foreach(var v in s.types){
    int frames=0;
    for(int i=0;i<=10;i++){
     g.Clear(Color.Transparent);rig.Draw(g,v.skin,97,97,136,Math.PI*i/10,.13,1.12*i,.31);g.Flush();
     int coverage=0;
     for(int y=4;y<190;y+=4)for(int x=4;x<190;x+=4)if(img.GetPixel(x,y).A>30)coverage++;
     if(coverage<4)throw new InvalidDataException(v.name+" 投影异常");
     frames++;
    }
    File.AppendAllText(Disk.PathFor("check.txt"),v.skin+"  "+frames+" projections OK\r\n");
   }
  }
  foreach(var s in schools){
   int initialMeals=s.eaten,maxHunters=0;
   for(int k=0;k<400;k++){
    if(k%100==0)s.Feed(k%200==0?252:1360);
    double[] px=s.fish.Select(f=>f.x).ToArray(),py=s.fish.Select(f=>f.y).ToArray();
    s.Tick(1.0/60);
    maxHunters=Math.Max(maxHunters,s.fish.Count(fish=>fish.chase));
    for(int j=0;j<s.fish.Count;j++){
     var f=s.fish[j];
     if(Double.IsNaN(f.x+f.y+f.yaw+f.pitch)||Math.Abs(f.x-px[j])>9||Math.Abs(f.y-py[j])>9)throw new InvalidDataException("非连续位移");
    }
   }
   if(s.eaten==initialMeals||maxHunters>(s.sea?3:5))throw new InvalidDataException("Feeding check failed");
   File.AppendAllText(Disk.PathFor("check.txt"),(s.sea?"Reef":"Planted")+" feeding OK. Eaten "+(s.eaten-initialMeals)+", max simultaneous chasers "+maxHunters+"\r\n");
  }
  File.AppendAllText(Disk.PathFor("check.txt"),"Both tanks, four animals and movement OK\r\n");
 }
 void Quit(){quitting=true;Close();}
 protected override void OnFormClosing(FormClosingEventArgs e){
  if(!quitting&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();return;}
  timer.Stop();if(!check){SaveNow();UnregisterHotKey(Handle,208);}base.OnFormClosing(e);
 }
 protected override void Dispose(bool disposing){
  if(disposing){
   timer.Dispose();
   if(tray!=null){tray.Visible=false;tray.Dispose();}
   foreach(var p in pets)if(p!=null)p.Dispose();
   foreach(var s in schools)s.Dispose();
   if(rig!=null)rig.Dispose();
  }
  base.Dispose(disposing);
 }
}
static class EntryPoint {
 [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
 [STAThread]static int Main(string[] args){
  bool checking=args.Contains("--check");
  try{
   SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
   if(checking)File.WriteAllText(Disk.PathFor("check.txt"),"RoseShoal 3\r\n");
   bool first;
   using(var gate=new System.Threading.Mutex(true,checking?"Local\\RoseShoal3Test":"Local\\RoseShoal3Running",out first)){
    if(!first){if(!checking)MessageBox.Show("桌宠已运行，可双击托盘图标或按 Ctrl + Alt + F8 打开。");return checking?1:0;}
    Media.Load();
    using(var station=new Station(checking)){
     if(checking)station.Verify();else Application.Run(station);
    }
    if(checking&&args.Contains("--record")){
     using(var actual=new Station(true))actual.Record();
    }
   }
   return 0;
  }catch(Exception ex){
   try{File.AppendAllText(Disk.PathFor(checking?"check.txt":"error.txt"),ex.ToString()+Environment.NewLine);}catch{}
   if(!checking)MessageBox.Show(ex.Message+"\r\n"+Disk.PathFor("error.txt"),"RoseShoal");
   return 1;
  }finally{Media.Close();}
 }
}
sealed class AviWriter : IDisposable {
 readonly BinaryWriter b;
 readonly int width,height,rate;
 readonly List<int> sizes=new List<int>();
 readonly MemoryStream jpeg=new MemoryStream();
 readonly ImageCodecInfo codec;
 readonly EncoderParameters options=new EncoderParameters(1);
 int peak;
 bool closed;
 void Tag(string s){b.Write(Encoding.ASCII.GetBytes(s));}
 void N(int value){b.Write(value);}
 void Patch(int offset,int value){b.BaseStream.Position=offset;N(value);}
 public AviWriter(string file,int w,int h,int fps){
  width=w;height=h;rate=fps;
  codec=ImageCodecInfo.GetImageEncoders().First(c=>c.FormatID==ImageFormat.Jpeg.Guid);
  options.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,89L);
  b=new BinaryWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536));
  try{
   Tag("RIFF");N(0);Tag("AVI ");
   Tag("LIST");N(192);Tag("hdrl");
   Tag("avih");N(56);
   N((1000000+fps/2)/fps);N(0);N(0);N(0x10);
   N(0);N(0);N(1);N(0);N(w);N(h);
   N(0);N(0);N(0);N(0);
   Tag("LIST");N(116);Tag("strl");
   Tag("strh");N(56);
   Tag("vids");Tag("MJPG");N(0);N(0);N(0);
   N(1);N(fps);N(0);N(0);N(0);N(-1);N(0);
   N(0);b.Write((short)w);b.Write((short)h);
   Tag("strf");N(40);
   N(40);N(w);N(h);b.Write((short)1);b.Write((short)24);
   Tag("MJPG");N(((w*3+3)&~3)*h);
   N(0);N(0);N(0);N(0);
   Tag("LIST");N(0);Tag("movi");
   if(b.BaseStream.Position!=224)throw new InvalidDataException("AVI header");
  }catch{b.Dispose();options.Dispose();jpeg.Dispose();throw;}
 }
 public void Add(Bitmap image){
  if(image.Width!=width||image.Height!=height)throw new ArgumentException("AVI frame size mismatch");
  jpeg.SetLength(0);jpeg.Position=0;
  image.Save(jpeg,codec,options);
  int len=checked((int)jpeg.Length);
  Tag("00dc");N(len);b.Write(jpeg.GetBuffer(),0,len);
  if((len&1)!=0)b.Write((byte)0);
  sizes.Add(len);peak=Math.Max(peak,len);
 }
 public void Dispose(){
  if(closed)return;closed=true;
  try{
   int indexStart=checked((int)b.BaseStream.Position);
   Tag("idx1");N(sizes.Count*16);
   int offset=4;
   foreach(int len in sizes){Tag("00dc");N(0x10);N(offset);N(len);offset+=8+len+(len&1);}
   int end=checked((int)b.BaseStream.Position);
   if(offset!=indexStart-220)throw new InvalidDataException("AVI index mismatch");
   Patch(4,end-8);Patch(36,(int)Math.Min(Int32.MaxValue,(peak+9L)*rate));
   Patch(48,sizes.Count);Patch(60,peak);Patch(140,sizes.Count);Patch(144,peak);Patch(216,indexStart-220);
   b.BaseStream.Position=end;b.Flush();
  }finally{b.Dispose();jpeg.Dispose();options.Dispose();}
 }
 public static void Check(string path,int frames){
  using(var rd=new BinaryReader(File.OpenRead(path))){
   var stream=rd.BaseStream;
   if(rd.ReadUInt32()!=0x46464952||rd.ReadInt32()!=stream.Length-8)throw new InvalidDataException("RIFF length");
   stream.Position=48;if(rd.ReadInt32()!=frames)throw new InvalidDataException("AVI count");
   stream.Position=216;int index=rd.ReadInt32()+220;stream.Position=224;
   for(int i=0;i<frames;i++){
    if(rd.ReadUInt32()!=0x63643030)throw new InvalidDataException("Frame "+i);
    int n=rd.ReadInt32();long end=stream.Position+n;
    if(n<512||end>index||rd.ReadByte()!=255||rd.ReadByte()!=216)throw new InvalidDataException("JPEG header");
    stream.Position=end-2;
    if(rd.ReadByte()!=255||rd.ReadByte()!=217)throw new InvalidDataException("JPEG footer");
    if((n&1)!=0)stream.Position++;
   }
   if(stream.Position!=index||rd.ReadUInt32()!=0x31786469||rd.ReadInt32()!=frames*16||stream.Length!=index+8+16*frames)throw new InvalidDataException("Index size");
  }
 }
}
