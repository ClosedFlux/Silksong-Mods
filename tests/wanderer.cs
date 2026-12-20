using System;
class WanderTests {
 static int count;
 static void C(bool v){count++;if(!v)throw new Exception("Wanderer test "+count);}
 static void Main(){
  foreach(string id in new[]{"Wanderer","Reaper","Warrior","Hunter_v2","Shaman",null})
  for(int kind=0;kind<=2;kind++)C(WanderRules.Equipped(kind,id)==(kind==1 && id=="Wanderer"));
  C(WanderRules.Windup(-1,24,0)==0 && WanderRules.Windup(2,0,0)==0);
  C(WanderRules.Windup(1,24,0)>0 && WanderRules.Windup(1,24,.08f)==0 && WanderRules.Windup(10,24,0)==0);
  foreach(float hz in new[]{50f,60f,120f,165f}){
   for(int mask=0;mask<16;mask++){
    bool a=(mask&1)!=0,b=(mask&2)!=0,c=(mask&4)!=0,d=(mask&8)!=0;
    C(WanderRules.Source(a,b,c,d)==(mask==15));
    C(WanderRules.Follow(a,b,c,d,1/hz)==(mask==15));
    C(WanderRules.Finish(a,b,c,d?1:0,1/hz)==(mask==15));
   }
  }
  C(!WanderRules.Follow(true,true,true,true,.12f));
  C(!WanderRules.Finish(true,true,true,2,.45f));
  foreach(int side in new[]{1,-1}){
   C(WanderRules.Eligible(0,1,.4f,.4f,3.6f,side));
   C(WanderRules.Eligible(1.15f*side,2,.4f,.4f,3.6f,side));
   C(!WanderRules.Eligible(1.15f*side,2,.4f,.4f,3.6f,-side));
   C(!WanderRules.Eligible(1.15f*side,-1,.4f,.4f,3.6f,side));
   C(!WanderRules.Eligible(1.15f*side,4.2f,.4f,.4f,3.6f,side));
   C(!WanderRules.Eligible(4.5f*side,1,.4f,.4f,3.6f,side));
  }
  C(WanderRules.Hover(1,.4f)==1 && WanderRules.Hover(4,3)<=2.4f);
  Console.WriteLine(count+" Wanderer rule checks passed");
 }
}
