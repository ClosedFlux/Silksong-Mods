using System;
class TargetTests {
 static int checks;
 static void Check(bool ok,string note){
  checks++;
  if(!ok)throw new Exception(note);
 }
 static float Cost(float x,bool same,float stick,int facing,float age=.15f){
  float edge=Math.Max(0,Math.Abs(x)-.3f);
  return Flow.TargetCost(x*x,edge*edge,0,same,age,stick,x,facing);
 }
 static float Thrust(float x,int sign){
  return FaceRules.HitCost(x,3.4f,.3f,.4f,0,0,0,0,3.6f,.1f,18,.15f,sign,true);
 }
 static int PickGroup(bool reverse){
  float best=float.MaxValue;int id=int.MaxValue;
  for(int j=0;j<2;j++){
   int k=reverse?1-j:j;
   float local=float.MaxValue;int rank=int.MaxValue;
   for(int i=0;i<2;i++){
    float cost=k==0?.15f:(i==0?.08f:.23f);
    int type=Flow.PathRank(false,k==1 && i==0);
    if(Flow.Prefer(cost,type,0,local,rank,0)){local=cost;rank=type;}
   }
   if(Flow.Prefer(local,0,k,best,0,id)){best=local;id=k;}
  }
  return id;
 }
 static void Main(){
  foreach(int side in new[]{-1,1}){
   Check(FaceRules.WanderPull(side*1.5f,0,0,0,.10f,.24f)==.10f*side,"wander gentle shift");
   Check(FaceRules.WanderPull(side*1.5f,-side,0,0,.10f,.24f)==0,"opposite input");
   Check(FaceRules.WanderPull(side*1.5f,0,-side*5,0,.10f,.24f)==0,"moving away");
   Check(FaceRules.WanderPull(side*.25f,0,0,0,.10f,.24f)==0,"centered");
   Check(FaceRules.WanderPull(side*3,0,0,0,.10f,.24f)==0,"distant");
   Check(FaceRules.WanderPull(side*1.5f,0,0,0,0,.24f)==0,"disabled");
   Check(FaceRules.WanderPull(side*1.5f,0,0,0,.10f,.03f)==.03f*side,"limited");
  }
  foreach(float hz in new[]{50f,60f,120f,165f}){
   float[] times=new float[24],amounts=new float[24];int idx=0;
   for(int i=0;i<300;i++){
    float now=i/hz;
    float left=FaceRules.RemainingPull(now,times,amounts);
    float dx=FaceRules.WanderPull(1.5f,0,0,0,.1f,left);
    Check(dx>=0 && dx<=.1f && dx<=left,"rolling cap");
    if(dx>0){times[idx]=now;amounts[idx]=dx;idx=(idx+1)%24;}
   }
  }
  Check(PickGroup(false)==0 && PickGroup(true)==0,"enemy enumeration order");
  Check(!Flow.Prefer(.03f,2,1,.2f,0,2),"diagonal fallback");
  Check(Flow.Prefer(.2f,0,1,.03f,2,2),"primary over fallback");
  Check(!Flow.Prefer(float.MaxValue,0,1,.3f,1,2),"invalid primary");
  Check(!Flow.Better(float.NaN,1,1,2) && !Flow.Better(-1,1,1,2),"bad scores");
  Check(Flow.Rank(1,true,.3799f,0,2)>.999f,"smooth release");
  Check(Flow.Rank(1,true,.01f,-1,2)==Flow.Rank(1,false,0,-1,2),"manual override");
  Check(Flow.MotionCost(1,1,0,-10,0,8)==1,"uncertain motion");
  for(int i=1;i<=50;i++){
   float d=i*.1f;
   float toward=Flow.MotionCost(1,d,1,-5,0,0);
   float away=Flow.MotionCost(1,d,1,5,0,0);
   Check(toward<away && toward>=.879f && away<=1.121f,"bounded bias");
   Check(toward==Flow.MotionCost(1,-d,1,5,0,0),"symmetry");
  }
  for(int i=0;i<380;i++)Check(Flow.Rank(1,true,i/1000f,0,1)<=Flow.Rank(1,true,(i+1)/1000f,0,1),"memory decay");
  foreach(int sign in new[]{-1,1}){
   Check(Flow.Intent(-.12f*sign,sign)==sign,"stick drift");
   Check(Flow.Intent(-.9f*sign,sign)==-sign,"reverse input");
   Check(Cost(sign*2,false,0,sign)<Cost(-sign*2,false,0,sign),"prefer front");
   Check(Cost(sign*2,true,0,-sign)<Cost(-sign*1.95f,false,0,-sign),"keep close target");
   Check(Cost(sign*2,true,-sign,sign)>Cost(-sign*2,false,-sign,sign),"switch intentionally");
   Check(Cost(sign*2,true,0,-sign,.4f)>Cost(-sign*1.95f,false,0,-sign),"expired lock");
   Check(Cost(sign*3,true,sign,sign)>Cost(-sign*1,false,sign,sign),"nearer enemy wins");
   Check(Thrust(sign*1.8f,sign)<float.MaxValue && Thrust(sign*1.8f,-sign)==float.MaxValue,"thrust side");
   Check(Thrust(sign*5,sign)==float.MaxValue,"unreachable");
   for(int i=0;i<80;i++){
    float jitter=.04f*(i%2==0?1:-1);
    Check(Cost(sign*(2+jitter),true,0,sign)<Cost(-sign*(2-jitter),false,0,sign),"crossing ranges");
    Check(FaceRules.Aim(sign,1+jitter,true,true,true,0)==0,"horizontal jitter");
    Check(FaceRules.Aim(sign,1+jitter,true,true,true,1)==1,"upward jitter");
    Check(FaceRules.Aim(sign,-1+jitter,true,true,true,2)==2,"downward jitter");
   }
  }
  Check(FaceRules.Aim(1,1.4f,true,true,true,0)==1,"break horizontal lock");
  Check(FaceRules.Aim(1,-1,false,true,false,2)!=2,"no grounded down");
  Check(FaceRules.Aim(1,-1,true,true,false,2)!=2,"no blocked down");
  Check(FaceRules.Aim(1,1.05f,true,false,true,1)==0,"vertical option");
  Check(Flow.TargetCost(4,3,0,false,0,0,2,1)<Flow.TargetCost(3.9f,3,.95f,false,0,0,1,1),"alignment");
  Check(Flow.TargetCost(5,.25f,0,false,0,0,2,1)<Flow.TargetCost(4,3,0,false,0,0,2,1),"large hitbox");
  Check(Flow.Better(1,4,1,5) && !Flow.Better(1,5,1,4),"stable tie");
  Check(!Flow.Better(float.MaxValue,1,float.MaxValue,2),"no valid hit");
  Console.WriteLine(checks+" targeting checks passed");
 }
}
