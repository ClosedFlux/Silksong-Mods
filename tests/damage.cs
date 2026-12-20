using System;
class Time{public static float time;}
class SimObject{
 public static implicit operator bool(SimObject o){return o!=null;}
 public string name;
}
class Node:SimObject{public Node parent;}
class GameObject:SimObject{public Node transform;}
class HealthManager:SimObject{public HealthManager SendDamageTo;public int hp;public bool isDead;}
class SpinFsm:SimObject{public string ActiveStateName="SpinBall Grind";}
class Hero:GameObject{public SpinFsm crestAttacksFSM=new SpinFsm();}
class Log{public void LogInfo(string info){}public void LogWarning(string info){throw new Exception(info);}}
enum AttackTypes{Nail,Generic}
class HitInstance{public GameObject Source;public bool IsHeroDamage,IsNailTag;public AttackTypes AttackType;}
class Blade{
 public static bool Watching(){return false;}
 public static bool IsTarget(HealthManager paid){return false;}
 public static void Damage(HitInstance info,HealthManager paid,int before){throw new Exception();}
}
partial class DamageTest {
 static int id,budget=64,samples,unknownBudget=16,checks;
 static bool pending=true,warned,lethal,legacyHp,legacyDirect,hpDrop,elsewhere,direct,forwarded,linkOpen,rageSource,other,external;
 static HealthManager victim;
 static Hero actor=new Hero{transform=new Node{name="hero"}};
 static float start;
 static Log logger=new Log();
 static void RememberContact(GameObject src,HealthManager hit){}
 static void C(bool value){if(!value)throw new Exception("damage test "+checks);checks++;}
 static void Run(bool via,string source,bool owned,int hpAfter,bool chosen,bool expect){
  id++;samples=0;direct=lethal=forwarded=linkOpen=rageSource=other=external=hpDrop=false;
  var root=new HealthManager{name="A",hp=336};victim=chosen?root:new HealthManager{hp=20};
  var part=via?new HealthManager{name="B",hp=1,SendDamageTo=root}:root;
  var hit=new HitInstance{Source=new GameObject{name=source,transform=new Node{name=source,parent=owned?actor.transform:null}},
   IsHeroDamage=true,IsNailTag=source!="Ball",AttackType=source=="Ball"?AttackTypes.Generic:AttackTypes.Nail};
  Snapshot state;Before(part,out state);root.hp=hpAfter;After(part,hit,state);
  C(direct==expect);C(forwarded==(via && expect));C(linkOpen==(expect && hpAfter>0));
  C(hpDrop==(chosen && hpAfter<336));C(lethal==(chosen && hpAfter<=0));
  if(via)C(part.hp==1);
 }
 static void Main(){
  foreach(bool via in new[]{false,true}){
   Run(via,"SpinSlash",true,328,true,true);
   Run(via,"SpinSlashRage",true,328,true,true);
   Run(via,"SpinSlash",true,336,true,false);
   Run(via,"SpinSlash",true,0,true,true);
   Run(via,"SpinSlash",false,328,true,false);
   Run(via,"SpinSlash",true,328,false,false);
   Run(via,"Ball",true,328,true,false);
  }
  Console.WriteLine(checks+" direct/forwarded damage checks passed");
 }
}
