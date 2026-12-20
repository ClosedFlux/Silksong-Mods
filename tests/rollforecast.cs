using System;
// Rectangular targets. A decision at each physics tick may defer until the
// next tick, up to 100 ms. The collision simulation runs independently of
// the ranking score and can change enemy speed after the roll starts.
class RollTest {
 static void Check(bool ok,string note){if(!ok)throw new Exception(note);}
 static float Gap(float x,float y,float w,float h){
  float a=Math.Max(0,Math.Abs(x)-w),b=Math.Max(0,Math.Abs(y)-h);
  return a*a+b*b;
 }
 static float Limit(float x,float a,float b){return Math.Min(b,Math.Max(a,x));}
 struct Case {
  public float x,y,w,h,ex,ey,vx,vy,travel,dt,duration,noise,brake,phase,shift;
  public bool rage,fast;
  public float span {get{return Limit(duration*.62f,.095f,.21f);}}
  public float delay {get{return fast?0:.035f;}}
  public float advance {get{return travel+Limit(vx*.024f,-.32f,.32f);}}
  public float rise {get{return Limit(vy*(fast?.015f:.042f),-.4f,.54f);}}
  public bool stable;
  public bool Decide(out bool guarded,out bool core){
   stable=guarded=core=false;
   float u;
   float raw=BeastArc.Contact(x,y,w,h,vx,vy,ex,ey,1,3.6f,duration,rage,travel,fast,out u);
   if(raw==float.MaxValue)return false;
   float t=delay+u*span;
   float px=.38f+advance*u-x-ex*t,py=y+rise-.58f-1.68f*u*u-ey*t;
   float gap=Gap(px,py,w,h),spread=0;
   for(int k=-1;k<=1;k+=2){
    float delta=k*Math.Min(.018f,t*.4f),a=Limit(u+delta/span,0,1);
    spread=Math.Max(spread,Gap(px+advance*(a-u)-ex*delta,py-1.68f*(a*a-u*u)-ey*delta,w,h));
   }
   float score=Confirm.Confidence(raw,t,spread,gap,noise,false);
   if(score==float.MaxValue)return false;
   core=gap==0 && spread<.02f;
   var plan=new RollForecast{time=t,advance=advance,span=span,step=u,gap=gap,guard=gap};
   if(plan.Prepare(x,y,w,1,ex,ey,noise)){
    for(int k=-1;k<=1;k+=2){
     float dx,dy;plan.Offset(1,k*Math.Min(dt*.5f,.012f),out dx,out dy);
     plan.Sample(Gap(px+dx,py+dy,w,h));
    }
    score=plan.Adjust(score,rage);
   }
   guarded=score<float.MaxValue;plan.score=score;stable=guarded && fast && plan.Stable();
   return true;
  }
  public bool Touch(float deadline=1f){
   for(float t=phase*dt;t<=Math.Min(deadline,span+delay);t+=dt){
    if(t<delay)continue;
    float u=(t-delay)/span;
    float move=t-brake*Math.Max(0,t-.032f);
    float px=.38f+advance*u-x-ex*move,py=y+rise+shift-.58f-1.68f*u*u-ey*move;
    if(Gap(px,py,w,h)<=(rage?.51f*.51f:.4f*.4f))return true;
   }
   return false;
  }
 }
 static Random rng=new Random(7831);
 static float R(float a,float b){return a+(float)rng.NextDouble()*(b-a);}
 static void Run(bool changed){
  int extra=0,touch=0;
  int old=0,hit=0,now=0,landed=0,core=0,kept=0,late=0;
  int[] rates={50,60,120};
  for(int i=0;i<80000;i++){
   bool rage=i%2==0;
   var c=new Case{x=R(-1,4),y=R(.45f,3.9f),w=R(.22f,.9f),h=R(.3f,1.2f),ex=R(-12,12),ey=R(-6,6),
    vx=R(-8,8),vy=R(-9,10),travel=i%4<2?1.380435f:2.25f,dt=1f/rates[i%3],
    duration=rage?.18f:.29f,rage=rage,fast=i%8<4,noise=R(0,3),brake=changed?R(.25f,1):0,
    phase=R(0,1),shift=changed?R(-.16f,.16f):0};
   bool seen=false;
   for(float wait=0;wait<=.1001f;wait+=c.dt){
    bool safe,deep;
    if(c.Decide(out safe,out deep)){
     if(!seen){
      old++;seen=true;if(c.Touch())hit++;
      if(deep){core++;if(safe)kept++;}
     }else if(safe)late++;
     if(c.stable){extra++;if(c.Touch())touch++;}
     if(safe){now++;if(c.Touch())landed++;break;}
    }
    c.x+=(c.ex-c.vx)*c.dt;c.y+=(c.vy-c.ey)*c.dt;
   }
  }
  Console.WriteLine("braking={0} old={1}/{2} new={3}/{4} deferred={5} core={6}/{7}",changed,hit,old,landed,now,late,kept,core);
  Console.WriteLine("central turbo candidates: "+touch+"/"+extra);
  Check(extra>100 && (long)touch*now>=(long)landed*extra,"central contact quality");
  Check(now>.98f*old && kept>.96f*core,"lost too many attempts");
  if(changed){
   Check((long)landed*old>(long)hit*now,"braking precision");
   Check(landed>=hit*.995f,"braking contacts");
  }
 }
 static void Links(){
  int previous=0,added=0,hits=0,swept=0,contacted=0;
  var probe=new LinkProbe();
  foreach(int sign in new[]{-1,1}){
   Check(probe.Find(.52f*sign,.54f,.73f,.68f,0,12,0,0,sign,3.6f,1.38f,.29f,.02f,.02f,0),"close overlap");
   Check(!probe.Find(-.52f*sign,.54f,.73f,.68f,0,12,0,0,sign,3.6f,1.38f,.29f,.02f,.02f,0),"wrong side");
   Check(!probe.Find(.52f*sign,.54f,.73f,.68f,0,12,0,0,sign,3.6f,1.38f,.29f,.02f,.12f,0),"expired");
   Check(!probe.Find(2.11f*sign,.62f,.5f,.5f,0,12,0,0,sign,3.6f,1.38f,.29f,.02f,.02f,0),"side graze");
   Check(!probe.Find(.52f*sign,4.5f,.73f,.68f,0,12,0,0,sign,3.6f,1.38f,.29f,.02f,.02f,0),"below range");
  }
  int[] rates={50,60,120};
  for(int i=0;i<100000;i++){
   bool rage=i%2==0;
   float age=R(.015f,.11f);
   var c=new Case{x=R(-.3f,3),y=R(.4f,3.3f),w=R(.3f,1.2f),h=R(.35f,1.25f),ex=R(-9,9),ey=R(-6,6),
    vx=R(-9,9),vy=R(-10,19),travel=i%4<2?1.380435f:2.25f,dt=1f/rates[i%3],
    duration=rage?.18f:.29f,rage=rage,fast=true,noise=R(0,3),brake=R(0,1),phase=R(0,1),shift=R(-.16f,.16f)};
   bool safe,deep;
   c.Decide(out safe,out deep);
   if(safe){if(c.Touch(.12f-age))previous++;continue;}
   if(!probe.Find(c.x,c.y,c.w,c.h,c.vx,c.vy,c.ex,c.ey,1,3.6f,c.travel,c.duration,c.dt,age,c.noise)){
    if(probe.Find(c.x,c.y,c.w,c.h,c.vx,c.vy,c.ex,c.ey,1,3.6f,c.travel,c.duration,c.dt,age,c.noise,true)){
     swept++;
     if(c.Touch(.12f-age))contacted++;
    }
    continue;
   }
   added++;
   if(c.Touch(.12f-age))hits++;
  }
  Console.WriteLine("100000 synthetic follow-up positions: previous contacts within 120ms="+previous+" added="+hits+"/"+added);
  Console.WriteLine("additional swept contacts="+contacted+"/"+swept);
  Check(swept>100 && contacted>=swept*.99f,"sweep precision");
  Check(added>100 && hits>=added*.99f,"link precision");
 }
 static bool RoundMatch(LinkProbe p,float x,float depth,float radius,float ex,int side){
  for(int i=-1;i<=1;i++){
   float t=p.at+i*p.spacing,px,py;p.Point(t,out px,out py);
   foreach(float scale in new[]{1f,.45f}){
    float dx=px-side*(x+ex*t*scale),dy=py+depth;
    if(dx*dx+dy*dy>radius*radius)return false;
   }
  }
  return true;
 }
 static void RoundBodies(){
  int old=0,added=0,landed=0;
  var probe=new LinkProbe();
  foreach(float hz in new[]{50f,60f,120f})foreach(int side in new[]{-1,1})
  for(int i=0;i<20000;i++){
   float x=R(0,2.7f),y=R(.48f,2.7f),radius=R(.25f,1.25f),ex=R(-6,6),age=R(.018f,.085f);
   float after=-1;
   for(int retry=0;retry<3;retry++){
    if(!probe.Find(x*side,y,radius,radius,0,0,ex*side,0,side,3.6f,1.38f,.29f,1/hz,age,0,false,after))break;
    Check(probe.at>after && probe.at+probe.spacing+age<=.12001f,"retry deadline");
    after=probe.at+.5f*probe.spacing;
    if(!RoundMatch(probe,x,y,radius,ex,side))continue;
    if(retry==0){old++;break;}
    added++;
    float shift=R(-.16f,.16f),brake=R(0,1);
    for(float t=R(0,1/hz);t<=.12f-age;t+=1/hz){
     float px,py;probe.Point(t,out px,out py);
     float dx=px-side*(x+ex*(t-brake*Math.Max(0,t-.032f))),dy=py+y+shift;
     if(dx*dx+dy*dy<=(radius+.40f)*(radius+.40f)){landed++;break;}
    }
    break;
   }
  }
  Console.WriteLine("Round shape probe first="+old+" additional="+landed+"/"+added);
  Check(added>100 && landed>=added*.99f,"round shape precision");
 }
 static bool Diagonal(Case c,int side){
  var a=new DiagonalArc();
  if(!a.Init(c.x*side,c.y,c.w,c.h,c.vx*side,c.vy,c.ex*side,c.ey,side,3.6f,c.travel,c.duration,c.dt,c.noise,c.fast,c.rage))return false;
  for(int i=0;i<=20;i++){
   float time;
   if(a.Candidate(i,c.x*side,c.y,c.w,c.h,c.ex*side,c.ey,out time))return true;
  }
  return false;
 }
 static void TestDiagonal(){
  Check(DiagonalArc.Underfoot(.6f,.5f) && !DiagonalArc.Underfoot(-1.6f,.5f),"ledge");
  int old=0,added=0,hit=0,grid=0,gridOld=0;
  foreach(float travel in new[]{1.380435f,2.25f}){
   int before=0,after=0;
   for(int i=8;i<=30;i++)for(int j=9;j<=33;j++){
    var c=new Case{x=.1f*i,y=.1f*j,w=.55f,h=.65f,travel=travel,dt=.02f,duration=.29f,fast=true};
    bool safe,deep;c.Decide(out safe,out deep);
    bool ok=Diagonal(c,1);
    Check(ok==Diagonal(c,-1),"left/right");
    if(safe)before++;if(safe || ok)after++;
    if(!safe && ok)Check(c.Touch(),"static miss");
   }
   Console.WriteLine("diagonal grid travel="+travel+" old="+before+" now="+after+" of 575");
   grid+=after;gridOld+=before;
  }
  Check(grid>gridOld,"no gain on diagonal grid");
  var near=new Case{x=.6f,y=.55f,w=.5f,h=.6f,travel=1.380435f,dt=.02f,duration=.29f,fast=true};
  Check(Diagonal(near,1),"near diagonal");near.x=-1.2f;Check(!Diagonal(near,1),"wrong side");
  near.x=1.5f;near.y=4.8f;Check(!Diagonal(near,1),"far below");
  near.y=-1;Check(!Diagonal(near,1),"above");
  near.y=1.4f;near.x=5;Check(!Diagonal(near,1),"far away");
  int[] rates={50,60,120};
  for(int i=0;i<120000;i++){
   bool rage=i%2==0;
   var c=new Case{x=R(.45f,3.4f),y=R(.48f,3.8f),w=R(.25f,1.1f),h=R(.35f,1.25f),ex=R(-10,10),ey=R(-6,6),
    vx=R(-9,9),vy=R(-18,19),travel=i%4<2?1.380435f:2.25f,dt=1f/rates[i%3],
    duration=rage?.18f:.29f,rage=rage,fast=i%8<6,noise=R(0,3),brake=R(0,1),phase=R(0,1),shift=R(-.16f,.16f)};
   bool safe,deep;c.Decide(out safe,out deep);
   if(safe){old++;continue;}
   if(!Diagonal(c,1))continue;
   added++;if(c.Touch())hit++;
  }
  Console.WriteLine("moving diagonal 120000 cases old="+old+" additional contacts="+hit+"/"+added);
  Check(added>500 && hit>=added*.99f,"moving diagonal precision");
 }
 static void Main(){
  var p=new RollForecast{time=.1f,span=.16f,step=.5f,advance=2};
  Check(!p.Prepare(1.4f,1.5f,.3f,1,0,0,0),"stationary center");
  Check(p.Prepare(2.11f,.62f,.5f,1,0,0,0) && p.shallow,"shallow side");
  Check(p.Prepare(-.63f,3.74f,.6f,1,9,0,0) && p.cross,"cross");
  var mirror=p;
  mirror.Prepare(.63f,3.74f,.6f,-1,-9,0,0);
  float dx,dy,x,y;p.Offset(1,.01f,out dx,out dy);mirror.Offset(-1,.01f,out x,out y);
  Check(Math.Abs(dx+x)<.0001f && dy==y,"mirror");
  p.guard=.19f;Check(p.Adjust(.01f,false)==float.MaxValue && p.Adjust(.01f,true)<float.MaxValue,"rage");
  p.guard=0;Check(p.Adjust(float.MaxValue,false)==float.MaxValue,"no resurrection");
  var q=new RollForecast{time=.06f,score=.1f,gap=0,guard=.01f};
  Check(q.Stable(),"center");q.cross=true;Check(!q.Stable(),"cross");q.cross=false;
  q.shallow=true;Check(!q.Stable(),"shallow");q.shallow=false;
  q.guard=.04f;Check(!q.Stable(),"braking edge");q.guard=0;
  q.time=.18f;Check(!q.Stable(),"long prediction");
  foreach(int side in new[]{-1,1}){
   Check(Recontact.Valid(.8f*side,1.8f,.7f,3.6f,side,.02f,1,.9f*side,-1.6f),"contact reuse");
   Check(!Recontact.Valid(.8f*side,1.8f,.7f,3.6f,side,.12f,1,.9f*side,-1.6f),"stale");
   Check(!Recontact.Valid(-.8f*side,1.8f,.7f,3.6f,side,.02f,1,.9f*side,-1.6f),"opposite");
   Check(!Recontact.Valid(.8f*side,1.8f,.7f,3.6f,side,.02f,5,.9f*side,-1.6f),"uncertain");
   Check(!Recontact.Valid(.8f*side,1.8f,.7f,3.6f,side,.02f,1,.9f*side,-3f),"far");
  }
  var distant=new RollForecast{time=.145f,ex=27.7f,guard=.137f};
  Check(distant.Adjust(.14f,false)==float.MaxValue,"fast marginal intercept");
  distant.guard=.035f;Check(distant.Adjust(.17f,true)<float.MaxValue,"moving boss");
  distant.time=.017f;distant.guard=.11f;
  Check(distant.Adjust(.04f,false)<float.MaxValue,"keep close fast hits");
  Run(false);Run(true);Links();RoundBodies();TestDiagonal();
 }
}
