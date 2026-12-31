using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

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
  if(sea)BakeReef();
 }
 void Row(Field[] line,int py,double t){
  double y=py*941.0/h;
  for(int k=0;k<line.Length;k++){
   double x=k*8.0*1672/w,dx=0,dy=0,l=0;
   double surf=y-218;
   if(surf>=0&&surf<112&&(x>48&&x<1624)){
    double q=Soft(surf/17)*Soft((112-surf)/52);
    dx=q*(5*S(x*.031+t*2.54+y*.26)+7*S(x*.015-t*1.97+y*.13));
    dy=q*(2.4*C(x*.03+t*2.7+y*.14)+1.8*C(.106*x-t*3.6));
    l=q*.065*S(y*.27+x*.049+2.64*t);
   }
   if(y<217&&x>690){
    double bend=Soft((217-y)/178)*Soft((1660-x)/55);
    dx=bend*(6.4*S(.93*t+x*.002)+2.5*S(1.6*t+x*.024));
    dy=bend*(2.1*C(1.17*t+x*.016)+1.4*S(1.7*t+x*.008));
   }
   if(surf>95){
    double u=x*.019,v=y*.031,z=S(v*1.06-1.12*t);
    double m=S(v+.66*S(u*1.62+t*1.08)+.66*z+.68*t)*C(u+.7*S(v*1.24+t*1.26)+.53*S(u*2.29+v-t)-t*.61)+.31*C(.75*u+.87*v+z+.78*t);
    l+=Soft((surf-95)/588)*(.06+.04*S(.2*u+.18*v+t*.64))*(1/(1+24*m*m)-.15)*.49;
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
  int g=(color>>8)&255,blue=color&255;
  if(y>=295){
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
 // The glass and rock remain fixed. Coordinates in this pass are logical
 // design units, independent of the physical pixel size of the layer window.
 byte[] reefDepth;
 sbyte[] sunlight;
 const double Water=24;
 const int Dark=unchecked((int)0xff06294c),Pearl=unchecked((int)0xffd0f9ff);
 double feedingX,feedingAge;
 void BakeReef(){
  reefDepth=new byte[w*h];
  sunlight=new sbyte[w*h];
  GrowReef();
  for(int j=0,n=0;j<h;j++){
   double y=j*941.0/h;
   for(int i=0;i<w;i++,n++){
    double x=i*1672.0/w;
    int c=source[n];
    reefDepth[n]=ReefDepth(c,x,y);
   }
  }
 }
 // Vertical height of the surface glint and the feed rings, in design units.
 double Swell(double x,double t){
  double y=1.95*S(.018*x-1.74*t)+1.4*S(.031*x+2.21*t)+.68*C(.087*x-2.74*t);
  if(feedingAge>=0&&feedingAge<2.55){
   double d=Math.Abs(x-feedingX)-feedingAge*178;
   y+=4.9*S(.074*d)*Soft((150-Math.Abs(d))/138)*Soft((2.55-feedingAge)/2)*Soft(feedingAge/.16);
  }
  return y;
 }
 void ReefRow(Field[] line,int py){
  double y=py*941.0/h,t=time;
  for(int k=0;k<line.Length;k++){
   double x=k*8.0*1672/w,l=0;
   if(y<Water+63){
    double h1=y-Water+Swell(x,t);
    double edge=Soft((h1+10)/12)*Soft((63-h1)/55)*Soft(Math.Min(x,1672-x)/34);
    l=edge*(.084*S(h1*.23+x*.075+1.86*t)+.048*C(h1*.36-x*.049+.92*t));
   }
   if(y>Water+18){
    double a1=.014*x+.005*y,b1=y*.019+Soft((y-642)/190)*(y-642)*.035;
    double q1=S(.85*a1+b1-.78*t),q2=C(a1*.56-.91*b1+.85*t);
    double u=S(a1+.72*q1+.38*q2+.82*t),v=C(1.18*b1+.66*q2+.57*S(a1+.61*t)-.54*t);
    double k1=u*v+.28*S(.61*a1+1.61*b1+.95*t+.71*q1);
    double caustic=1/(1+42*k1*k1);
    double shafts=S(.63*a1+.51*t+q1*.21)+.59*C(1.13*a1-.48*t+.4*q2);
    l+=Soft((y-Water-18)/66)*(.014*shafts+(.025+.078*Soft((y-286)/536))*(caustic-.217));
   }
   line[k].glow=l*256;
  }
 }
 void ReefRaster(){
  // The same source sample is used at each pixel every frame. Only light
  // travels across the rock, glass and sand.
  Array.Copy(reefDepth,distance,reefDepth.Length);
  ReefRow(a,0);
  for(int y=0;y<h;y+=8){
   ReefRow(b,y+8);
   for(int j=0;j<8;j++){
    double f=j*.125;
    for(int x=0;x<w;x+=8){
     int k=x/8,pos=(y+j)*w+x;
     double lit=a[k].glow+f*(b[k].glow-a[k].glow);k++;
     double sl=(a[k].glow+f*(b[k].glow-a[k].glow)-lit)*.125;
     for(int i=0;i<8;i++,pos++,lit+=sl){
      int c=source[pos],gl=(int)lit;
      sunlight[pos]=(sbyte)gl;
      if((uint)c>>24==255){
       if(gl>0)c=Mix(c,Pearl,gl);
       else if(gl<0)c=Mix(c,Dark,-gl);
      }
      pixels[pos]=c;
     }
    }
   }
   var sw=a;a=b;b=sw;
  }
  Sway();
 }
 // A broad, weak penumbra can only land on a solid receptor behind a fish.
 // Compute shadows before drawing any fish so one fish cannot darken another.
 void ReefShadow(Swimmer f){
  double sc=w/1672.0,sz=f.type.size*f.growth*sc;
  int cx=(int)(f.x*sc+sz*.13),cy=(int)(f.y*sc+sz*.54+74*sc);
  double rx=sz*(.38+.29*Math.Abs(C(f.yaw))),ry=sz*.31;
  int low=Math.Max(0,(int)(cy-ry)),high=Math.Min(h-1,(int)(cy+ry));
  int l=Math.Max(0,(int)(cx-rx)),r=Math.Min(w-1,(int)(cx+rx));
  int z=(int)(f.z*255);
  for(int y=low;y<=high;y++){
   double sy=(y-cy)/ry;
   for(int x=l;x<=r;x++){
    int p=y*w+x,d=distance[p];
    if(d>=239||d<=z)continue;
    double sx=(x-cx)/rx,q=1-sy*sy-sx*sx;
    if(q>0)pixels[p]=Mix(pixels[p],Dark,(int)(38*q*q*Soft((d-z)/32)*Soft((165-d+z)/92)));
   }
  }
 }
 // Build depth once from scene geometry and the chroma of the illuminated
 // back panel. A feathered silhouette retains holes between coral branches.
 static double Dome(double x,double y,double cx,double cy,double rx,double ry){
  double a=(x-cx)/rx,b=(y-cy)/ry;
  return Soft((1.0-a*a-b*b)*2.9);
 }
 byte ReefDepth(int c,double x,double y){
  int r=(c>>16)&255,g=(c>>8)&255,b=c&255;
  if(y<Water+11)return 0;
  double reef=0;
  if(x<852&&y>89){
   double slope=Soft((y-.78*x+104)/142)*Soft((855-x)/108);
   double warm=Dome(x,y,161,197,175,101);
   double ice=Dome(x,y,393,330,171,111);
   double pink=Dome(x,y,579,499,153,88);
   double solid=Soft((162-g)/64.0);
   double chroma=Soft((r-g+44)/52.0);
   double shape=Math.Max(solid,chroma);
   double coverage=Math.Max(Math.Max(warm,pink),Math.Max(ice,slope));
   reef=coverage*shape*(.30+.40*Soft((y-208)/578));
   reef=Math.Max(reef,.80*Soft((g-b+16)/50.0)*Math.Max(Dome(x,y,160,795,141,106),Dome(x,y,512,813,123,108)));
  }else if(x>958&&y>355){
   double skin=Soft((r-g+18)/52.0);
   double tentacles=skin*Dome(x,y,1394,646,229,149);
   double stone=Soft((y-454+.25*(x-1365))/217)*Soft((x-980)/149);
   double solids=Math.Max(Soft((166-g)/68.0),skin);
   reef=Math.Max(stone*solids*(.42+.25*Soft((y-455)/330)),tentacles*(.76+.12*Soft((y-530)/244)));
  }
  double bed=Soft((y-746)/168);
  return (byte)(255*(1-Math.Max(reef,bed)));
 }
 // The backdrop and all mineral coral stay registered to the glass.
 // Each blade and each tentacle is a chain of fixed-length links anchored
 // to its own socket. The projections below write both colour and depth
 // before the fish pass, so fish, food and light share the same occluders.
 struct Frond {
  public double x,y,z,length,width,spread,curl,phase,tone,twist,heading;
  public bool polyp;
 }
 Frond[] growth;
 static double Limit(double x,double low,double high){return x<low?low:x>high?high:x;}
 static void Meadow(System.Collections.Generic.List<Frond> bed,Random seed,int count,
                    double x,double y,double span,double height,double width,double z,double lean){
  for(int i=0;i<count;i++){
   double u=(i+.5)/count-.5;
   double v=seed.NextDouble();
   bed.Add(new Frond{
    x=x+span*(u+(seed.NextDouble()-.5)*.14),y=y+(seed.NextDouble()-.5)*24,
    z=z+v*39,length=height*(.56+.52*seed.NextDouble())*(1-.54*u*u),
    width=width*(.55+.58*seed.NextDouble()),spread=u*1.26+lean+.23*(seed.NextDouble()-.5),
    curl=(seed.NextDouble()-.5)*.64,phase=6.28*seed.NextDouble(),twist=6.28*seed.NextDouble(),
    heading=.85*(seed.NextDouble()-.5),tone=seed.NextDouble(),polyp=false
   });
  }
 }
 void GrowReef(){
  if(growth!=null)return;
  var bed=new System.Collections.Generic.List<Frond>(94);
  var seed=new Random(29673);
  // The large meadow emerges from behind the raised shelf. Keep the
  // centre and the open sand corridor clear for the swimming school.
  Meadow(bed,seed,16,1503,602,155,284,10.2,177,-.27);
  Meadow(bed,seed,12,662,739,112,198,8.3,150,.23);
  Meadow(bed,seed,8,1101,841,61,125,6.7,99,-.11);
  // Bubble-tip anemone. Ranks are staggered both vertically and in
  // depth so that stems can disappear into the oral disc or re-emerge.
  for(int row=0;row<4;row++){
   int count=row==3?9:row==2?12:14;
   for(int i=0;i<count;i++){
    double u=((i+.23+.54*seed.NextDouble())/count-.5)*2;
    double r=seed.NextDouble(),j=seed.NextDouble();
    bed.Add(new Frond{
     x=1397+(row==3?91:126)*u,y=643+row*34+15*u*u+18*(j-.5),
     z=(row==0?101:row==1?43:row==2?20:9)+r*9,
     length=(row==0?133:row==1?122:row==2?98:66)*(.68+.49*r)*(1-.18*u*u),
     width=11.3+5.5*seed.NextDouble()+.9*row,spread=u*(row==3?1.2:.96)+.53*(j-.5),
     curl=.7*(seed.NextDouble()-.5),phase=6.28*seed.NextDouble(),
     heading=1.03*(seed.NextDouble()-.5),twist=seed.NextDouble()*6.28,tone=seed.NextDouble(),polyp=true
    });
   }
  }
  bed.Sort(delegate(Frond p,Frond q){return q.z.CompareTo(p.z);});
  growth=bed.ToArray();
 }
 struct Link {
  public double x,y,r,exposure,height;
 }
 readonly Link[] chain=new Link[19];
 void Sway(){
  double scale=w/1672.0;
  double agitation=(feedingAge>0&&feedingAge<3.6)?Soft(feedingAge/.36)*Soft((3.6-feedingAge)/2.4):0;
  for(int k=0;k<growth.Length;k++){
   Frond f=growth[k];
   int count=f.polyp?13:(w>=768?18:13);
   double step=f.length/count;
   double x=f.x,y=f.y,phase=f.phase;
   double q=time*1.59-.0038*f.x+.0023*f.y+.18*S(phase);
   double feed=agitation*Soft((330-Math.Abs(f.x-feedingX))/280);
   double drift=.87+.17*C(time*.56+.002*f.x);
   double xLean=.13*C(phase),side=.14*S(phase);
   for(int j=0;j<=count;j++){
    double s=(double)j/count;
    // An advected pressure wave reaches the distal links later than the base.
    double u=q-s*(f.polyp?1.32:1.91);
    double flow=drift*(.69*S(u)+.25*S(1.54*q-2.63*s+side)+.14*C(2.54*u+phase));
    flow+=feed*.24*S(5.9*feedingAge-s*3+f.x*.025);
    double turn=f.spread*(.64+.47*s)+f.curl*S(s*3.65)+(.13+.85*s)*flow;
    double pitch=f.heading+.16*C(phase+1.64*time-1.9*s);
    double angle=Limit(turn+xLean*S(5*s+phase),-1.35,1.35);
    // Deflect the free end tangentially along the glass. Leave a
    // margin for the full blade width; never stretch the tank photograph.
    if(!f.polyp&&angle>0)angle*=Soft((1636-x)/84);
    if(!f.polyp&&angle<0)angle*=Soft((x-36)/84);
    double radius,light;
    if(f.polyp){
     double t=(s-.90)/.164;
     double bulb=t*t<1?Math.Sqrt(1-t*t):0;
     radius=f.width*(.39+.18*(1-s)+.56*bulb);
     // The terminal dome uses a separate tip, no sharp cap on the shaft.
     if(j==count)radius=f.width*.68;
     light=.47+.28*s+.09*C(angle+.76)+.07*S(phase+q*.68-1.6*s);
    }else{
     double twist=f.twist+3.72*s+.53*flow+.46*C(q-4*s);
     double face=C(twist);
     radius=f.width*(.24+.76*Math.Abs(face))*(.78+.26*S(3.1*s))*(1-.93*Soft((s-.77)/.25));
     light=.28+.42*s+.14*face+.13*C(angle-.49)+.08*S(q+phase-6*s);
    }
    if(j>0){
     double len=step*C(pitch);
     x+=len*S(angle);y-=len*C(angle);
    }
    chain[j]=new Link{x=x*scale,y=y*h/941.0,r=Math.Max(.24,radius*scale),exposure=light,height=s};
   }
   for(int j=1;j<=count;j++)Ribbon(f,j,chain[j-1],chain[j],j==count);
  }
 }
 static int Rgb(double r,double g,double b){
  return unchecked((int)0xff000000)|((int)Limit(r,0,255)<<16)|((int)Limit(g,0,255)<<8)|(int)Limit(b,0,255);
 }
 // A swept disc with a moving radius gives the tissue a smooth, rounded
 // silhouette. The width of a blade already includes the twist of its face.
 void Ribbon(Frond f,int joint,Link p,Link q,bool tip){
  double dx=q.x-p.x,dy=q.y-p.y;
  double len2=dx*dx+dy*dy;
  if(len2<.00001)return;
  double inv=1.0/len2;
  // Bisectors are shared by the adjoining sections. Each pixel gets
  // exactly one layer of skin across a joint, even in a tight bend.
  double ax=joint>1?q.x-chain[joint-2].x:0;
  double ay=joint>1?q.y-chain[joint-2].y:0;
  double ex=tip?0:chain[joint+1].x-p.x;
  double ey=tip?0:chain[joint+1].y-p.y;
  double extent=Math.Max(p.r,q.r)+.77;
  int x0=Math.Max(6,(int)(Math.Min(p.x,q.x)-extent));
  int x1=Math.Min(w-7,(int)(Math.Max(p.x,q.x)+extent));
  int y0=Math.Max(0,(int)(Math.Min(p.y,q.y)-extent));
  int y1=Math.Min(h-1,(int)(Math.Max(p.y,q.y)+extent));
  int d=(int)f.z;
  double tone=f.tone;
  for(int y=y0;y<=y1;y++){
   double by=y+.5-p.y;
   for(int x=x0,n=y*w+x0;x<=x1;x++,n++){
    if(distance[n]<d)continue;
    double bx=x+.5-p.x;
    if(bx*ax+by*ay<0||(!tip&&(x+.5-q.x)*ex+(y+.5-q.y)*ey>=0))continue;
    double u=(bx*dx+by*dy)*inv;
    if(u<0)u=0;else if(u>1)u=1;
    double vx=bx-u*dx,vy=by-u*dy;
    double radial=vx*vx+vy*vy,r=p.r+(q.r-p.r)*u;
    if(radial>(r+.66)*(r+.66))continue;
    double s=p.height+(q.height-p.height)*u;
    double edge=Math.Sqrt(radial);
    double alpha=Soft((r+.66-edge)*.78)*Soft(s*(f.polyp?4.7:7.0));
    if(alpha<.01)continue;
    double v=Limit(vx/r,-1,1);
    double brightness=p.exposure+(q.exposure-p.exposure)*u;
    int color;
    if(f.polyp){
     double facing=Math.Sqrt(Math.Max(0,1-radial/(r*r)));
     double bulb=Soft((s-.6)/.35);
     double tipColor=Soft((s-.865)/.14);
     double nv=vy/r;
     double shade=brightness+.30*facing-.12*v-.13*nv;
     double shine=(v+.37)*(v+.37)+(nv+.41)*(nv+.41);
     double spec=(.24+.76*bulb)/(1+28*shine);
     double rim=Soft((edge/r-.65)*3)*(.3+.7*bulb);
     double rose=tipColor*Soft((.91-edge/r)*1.6);
     color=Rgb(65+106*shade+24*bulb+19*tone+27*rose+52*spec+24*rim,
               24+91*shade+23*bulb+8*tone-27*rose+84*spec+35*rim,
               26+66*shade+67*bulb+29*tone+5*rose+99*spec+52*rim);
     alpha*=.74+.21*bulb;
    }else{
     double abs=Math.Abs(v);
     double vein=1/(1+104*v*v);
     double crease=1/(1+67*(abs-.67)*(abs-.67));
     double gleam=brightness+.10*v+.14*vein-.10*abs+.11*crease;
     double depth=(f.z-95)/124;
     color=Rgb(16+68*gleam+37*tone,43+113*gleam+24*tone,
               32+52*gleam+39*depth-16*tone);
     alpha*=(.80+.14*s)*(tip?1-.43*Soft((s-.94)/.06):1);
    }
    int gl=sunlight[n];
    if(gl>0)color=Mix(color,Pearl,gl);
    else if(gl<0)color=Mix(color,Dark,-gl);
    pixels[n]=Mix(pixels[n],color,(int)(alpha*256));
    if(alpha>.48)distance[n]=(byte)d;
   }
  }
 }
 readonly PointF[] meniscus=new PointF[145];
 void Glass(Graphics g){
  // Front pane picks up a narrow travelling highlight on the meniscus.
  for(int i=0;i<meniscus.Length;i++){
   float x=12+1648f*i/(meniscus.Length-1);
   meniscus[i]=new PointF(x,(float)(Water-Swell(x,time)));
  }
  using(var line=new Pen(Color.FromArgb(92,222,253,255),2.8f))g.DrawLines(line,meniscus);
  using(var side=new Pen(Color.FromArgb(79,198,248,248),3.5f)){
   g.DrawRectangle(side,2,2,1668,937);
   side.Color=Color.FromArgb(82,34,110,137);
   g.DrawLine(side,9,6,9,933);g.DrawLine(side,1662,6,1662,933);
   side.Color=Color.FromArgb(87,252,255,255);side.Width=2;
   g.DrawLine(side,12,10,12,923);g.DrawLine(side,1659,12,1659,921);
  }
  // Different drift and falloff rates for near and far suspended matter.
  using(var flake=new SolidBrush(Color.White)){
   for(int i=0;i<82;i++){
    double seed=i*1.618034,d=.5+.5*S(seed*127.1),t=time*(.69+.5*d);
    double y=856-((t*(4+13*d)+i*151.77)%808);
    double x=65+(i*197.73)%1538+21*S(seed+.57*t)+6*C(.83*t+seed+(.014*y));
    int index=(int)(x*w/1672)+(int)(y*h/941)*w;
    if(distance[index]<166*d)continue;
    float r=(float)(.68+1.48*d);
    flake.Color=Color.FromArgb((int)((38+23*S(i+t)+15*d)*Soft((y-Water)/55)*Soft((856-y)/54)),222,254,255);
    g.FillEllipse(flake,(float)x-r,(float)y-r,r+r,r+r);
   }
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
  int top=sea?(int)(h*(Water+5)/941):h*229/941;
  for(int j=0,k=0;j<span;j++){
   int row=cy-radius+j;
   if(row<top||row>=h-4){k+=span;continue;}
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
    if(sea){
     int gl=sunlight[n],alpha=255-inv;
     if(gl>0)result=Mix(result,Pearl,gl*alpha/255);
     else if(gl<0)result=Mix(result,Dark,-gl*alpha/255);
    }
    pixels[n]=diff>=17?result:Mix(bg,result,(int)(256*Soft((diff+17)/34.0)));
   }
  }
 }
 public void Paint(Graphics g,int width,int height,School school,FishRig rig){
  Ensure(width);time=school.flow;animTime=school.t;
  if(sea){
   feedingAge=school.t-school.fed;feedingX=school.at;
   ReefRaster();
   foreach(var f in school.fish)ReefShadow(f);
  }else Raster();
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
   if(sea)Glass(g);else
   using(var dust=new SolidBrush(Color.White))
   for(int i=0;i<24;i++){
    float x=(float)(72+(i*174.32)%1520+14*S(.7*time+.2*i));
    float y=(float)(852-((time*(4+(i%7)*1.4)+i*241.7)%563));
    float r=.95f+.63f*(i%4);dust.Color=Color.FromArgb(52+(int)(29*S(i+time)),235,253,255);
    g.FillEllipse(dust,x,y,r,r);
   }
   foreach(var p in school.food){
    float x=(float)p.x,y=(float)p.y;
    if(sea&&(x<12||x>1660||y<Water||y>=941||distance[(int)(y*h/941)*w+(int)(x*w/1672)]<32))continue;
    g.FillEllipse(Brushes.SaddleBrown,x-3.6f,y-3.6f,7.2f,7.2f);g.DrawEllipse(Pens.Wheat,x-3.6f,y-3.6f,7.2f,7.2f);
   }
   double progress=(school.t-school.fed)/1.48;
   if(!sea&&progress>=0&&progress<1){
    float r=(float)(9+134*progress);
    using(var pen=new Pen(Color.FromArgb((int)(182*(1-progress)),Color.White),2))g.DrawEllipse(pen,(float)school.at-r,234-r*.08f,2*r,r*.16f);
   }
  }finally{g.Restore(state);}
 }
 public void Dispose(){canvas.Dispose();tile.Dispose();if(panel!=null)panel.Dispose();}
}
