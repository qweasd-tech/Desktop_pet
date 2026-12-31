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
 const int N=32,Spine=0,Chest=1,Hip=2,Neck=3,Head=4,Ear=5,Leg=7,Tail=23,Jaw=32;
 const int W=1536,H=512;
 readonly bool dog;
 readonly double center,unit,ground,nx,ny;
 readonly int[] side,front,blink;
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
  public double bx,by,neck;
  public int a,b;
 }
 struct ScreenPoint {public double x,y,z,u,v,fu,fv,light,face;}
 readonly Bone[] bones=new Bone[Jaw+1];
 readonly List<Vertex> points=new List<Vertex>();
 readonly List<int> triangles=new List<int>();
 Vertex[] mesh;int[] indices;ScreenPoint[] view;
 int[] pixels;float[] depth;int w,h;
 Bitmap image;
 double yaw,gaze,turnSin,turnCos,screenScale,frontWeight;
 double dip,foodBeat,neckLift,headYaw;
 public void Turn(double phase){
  pivot=Math.Sin(4*Pi*phase)*Math.Sin(Pi*phase);
 }
 public int Steps,Meals;
 public int TriangleCount{get{return indices.Length/3;}}
 public double JawOffset{get{return (dog?440:353)/unit;}}
 public double GaitLength{get{return (dog?316:391)/unit;}}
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
  blink=Coat(Media.Photos[dog?"dog":"cat"],0,512,512);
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
   // The frontal map is pinned to the muzzle, orbital line and ear tips.
   // A second eye must never wrap across the rear hemisphere of the skull.
   if(face>0){
    bool ear=a==Ear||a==Ear+1||b==Ear||b==Ear+1;
    if(ear){
     fU=(dog?199:264)+pz*(dog?.91:.94);
     fV=(dog?136:117)+(py-(dog?133:111))*(dog?.89:.98);
    }else{
     double sideEye=dog?360:370,modelEye=dog?348:354;
     double dx=sideEye-modelEye;
     u+=dx*Ease((px-(dog?315:335))/(modelEye-(dog?315:335)))*Ease(((dog?414:410)-px)/46);
     double mx=dog?199:264;
     fU=mx+pz*Mix(dog?.59:.61,.98,Ease((px-modelEye)/36));
     fV=(dog?136:117)+(py-(dog?133:111))*(dog?.84:1.04);
     if(px>(dog?392:393))fU=mx+(pz<0?-1:1)*Math.Max(Math.Abs(fU-mx),67);
    }
   }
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
 // A continuous series of elliptical sections from the skull base to
 // the rib cage. The two guide curves describe the nape and the bib.
 // At full reach each ring rotates separately, avoiding a throat that
 // shears through the chest or leaves a stationary head at the withers.
 void Collar(double x,double top,double bottom,double radius,double tx,double ty,double lx,double ly,double neck){
  int n=points.Count;
  Ring(x,(top+bottom)/2,0,0,(bottom-top)*.5,radius,Chest,Head,neck,1);
  for(int j=n;j<points.Count;j++){
   Vertex v=points[j];
   double q=(v.y-top)/(bottom-top);
   v.bx=Mix(tx,lx,q);v.by=Mix(ty,ly,q);v.neck=neck+.0001;
   // Sample the ruff, not the eye, when the head rotates clear.
   v.u+=Math.Max(0,443-x)*Ease((175-v.y)/75);
   v.v+=Math.Max(0,151-v.y)*Ease((470-x)/62)*.87;
   points[j]=v;
  }
 }
 void Body(){
  Start();
  if(dog){
   Collar(398,111,201,57,311,321,394,402,1);
   Collar(424,89,246,76,318,296,424,418,.92);
   Collar(452,98,312,94,331,269,461,428,.73);
   Collar(475,112,362,106,354,244,498,434,.51);
   Collar(506,127,388,115,392,221,534,437,.3);
   Collar(548,147,401,117,442,207,572,436,.16);
   Collar(589,166,405,113,501,197,605,432,.06);
   Collar(627,177,407,109,581,192,645,426,0);
   Rump(677,181,406,104);Rump(765,181,393,100);Rump(837,177,373,91);
   Rump(920,172,382,102);Rump(980,185,366,82);Rump(1019,211,334,54);Rump(1034,262,270,1);
  }else{
   Collar(400,93,162,55,324,370,403,429,1);
   Collar(423,72,230,73,323,342,422,437,.92);
   Collar(444,74,296,89,331,309,453,439,.78);
   Collar(470,93,333,98,350,270,490,436,.52);
   Collar(506,114,360,104,382,231,529,426,.32);
   Collar(547,134,373,106,428,199,566,413,.18);
   Collar(589,146,381,105,490,176,605,407,.07);
   Collar(627,150,382,103,579,163,641,402,0);
   Rump(675,149,382,99);Rump(766,143,372,94);Rump(833,138,362,92);
   Rump(910,145,360,94);Rump(965,171,332,67);Rump(990,204,297,43);Rump(998,243,251,1);
  }
 }
 void Cranium(double x,double top,double bottom,double radius){
  int n=points.Count;
  Ring(x,(top+bottom)/2,0,0,(bottom-top)*.5,radius,Head,Head,0,1,1);
  for(int i=n;i<points.Count;i++){
   Vertex v=points[i];
   v.b=Jaw;
   v.mix=Ease(((dog?357:392)-v.x)/(dog?37:30))*Ease((v.y-(dog?186:149))/(dog?15:13));
   points[i]=v;
  }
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
   Ring(u,y,s*47,34,0,36,Head,joint,0,1,1);
   Ring(u-2,y-31,s*57,30,0,31,Head,joint,.63,1.02,1);
   Ring(u-5,y-58,s*65,21,0,23,joint,joint,0,1,1);
   Ring(u-8,y-(dog?95:79),s*76,dog?12:8,0,dog?12:7,joint,joint,0,1,1);
   Ring(u-10,y-(dog?106:86),s*78,dog?5:1,0,dog?5:1,joint,joint,0,1,1);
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
 // Give a planted paw a small contact shadow. Airborne paws never stamp
 // the ground. Compute the contact from the actual animated digit bone.
 void Contact(Graphics g,double x,double y,double size){
  double k=size/unit;
  for(int i=0;i<4;i++){
   Bone foot=bones[Leg+4*i+3];
   double px=JointX(i,3)-16,py=ground;
   double ex=foot.X(px,py)-center,ez=(i%2==0?1:-1)*(i<2?62:60)+foot.z;
   double dz=-ex*turnSin+ez*turnCos;
   double weight=Clamp(1-(ground-foot.Y(px,py))/39,0,1);
   if(weight<=0)continue;
   double cx=x+k*(ex*turnCos+ez*turnSin)*(1+.000088*dz);
   for(int j=1;j<=4;j++){
    float r=(float)(k*(23+8*j)),d=(float)(k*(3+j*2));
    using(var pen=new SolidBrush(Color.FromArgb((int)(17*weight),64,44,35)))
     g.FillEllipse(pen,(float)cx-r,(float)(y-k*.045*dz)-d,r*2,d*2);
   }
  }
 }
 void Brush(){
  tailX=dog?new double[]{956,1008,1062,1115,1162,1203,1237,1262,1270}:new double[]{934,993,1049,1091,1116,1146,1184,1220,1241};
  tailY=dog?new double[]{236,237,237,219,192,148,102,54,23}:new double[]{191,204,190,161,120,89,76,88,115};
  double[] radii=dog?new double[]{29,50,66,73,77,72,54,27,2}:new double[]{28,39,49,53,55,54,51,35,1};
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
 double walkEnd,pivot,sit,blinkAmount,restTime;
 public void Sit(double amount){sit=amount;}
 public int PlantedChecks {get;private set;}
 public double SlideError {get;private set;}
 readonly double[] lastPlant=new double[4],lastBlock=new double[4];
 // Plan each contact in path space. A stance covers a fixed world
 // position even while the animal is starting up or braking.
 double Anchor(double begin,double hold){
  if(begin<=0)return 0;
  if(begin+hold+.118>=walkEnd)return walkEnd;
  return begin+.5*hold;
 }
 void Step(int i,double stride,double strength,double lean,double turn){
  int m=Leg+4*i;bool fore=i<2;int sign=i%2==0?1:-1;
  double lag=(fore?(dog?.20:.24):0)+(sign>0?0:.5);
  double block=Math.Floor(stride-lag)+lag,u=stride-block;
  double hold=dog?(fore?.64:.62):(fore?.61:.575);
  double start=Anchor(block,hold),end=Anchor(block+1,hold);
  double release=Math.Max(0,block+hold),plant=Math.Min(walkEnd,block+1);
  double v=u<=hold?0:Clamp((stride-release)/Math.Max(.00001,plant-release),0,1);
  double k=GaitLength*unit;
  double dst=Mix(start,end,Ease(v));
  double swing=Math.Pow(Math.Sin(Pi*v),1.28);
  double lift=(fore?(dog?32:49):(dog?36:45))*swing*(1.17-.32*v);
  double step=k*(stride-dst);
  if(stride>=walkEnd-.000001||stride<.000001)step=lift=0;
  if(u>hold&&v>0&&v<1){
   double active=Math.Min(1,(plant-release)*4)*Math.Min(1,(end-start)*3);
   lift*=active;swing*=active;
  }
  double sx=JointX(i,0),sy=JointY(i,0),kx=JointX(i,1),ky=JointY(i,1),ax=JointX(i,2),ay=JointY(i,2);
  double px=JointX(i,3),py=JointY(i,3);
  Bone root=bones[fore?Chest:Hip];
  double toe=step+(fore?(dog?-10:-16):(dog?-27:-33));
  double swivel=turn*sign*(fore?1:-1);
  double up=lift+Math.Max(0,swivel)*(fore?32:23);
  toe+=sign*turn*(fore?28:-30);
  // Scapular travel is longest in the cat. The elbow trails the shoulder;
  // the stifle comes forward and the hock folds back below it.
  double X=root.X(sx,sy)+(fore?(dog?.195:.255):.105)*step;
  double Y=root.Y(sx,sy)-6*Math.Cos((u-.06)*2*Pi)*strength;
  double ankleX=ax+toe+(fore?.11:.39)*up,ankleY=ay-up*(fore?.92:1.11);
  double dx=ankleX-X,dy=ankleY-Y;
  double r=Math.Max(1,Math.Sqrt(dx*dx+dy*dy));
  double a=fore?117:dog?116:119,b=fore?123:dog?120:124;
  double along=(a*a-b*b+r*r)/(2*r);
  double bend=Math.Sqrt(Math.Max(0,a*a-along*along))*(fore?1:-1);
  double K=X+(along*dx+bend*dy)/r,J=Y+(along*dy-bend*dx)/r;
  double side=sign*up*.13;
  bones[m].Link(sx,sy,kx,ky,X,Y,K,J,side);
  bones[m+1].Link(kx,ky,ax,ay,K,J,ankleX,ankleY,side);
  if(!fore)bones[m+2].Link(ax,ay,px,py,ankleX,ankleY,px+toe,py-up,side);
  double curl=swing*(fore?-.48:-.38)*Math.Cos(Pi*v);
  bones[m+3].Set(px,py,px+toe,py-up,curl,side);
  if(u<=hold&&stride>0&&stride<walkEnd&&Math.Abs(turn)<.0001){
   double world=bones[m+3].X(px-16,ground)-stride*k;
   if(block==lastBlock[i]){
    PlantedChecks++;SlideError=Math.Max(SlideError,Math.Abs(world-lastPlant[i]));
   }else Steps++;
   lastPlant[i]=world;lastBlock[i]=block;
  }
 }
 public void NewWalk(double distance){
  walkEnd=distance;
  for(int i=0;i<4;i++)lastBlock[i]=-1000;
 }
 void Pose(double t,double stride,double strength,double lean,double angle,double nibble){
  yaw=angle;turnSin=Math.Sin(yaw);turnCos=Math.Cos(yaw);
  double beat=2*Pi*stride;
  dip=lean;foodBeat=nibble;restTime=t;
  double blinkTime=(t+(dog?.8:1.7))%4.7;
  blinkAmount=sit*Ease(blinkTime/.072)*Ease((.208-blinkTime)/.084);
  double breath=1.65*Math.Sin((dog?3.55:2.85)*t);
  double rise=-strength*(2.5+3.9*Math.Cos(2*beat-.6))+breath;
  double chest=rise+lean*(dog?32:36)+strength*3*Math.Sin(beat);
  double hips=rise+lean*5-strength*4*Math.Sin(beat);
  double sway=7*strength*Math.Sin(beat+.2);
  bones[Spine].Set(center,256,center,256+rise+lean*12,-.057*lean,sway*.25);
  bones[Chest].Set(520,245,520-lean*13,245+chest,-.119*lean,sway);
  bones[Hip].Set(900,245,900,245+hips,-.026*lean,-sway);
  // Extend the muzzle ahead of the forepaws, then arc down to the bowl.
  double liftOff=Math.Sin(Pi*lean);
  double observe=turnSin*(1-lean)*(1-strength);
  neckLift=rise+strength*(dog?4:5)*Math.Sin(beat*2+.65)+nibble*5;
  double hx=Mix(nx,dog?353:365,lean)-liftOff*(dog?43:51)-strength*(dog?14:21)+nibble*3;
  double hy=Mix(ny,dog?357:392,lean)+neckLift+strength*(dog?14:35)-observe*9;
  double pitch=-(dog?.87:1.04)*lean-.14*liftOff-.047*strength+.021*strength*Math.Cos(2*beat)-.024*nibble+.021*Math.Sin(2.6*t)*observe;
  bones[Head].Set(nx,ny,hx,hy,pitch,sway);
  // The skull follows the feeding target. Only the mandible rotates
  // through the small open/contact cycle between successive bites.
  double open=lean*lean*(1-nibble)*.5;
  bones[Jaw].From(bones[Head],dog?350:391,dog?183:147,-open*(dog?.088:.117),0);
  gaze=.028*strength*Math.Sin(beat)+.057*Math.Sin(t*2.05)*observe;
  headYaw=-.176*Math.Sin(2*yaw)+gaze;
  frontWeight=Ease((Math.Sin(yaw+headYaw)-.48)/.51);
  for(int i=0;i<2;i++)bones[Ear+i].From(bones[Head],431,dog?108:98,.051*Math.Cos(beat*2+i)*strength+.044*Math.Sin(5*t+i)+.14*observe*Math.Pow(Math.Max(0,Math.Cos(3.23*t+i)),24),0);
  for(int i=0;i<4;i++)Step(i,stride,strength,lean,pivot);
  for(int j=0;j<=8;j++){
   double wave=t*(dog?7.5:3.3)-j*.31;
   double iz=(dog?23:10)*Math.Sin(wave);
   double roll=.021*Math.Sin(wave+.35)+(dog?.007:.006)*Math.Cos(beat*2-j*.27)*strength;
   if(j==0)roll+=dog?.09+.10*lean:.032+.125*lean;
   bones[Tail+j].From(bones[j==0?Hip:Tail+j-1],tailX[j],tailY[j],roll,iz);
  }
 }
 struct GuideRing {
  public double topX,topY,baseX,baseY;
  public double Fraction(double py){return Clamp((py-topY)/Math.Max(1,baseY-topY),0,1);}
  public double At(double py){return Mix(topX,baseX,Fraction(py));}
 }
 readonly GuideRing[] coatGuides=new GuideRing[9];
 // The scapula slides under the fur. Find its current position in the
 // trunk's texture field, then taper that influence down to the elbow.
 void Shoulder(ref Vertex v,double x,double y){
  double cover=Ease((368-v.y)/61);
  if(cover<=0)return;
  for(int i=1;i<coatGuides.Length;i++){
   GuideRing left=coatGuides[i-1],right=coatGuides[i];
   double l=left.At(y),r=right.At(y);
   if(r<x&&i<coatGuides.Length-1)continue;
   double q=Clamp((x-l)/Math.Max(1,r-l),0,1);
   int n=N*(i-1),m=N*i;
   double u0=mesh[n].x,u1=mesh[m].x;
   double v0=Mix(mesh[n+N/2].y,mesh[n].y,left.Fraction(y));
   double v1=Mix(mesh[m+N/2].y,mesh[m].y,right.Fraction(y));
   v.u=Mix(v.u,Mix(u0,u1,q),cover);
   v.v=Mix(v.v,Mix(v0,v1,q),cover);
   break;
  }
 }
 void Transform(){
  for(int i=0;i<mesh.Length;i++){
   Vertex v=mesh[i];Bone a=bones[v.a],b=bones[v.b];
   double x=Mix(a.X(v.x,v.y),b.X(v.x,v.y),v.mix)-center;
   double y=Mix(a.Y(v.x,v.y),b.Y(v.x,v.y),v.mix)-ground;
   double z=v.z+Mix(a.z,b.z,v.mix);
   if(v.neck>0){
    double guide=v.neck-.0001;
    // Continuous nape / throat guides, independent of skull pitch.
    double ex=Mix(a.X(v.x,v.y),v.x+(bones[Head].X(nx,ny)-nx)*(1-dip),guide);
    double ey=Mix(a.Y(v.x,v.y),v.y+(bones[Head].Y(nx,ny)-ny)*(1-dip),guide);
    x=Mix(ex,v.bx+3*foodBeat*guide,dip)-center;
    y=Mix(ey,v.by+neckLift*guide,dip)-ground;
   }
   if(v.face>0){
    // The animal looks over the turning shoulder before the rump follows.
    double d=headYaw;
    double ex=x-(bones[Head].X(nx,ny)-center),ez=z-bones[Head].z;
    x+=ex*(Math.Cos(d)-1)+ez*Math.Sin(d);
    z+=ez*(Math.Cos(d)-1)-ex*Math.Sin(d);
   }
   if(i<coatGuides.Length*N){
    int n=i/N;
    if(i%N==0){coatGuides[n].baseX=x;coatGuides[n].baseY=y;}
    if(i%N==N/2){coatGuides[n].topX=x;coatGuides[n].topY=y;}
   }else if(v.b>=Leg&&v.b<Leg+8)Shoulder(ref v,x,y);
   bool skull=v.face>0,tail=v.a>=Tail;
   double anatomicalZ=z;
   // Fold the hind limbs under the pelvis. Use a single posed mesh for
   // the transition so sitting and walking never appear simultaneously.
   if(sit>0){
    if(tail){
     double u=Clamp((v.a-Tail+v.mix)/8,0,1);
     double axisY=Curve(tailY,8*u);
     double wave=8*Math.Sin(3.8*restTime-u*2);
     // The brush rests to the animal's right, curling round the haunch.
     double curl=dog?u:Math.Sin(u*2.37);
     double rad=(dog?69:51)*(1-.52*Ease((u-.7)/.3));
     z=Mix(z,(dog?264:142)*curl+v.z*.72+wave*u,sit);
     double rayX=v.x-Curve(tailX,8*u),rayY=v.y-axisY;
     double section=Math.Sqrt(rayX*rayX+rayY*rayY)*(i%N>N/4&&i%N<3*N/4?-1:1);
     y=Mix(y,-rad-12+section*(dog?.69:.84)-58*(1-Ease(u/.32)),sit);
     x=Mix(x,180-(dog?170:338)*Ease(u),sit);
    }else if(skull){
     z*=1+sit*(dog?.146:.213);
     y-=sit*(dog?7:11);
    }else{
     bool fore=v.a>=Leg&&v.a<Leg+8;
     double hind=fore?0:Ease((v.x-600)/218);
     double drop=Ease((-y-6)/174);
     y+=sit*hind*(dog?102:114)*drop;
     z*=1+sit*(hind*(dog?.19:.32)+.045+.077*Ease((313-v.y)/130));
     if(fore)z-=sit*Math.Sign(v.z)*(dog?8:33)*Ease((v.y-306)/141);
     x-=sit*hind*113;
    }
   }
   double depthZ=-x*turnSin+z*turnCos;
   double light=v.shade*(1+.00015*depthZ-.00034*Math.Max(0,-depthZ));
   // Bind a frontal coat to the breast and lower legs too. A side UV
   // viewed end-on repeats a single strip of fur across the entire ruff.
   double fu=v.fu,fv=v.fv,weight=frontWeight*v.face;
   if(skull){
    double phase=Ease((turnSin-.74)/.23);
    double faceScale=dog?.962:1.025;
    fu=Mix(fu,(dog?199:264)+faceScale*v.z,phase);
    fv=Mix(fv,(dog?136:117)+(v.y-(dog?133:111))*(dog?.877:1.018),phase);
    if(dog)fv+=phase*Ease((v.y-181)/34)*19;
   }else if(!tail){
    weight=Ease((turnSin-.55)/.42)*Mix(1,Ease((turnSin-.85)/.145),Ease((v.x-595)/142));
    fu=(dog?199:264)+Mix(anatomicalZ,z,sit)*.94;
    fv=Clamp(ground+y-(dog?13:9),dog?242:187,dog?486:491);
    if(v.a<Leg&&v.x<510)fv=Math.Max(fv,dog?243:189);
   }
   light=Mix(light,1-.00014*Math.Max(0,-depthZ),weight*.94);
   double k=screenScale*(1+.000062*depthZ*turnSin);
   view[i]=new ScreenPoint{x=w*.5+k*(x*turnCos+z*turnSin),y=h*.931+k*(y-.045*depthZ),z=depthZ,u=v.u,v=v.v,fu=fu,fv=fv,light=light,face=weight};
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
    if(a.face>0){
     double fu=q*a.fu+u*b.fu+v*c.fu,fv=q*a.fv+u*b.fv+v*c.fv;
     int wash=Read(front,H,fu,fv);
     if(blinkAmount>0&&fv<177&&fv>77){
      double mask=blinkAmount*Ease((fv-77)/11)*Ease((177-fv)/14);
      wash=Interp(wash,Read(blink,H,fu,fv-(dog?6:2)),(int)(mask*256));
     }
     col=Interp(col,wash,(int)(Clamp(q*a.face+u*b.face+v*c.face,0,1)*256));
    }
    int f=(int)((q*a.light+u*b.light+v*c.light)*256);
    int red=Math.Min(255,((col>>16)&255)*f>>8),green=Math.Min(255,((col>>8)&255)*f>>8),blue=Math.Min(255,(col&255)*f>>8);
    pixels[n]=unchecked((int)0xff000000)|(red<<16)|(green<<8)|blue;depth[n]=(float)z;
   }
  }
 }
 public void Paint(Graphics g,double x,double y,double size,double t,double stride,double amount,double angle,double lean,double chew,double opacity){
  int width=(int)Clamp(Math.Ceiling(size*2.12*1.36),260,868);
  if(w!=width){
   w=width;h=(int)(width*.56);
   pixels=new int[w*h];depth=new float[w*h];
   if(image!=null)image.Dispose();image=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
  }
  screenScale=w/(unit*2.12);
  Pose(t,stride,amount,lean,angle,chew);
  if(sit<.98)Contact(g,x,y,size);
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
