using System;
using UnityEngine;
namespace BepInEx.Logging{class ManualLogSource{public void LogInfo(string s){}public void LogWarning(string s){throw new Exception(s);}}}
namespace UnityEngine{
 class Obj{public static implicit operator bool(Obj o){return o!=null;}}
 struct Vector2{
  public static Vector2 down{get{return new Vector2(0,-1);}}
  public float x,y;public Vector2(float a,float b){x=a;y=b;}
  public static Vector2 zero{get{return new Vector2();}}
  public static Vector2 operator+(Vector2 a,Vector2 b){return new Vector2(a.x+b.x,a.y+b.y);}
  public static Vector2 operator-(Vector2 a,Vector2 b){return new Vector2(a.x-b.x,a.y-b.y);}
  public static Vector2 operator*(Vector2 a,float f){return new Vector2(a.x*f,a.y*f);}
  public static implicit operator Vector3(Vector2 v){return new Vector3{x=v.x,y=v.y};}
 }
 struct Vector3{public float x,y;public static implicit operator Vector2(Vector3 v){return new Vector2(v.x,v.y);}}
 class Component:Obj{
  public string name="Blade";public Transform transform;public PolygonCollider2D poly;
  public T GetComponent<T>() where T:class{return poly as T;}
 }
 class Transform:Component{
  public Transform parent;
  public Transform link;public float scale=1;
  public Transform Find(string path){return link;}
  public bool IsChildOf(Transform root){return true;}
  public Vector3 TransformPoint(Vector2 p){return p*scale;}
  public Vector3 InverseTransformPoint(Vector3 p){return p;}
 }
 class PolygonCollider2D:Component{
  public int pathCount=1;public Vector2 offset;public Vector2[] path;
  public Vector2[] GetPath(int index){return path;}
 }
 class Bounds{public Vector2 center,extents=new Vector2(.2f,.2f);}
 class Collider2D:Obj{
  public Bounds bounds=new Bounds();public bool enabled=true;
  public Vector2 ClosestPoint(Vector2 p){
   var b=bounds;
   return new Vector2(Math.Max(b.center.x-b.extents.x,Math.Min(b.center.x+b.extents.x,p.x)),Math.Max(b.center.y-b.extents.y,Math.Min(b.center.y+b.extents.y,p.y)));
  }
 }
 class Time{public static float time,fixedDeltaTime=.02f;public static float timeSinceLevelLoad=10;public static int frameCount=2;}
}
partial class HeroController:Component{
 public HeroController Config{get{return this;}}public HeroController cState{get{return this;}}
 public HeroController Body{get{return this;}}public HeroController playerData{get{return this;}}
 public string CurrentCrestID="Demo",DownSlashEvent;public int DownSlashType=1,prevAttackDir;
 public bool altAttack,DownspikeThrusts;public float AttackRecoveryTime=.5f,altAttackTime,DownSpikeAnticTime,DownspikeSpeed,DownSpikeTime;
 public Component normalSlash,alternateSlash,upSlash,altUpSlash,downSlash,altDownSlash,downSpike,altDownSpike;
 public Vector2 linearVelocity;
}
partial class CombatFilter{public static bool blocked;public static bool Clear(Vector2 a,Vector2 b){return !blocked;}}
class ReachTest{
 static int checks;
 static void Check(bool v){if(!v)throw new Exception("range "+checks);checks++;}
 static Transform Weapon(float x1,float x2,float y1,float y2){
  var tr=new Transform();
  tr.poly=new PolygonCollider2D{transform=tr,path=new[]{new Vector2(-x1,y1),new Vector2(-x2,y1),new Vector2(-x2,y2),new Vector2(-x1,y2)}};
  return tr;
 }
 static void Main(){
  var h=new HeroController{transform=new Transform(),normalSlash=Weapon(0,2,-.5f,.5f),alternateSlash=Weapon(0,3,-.5f,.5f),upSlash=Weapon(-1,1,0,3),downSlash=Weapon(-1,1,-2,0)};
  CrestReach.Init(new BepInEx.Logging.ManualLogSource());
  var box=new Collider2D();
  foreach(int sign in new[]{-1,1}){
   for(int i=1;i<=50;i++){
    float x=i*.1f;box.bounds.center=new Vector2(x*sign,0);
    Check(CrestReach.Get(h,0).Covers(box,Vector2.zero,Vector2.zero,sign,.025f)==(x<2.18f));
   }
   box.bounds.center=new Vector2(2.7f*sign,0);
   h.altAttack=true;h.altAttackTime=9.9f;
   Check(CrestReach.Get(h,0).Covers(box,Vector2.zero,Vector2.zero,sign,.025f));
   h.altAttackTime=9;Check(CrestReach.Get(h,0).length==2);
   h.altAttack=false;
   box.bounds.center=new Vector2(.6f*sign,1.8f);
   Check(CrestReach.Aim(h,box,new Vector3(),box.bounds.center,true,false,sign,0,false)==1);
   Check(CrestReach.Aim(h,box,new Vector3(),box.bounds.center,false,false,sign,0,false)==-1);
   box.bounds.center=new Vector2(2*sign,-3);
   Check(CrestReach.Down(CrestReach.Get(h,2),box,Vector2.zero,Vector2.zero,Vector2.zero,sign,0,20,.12f)<float.MaxValue);
   Check(CrestReach.Down(CrestReach.Get(h,2),box,Vector2.zero,Vector2.zero,Vector2.zero,-sign,0,20,.12f)==float.MaxValue);
  }
  h.downSlash=Weapon(-2,-.2f,-2,0);
  box.bounds.center=new Vector2(0,-1);box.bounds.extents=new Vector2(1,1);
  Check(CrestReach.Get(h,2).Covers(box,Vector2.zero,Vector2.zero,1,.02f));
  box.bounds.extents=new Vector2(.2f,.2f);
  h.normalSlash=Weapon(0,4,-1,1);Check(CrestReach.Get(h,0).length==4);
  h.normalSlash.poly.transform.scale=1.2f;Time.frameCount++;
  Check(Math.Abs(CrestReach.Get(h,0).length-4.8f)<.001f);
  CombatFilter.blocked=true;box.bounds.center=new Vector2(1,0);
  Check(!CrestReach.Get(h,0).Covers(box,Vector2.zero,Vector2.zero,1,.02f));
  h.DownSlashType=2;h.DownSlashEvent="WITCH DOWNSLASH";h.transform.link=Weapon(-1,1,-4,0);
  Check(CrestReach.Get(h,2).length==4);
  h.DownSlashEvent="OTHER";Check(CrestReach.Get(h,2)==null);
  Check(ReachRules.Hover(4,.5f,2)==2);
  Console.WriteLine(checks+" live-shape selection checks passed");
 }
}
