using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A prop owns only its small transparent rectangle. Never capture the desktop
// or put a mouse hook / full-screen input window in front of other apps.
sealed class Prop : Form {
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,int flags);
 Bitmap image; Point where; byte opacity;
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x80000|0x20|0x08000000|0x80;return p;}}
 public Prop(){
  AutoScaleMode=AutoScaleMode.None;ShowInTaskbar=false;TopMost=true;
  FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
 }
 public void Make(int w,int h,Action<Graphics> paint){
  if(image!=null)image.Dispose();
  image=new Bitmap(Math.Max(1,w),Math.Max(1,h),PixelFormat.Format32bppPArgb);
  using(var g=Graphics.FromImage(image)){
   g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.Half;
   g.InterpolationMode=InterpolationMode.HighQualityBicubic;paint(g);
  }
  opacity=0;
 }
 public void FeatherSleeve(bool reverse){
  var area=new Rectangle(0,0,image.Width,image.Height);
  var d=image.LockBits(area,ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
  try{
   byte[] line=new byte[image.Width*4];
   int len=Math.Max(2,image.Width/7);
   for(int y=0;y<image.Height;y++){
    var row=IntPtr.Add(d.Scan0,y*d.Stride);
    Marshal.Copy(row,line,0,line.Length);
    for(int x=0;x<len;x++){
     int n=(reverse?x:image.Width-1-x)*4;
     double t=(double)x/len,k=t*t*(3-2*t);
     for(int i=0;i<4;i++)line[n+i]=(byte)(line[n+i]*k);
    }
    Marshal.Copy(line,0,row,line.Length);
   }
  }finally{image.UnlockBits(d);}
 }
 public void Place(Floating owner,int x,int y,double alpha,bool behind){
  byte a=(byte)(255*Math.Max(0,Math.Min(1,alpha)));
  if(a==0||image==null){Off();return;}
  if(Visible&&where.X==x&&where.Y==y&&opacity==a)return;
  where=new Point(x,y);opacity=a;
  if(!Visible){
   Bounds=new Rectangle(where,image.Size);Show();
   SetWindowPos(Handle,behind?owner.Handle:new IntPtr(-1),0,0,0,0,0x13);
  }
  Floating.Blit(this,image,where,a);
 }
 public void Off(){if(Visible)Hide();}
 public void Composite(Graphics g,Point origin){
  if(!Visible||image==null)return;
  var r=new Rectangle(where.X-origin.X,where.Y-origin.Y,image.Width,image.Height);
  if(opacity==255){g.DrawImageUnscaled(image,r.X,r.Y);return;}
  using(var at=new ImageAttributes()){
   var m=new ColorMatrix();m.Matrix33=opacity/255f;at.SetColorMatrix(m);
   g.DrawImage(image,r,0,0,r.Width,r.Height,GraphicsUnit.Pixel,at);
  }
 }
 protected override void Dispose(bool yes){if(yes&&image!=null){image.Dispose();image=null;}base.Dispose(yes);}
}

