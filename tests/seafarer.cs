using System;
using UnityEngine;
namespace HarmonyLib{class AccessTools{public static System.Reflection.FieldInfo Field(Type t,string n){return t.GetField(n);}}}
class Mathf{public static float Clamp(float x,float a,float b){return Math.Min(b,Math.Max(a,x));}}
class MockFsm:Obj{
 public int sent;public string ActiveStateName="Idle";
 public void SendEvent(string message){
  if(message!="FINISHED" || ActiveStateName!="SF Downstab Antic")throw new Exception("unexpected FSM event");
  sent++;ActiveStateName="SF Downstab";
 }
}
partial class HeroController{
 public int DOWNSPIKE_REBOUND_STEPS=8,downspike_rebound_steps;
 public float attack_cooldown=.3f,attackDuration=.25f,downSpikeRecoveryTimer,DownspikeRecoveryTime=.12f;
 public bool isActiveAndEnabled=true,onGround,dead,transitioning,dashing,evading,recoiling,casting,isToolThrowing,isUsingSilkSkill,isBinding,
  downSpikeBouncing,downSpikeRecovery,downAttacking,downSpiking,downSpikeAntic,isInCancelableFSMMove,attacking;
 public MockFsm crestAttacksFSM=new MockFsm();
}
class HealthManager:Component{public int hp=15;public bool isDead;public HealthManager SendDamageTo;public Collider2D box=new Collider2D();}
enum AttackTypes{Nail,Generic}
class HitInstance{public Component Source;public bool IsHeroDamage=true,IsNailTag=true;public AttackTypes AttackType;}
partial class CombatFilter{public static HealthManager Owner(HealthManager e){return e.SendDamageTo??e;}}
class SlabTargets{public static Collider2D Box(HealthManager e){return e.box;}}
class Beast{
 public static Vector2 speed;
 public static bool IsEvading(HealthManager e){return false;}
 public static Vector3 Point(HealthManager e){return e.box.bounds.center;}
 public static Vector2 Velocity(HealthManager e){return speed;}
}
class SeaTest{
 static int total;
 static void C(bool ok){if(!ok)throw new Exception("Sea "+total);total++;}
 static void Main(){
  Seafarer.Init(new BepInEx.Logging.ManualLogSource());
  var root=new Transform();var group=new Transform{name="Seafarer",parent=root};
  var node=root.link=new Transform{name="Downstab",parent=group};
  node.transform=node;
  // Rounded local points measured on the installed Downstab, before facing reflection.
  node.poly=new PolygonCollider2D{transform=node,path=new[]{new Vector2(-.3184f,-2.6483f),new Vector2(.0107f,-3.8974f),
   new Vector2(.6776f,-2.6919f),new Vector2(1.1851f,-1.0575f),new Vector2(-.5477f,-.13865f)}};
  var h=new HeroController{transform=root,CurrentCrestID="Seafarer",DownSlashEvent="SF DOWNSTAB",DownSlashType=2};
  var e=new HealthManager{name="Test"};
  var f=h.crestAttacksFSM;
  C(Seafarer.Equipped(h));C(!SeaRules.Equipped("Hunter_v2","SF DOWNSTAB"));C(!SeaRules.Equipped("Seafarer","SF HOOK DOWN"));
  foreach(string phase in new[]{"SF Hook Down","Hook Start","Hooked","SF Downstab End","Idle","SF Downstab","Prevent Recoil"})
   C(!SeaRules.Advance(phase,true,false,0));
  foreach(float hz in new[]{50f,60f,120f})foreach(int side in new[]{-1,1}){
   Time.fixedDeltaTime=1/hz;
   foreach(float speed in new[]{-3f,0,3f}){
    Beast.speed=new Vector2(speed,0);
    foreach(float depth in new[]{1.1f,1.8f,2.6f,3.2f}){
     e.box.bounds.center=new Vector2(0,-depth);
     C(Seafarer.Score(h,e,Vector2.zero,3.6f,side,true,false)<float.MaxValue);
    }
   }
   Beast.speed=Vector2.zero;
   foreach(Vector2 pos in new[]{new Vector2(0,1),new Vector2(0,-5),new Vector2(4,-1)}){
    e.box.bounds.center=pos;C(Seafarer.Score(h,e,Vector2.zero,3.6f,side,true,false)==float.MaxValue);
   }
   e.box.bounds.center=new Vector2(0,-2);CombatFilter.blocked=true;
   C(Seafarer.Score(h,e,Vector2.zero,3.6f,side,true,false)==float.MaxValue);CombatFilter.blocked=false;
   h.downspike_rebound_steps=0;h.attack_cooldown=.3f;h.downSpikeBouncing=false;h.downSpikeRecovery=false;
   int sent=f.sent;f.ActiveStateName="SF Downstab Antic";e.hp=15;
   Seafarer.Arm(h,e,true,side,false);Seafarer.Tick(h,true);Seafarer.Tick(h,true);C(f.sent==sent+1);
   var hit=new HitInstance{Source=node};
   node.name="Downstab Tear";e.hp=10;Seafarer.Damage(hit,e,15);C(!Seafarer.Confirmed(h));
   node.name="Downstab";Seafarer.Damage(hit,e,10);C(!Seafarer.Confirmed(h));
   Seafarer.Damage(hit,e,15);C(Seafarer.Confirmed(h));C(!Seafarer.CanLink(h));
   f.ActiveStateName="Idle";h.downSpikeBouncing=h.downSpikeRecovery=true;Seafarer.Tick(h,true);
   C(h.downSpikeBouncing && h.attack_cooldown==.3f);
   h.downspike_rebound_steps=1;Time.time+=1/hz;Seafarer.Tick(h,true);
   C(Seafarer.CanLink(h) && h.attack_cooldown==0 && !h.downSpikeBouncing && !h.downSpikeRecovery);
   C(Seafarer.Score(h,new HealthManager(),Vector2.zero,3.6f,side,true,true)==float.MaxValue);
   e.isDead=true;C(!Seafarer.CanLink(h));e.isDead=false;
   Time.time+=.13f;C(!Seafarer.CanLink(h));Seafarer.Stop("test");
   f.ActiveStateName="SF Downstab Antic";Seafarer.Arm(h,e,false,side,false);Seafarer.Tick(h,false);C(f.sent==sent+1);
   f.ActiveStateName="SF Hook Down";Seafarer.Tick(h,true);C(Seafarer.Hooking(h) && !Seafarer.Watching());
   f.ActiveStateName="Idle";Seafarer.Arm(h,e,true,side,false);h.dashing=true;Seafarer.Tick(h,true);C(!Seafarer.Watching());h.dashing=false;
  }
  foreach(float hz in new[]{50f,60f,120f}){
   Time.fixedDeltaTime=1/hz;
   e.hp=1200;Seafarer.ResetLife(e);
   var hit=new HitInstance{Source=node};
   for(int i=0;i<100;i++){
    C(Seafarer.Score(h,e,Vector2.zero,3.6f,1,true,i>0)<float.MaxValue);
    Seafarer.Arm(h,e,true,1,i>0);f.ActiveStateName="SF Downstab Antic";
    h.downspike_rebound_steps=0;h.attack_cooldown=.3f;
    Seafarer.Tick(h,true);C(f.ActiveStateName=="SF Downstab");
    int before=e.hp;e.hp-=5;Seafarer.Damage(hit,e,before);
    f.ActiveStateName="Idle";h.downSpikeBouncing=h.downSpikeRecovery=true;
    Seafarer.Tick(h,true);C(!Seafarer.CanLink(h));
    Time.time+=Time.fixedDeltaTime;h.downspike_rebound_steps=1;
    Seafarer.Tick(h,true);C(Seafarer.CanLink(h) && h.attack_cooldown==0);
   }
   Seafarer.Stop("sim");
  }
  C(!SeaRules.Source("Downstab","Wanderer",true,true,true));
  C(!SeaRules.Source("Downstab","Seafarer",false,true,true));
  C(!SeaRules.Source("Downstab","Seafarer",true,false,true));
  C(!SeaRules.Source("Downstab","Seafarer",true,true,false));
  Seafarer.Arm(h,e,true,1,false);h.CurrentCrestID="Hunter_v2";Seafarer.Tick(h,true);
  C(!Seafarer.Watching() && !Seafarer.Equipped(h));
  Console.WriteLine(total+" Seafarer geometry, ownership, hook and recovery checks passed");
 }
}
