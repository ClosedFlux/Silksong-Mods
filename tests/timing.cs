using System;
using System.Reflection;
class AccessTools {public static FieldInfo Field(Type t,string n){return t.GetField(n);}}
class Time{public static float time;}
class Beast{public static bool Equipped(HeroController h){return h.beast;}}
class HeroController{
 public bool beast=true,attacking=true,onGround,dead,transitioning,isToolThrowing,isUsingSilkSkill,dashing,recoiling,isBinding,evading,nailCharging,casting,downSpikeRecovery,downSpikeBouncing,isInCancelableFSMMove;
 public HeroController cState{get{return this;}}public HeroController Config{get{return this;}}
 public static implicit operator bool(HeroController h){return h!=null;}
 public float attackDuration=.3f,attack_cooldown=.45f,AttackDuration=.3f,DownspikeRecoveryTime=.15f,downSpikeRecoveryTimer;
 public int DOWNSPIKE_REBOUND_STEPS=8,downspike_rebound_steps;
}
class HealthManager {public int hp=100;public bool isDead;public static implicit operator bool(HealthManager h){return h!=null;}}
class CombatFilter{public static HealthManager Owner(HealthManager e){return e;}}
class Test{
 static int n;
 static void C(bool ok){if(!ok)throw new Exception("failure "+n);n++;}
 static void Main(){
 foreach(float time in new[]{.15f,.24f,.3f,.42f})foreach(int factor in new[]{1,2,3,4,5}){
 var h=new HeroController{attackDuration=time};Time.time=0;BeastSpeed.Stop();var e=new HealthManager(); BeastSpeed.Arm(e);float gate=BeastSpeed.Start(h,factor);
 if(factor==1){C(gate==0 && h.attack_cooldown==.45f && h.attackDuration==time);continue;}
 C(gate>=.085f && gate<time);C(h.attackDuration==time);C(h.attack_cooldown==.45f);
 Time.time=.05f;BeastSpeed.Tick(h,true);C(h.attackDuration==time && h.attack_cooldown==.45f);
 e.hp--;BeastSpeed.Tick(h,true);C(h.attackDuration==gate);C(h.attack_cooldown==gate-.05f);
 Time.time=gate+.001f;h.downSpikeRecovery=true;h.downSpikeBouncing=true;h.downspike_rebound_steps=1;BeastSpeed.Tick(h,true);
 C(h.attack_cooldown==0 && h.downSpikeRecoveryTimer==.15f && h.downspike_rebound_steps==9);
 h.attack_cooldown=.4f;h.beast=false;BeastSpeed.Tick(h,true);C(h.attack_cooldown==.4f);
 }
 Console.WriteLine(n+" timing tests passed");
 }}
internal static class BeastTiming {
 internal static float Window(float duration,float factor){
  return Math.Min(duration,Math.Max(.085f,duration/Math.Max(1f,factor)));
 }
 internal static bool Valid(bool enabled,bool warrior,bool airborne,bool interrupted,float elapsed){
  return enabled && warrior && airborne && !interrupted && elapsed>=0 && elapsed<.65f;
 }
}
internal static class BeastSpeed {
 static readonly FieldInfo duration=AccessTools.Field(typeof(HeroController),"attackDuration");
 static readonly FieldInfo cooldown=AccessTools.Field(typeof(HeroController),"attack_cooldown");
 static readonly FieldInfo recovery=AccessTools.Field(typeof(HeroController),"downSpikeRecoveryTimer");
 static readonly FieldInfo steps=AccessTools.Field(typeof(HeroController),"downspike_rebound_steps");
 static readonly FieldInfo limit=AccessTools.Field(typeof(HeroController),"DOWNSPIKE_REBOUND_STEPS");
 static HeroController actor;
 static float began;
 static float gate;
 static HealthManager victim;
 static int hpBefore;
 static bool confirmed;
 internal static void Arm(HealthManager e){
  victim=e?CombatFilter.Owner(e):null;
  hpBefore=victim?victim.hp:0;confirmed=false;
 }
 internal static bool Available(){return duration!=null && cooldown!=null && recovery!=null && steps!=null && limit!=null;}
 internal static void Stop(){actor=null;}
 internal static float Start(HeroController h,float multiplier){
  if(!Available() || multiplier<=1 || !h || h.cState.onGround)return 0;
  actor=h;began=Time.time;
  float original=h.cState.attacking?(float)duration.GetValue(h):h.Config.AttackDuration;
  gate=BeastTiming.Window(Math.Max(.085f,original),multiplier);

  Tick(h,true);
  return gate;
 }
 internal static void Tick(HeroController h,bool enabled){
  if(!actor)return;
  if(!h || h!=actor || h.cState==null){Stop();return;}
  var s=h.cState;
  float age=Time.time-began;
  if(!BeastTiming.Valid(enabled,Beast.Equipped(h),!s.onGround,s.dead || s.transitioning || s.isToolThrowing || s.isUsingSilkSkill || s.dashing || s.recoiling || s.isBinding || s.evading || s.nailCharging || s.casting,age)){Stop();return;}
  if(!confirmed){
   if(!victim || hpBefore<=0 || (victim.hp>=hpBefore && !victim.isDead))return;
   confirmed=true;
   if(s.attacking && (float)duration.GetValue(h)>gate)duration.SetValue(h,gate);
  }
  float left=Math.Max(0f,gate-age);
  if((float)cooldown.GetValue(h)>left)cooldown.SetValue(h,left);
  if(s.downSpikeRecovery)recovery.SetValue(h,h.Config.DownspikeRecoveryTime);
  if(s.downSpikeBouncing && (int)steps.GetValue(h)>0)steps.SetValue(h,(int)limit.GetValue(h)+1);
  if(age>gate && !s.attacking && !s.isInCancelableFSMMove && !s.downSpikeBouncing && !s.downSpikeRecovery && age>gate+.06f)Stop();
 }
}