sealed class Playfield : IDisposable {
 readonly Floating owner;
 readonly Companion pose;
 readonly JavaFlight wings;
 readonly bool bird,gray,dog;
 readonly Random dice=new Random(Guid.NewGuid().GetHashCode());
 readonly Prop rail=new Prop(),gift=new Prop(),finger=new Prop(),palm=new Prop();
 Rectangle stage,railArea;
 bool entered,travel,right,mirror,onHand,hasPalm,sitting;
 float cx,foot,size,startX,startY,startSize,tx,ty,destSize,handX,handY,handSize,foodX,foodY;
 int perchStyle,cachedRail=-1,grainCount=-1,handWidth,strokeWidth;
 double clock,start,duration,landed,brush=-10,handAt,handAway=-1,stride;
 string mode="home",pending;
 Point screenPoint;
 public Point DrawAt;
 public int Arrivals,Bites,Touches,Sleeps;
 public int SeedContacts {get{return pose.GrainsTaken;}}
 public bool Moving {get{return travel;}}
 public bool OnPalm {get{return onHand;}}
 public int LastSize {get{return (int)size;}}
 public Rectangle PreviewArea=Rectangle.Empty;
 public Point? PreviewTarget=null;
 int Scale {get{return owner.slot.w;}}
 public Playfield(Floating pet,Companion companion){
  owner=pet;pose=companion;bird=owner.id<4;gray=owner.id==3;dog=owner.id==5;
  if(bird)wings=new JavaFlight(gray,Media.Photos["birds"]);
 }
 static double Bound(double x,double a,double b){return Math.Max(a,Math.Min(Math.Max(a,b),x));}
 static double Smooth(double x){x=Bound(x,0,1);return x*x*(3-2*x);}
 static float Lerp(double a,double b,double f){return (float)(a+(b-a)*f);}
 static int I(double x){return (int)Math.Round(x);}
 void RefreshArea(){
  stage=PreviewArea.IsEmpty?Screen.FromRectangle(new Rectangle(owner.slot.x,owner.slot.y,Scale,Scale)).WorkingArea:PreviewArea;
  railArea=stage;
  perchStyle=bird?Math.Max(0,Math.Min(2,owner.slot.perch)):0;
 }
 float FarSize {get{return (float)Math.Min(Math.Max(58,Scale*.67),Math.Min(railArea.Height*.245,railArea.Width*.24));}}
 float RailX {get{
  float pad=Math.Max(22,railArea.Width*.018f);
  float slot=FarSize*1.09f;
  if(PreviewArea.IsEmpty){
   float other=owner.OtherBirdWidth();
   if(other>0)slot=Math.Max(slot,(float)Math.Min(railArea.Height*.245,Math.Max(58,other*.67))*1.09f);
  }
  return railArea.Right-pad-slot*(gray?.56f:1.58f);
 }}
 float RailY {get{return railArea.Top+FarSize*1.21f+9;}}
 void Home(out float x,out float y,out float w){
  if(perchStyle>0){x=RailX;y=RailY;w=FarSize;}
  else{x=owner.slot.x+Scale*.5f;y=owner.slot.y+Scale*(bird?.949f:.969f);w=Scale;}
 }
 public void Reset(){
  entered=false;travel=false;onHand=false;sitting=false;pending=null;hasPalm=false;
  brush=-10;handAway=-1;mode="home";mirror=false;cachedRail=-1;HideProps();
 }
 public void HideProps(){rail.Off();gift.Off();palm.Off();finger.Off();}
 void Begin(){
  RefreshArea();Home(out cx,out foot,out size);entered=true;mode="home";
  pose.Cue(perchStyle>0?"perch":"idle");landed=clock;
 }
 void DrawRail(){
  if(perchStyle==0){rail.Off();return;}
  int w=I(FarSize*1.07),h=I(FarSize*1.18);
  int stamp=perchStyle*10000+w;
  if(cachedRail!=stamp){
   cachedRail=stamp;
   rail.Make(w,h,delegate(Graphics g){
    float y=h-w*.116f,thick=Math.Max(5,w*.075f);
    float a=w*.035f,b=w*.965f;
    if(perchStyle==2){
     float r=w*.44f,top=y-2*r-w*.005f;
     using(var metal=new LinearGradientBrush(new RectangleF(0,top,w,2*r),Color.FromArgb(255,228,163),Color.FromArgb(143,85,48),54f))
     using(var line=new Pen(metal,Math.Max(3,w*.039f))){
      g.DrawLine(line,w*.5f,-1,w*.5f,top);
      g.DrawEllipse(line,w*.5f-r,top,2*r,2*r);
      g.DrawEllipse(line,w*.445f,top-w*.093f,w*.11f,w*.106f);
     }
     using(var glint=new Pen(Color.FromArgb(206,255,254,218),1.1f))g.DrawArc(glint,w*.5f-r,top,2*r,2*r,164,128);
     a=.235f*w;b=.765f*w;
    }else{
     using(var thread=new Pen(Color.FromArgb(205,139,102,69),Math.Max(1.5f,w*.016f))){
      g.DrawLine(thread,.108f*w,0,.108f*w,y);g.DrawLine(thread,.892f*w,0,.892f*w,y);
     }
    }
    using(var wood=new LinearGradientBrush(new RectangleF(a,y-thick*.5f,b-a,thick+1),Color.FromArgb(251,216,155),Color.FromArgb(119,65,34),90f)){
     wood.InterpolationColors=new ColorBlend{Colors=new[]{Color.FromArgb(170,104,60),Color.FromArgb(249,213,160),Color.FromArgb(207,148,91),Color.FromArgb(110,66,40)},Positions=new[]{0f,.23f,.58f,1f}};
     using(var line=new Pen(wood,thick){StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLine(line,a,y,b,y);
    }
    using(var band=new Pen(Color.FromArgb(140,96,57),Math.Max(1,w*.012f))){
     foreach(float x in new[]{a+w*.068f,b-w*.068f})for(int k=-1;k<=1;k++)g.DrawLine(band,x+k*w*.017f,y-thick*.52f,x+k*w*.017f-1,y+thick*.51f);
    }
   });
  }
  rail.Place(owner,I(RailX-w*.5),I(RailY-h+w*.125),1,true);
 }
 public void SetRail(int style){
  if(!bird)return;if(!entered)Begin();
  owner.slot.perch=style;RefreshArea();cachedRail=-1;owner.Remember();
  Command("home",Point.Empty);
 }
 public void Command(string action,Point cursor){
  if(!entered)Begin();
  if(action=="pet"){
   if(travel){pending=action;return;}
   brush=clock;Touches++;pose.Cue("pet");return;
  }
  if(action=="wake"){action="home";}
  if(travel){pending=action;screenPoint=cursor;return;}
  RefreshArea();
  if(action=="sleep"){if(mode=="feed"){mode="nap";gift.Off();}sitting=true;pose.Cue("rest");Sleeps++;return;}
  bool goHome=action=="home";
  if(goHome&&mode=="home"&&!onHand&&!sitting){
   float hx,hy,hw;Home(out hx,out hy,out hw);
   if(Math.Abs(hx-cx)+Math.Abs(hy-foot)+Math.Abs(hw-size)<.5){
    pose.Cue(perchStyle>0?"perch":"idle");return;
   }
  }
  brush=-10;finger.Off();gift.Off();sitting=false;
  if(onHand){onHand=false;handAway=clock+.54;}
  if(goHome){Home(out tx,out ty,out destSize);}
  else{
   bool call=action=="palm";
   if(call&&!PreviewArea.IsEmpty)cursor=new Point(stage.Left+I(stage.Width*.45),stage.Top+I(stage.Height*.68));
   if(call&&PreviewArea.IsEmpty&&cursor!=Point.Empty)stage=Screen.FromPoint(cursor).WorkingArea;
   float s=(float)Math.Min(Scale*(call&&bird?1.14:1),Math.Min(stage.Height*.46,stage.Width*(bird?.37:.38)));
   destSize=s;
   if(call){
    if(cursor==Point.Empty)cursor=new Point(I(stage.Left+stage.Width*.52),I(stage.Top+stage.Height*.67));
    tx=(float)Bound(cursor.X,stage.Left+s*.76,stage.Right-s*1.02);
    ty=(float)Bound(cursor.Y,stage.Top+s*1.17,stage.Bottom-s*.34);
    if(bird){
     hasPalm=true;handAt=clock;handAway=-1;handSize=s;handX=tx;handY=ty;
    }
   }else{
    for(int attempt=0;attempt<12;attempt++){
     tx=(float)(stage.Left+s*.65+dice.NextDouble()*(stage.Width-1.3*s));
     ty=bird?(float)(stage.Top+s*1.24+dice.NextDouble()*(stage.Height-1.47*s)):foot;
     if(Math.Abs(tx-cx)>stage.Width*.25)break;
    }
    if(!bird){ty=(float)Bound(ty,stage.Top+1.04*s,stage.Bottom-10);}
   }
   if(PreviewTarget.HasValue){tx=PreviewTarget.Value.X;ty=PreviewTarget.Value.Y;PreviewTarget=null;if(call&&bird){handX=tx;handY=ty;}}
  }
  right=tx>cx;
  startX=cx;startY=foot;startSize=size;start=clock;mode=action;travel=true;
  double distance=Math.Sqrt((tx-cx)*(tx-cx)+(ty-foot)*(ty-foot));
  duration=bird?Bound(.63+distance/Math.Max(490,stage.Width*.84),.73,2.1):Bound(.64+distance/Math.Max(260,Scale*2.35),.65,3.8);
  stride=Math.Max(2,Math.Round(duration*(dog?3.32:2.83)));
  if(action=="feed"){
   foodX=tx+(bird?(right?1:-1)*destSize*.188f:0);
   foodY=ty-(bird?.008f:.038f)*destSize;grainCount=-1;
  }
  if(bird)pose.Cue("side");else pose.Cue("walk");
 }
 void HandArt(Prop prop,int width,bool open,bool reverse){
  int height=I(width/3.0);
  prop.Make(width,height,delegate(Graphics g){
   if(reverse){g.TranslateTransform(width,0);g.ScaleTransform(-1,1);}
   var atlas=Media.Photos["gesture"];
   g.DrawImage(atlas,new Rectangle(0,0,width,height),0,open?0:atlas.Height/2,atlas.Width,atlas.Height/2,GraphicsUnit.Pixel);
  });
  prop.FeatherSleeve(reverse);
 }
 void Hands(){
  if(hasPalm){
   int w=I(handSize*1.58);
   if(w!=handWidth){handWidth=w;HandArt(palm,w,true,false);}
   double fade=Smooth((clock-handAt)/.39)*(handAway<0?1:1-Smooth((clock-handAway)/.52));
   palm.Place(owner,I(handX-w*.407+w*.22*(1-fade)),I(handY-w*.165+w*.06*(1-fade)),fade,true);
   if(handAway>=0&&clock>handAway+.53){hasPalm=false;palm.Off();}
  }
  double elapsed=clock-brush;
  if(elapsed>2.18||travel){
   finger.Off();
   if(!travel&&brush>0&&elapsed>2.18){
    brush=-10;
    pose.Cue(sitting?"rest":perchStyle!=0&&mode=="home"?"perch":"idle");
   }
   return;
  }
  bool flip=(cx>stage.Right-size*.99);
  int ww=I(size*(bird?1.31:.92));
  if((flip?-ww:ww)!=strokeWidth){strokeWidth=flip?-ww:ww;HandArt(finger,ww,false,flip);}
  double a=Smooth(elapsed/.42)*(1-Smooth((elapsed-1.73)/.45)),wave=Math.Sin(7.5*(elapsed-.35));
  double px=cx+size*((bird?0:dog?-.036:.01)+.069*wave)+(flip?-1:1)*(1-a)*ww*.17;
  double py=foot-size*(bird?.646:dog?.659:.714)+.020*size*Math.Cos(elapsed*7.5)-size*.21*(1-a);
  finger.Place(owner,I(px-ww*(flip?.935:.065)),I(py-ww*.296),a,false);
 }
 void Seeds(){
  if(mode!="feed"){gift.Off();return;}
  double after=travel?-10:clock-landed;
  int n=travel?0:pose.GrainsTaken;
  int count=bird?(n==0?7:n==1?5:n==2?3:n==3?2:0):(after<.8?3:after<1.2?2:after<1.65?1:0);
  if(count==0){gift.Off();return;}
  int width=Math.Max(27,I(destSize*(bird?.28:.21))),h=width;
  if(count!=grainCount){
   grainCount=count;
   gift.Make(width,h,delegate(Graphics g){
    for(int i=0;i<count;i++){
     var save=g.Save();
     float k=width/41f;
     g.TranslateTransform(width*.5f+(float)Math.Sin(i*2.33)*width*.32f,h*.53f+(float)Math.Cos(i*3.74)*3*k);
     g.RotateTransform(i*73-18);g.ScaleTransform(k,k);
     using(var shadow=new SolidBrush(Color.FromArgb(90,68,40,26)))g.FillEllipse(shadow,-4,-1,8,4);
     if(bird){
      using(var b=new LinearGradientBrush(new RectangleF(-4,-2.4f,8,5),Color.FromArgb(255,247,178),Color.FromArgb(172,103,39),90f))
      using(var pen=new Pen(Color.FromArgb(154,102,48),.75f)){
       g.FillEllipse(b,-4,-2,8,4);g.DrawEllipse(pen,-4,-2,8,4);
       g.DrawLine(Pens.Wheat,-3,0,2,0);
      }
     }else{
      using(var b=new LinearGradientBrush(new Rectangle(-5,-4,10,8),Color.BurlyWood,Color.SaddleBrown,60f))g.FillEllipse(b,-5,-4,10,8);
     }
     g.Restore(save);
    }
   });
  }
  double fall=Bound((clock-start)/.48,0,1),bounce=Bound((clock-start-.48)/.25,0,1);
  gift.Place(owner,I(foodX-width*.5-54*(1-fall)),I(foodY-h*.5-Math.Min(170,destSize*.9)*(1-fall*fall)-9*Math.Sin(Math.PI*bounce)),Smooth(fall*5),false);
 }
 void Land(){
  travel=false;cx=tx;foot=ty;size=destSize;landed=clock;Arrivals++;
  if(mode=="feed"){Bites++;pose.Cue("eat");}
  else if(mode=="palm"){
   onHand=bird;sitting=true;Sleeps++;pose.Cue("rest");
  }else pose.Cue(perchStyle>0?"perch":"idle");
 }
 public void Advance(double dt){
  if(!entered)Begin();clock+=Math.Max(0,dt);
  if(!travel&&pending!=null){
   string next=pending;pending=null;Command(next,screenPoint);
  }
  if(!travel&&mode=="feed"&&clock-landed>(bird?3.34:2.47)&&clock-brush>2.18)Command("home",Point.Empty);
  if(travel){
   double q=clock-start-(bird?.40:.26),f=Bound(q/duration,0,1);
   double u=Smooth(f),an=Math.Sin(Math.PI*f);
   cx=Lerp(startX,tx,u);size=Lerp(startSize,destSize,u);
   foot=Lerp(startY,ty,u);
   if(bird){
    double clearance=Math.Max(0,foot-stage.Top-size*1.14);
    double rise=Math.Min(stage.Height*.22,Math.Abs(tx-startX)*.21+Math.Abs(ty-startY)*.16+size*.28);
    foot-=(float)(Math.Min(clearance,rise)*Math.Pow(an,1.36));
    if(q>-.27)mirror=right==gray;
   }else{
    double step=Math.Sin(Math.PI*stride*f);
    foot-=(float)(size*.061*step*step*an);
    cx+=(float)(size*.018*an*Math.Sin(2*Math.PI*stride*f));
   }
   if(f>=1)Land();
  }
  if(!travel&&mode=="home"&&perchStyle>0){cx=RailX;foot=RailY;size=FarSize;}
  DrawRail();Hands();Seeds();
 }
 public Bitmap Paint(Bitmap output,double dt){
  Advance(dt);
  double q=clock-start-.4;
  bool flying=bird&&travel&&q>=0;
  int w=flying?I(size*1.76):I(size),h=flying?I(size*1.67):w;
  w=Math.Max(1,w);h=Math.Max(1,h);
  if(output==null||output.Width!=w||output.Height!=h){
   if(output!=null)output.Dispose();output=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
  }
  DrawAt=new Point(I(cx-w*.5),I(foot-(flying?size*1.30:w*(bird?.949:.969))));
  using(var g=Graphics.FromImage(output)){
   g.Clear(Color.Transparent);
   if(flying){
    double f=Bound(q/duration,0,1);
    double power=Smooth(q/.20)*Smooth((duration-q)/.215);
    double pitch=.29*(2*f-1)+.38*(startY-ty)/(Math.Abs(tx-startX)+size);
    wings.Paint(g,cx-DrawAt.X,foot-DrawAt.Y,size,right,clock,power,pitch);
   }else{
    if(bird&&mirror){g.TranslateTransform(w,0);g.ScaleTransform(-1,1);}
    pose.Paint(g,w,h,dt);
   }
  }
  return output;
 }
 public void Composite(Graphics g,Point origin,Bitmap frame){
  rail.Composite(g,origin);palm.Composite(g,origin);
  g.DrawImageUnscaled(frame,DrawAt.X-origin.X,DrawAt.Y-origin.Y);
  gift.Composite(g,origin);finger.Composite(g,origin);
 }
 public void Dispose(){rail.Dispose();gift.Dispose();finger.Dispose();palm.Dispose();if(wings!=null)wings.Dispose();}
}
