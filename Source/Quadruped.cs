using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// The rest meshes live in orthographic coat-map coordinates. Positive X points
// toward the tail, positive Y down, Z toward the near side. Poses are absolute
// bind-to-world transforms, so neither gait nor skinning accumulates drift.
sealed class Quadruped : IDisposable {
 const double Pi=Math.PI;
 const int N=22,Spine=0,Chest=1,Hip=2,Neck=3,Head=4,Ear=5,Leg=7,Tail=23;
 const int W=1536,H=512;
 readonly bool dog;
 readonly double center,unit,ground,nx,ny;
 readonly int[] side,front;
 struct Bone {
  public double c,s,x,y,z;
  public void Set(double ax,double ay,double bx,double by,double angle,double dz){
   c=Math.Cos(angle);s=Math.Sin(angle);
   x=bx-ax*c+ay*s;y=by-ax*s-ay*c;z=dz;
  }
  public double X(double a,double b){return x+a*c-b*s;}
  public double Y(double a,double b){return y+a*s+b*c;}
  public void From(Bone parent,double a,double b,double ang,double dz){
   Set(a,b,parent.X(a,b),parent.Y(a,b),Math.Atan2(parent.s,parent.c)+ang,parent.z+dz);
  }
  public void Link(double ax,double ay,double bx,double by,double x0,double y0,double x1,double y1,double dz){
   Set(ax,ay,x0,y0,Math.Atan2(y1-y0,x1-x0)-Math.Atan2(by-ay,bx-ax),dz);
   double k=Math.Sqrt(((x1-x0)*(x1-x0)+(y1-y0)*(y1-y0))/Math.Max(1,(bx-ax)*(bx-ax)+(by-ay)*(by-ay)));
   c*=k;s*=k;x=x0-ax*c+ay*s;y=y0-ax*s-ay*c;
  }
 }
 struct Vertex {
  public double x,y,z,u,v,fu,fv,mix,shade,face;
  public int a,b;
 }
 struct ScreenPoint {public double x,y,z,u,v,fu,fv,light,face;}
 readonly Bone[] bones=new Bone[Tail+9];
 readonly List<Vertex> points=new List<Vertex>();
 readonly List<int> triangles=new List<int>();
 Vertex[] mesh;int[] indices;ScreenPoint[] view;
 int[] pixels;float[] depth;int w,h;
 Bitmap image;
 double yaw,gaze,turnSin,turnCos,screenScale,frontWeight;
 double lastFoot,previousPhase=-100;
 public int Steps,Meals;
 public int TriangleCount{get{return indices.Length/3;}}
 public double JawOffset{get{return (dog?439:368)/unit;}}
 public double GaitLength{get{return (dog?242:305)/unit;}}
 static double Clamp(double x,double a,double b){return Math.Max(a,Math.Min(b,x));}
 static double Ease(double v){v=Clamp(v,0,1);return v*v*(3-2*v);}
 static double Mix(double a,double b,double u){return a+(b-a)*u;}
 static int[] Coat(Bitmap sheet,int x,int y,int width){
  int[] t=new int[width*H];
  using(var b=sheet.Clone(new Rectangle(x,y,width,H),PixelFormat.Format32bppArgb)){
   var data=b.LockBits(new Rectangle(0,0,width,H),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
   try{Marshal.Copy(data.Scan0,t,0,t.Length);}finally{b.UnlockBits(data);}
  }
  // Extend opaque fur into the UV margin, never sample a neighbouring limb's
  // transparent fringe as black paint.
  // Grow a narrow border in all directions. Use the nearest opaque
  // texel instead of smearing the first leg across the inter-leg gaps.
  int[] edges=new int[t.Length];int head=0,last=0;
  for(int n=0;n<t.Length;n++){
   if(((uint)t[n]>>24)<105)t[n]=0;else t[n]|=unchecked((int)0xff000000);
  }
  for(int n=0;n<t.Length;n++)if(t[n]!=0){
   int u=n%width;
   if((u>0&&t[n-1]==0)||(u<width-1&&t[n+1]==0)||(n>=width&&t[n-width]==0)||(n+width<t.Length&&t[n+width]==0))edges[last++]=n;
  }
  while(head<last){
   int n=edges[head++],u=n%width,c=t[n];
   if(u>0&&t[n-1]==0){t[n-1]=c;edges[last++]=n-1;}
   if(u+1<width&&t[n+1]==0){t[n+1]=c;edges[last++]=n+1;}
   if(n>=width&&t[n-width]==0){t[n-width]=c;edges[last++]=n-width;}
   if(n+width<t.Length&&t[n+width]==0){t[n+width]=c;edges[last++]=n+width;}
  }
  return t;
 }
 public Quadruped(bool canine){
  dog=canine;ground=dog?508:505;center=dog?731:707;unit=dog?631:616;
  nx=dog?405:414;ny=dog?143:119;
  side=Coat(Media.Photos["coats"],0,dog?512:0,W);
  front=Coat(Media.Photos[dog?"dog":"cat"],0,0,512);
  Body();Skull();
  for(int i=0;i<4;i++)Limbs(i);
  Brush();
  mesh=points.ToArray();indices=triangles.ToArray();view=new ScreenPoint[mesh.Length];
  points.Clear();triangles.Clear();
 }
 int startRing;
 void Start(){startRing=points.Count;}
 void Ring(double x,double y,double z,double rx,double ry,double rz,int a,int b,double blend,double shade,double face=0,double du=0,double dv=0){
  int at=points.Count;
  for(int i=0;i<N;i++){
   double q=i*2*Pi/N,c=Math.Cos(q),s=Math.Sin(q);
   double px=x+rx*c,py=y+ry*c,pz=z+rz*s;
   double u=px+du,v=py+dv;
   double fU=(dog?199:264)+pz*(dog?.88:.91);
   double fV=(dog?136:117)+(py-(dog?133:111))*(dog?.88:1.01);
   double light=shade*(.94+.087*Math.Abs(s)-.065*c*(ry==0?.25:1));
   points.Add(new Vertex{x=px,y=py,z=pz,u=u,v=v,fu=fU,fv=fV,a=a,b=b,mix=blend,shade=light,face=face});
   if(at==startRing)continue;
   int l=at-N+i,r=at-N+(i+1)%N;
   triangles.Add(l);triangles.Add(r);triangles.Add(l+N);
   triangles.Add(r);triangles.Add(r+N);triangles.Add(l+N);
  }
 }
 void Rump(double x,double top,double bottom,double width){
  int b=x<675?Chest:Hip;double v=x<675?Ease((695-x)/167):Ease((x-675)/197);
  Ring(x,(top+bottom)/2,0,0,(bottom-top)/2,width,Spine,b,v,1);
 }
 void Body(){
  Start();
  if(dog){
   Rump(369,221,225,1);Rump(383,178,301,60);Rump(404,154,342,86);Rump(455,129,378,108);
   Rump(519,123,395,119);Rump(596,163,408,114);Rump(677,181,406,104);Rump(765,181,393,100);
   Rump(837,177,373,91);Rump(920,172,382,102);Rump(980,185,366,82);Rump(1019,211,334,54);Rump(1034,262,270,1);
  }else{
   Rump(365,217,221,1);Rump(379,157,282,62);Rump(411,134,321,82);Rump(457,105,345,95);
   Rump(514,119,370,104);Rump(588,151,381,105);Rump(675,149,382,99);Rump(766,143,372,94);
   Rump(833,138,362,92);Rump(910,145,360,94);Rump(965,171,332,67);Rump(990,204,297,43);Rump(998,243,251,1);
  }
  Start();
  Ring(493,dog?288:264,0,92,0,92,Chest,Neck,.12,1);
  Ring(463,dog?230:210,0,94,0,93,Chest,Neck,.64,1);
  Ring(448,dog?178:161,0,88,0,87,Neck,Head,.46,1);
  Ring(434,ny,0,60,0,65,Neck,Head,1,1);
 }
 void Cranium(double x,double top,double bottom,double radius){
  Ring(x,(top+bottom)/2,0,0,(bottom-top)*.5,radius,Head,Head,0,1,1);
 }
 void Skull(){
  Start();
  if(dog){
   Cranium(268,178,182,1);Cranium(274,169,194,18);Cranium(286,162,201,26);Cranium(312,153,210,35);
   Cranium(331,139,215,45);Cranium(344,108,218,62);Cranium(364,89,220,78);Cranium(393,76,224,88);
   Cranium(431,81,218,91);Cranium(467,106,207,73);Cranium(494,131,185,43);Cranium(508,156,161,2);
  }else{
   Cranium(325,140,144,1);Cranium(331,134,154,16);Cranium(339,124,166,29);Cranium(346,106,177,45);
   Cranium(356,85,181,57);Cranium(373,69,187,72);Cranium(401,58,191,80);Cranium(439,57,191,80);
   Cranium(471,72,181,69);Cranium(489,98,157,47);Cranium(501,123,129,1);
  }
  for(int i=0;i<2;i++){
   Start();int joint=Ear+i;int s=i==0?-1:1;
   double u=dog?430:432,y=dog?113:103;
   Ring(u,y,s*45,39,0,32,Head,joint,0,1,1);
   Ring(u-2,y-31,s*58,32,0,24,Head,joint,.63,1.02,1);
   Ring(u-5,y-58,s*64,22,0,16,joint,joint,0,1,1);
   Ring(u-8,y-(dog?95:79),s*72,8,0,6,joint,joint,0,1,1);
   Ring(u-10,y-(dog?106:86),s*75,1,0,1,joint,joint,0,1,1);
  }
 }
 double JointX(int i,int k){
  if(i<2)return dog?(k==0?523:k==1?561:547):(k==0?523:k==1?553:532);
  return dog?(k==0?928:k==1?871:k==2?969:954):(k==0?883:k==1?832:k==2?932:918);
 }
 double JointY(int i,int k){
  if(i<2)return dog?(k==0?246:k==1?355:476):(k==0?244:k==1?356:475);
  return dog?(k==0?249:k==1?349:k==2?419:477):(k==0?231:k==1?337:k==2?402:473);
 }
 void Limbs(int i){
  bool fore=i<2;int b=Leg+i*4;double z=(i%2==0?1:-1)*(fore?62:60);
  int root=fore?Chest:Hip;
  double x=JointX(i,0),y=JointY(i,0),k=JointX(i,1),j=JointY(i,1),ax=JointX(i,2),ay=JointY(i,2);
  double px=JointX(i,3),py=JointY(i,3);
  Start();
  Ring(x,y-62,z*.73,8,0,6,root,b,0,1);
  Ring(x,y-14,z*.9,fore?62:82,0,52,root,b,.36,1);
  Ring((x+k)*.5,(y+j)*.5,z,fore?61:79,0,53,root,b,.89,1);
  if(fore){
   Ring(k-4,j-14,z,47,0,44,b,b+1,.24,1);
   Ring(k-5,j+14,z,38,0,35,b,b+1,.78,1);
   Ring((k+ax)*.5-4,(j+ay)*.5,z,30,0,29,b+1,b+1,0,.99);
  }else{
   Ring(k+29,j-8,z,68,0,48,b,b+1,.46,.99);
   Ring((k+ax)*.5+12,(j+ay)*.5,z,59,0,41,b,b+1,.87,1);
   Ring(ax-9,ay,z,35,0,32,b+1,b+2,.50,.99);
   Ring((ax+px)*.5,(ay+py)*.5,z,26,0,24,b+2,b+2,0,1);
  }
  int last=fore?b+1:b+2;
  Ring(px,py-20,z,25,0,24,last,last,0,1);
  Ring(px,py+5,z,24,0,24,last,b+3,.78,1);
  Ring(px,py+12,z,12,0,11,b+3,b+3,0,1);
  Start();
  Ring(px-49,ground-12,z,0,1,1,b+3,b+3,0,1);
  Ring(px-39,ground-14,z,0,12,21,b+3,b+3,0,1);
  Ring(px-18,ground-16,z,0,16,29,b+3,b+3,0,1);
  Ring(px+8,ground-20,z,0,19,27,b+3,b+3,0,1);
  Ring(px+22,ground-18,z,0,12,15,b+3,b+3,0,1);
  Ring(px+24,ground-16,z,0,1,1,b+3,b+3,0,1);
 }
 double[] tailX,tailY;
 void Brush(){
  tailX=dog?new double[]{956,1008,1062,1115,1162,1203,1237,1262,1270}:new double[]{934,993,1049,1091,1116,1146,1184,1220,1241};
  tailY=dog?new double[]{236,237,237,219,192,148,102,54,23}:new double[]{191,203,185,147,103,71,64,81,115};
  double[] radii=dog?new double[]{29,50,66,73,77,72,54,27,2}:new double[]{31,43,50,52,52,50,45,34,1};
  Start();
  // Continuous centreline and a convex, fur-covered tip.
  for(int j=0;j<=32;j++){
   double f=j*.25;
   int n=Math.Min(7,j/4);
   double ax=Curve(tailX,f),ay=Curve(tailY,f);
   double tilt=Math.Atan2(Curve(tailY,f+.03)-Curve(tailY,f-.03),Curve(tailX,f+.03)-Curve(tailX,f-.03));
   double r=Curve(radii,f);
   if(f>7)r=1+(radii[7]-1)*Math.Sqrt(Math.Max(0,1-(f-7)*(f-7)));
   Ring(ax,ay,0,-Math.Sin(tilt)*r,Math.Cos(tilt)*r,r*.87,Tail+n,Tail+n+1,f-n,1);
  }
 }
 static double Curve(double[] q,double f){
  f=Clamp(f,0,8);int n=Math.Min(7,(int)f);f-=n;
  double a=q[Math.Max(0,n-1)],b=q[n],c=q[n+1],d=q[Math.Min(8,n+2)];
  return b+.5*f*((c-a)+f*(2*a-5*b+4*c-d+f*(3*(b-c)+d-a)));
 }
 // Alternating foot plants along the travelled path, with a flexing hock.
 // Solve shoulder-elbow-wrist or hip-stifle-hock in the leg's sagittal plane.
 void Step(int i,double stride,double strength,double lean,double turn){
  int m=Leg+4*i;bool fore=i<2;int sign=i%2==0?1:-1;
  double u=stride+(fore?.27:0)+(sign>0?0:.5);u-=Math.Floor(u);
  double hold=dog?.62:.60;
  double lift=0,step=(dog?242:305)*(u-hold*.5);
  if(u>hold){
   double t=(u-hold)/(1-hold);
   step-=(dog?242:305)*Ease(t);
   lift=(dog?45:57)*Math.Pow(Math.Sin(Pi*t),1.42);
  }
  double sx=JointX(i,0),sy=JointY(i,0),kx=JointX(i,1),ky=JointY(i,1),ax=JointX(i,2),ay=JointY(i,2);
  double px=JointX(i,3),py=JointY(i,3);
  Bone root=bones[fore?Chest:Hip];
  double toe=step*strength+sign*turn*(fore?26:-29)+(fore?-30:13)*lean;
  double up=lift*strength;
  // Lift opposite feet in sequence during a pivot, before the first stride.
  double swivel=turn*sign*(fore?1:-1);
  up+=Math.Max(0,swivel)*34;
  toe-=sign*(fore?20:-23)*(1-strength)*(1-turnSin);
  double X=root.X(sx,sy)+.13*toe,Y=root.Y(sx,sy)+7*Math.Cos(u*2*Pi)*strength;
  double ankleX=ax+toe+(!fore?up*.24:0),ankleY=ay-up;
  double dx=ankleX-X,dy=ankleY-Y;
  double r=Math.Max(1,Math.Sqrt(dx*dx+dy*dy));
  double a=fore?129:dog?116:123,b=fore?132:dog?120:126;
  double along=(a*a-b*b+r*r)/(2*r);
  double bend=Math.Sqrt(Math.Max(0,a*a-along*along))*(fore?1:-1);
  double K=X+(along*dx+bend*dy)/r,J=Y+(along*dy-bend*dx)/r;
  double side=sign*up*.14;
  bones[m].Link(sx,sy,kx,ky,X,Y,K,J,side);
  bones[m+1].Link(kx,ky,ax,ay,K,J,ankleX,ankleY,side);
  if(!fore)bones[m+2].Link(ax,ay,px,py,ankleX,ankleY,px+toe,py-up,side);
  bones[m+3].Set(px,py,px+toe,py-up,.005*up*Math.Sin(u*2*Pi),side);
 }
 public void NewWalk(){previousPhase=0;lastFoot=-1;}
 void Pose(double t,double stride,double strength,double lean,double angle,double nibble){
  yaw=angle;turnSin=Math.Sin(yaw);turnCos=Math.Cos(yaw);
  frontWeight=Ease((turnSin-.69)/.24);
  double beat=2*Pi*stride;
  if(strength>.18&&stride>previousPhase){
   double contact=Math.Floor(stride*4);
   if(contact!=lastFoot){Steps++;lastFoot=contact;}
   previousPhase=stride;
  }
  double rise=-strength*(5+8*Math.Cos(2*beat))+.85*Math.Sin(3.1*t);
  double chest=rise+lean*(dog?53:64)+strength*5*Math.Sin(beat);
  double hips=rise+lean*7-strength*5*Math.Sin(beat);
  double sway=9*strength*Math.Sin(beat+.2);
  bones[Spine].Set(center,256,center,256+rise+lean*17,-.084*lean,sway*.25);
  bones[Chest].Set(520,245,520-lean*6,245+chest,-.21*lean,sway);
  bones[Hip].Set(900,245,900,245+hips,-.04*lean,-sway);
  double hx=Mix(nx,dog?353:365,lean)+strength*6*Math.Sin(beat)+nibble*3;
  double hy=Mix(ny,dog?359:399,lean)+rise+strength*4*Math.Sin(beat*2+.65)+nibble*8;
  double pitch=-(dog?.87:1.04)*lean+.025*strength*Math.Cos(2*beat)-.026*nibble;
  // The cervical spine joins its moving scapular socket to the skull base.
  Bone sh=bones[Chest];
  double collarX=sh.X(480,254),collarY=sh.Y(480,254);
  bones[Neck].Link(480,254,nx,ny,collarX,collarY,hx,hy,sway);
  bones[Head].Set(nx,ny,hx,hy,pitch,sway);
  gaze=.055*strength*Math.Sin(beat)+.036*Math.Sin(t*4);
  for(int i=0;i<2;i++)bones[Ear+i].From(bones[Head],431,dog?108:98,.095*Math.Cos(beat*2+i)*strength+.045*Math.Sin(7*t+i),0);
  for(int i=0;i<4;i++)Step(i,stride,strength,lean,Math.Sin(2*angle));
  for(int j=0;j<=8;j++){
   double wave=t*(dog?8:3.7)-j*.36;
   double iz=(dog?22:12)*Math.Sin(wave);
   double roll=.032*Math.Sin(wave+.35)+(dog?.012:.008)*Math.Cos(beat*2-j*.27)*strength;
   bones[Tail+j].From(bones[j==0?Hip:Tail+j-1],tailX[j],tailY[j],roll,iz);
  }
 }
 void Transform(){
  for(int i=0;i<mesh.Length;i++){
   Vertex v=mesh[i];Bone a=bones[v.a],b=bones[v.b];
   double x=Mix(a.X(v.x,v.y),b.X(v.x,v.y),v.mix)-center;
   double y=Mix(a.Y(v.x,v.y),b.Y(v.x,v.y),v.mix)-ground;
   double z=v.z+Mix(a.z,b.z,v.mix);
   if(v.face>0){
    z+=(nx-v.x)*gaze;
    // The animal looks over the turning shoulder before the rump follows.
    double d=.155*Math.Sin(2*yaw);
    double ex=x-(bones[Head].X(nx,ny)-center),ez=z-bones[Head].z;
    x+=ex*(Math.Cos(d)-1)+ez*Math.Sin(d);
    z+=ez*(Math.Cos(d)-1)-ex*Math.Sin(d);
   }
   double depthZ=-x*turnSin+z*turnCos;
   double light=v.shade*(1+.00015*depthZ-.00034*Math.Max(0,-depthZ));
   double k=screenScale*(1+.000088*depthZ);
   view[i]=new ScreenPoint{x=w*.5+k*(x*turnCos+z*turnSin),y=h*.931+k*(y-.045*depthZ),z=depthZ,u=v.u,v=v.v,fu=v.fu,fv=v.fv,light=light,face=frontWeight*v.face};
  }
 }
 static int Interp(int a,int b,int f){
  unchecked{
   int k=256-f;
   int rb=(((a&0xff00ff)*k+(b&0xff00ff)*f)>>8)&0xff00ff;
   int g=(((a&65280)*k+(b&65280)*f)>>8)&65280;
   return rb|g;
  }
 }
 static int Read(int[] source,int width,double u,double v){
  u=Clamp(u,0,width-1.001);v=Clamp(v,0,H-1.001);
  int x=(int)u,y=(int)v,k=x+y*width,f=(int)((u-x)*256);
  return Interp(Interp(source[k],source[k+1],f),Interp(source[k+width],source[k+width+1],f),(int)((v-y)*256));
 }
 void Face(ScreenPoint a,ScreenPoint b,ScreenPoint c){
  double dx=b.x-a.x,dy=b.y-a.y,ex=c.x-a.x,ey=c.y-a.y;
  double d=dx*ey-dy*ex;
  if(Math.Abs(d)<.002)return;
  int l=Math.Max(0,(int)Math.Ceiling(Math.Min(a.x,Math.Min(b.x,c.x)))),r=Math.Min(w-1,(int)Math.Max(a.x,Math.Max(b.x,c.x)));
  int lo=Math.Max(0,(int)Math.Ceiling(Math.Min(a.y,Math.Min(b.y,c.y)))),hi=Math.Min(h-1,(int)Math.Max(a.y,Math.Max(b.y,c.y)));
  double du=ey/d,dv=-dy/d;
  for(int y=lo;y<=hi;y++){
   double u=((l-a.x)*ey-(y-a.y)*ex)/d,v=((y-a.y)*dx-(l-a.x)*dy)/d;
   int n=y*w+l;
   for(int x=l;x<=r;x++,u+=du,v+=dv,n++){
    double q=1-u-v;if(q<-.00001||u<-.00001||v<-.00001)continue;
    double z=q*a.z+u*b.z+v*c.z+900;
    if(z<depth[n])continue;
    int col=Read(side,W,q*a.u+u*b.u+v*c.u,q*a.v+u*b.v+v*c.v);
    if(a.face>0)col=Interp(col,Read(front,H,q*a.fu+u*b.fu+v*c.fu,q*a.fv+u*b.fv+v*c.fv),(int)(a.face*256));
    int f=(int)((q*a.light+u*b.light+v*c.light)*256);
    int red=Math.Min(255,((col>>16)&255)*f>>8),green=Math.Min(255,((col>>8)&255)*f>>8),blue=Math.Min(255,(col&255)*f>>8);
    pixels[n]=unchecked((int)0xff000000)|(red<<16)|(green<<8)|blue;depth[n]=(float)z;
   }
  }
 }
 public void Paint(Graphics g,double x,double y,double size,double t,double stride,double amount,double angle,double lean,double chew,double opacity){
  int width=(int)Clamp(Math.Ceiling(size*2.12*1.20),240,768);
  if(w!=width){
   w=width;h=(int)(width*.56);
   pixels=new int[w*h];depth=new float[w*h];
   if(image!=null)image.Dispose();image=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
  }
  screenScale=w/(unit*2.12);
  Pose(t,stride,amount,lean,angle,chew);
  Transform();Array.Clear(pixels,0,pixels.Length);Array.Clear(depth,0,depth.Length);
  for(int i=0;i<indices.Length;i+=3)Face(view[indices[i]],view[indices[i+1]],view[indices[i+2]]);
  var data=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
  try{Marshal.Copy(pixels,0,data.Scan0,pixels.Length);}finally{image.UnlockBits(data);}
  var old=g.Save();
  g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.PixelOffsetMode=PixelOffsetMode.Half;
  float scale=(float)(size*2.12/w);
  float left=(float)x-w*scale*.5f,top=(float)y-h*scale*.931f;
  if(opacity>.999)g.DrawImage(image,left,top,w*scale,h*scale);
  else using(var att=new ImageAttributes()){
   var m=new ColorMatrix();m.Matrix33=(float)opacity;att.SetColorMatrix(m);
   var dest=new Rectangle((int)Math.Round(left),(int)Math.Round(top),(int)Math.Round(w*scale),(int)Math.Round(h*scale));
   g.DrawImage(image,dest,0,0,w,h,GraphicsUnit.Pixel,att);
  }
  g.Restore(old);
 }
 public void Dispose(){if(image!=null)image.Dispose();}
}
