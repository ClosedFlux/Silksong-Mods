using System;
using System.Reflection;
namespace HarmonyLib{class AccessTools{public static FieldInfo Field(Type t,string n){return t.GetField(n);}}}
namespace UnityEngine{static class Time{public static float time;}}
class HeroController{
 public static implicit operator bool(HeroController h){return h!=null;}
 public HeroController cState{get{return this;}}public HeroController Config{get{return this;}}public HeroController playerData{get{return this;}}
 public string CurrentCrestID;
 public float downSpikeTimer,downSpikeRecoveryTimer,attack_cooldown=.3f,DownSpikeAnticTime=.1f,DownspikeRecoveryTime=.15f;
 public int downspike_rebound_steps,DOWNSPIKE_REBOUND_STEPS=8;
 public bool onGround,dead,transitioning,dashing,evading,recoiling,isBinding,isUsingSilkSkill,isToolThrowing,casting,downSpikeAntic,downSpikeBouncing,downSpiking,isInCancelableFSMMove,downSpikeRecovery;
}
class Beast{public static bool Equipped(HeroController h){return h.CurrentCrestID=="Warrior";}}
class PaceTest{
 static int count;
 static void C(bool b){if(!b)throw new Exception("pace "+count);count++;}
 static void Main(){
 foreach(string name in new[]{"Hunter_v2","Wanderer","Reaper","Warrior","Toolmaster","Shaman","Witch","Cloakless","Seafarer"})
 foreach(int factor in new[]{1,2,3,5,8,10}){
  UnityEngine.Time.time=0;
  var h=new HeroController{CurrentCrestID=name,downSpikeAntic=true};
  bool standard=name!="Wanderer" && name!="Reaper" && name!="Warrior" && name!="Seafarer";
  AutoPace.Begin(h,factor,standard);AutoPace.Tick(h,factor);
  bool active=factor>1 && name!="Warrior";
  C(AutoPace.Ready(h,factor)!=active);
  C(Math.Abs(h.downSpikeTimer-(standard?.1f*(1-1f/factor):0))<.0001f);
  h.downSpikeAntic=false;h.downSpikeBouncing=true;h.downSpikeRecovery=true;
  AutoPace.Tick(h,factor);C(h.downSpikeBouncing && h.attack_cooldown==.3f);
  UnityEngine.Time.time=.15f/factor;h.downspike_rebound_steps=1;AutoPace.Tick(h,factor);
  C(AutoPace.Ready(h,factor));C(h.downSpikeBouncing!= (standard && active));
  C((h.attack_cooldown==0)==(standard && active));
  AutoPace.Begin(h,factor,standard);h.dashing=true;C(AutoPace.Ready(h,factor));
  h.dashing=false;AutoPace.Begin(h,factor,standard);h.CurrentCrestID="other";C(AutoPace.Ready(h,factor));
  AutoPace.Begin(h,factor,standard);AutoPace.Stop();C(AutoPace.Ready(h,factor));
 }
 Console.WriteLine(count+" global pace checks passed");
 }}
