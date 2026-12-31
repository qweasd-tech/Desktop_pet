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
 readonly Quadruped animal3;
 double heading=Math.PI*.5,fromAngle,turnTime,walkPhase,gait,bow,chew,settle,settleAngle;
 bool walking,meal,settling,rising;
 // A single skinned mesh owns all awake quadruped poses, including turns.
 double spanCycles,turnPhase;
 public int PlantedChecks {get{return bird?0:animal3.PlantedChecks;}}
 public double Slip {get{return bird?0:animal3.SlideError;}}
 int eaten;
 public int PawSteps {get{return bird?0:animal3.Steps;}}
 public int MealCount {get{return bird?0:animal3.Meals;}}
 public int Triangles {get{return bird?0:animal3.TriangleCount;}}
 readonly bool bird,gray,dog;
 readonly Random dice=new Random(Guid.NewGuid().GetHashCode());
 readonly Prop rail=new Prop(),gift=new Prop(),palm=new Prop();
 Rectangle stage,railArea;
 bool entered,travel,right,mirror,onHand,hasPalm,sitting;
 float cx,foot,size,startX,startY,startSize,tx,ty,destSize,handX,handY,handSize,foodX,foodY;
 int perchStyle,cachedRail=-1,grainCount=-1,handWidth;
 double clock,start,duration,landed,handAt,handAway=-1;
 bool hop,waking,palmDirection,afterPeck,previousRight;
 public int RestFrames{get{return bird?wings.RestFrames:0;}}
 public int PalmLeaks{get{return bird?wings.PalmLeaks:0;}}
 public double WingReach{get{return bird?wings.WingReach:0;}}
 double down,climb;
 public int Descents {get{return bird?wings.Descents:0;}}
 public int Ascents {get{return bird?wings.Ascents:0;}}
 public int Cushion {get{return bird?wings.Cushion:0;}}
 public int Hops {get{return bird?wings.Hops:0;}}
 string mode="home",pending;
 Point screenPoint;
 public Point DrawAt;
 public int Arrivals,Bites ,Sleeps;
 public int Flared {get{return bird?wings.Flared:0;}}
 public int Gathered {get{return bird?wings.Gathered:0;}}
 public int SeedContacts {get{return pose.GrainsTaken;}}
 public bool Moving {get{return travel;}}
 public bool OnPalm {get{return onHand;}}
 public int LastSize {get{return (int)size;}}
 public Rectangle PreviewArea=Rectangle.Empty;
 public Point? PreviewTarget=null;
 int Scale {get{return owner.slot.w;}}
 public Playfield(Floating pet,Companion companion){
  owner=pet;pose=companion;bird=owner.id<4;gray=owner.id==3;dog=owner.id==5;
  if(bird)wings=new JavaFlight(gray,Media.Photos["birds"]);else animal3=new Quadruped(dog);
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
  entered=false;travel=false;onHand=waking=false;sitting=false;pending=null;hasPalm=false;
  walking=meal=settling=false;heading=Math.PI*.5;walkPhase=turnPhase=gait=bow=chew=0;handAway=-1;mode="home";mirror=false;cachedRail=-1;HideProps();
 }
 public void HideProps(){rail.Off();gift.Off();palm.Off();}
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
  if(action=="wake"){action="home";}
  if(travel||settling||meal){pending=action;screenPoint=cursor;return;}
  RefreshArea();
  if(action=="sleep"){if(mode=="feed"){mode="nap";gift.Off();}sitting=true;pose.Cue("rest");Sleeps++;return;}
  bool goHome=action=="home";
  if(goHome&&mode=="home"&&!onHand&&!sitting){
   float hx,hy,hw;Home(out hx,out hy,out hw);
   if(Math.Abs(hx-cx)+Math.Abs(hy-foot)+Math.Abs(hw-size)<.5){
    pose.Cue(perchStyle>0?"perch":"idle");return;
   }
  }
  gift.Off();sitting=false;
  afterPeck=bird&&mode=="feed"&&clock-landed>3.2;
  previousRight=right;
  waking=onHand;
  if(onHand){onHand=false;handAway=clock+.90;}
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
     float pad=bird?.65f:.875f;
     tx=(float)(stage.Left+s*pad+dice.NextDouble()*(stage.Width-2*pad*s));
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
  if(bird){
   double span=.5*(startSize+destSize);
   down=JavaFlight.Drop(ty-startY,span);climb=JavaFlight.Drop(startY-ty,span);
   hop=Math.Abs(ty-startY)<.142*span && distance<span*1.02;
   duration=hop?.185+.105*distance/span:Bound(.357+distance/Math.Max(530,stage.Width*.99),.535,1.53);
  }else{

   rising=Math.Abs(heading-Math.PI*.5)<.001;
   fromAngle=heading;turnTime=(rising?.36:.22)+.197*Math.Abs((right?Math.PI:0)-heading);
   walking=true;settling=false;walkPhase=gait=chew=bow=0;eaten=0;
   spanCycles=distance/(animal3.GaitLength*.5*(startSize+destSize));
   animal3.NewWalk(spanCycles);
   duration=Math.Max(.55,distance/Math.Max(60,(dog?.89:.84)*.5*(startSize+destSize))+.19);
  }
  if(action=="feed"){
   foodX=tx+(right?1:-1)*destSize*(bird?.188f:(float)animal3.JawOffset);
   foodY=ty-(bird?.008f:.022f)*destSize;grainCount=-1;
  }
  if(bird)pose.Cue("side");else pose.Cue("idle");
 }
 void Palm(){
  if(!hasPalm)return;
  int w=I(handSize*1.58);
  if(w!=handWidth){
   handWidth=w;
   palm.Make(w,I(w/3.0),delegate(Graphics g){
    var atlas=Media.Photos["gesture"];
    g.DrawImage(atlas,new Rectangle(0,0,w,I(w/3.0)),0,0,atlas.Width,atlas.Height/2,GraphicsUnit.Pixel);
   });
   palm.FeatherSleeve(false);
  }
  double fade=Smooth((clock-handAt)/.39)*(handAway<0?1:1-Smooth((clock-handAway)/.52));
  palm.Place(owner,I(handX-w*.407+w*.22*(1-fade)),I(handY-w*.165+w*.06*(1-fade)),fade,true);
  if(handAway>=0&&clock>handAway+.53){hasPalm=false;palm.Off();}
 }
  void Seeds(){
  if(mode!="feed"){gift.Off();return;}
  int n=travel?0:pose.GrainsTaken;
  int count=bird?(n==0?7:n==1?5:n==2?3:n==3?2:0):3-eaten;
  if(count==0){gift.Off();return;}
  int width=Math.Max(27,I(destSize*(bird?.28:.145))),h=width;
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
  travel=waking=false;cx=tx;foot=ty;size=destSize;landed=clock;Arrivals++;
  if(!bird){
   gait=0;walking=false;
   if(mode=="feed"){Bites++;meal=true;return;}
   settling=true;settle=clock;settleAngle=heading;
   sitting=mode=="palm";if(sitting)Sleeps++;
   pose.Cue("idle");return;
  }
  if(mode=="feed"){Bites++;pose.Cue("eat");}
  else if(mode=="palm"){
   onHand=true;palmDirection=right;sitting=true;Sleeps++;
  }else pose.Cue(perchStyle>0?"perch":"idle");
 }
 public void Advance(double dt){
  if(!entered)Begin();clock+=Math.Max(0,dt);
  if(!bird){
   if(meal){
    double age=clock-landed;
    double cycle=2*Math.PI*(age-.69)/.44;
    chew=Smooth((age-.48)/.19)*Smooth((1.88-age)/.22)*Math.Cos(cycle);
    bow=Smooth((age-.08)/.52)*Smooth((2.34-age)/.59);
    int count=age<.69?0:age<1.13?1:age<1.57?2:3;
    if(count>eaten){animal3.Meals+=count-eaten;eaten=count;}
    if(age>2.45){meal=false;chew=bow=0;if(pending==null)Command("home",Point.Empty);}
   }
   if(settling){
    double end=clock-settle;turnPhase=Bound(end/.55,0,1);heading=Lerp(settleAngle,Math.PI/2,Smooth(turnPhase));
    if(end>.64){settling=false;heading=Math.PI*.5;pose.Cue(sitting?"rest":"idle");}
   }
  }
  if(!travel&&!settling&&!meal&&pending!=null){
   string next=pending;pending=null;Command(next,screenPoint);
  }
  if(bird&&!travel&&mode=="feed"&&clock-landed>3.34)Command("home",Point.Empty);
  if(travel){
   double q=clock-start-(bird?(waking?.86:afterPeck?.505:.40):turnTime),f=Bound(q/duration,0,1);
   double u=Smooth(f),an=Math.Sin(Math.PI*f);
   if(bird){
    // Short push-off, a longer crossing and a steeper final brake.
    double a=hop?.07:.108,b=hop?.105:.275,weight=1-(a+b)*.5;
    u=(f<a?f*f/(2*a):f>1-b?weight-(1-f)*(1-f)/(2*b):f-.5*a)/weight;
   }else{
    double ramp=Math.Min(.3,.19/duration);
    u=(f<ramp?f*f/(2*ramp):f>1-ramp?1-ramp-(1-f)*(1-f)/(2*ramp):f-.5*ramp)/(1-ramp);
   }
   cx=Lerp(startX,tx,u);size=Lerp(startSize,destSize,u);
   foot=Lerp(startY,ty,u);
   if(bird){
    // Leave a high rail horizontally. On the way back, gain height early.
    // Limit the apex smoothly when little headroom is available.
    double v=u+u*(1-u)*(.49*climb-down*(1-.42*u));
    foot=Lerp(startY,ty,v);
    double clearance=Math.Max(0,foot-stage.Top-size*1.055);
    double rise=Math.Min(stage.Height*.155,Math.Abs(tx-startX)*.102+size*.228);
    double arc=an*(1.15-.39*f);
    double lift=rise*arc*(1-.79*down-.46*climb);
    if(hop)lift=4*f*(1-f)*size*.163;
    foot-=(float)(clearance>0?clearance*Math.Tanh(lift/clearance):0);
    if(q>-.27)mirror=right==gray;
   }else{
    double prepare=rising?.14:0;
    turnPhase=Bound((clock-start-prepare)/(turnTime-prepare),0,1);
    heading=Lerp(fromAngle,right?Math.PI:0,Smooth(turnPhase));
    walkPhase=spanCycles*u;
    gait=Smooth(q/.125)*Smooth((duration-q)/.155);
    if(q<0)gait=0;
   }
   if(q>=duration+(bird?JavaFlight.Contact:0))Land();
  }
  if(!travel&&mode=="home"&&perchStyle>0){cx=RailX;foot=RailY;size=FarSize;}
  DrawRail();Palm();Seeds();
 }
 public Bitmap Paint(Bitmap output,double dt){
  Advance(dt);
  double q=clock-start-(waking?.86:afterPeck?.505:.40);
  bool palmPose=bird&&(onHand||(waking&&clock-start<.375));
  bool flying=bird&&travel&&q>-.135;
  bool quadruped=!bird&&(walking||meal||settling||!sitting);
  int w=quadruped?I(size*2.16):flying?I(size*1.76):I(size),h=quadruped?I(size*1.25):flying?I(size*1.67):w;
  w=Math.Max(1,w);h=Math.Max(1,h);
  if(output==null||output.Width!=w||output.Height!=h){
   if(output!=null)output.Dispose();output=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
  }
  DrawAt=new Point(I(cx-w*.5),I(foot-(quadruped?size*1.14:flying?size*1.30:w*(bird?.949:.969))));
  using(var g=Graphics.FromImage(output)){
   g.Clear(Color.Transparent);
   if(quadruped){
    animal3.Sit(settling?Smooth((clock-settle-.26)/.38):walking?(rising?1-Smooth((clock-start)/.365):0):meal?0:1);
    animal3.Turn(turnPhase);
    animal3.Paint(g,cx-DrawAt.X,foot-DrawAt.Y,size,clock,walkPhase,gait,heading,bow,chew,1);
   }else if(palmPose){
    wings.Rest(g,cx-DrawAt.X,foot-DrawAt.Y,size,palmDirection,clock,clock-landed,waking?clock-start:0);
   }else if(afterPeck&&travel&&!flying){
    pose.Pivot(g,w,h,(clock-start)/.37,right==gray,right!=previousRight);
   }else if(waking&&bird&&!flying){
    pose.Pivot(g,w,h,(clock-start-.375)/.35,right==gray,right!=palmDirection);
   }else if(flying){
    double slope=.45*Math.Atan2(startY-ty,Math.Abs(tx-startX)+size*.78);
    wings.Paint(g,cx-DrawAt.X,foot-DrawAt.Y,size,right,clock,q,duration,slope,down,climb,hop);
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
  gift.Composite(g,origin);
 }
 public void Dispose(){rail.Dispose();gift.Dispose();palm.Dispose();if(wings!=null)wings.Dispose();if(animal3!=null)animal3.Dispose();}
}
