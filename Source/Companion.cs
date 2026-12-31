using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// An articulated landmark cage. Positions are given in each artist's exposure;
// the head has its own neck pivot and the toes stay locked to the ground.
// All poses share a time-based skeleton, even during a change of exposure.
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
    readonly double[] feet,ground,eyes,level;
    Bitmap buffer,tail;
    int[] pixels;
    int old,last=-1;
    Beat act;
    double elapsed,t,origin,shift,excited;
    string mode="idle";
    public int GrainsTaken {get;private set;}
    bool contacted;
    double modeTime,restWeight,walkWeight,chewWeight;
    const int Count=14, Step=10;
    readonly double[][] bind=new double[6][];
    readonly double[] xj=new double[Count], yj=new double[Count];
    readonly double[] weights=new double[Count];
    struct UV{ public double x,y; }
    UV[] prev0,prev1,curr0,curr1;
    // crown, two eyes, muzzle, throat, left/right ear or cheek, shoulders,
    // flanks, chest, left/right contacts. These are local joint coordinates.
    void Bones(int key,params double[] joints){bind[key]=joints;}
    void SetSkeleton(bool gray){
        if(bird){
            Bones(0,193,31, 165,67,221,67,193,99,193,116,146,69,239,69,126,148,259,148,109,224,272,224,192,264,148,333,238,333);
            Bones(1,214,32,191,55,232,92,203,108,192,118,161,48,243,115,116,128,243,145,92,217,255,222,172,266,135,332,225,332);
            Bones(2,222,30,212,58,241,63,305,81,242,103,172,63,264,52,126,137,278,133,85,216,253,217,176,248,163,328,231,316);
            Bones(3,301,192,260,229,251,260,259,316,219,270,250,179,303,252,143,111,213,123,66,204,211,223,143,257,136,316,206,306);
            Bones(4,195,24,169,68,223,68,195,106,194,116,146,68,240,68,124,150,264,150,104,222,279,222,192,258,144,326,239,326);
            Bones(5,169,24,152,72,181,99,213,133,151,128,113,45,215,77,81,120,226,136,55,209,252,206,132,263,108,325,195,325);
            if(gray){
                // Mirror the two lateral poses, then adjust for individual markings and stance.
                for(int p=2;p<=3;p++)for(int j=0;j<Count;j++)bind[p][2*j]=353-bind[p][2*j];
                for(int p=0;p<6;p++)if(p!=2&&p!=3){
                    double dx=p==0||p==4?-12:p==1?11:10;
                    for(int j=0;j<Count;j++)bind[p][2*j]+=dx;
                    foreach(int pair in new[]{1,5,7,9,12})for(int q=pair*2;q<pair*2+2;q++){
                        double swap=bind[p][q];bind[p][q]=bind[p][q+2];bind[p][q+2]=swap;
                    }
                }
                bind[3][4]=79;bind[3][5]=253;bind[3][6]=72;
                bind[2][4]=112;bind[2][5]=60;bind[2][6]=45;
            }
        }else if(dog){
            Bones(0,199,85,165,136,231,136,199,174,199,240,123,24,281,26,101,271,301,271,102,380,300,380,199,351,142,482,251,482);
            Bones(1,197,84,178,127,231,126,231,154,194,222,128,28,251,28,100,261,287,262,86,384,291,384,187,358,132,482,241,482);
            Bones(2,227,105,182,136,237,165,186,192,177,235,183,12,334,99,103,271,287,271,100,382,287,382,192,352,148,482,253,482);
            Bones(3,199,85,165,134,231,134,199,169,199,237,123,22,281,26,100,270,300,270,102,380,300,380,199,351,142,476,251,476);
            Bones(4,145,179,114,224,177,224,145,269,145,322,70,107,213,115,57,320,248,312,52,366,365,360,150,380,89,435,182,435);
            Bones(5,150,316,116,370,182,370,150,417,151,434,62,235,231,246,61,300,260,290,38,367,355,374,151,383,86,434,213,434);
        }else{
            Bones(0,264,55,232,117,296,117,264,153,265,195,188,23,334,22,150,230,362,230,126,357,353,357,257,328,226,484,281,484);
            Bones(1,238,55,188,116,243,116,201,150,226,195,164,26,296,22,146,228,350,228,119,355,344,355,247,327,216,484,271,484);
            Bones(2,246,53,234,132,285,99,281,134,295,176,148,93,251,13,150,230,365,230,129,353,354,357,257,328,226,484,281,484);
            Bones(3,264,48,233,113,295,113,264,149,265,189,188,18,334,18,150,228,362,228,126,357,353,357,257,328,226,484,281,484);
            Bones(4,177,148,145,208,213,208,177,246,178,282,101,110,248,108,77,283,277,283,64,355,433,309,172,330,134,404,205,404);
            Bones(5,349,237,305,302,347,317,313,347,327,361,281,182,436,220,152,186,402,224,82,317,416,332,236,290,246,384,378,360);
        }
    }
    public Companion(string kind,Bitmap sheet) {
        dog=kind=="dog";bird=kind=="white"||kind=="gray";
        bool gray=kind=="gray";cell=bird?362:512;
        if(bird){
            feet=gray?new double[]{180,179,165,159,181,159}:new double[]{193,181,196,175,193,147};
            ground=gray?new double[]{342,342,333,326,332,332}:new double[]{343,343,336,332,333,333};
            eyes=gray?new double[]{182,213,112,79,183,184}:new double[]{193,212,241,251,196,181};
            level=gray?new double[]{67,76,60,253,74,104}:new double[]{66,75,63,260,69,98};

        }else if(dog){
            feet=new double[]{199,177,201,199,148,146};
            ground=new double[]{489,489,490,484,449,445};
            eyes=new double[]{199,201,211,198,146,146};
            level=new double[]{136,127,151,130,224,367};

        }else{
            feet=new double[]{258,247,256,258,174,272};
            ground=new double[]{495,495,495,494,420,423};
            eyes=new double[]{264,216,260,264,179,321};
            level=new double[]{117,117,115,117,208,309};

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
                if(bird&&k==3){
                    // The front toe touches the bill on the printed contact pose.
                    // Leave the two silhouettes separate before articulating them.
                    for(int y=297;y<cell;y++)
                        for(int x=gray?89:223;x<(gray?112:240);x++)a[y*cell+x]=0;
                }
                if(dog&&k==1)tail=pic.Clone(new Rectangle(321,257,185,216),PixelFormat.Format32bppPArgb);
                if(dog&&k<4){
                    int edge=k==1?325:k==2?333:337;
                    for(int y=181;y<cell;y++)for(int x=edge;x<cell;x++){
                        if(y>345||x>edge+Math.Max(0,(348-y)/11))a[y*cell+x]=0;
                    }
                }
            }
        }
        SetSkeleton(gray);
        t=rng.NextDouble()*6;
        Add(0,.03,1+rng.NextDouble()*2);
        Next();
    }
    void Add(int pose,double span,double hold,double hop=0,double target=0){
        plan.Enqueue(new Beat{pose=pose,span=span,hold=hold,hop=hop,end=target});
    }
    public void Cue(string cue){
        if(cue!="side"&&cue!="perch"&&cue!="walk"&&cue!="rest"&&cue!="eat"&&cue!="idle")return;
        if(mode==cue&&cue!="eat")return;
        mode=cue;modeTime=0;
        if(cue=="eat")GrainsTaken=0;
        if(cue=="eat")excited=2.8;
        plan.Clear();
        // Keep the fraction already played. Complete the current gesture
        // before changing direction, discarding only its remaining hold.
        act.hold=0;
        if(elapsed>act.span)elapsed=act.span;
    }
    void Plan(){
        if(mode=="side"&&bird){Add(2,.20,10);return;}
        if(mode=="perch"&&bird){
            if(old!=0)Add(0,.33,.8);
            if(rng.Next(2)==0){Add(1,.34,.65);Add(0,.32,1.5);}
            else{Add(4,.13,.09);Add(0,.14,1.0);}
            Add(0,.07,1+rng.NextDouble()*2);return;
        }
        if(mode=="rest"){
            if(bird){if(old>1&&old!=4)Add(0,.32,.16);Add(4,.37,60);}
            else{if(old<4)Add(4,.74,.38);Add(5,.81,60);}
            return;
        }
        if(!bird&&old==5)Add(4,.62,.15);
        if(!bird&&old>=4&&mode!="eat")Add(0,.61,.06);
        if(mode=="eat"){
            if(bird){
                if(old!=2)Add(2,.21,.05);
                else Add(2,.06,.15);
                for(int i=0;i<4;i++){
                    Add(3,.24,.078);Add(2,.25,.09+rng.NextDouble()*.15);
                }
            }else{Add(4,.42,2.5);}
            return;
        }
        if(mode=="walk"){Add(bird?2:0,.22,10);return;}
        if(bird&&old!=0)Add(0,.33,.22);
        int pick;
        do{pick=rng.Next(8);}while(pick==last);
        last=pick;
        double wait=.48+rng.NextDouble();
        if(bird){
            if(pick==0||pick==3){
                double x=(rng.Next(2)==0?1:-1)*(16+rng.Next(9));
                Add(1,.29,.42);Add(0,.25,.1);Add(2,.32,.32,29,x);
                Add(0,.36,.41,28,0);
            }else if(pick==1){
                Add(2,.35,.48);int n=rng.Next(2,4);
                for(int i=0;i<n;i++){Add(3,.27,.09);Add(2,.29,.21+rng.NextDouble()*.24);}
                Add(0,.34,.25);
            }else if(pick==2||pick==7){
                Add(1,.32,wait);Add(0,.3,.23);
            }else if(pick==4){
                Add(5,.46,1.4+wait);Add(0,.43,.48);
            }else{Add(4,.13,pick==5 ? .12:2.4+wait);Add(0,.16,.4);}
        }else{
            if(pick==0||pick==2){
                Add(1,.40,wait);Add(0,.36,.36);Add(2,.47,wait);Add(0,.43,.16);
            }else if(pick==1||pick==3){
                Add(2,.46,.91);Add(0,.42,.18);Add(3,.12,.3);Add(0,.14,.3);
            }else if(pick==4||pick==5){
                Add(3,.16,.32);Add(0,.22,.21);Add(4,.76,1.8+wait);
                if(pick==5){Add(5,.84,4+rng.NextDouble()*5);Add(4,.73,1.32);}
                Add(0,.71,.26);
            }else{Add(3,.12,dog ? .15:.63);Add(0,.16,.26);}
        }
        Add(0,.05,1.05+rng.NextDouble()*2.1);
    }
    void Next(){
        if(act!=null){old=act.pose;shift=act.end;}
        if(plan.Count==0)Plan();
        origin=shift;act=plan.Dequeue();contacted=false;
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
    // Weighted local similarity, evaluated on coarse tiles. Each of the
    // two exposures uses the same projected skeleton and planted feet.
    UV Project(double x,double y,double[] source){
        double sum=0,xx=0,yy=0,tx=0,ty=0;
        for(int i=0;i<Count;i++){
            double dx=xj[i]-x,dy=yj[i]-y;
            double w=1/(dx*dx+dy*dy+130);
            w*=w;weights[i]=w;sum+=w;
            xx+=w*dx;yy+=w*dy;
            tx+=w*source[i*2];ty+=w*source[i*2+1];
        }
        xx/=sum;yy/=sum;tx/=sum;ty/=sum;
        double a=0,b=0,d=0;
        for(int i=0;i<Count;i++){
            double dx=xj[i]-x-xx,dy=yj[i]-y-yy,ex=source[i*2]-tx,ey=source[i*2+1]-ty;
            double w=weights[i];
            a+=w*(dx*ex+dy*ey);b+=w*(dx*ey-dy*ex);d+=w*(dx*dx+dy*dy);
        }
        double m=Math.Sqrt(a*a+b*b);
        double div=Math.Max(.0000000001,Math.Max(m*.80,Math.Min(m*1.21,d)));
        return new UV{x=tx-(a*xx-b*yy)/div,y=ty-(a*yy+b*xx)/div};
    }
    void Move(int p,double u,double center,double floor){
        double breathe=Math.Sin(t*(bird?4.32:dog?2.91:2.32)+.22*Math.Sin(t*1.7));
        double stride=t*(dog?16:14), sway=Math.Sin(stride)*walkWeight;
        double lower=restWeight*(bird?39:0);
        double chew=chewWeight*(20+11*Math.Sin(t*12));
        double throb=0;
        double yaw=.037*Math.Sin(t*1.94)+.022*Math.Sin(t*3.5)+.076*throb;
        double pitch=.022*Math.Sin(2.67*t)+.084*throb+.035*sway;
        double roll=.025*Math.Sin(1.28*t)+.045*throb+.030*sway;
        double cy=Math.Cos(yaw),sy=Math.Sin(yaw),cp=Math.Cos(pitch),sp=Math.Sin(pitch),cr=Math.Cos(roll),sr=Math.Sin(roll);
        double nod=(bird?1.2:2.4)*breathe+throb*(bird?6:12);
        if(bird)nod+=Mix(old==5?1:0,p==5?1:0,u)*Math.Sin(t*11)*4;
        for(int i=0;i<Count;i++){
            double x=Mix(bind[old][2*i]-feet[old],bind[p][2*i]-feet[p],u);
            double y=Mix(bind[old][2*i+1]-ground[old],bind[p][2*i+1]-ground[p],u);
            // Forelimbs alternate with the opposite shoulder, while the
            // projected centre of mass rises twice in a complete stride.
            if(i<12){
                y-=walkWeight*(8+8*Math.Cos(stride*2));
                y+=lower*(i<7?1:.78);
                x+=sway*(i<7?8:6);
            }else if(!bird){
                double cycle=stride+(i==12?0:Math.PI);
                y-=walkWeight*32*Math.Max(0,Math.Sin(cycle));
                x+=walkWeight*12*Math.Cos(cycle);
            }
            if(i<7){
                double pivotX=Mix(eyes[old]-feet[old],eyes[p]-feet[p],u);
                double pivotY=Mix(level[old]-ground[old],level[p]-ground[p],u)+lower;
                double dx=x-pivotX,dy=y-pivotY,z=(i==3?71:i==1||i==2?40:i==5||i==6?-8:13)*(bird ? .63:1);
                double rx=cy*dx+sy*z,ry=cp*dy+sp*(cy*z-sy*dx);
                x=pivotX+cr*rx-sr*ry;
                y=pivotY+sr*rx+cr*ry+nod+chew;
            }else if(i<12){
                x*=1+breathe*.012;y+=1.8*breathe;
                if(i<9)y+=i==7?6*sway:-6*sway;
            }
            xj[i]=x+center;yj[i]=y+floor;
        }
    }
    static UV Interpolate(UV a,UV b,double w){
        return new UV{x=a.x+(b.x-a.x)*w,y=a.y+(b.y-a.y)*w};
    }
    static int Fuse(int a,int b,int f){
        // A silhouette is sampled once. Never display two transparent
        // outlines when a limb is being tucked in or revealed.
        int aa=(int)((uint)a>>24),bb=(int)((uint)b>>24);
        if(Math.Abs(aa-bb)>92)f=Math.Max(0,Math.Min(256,3*f-256));
        return Blend(a,b,f);
    }
    void Row(int k,double sc,int startY,UV[] row){
        for(int i=0;i<row.Length;i++)row[i]=Project((i*Step+.5)*sc,(startY+.5)*sc,bind[k]);
    }
    // When the bill passes the toes the inverse map folds over itself.
    // Send the plumage to the screen in source order for this motion,
    // with a rigid bill rotating on the same arc as the eye.
    const int Grid=31;
    readonly UV[] veil=new UV[(Grid+1)*(Grid+1)];
    readonly double[] cage=new double[Count*2];
    int[] otherPass;
    void PlumageFace(int side,int[] dest,int[] src,int a,int b,int c){
        UV o=veil[a],r=veil[b],s=veil[c];
        double dx=r.x-o.x,dy=r.y-o.y,ex=s.x-o.x,ey=s.y-o.y;
        double det=dx*ey-dy*ex;
        if(Math.Abs(det)<.0001)return;
        int l=Math.Max(0,(int)Math.Ceiling(Math.Min(o.x,Math.Min(r.x,s.x))));
        int h=Math.Min(side-1,(int)Math.Max(o.x,Math.Max(r.x,s.x)));
        int top=Math.Max(0,(int)Math.Ceiling(Math.Min(o.y,Math.Min(r.y,s.y))));
        int lastRow=Math.Min(side-1,(int)Math.Max(o.y,Math.Max(r.y,s.y)));
        double unit=(cell-1.0)/Grid;
        double sx=a%(Grid+1)*unit,sy=a/(Grid+1)*unit;
        double ux=b%(Grid+1)*unit-sx,uy=b/(Grid+1)*unit-sy;
        double vx=c%(Grid+1)*unit-sx,vy=c/(Grid+1)*unit-sy;
        for(int y=top;y<=lastRow;y++){
            double u=((l-o.x)*ey-(y-o.y)*ex)/det,v=((y-o.y)*dx-(l-o.x)*dy)/det;
            for(int x=l;x<=h;x++,u+=ey/det,v-=dy/det){
                if(u<-.00001||v<-.00001||u+v>1.00001)continue;
                int col=Sample(src,sx+ux*u+vx*v,sy+uy*u+vy*v);
                if(((uint)col>>24)>5)dest[y*side+x]=col;
            }
        }
    }
    void ProjectPlumage(int side,double scale,int key,int[] dest){
        Array.Clear(dest,0,dest.Length);
        for(int i=0;i<Count;i++){
            xj[i]=bind[key][2*i];yj[i]=bind[key][2*i+1];
        }
        int stride=Grid+1;
        for(int j=0,n=0;j<=Grid;j++)for(int i=0;i<=Grid;i++,n++){
            double sx=i*(cell-1.0)/Grid,sy=j*(cell-1.0)/Grid;
            UV z=Project(sx,sy,cage);
            if(key==3&&sy>272){
                bool left=bind[2][6]<180;
                double toe=Ease((sy-272)/21)*Ease((left?sx-92:237-sx)/12);
                if(toe>0){
                    double joint=Ease((left?188-sx:sx-160)/36);
                    double ox=Mix(cage[24]-xj[12],cage[26]-xj[13],joint);
                    double oy=Mix(cage[25]-yj[12],cage[27]-yj[13],joint);
                    z.x=Mix(z.x,sx+ox,toe);z.y=Mix(z.y,sy+oy,toe);
                }
            }
            z.x=z.x/scale-.5;z.y=z.y/scale-.5;veil[n]=z;
        }
        for(int j=Grid-1;j>=0;j--)for(int i=0;i<Grid;i++){
            int n=j*stride+i;
            PlumageFace(side,dest,tex[key],n,n+1,n+stride);
            PlumageFace(side,dest,tex[key],n+1,n+stride+1,n+stride);
        }
    }
    void Peck(int side,double scale,double down){
        double bow=4*down*(1-down);
        double sign=bind[2][6]>180?1:-1;
        for(int i=0;i<Count;i++){
            double x=xj[i],y=yj[i];
            if(i<7){
                // A short forward reach, then close the neck under the breast.
                x+=sign*bow*30;y-=bow*5;
                if(i==3 || i==0 || i==1 || i==5 || i==6){
                    double xa=bind[2][2*i]-bind[2][4],ya=bind[2][2*i+1]-bind[2][5];
                    double xb=bind[3][2*i]-bind[3][4],yb=bind[3][2*i+1]-bind[3][5];
                    double a=Math.Atan2(ya,xa);
                    double theta=a+Math.Atan2(xa*yb-ya*xb,xa*xb+ya*yb)*down;
                    double radius=Mix(Math.Sqrt(xa*xa+ya*ya),Math.Sqrt(xb*xb+yb*yb),down);
                    x+=radius*Math.Cos(theta)-Mix(xa,xb,down);
                    y+=radius*Math.Sin(theta)-Mix(ya,yb,down);
                }
            }
            cage[2*i]=x;cage[2*i+1]=y;
        }
        int blend=(int)Math.Round(256*Ease((down-.34)/.32));
        ProjectPlumage(side,scale,blend==256?3:2,pixels);
        if(blend>0&&blend<256){
            if(otherPass==null||otherPass.Length!=pixels.Length)otherPass=new int[pixels.Length];
            ProjectPlumage(side,scale,3,otherPass);
            for(int i=0;i<pixels.Length;i++)pixels[i]=Fuse(pixels[i],otherPass[i],blend);
        }
    }
    void Raster(int side,double scale,int p,double u){
        if(bird&&((old==2&&p==3)||(old==3&&p==2))){
            Peck(side,scale,p==3?u:1-u);return;
        }
        int f=old==p?0:(int)Math.Round(256*Ease((u-.25)*2));
        int k=f==256?p:old;
        bool pair=f>0&&f<256;
        Row(k,scale,0,prev0);if(pair)Row(p,scale,0,prev1);
        int offset=0;
        for(int y=0;y<side;y+=Step){
            Row(k,scale,y+Step,curr0);if(pair)Row(p,scale,y+Step,curr1);
            for(int line=0;line<Step;line++){
                double q=line/(double)Step;
                UV l=Interpolate(prev0[0],curr0[0],q),m=Interpolate(prev1[0],curr1[0],q);
                for(int i=1;i<prev0.Length;i++){
                    UV r=Interpolate(prev0[i],curr0[i],q);
                    double ax=l.x,ay=l.y,sx=(r.x-ax)/Step,sy=(r.y-ay)/Step;
                    if(!pair){
                        for(int a=0;a<Step;a++,ax+=sx,ay+=sy)pixels[offset++]=Sample(tex[k],ax,ay);
                    }else{
                        UV n=Interpolate(prev1[i],curr1[i],q);
                        double bx=m.x,by=m.y,dx=(n.x-bx)/Step,dy=(n.y-by)/Step;
                        for(int a=0;a<Step;a++,ax+=sx,ay+=sy,bx+=dx,by+=dy)
                            pixels[offset++]=Fuse(Sample(tex[k],ax,ay),Sample(tex[p],bx,by),f);
                        m=n;
                    }
                    l=r;
                }
            }
            UV[] tmp=prev0;prev0=curr0;curr0=tmp;tmp=prev1;prev1=curr1;curr1=tmp;
        }
    }
    // Palm departure includes a small pivot on both feet. Reverse the
    // profile only at the symmetric, front-facing pose between the steps.
    public void Pivot(Graphics g,int width,int height,double amount,bool mirrorRight,bool reverse){
        double phase=Clamp(amount);
        bool leaving=phase>=.5;
        double v=reverse?(leaving?2*phase-1:2*phase):1;
        int a=reverse&&leaving?0:2,b=reverse&&!leaving?0:2;
        old=a;shift=origin=0;mode="side";plan.Clear();
        act=new Beat{pose=b,span=1,hold=1,end=0};elapsed=v;
        var state=g.Save();
        if(reverse)g.TranslateTransform(0,(float)(height*-.037*Math.Sin(Math.PI*phase)));
        if(mirrorRight^(reverse&&!leaving)){g.TranslateTransform(width,0);g.ScaleTransform(-1,1);}
        Paint(g,width,height,0);
        g.Restore(state);
        old=2;act=new Beat{pose=2,span=.04,hold=10};elapsed=0;
    }
    public void Paint(Graphics g,int width,int height,double dt){
        if(width<1||height<1)return;
        dt=Math.Max(0,Math.Min(.18,dt));elapsed+=dt;t+=dt;modeTime+=dt;
        excited=Math.Max(0,excited-dt);
        while(elapsed>=act.span+act.hold){elapsed-=act.span+act.hold;Next();}
        double f=Clamp(elapsed/act.span),u=Ease(f);
        double chase=1-Math.Exp(-dt*12);
        int p=act.pose;
        if(bird&&mode=="eat"&&p==3&&u>.94&&!contacted){
            contacted=true;GrainsTaken++;
        }
        restWeight+=((mode=="rest"&&p==4&&bird?1:0)-restWeight)*(1-Math.Exp(-dt*5));
        walkWeight+=((mode=="walk"&&!bird?1:0)-walkWeight)*chase;
        chewWeight+=((mode=="eat"&&!bird?1:0)-chewWeight)*chase;
        shift=Mix(origin,act.end,u);
        double span=bird?453:604,center=(bird?226:dog?218:260)+shift;
        double baseY=span-(bird?23:19)-act.hop*4*f*(1-f);
        int side=Math.Max(110,Math.Min(400,(Math.Min(width,height)+9)/10*10));
        if(buffer==null||buffer.Width!=side){
            if(buffer!=null)buffer.Dispose();
            buffer=new Bitmap(side,side,PixelFormat.Format32bppPArgb);pixels=new int[side*side];
            int n=side/Step+1;prev0=new UV[n];prev1=new UV[n];curr0=new UV[n];curr1=new UV[n];
        }
        Move(p,u,center,baseY);
        Raster(side,span/side,p,u);
        var d=buffer.LockBits(new Rectangle(0,0,side,side),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try{Marshal.Copy(pixels,0,d.Scan0,pixels.Length);}finally{buffer.UnlockBits(d);}
        var state=g.Save();
        try{
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            float scale=(float)(Math.Min(width,height)/span);
            g.TranslateTransform((width-scale*(float)span)/2,height-scale*(float)span);
            g.ScaleTransform(scale,scale);
            double standing=Mix(old<4?1:0,p<4?1:0,u);
            if(dog&&standing>.015){
                var ts=g.Save();
                double intensity=Ease(excited/.55);
                double freq=7.1*t+Math.Sin(t*2.1);
                double arc=12+19*intensity+6*Math.Cos(t*1.64);
                double wag=arc*Math.Sin(freq)-5-13*intensity;
                g.TranslateTransform((float)(center+126),(float)(baseY-61));
                g.RotateTransform((float)wag);
                g.ScaleTransform((float)standing,(float)standing);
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
