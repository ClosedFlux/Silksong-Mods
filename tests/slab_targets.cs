using System;
using UnityEngine;
namespace BepInEx.Logging{class ManualLogSource{public void LogInfo(string text){}}}
namespace UnityEngine{
 class Obj{public static implicit operator bool(Obj o){return o!=null;}}
 class GameObject:Obj{public bool activeInHierarchy=true;public int layer=11;}
 struct Vector2{
  public float x,y;
  public float sqrMagnitude{get{return x*x+y*y;}}
  public static Vector2 operator-(Vector2 a,Vector2 b){return new Vector2{x=a.x-b.x,y=a.y-b.y};}
  public static implicit operator Vector3(Vector2 a){return new Vector3{x=a.x,y=a.y};}
 }
 struct Vector3{
  public float x,y;
  public float sqrMagnitude{get{return x*x+y*y;}}
  public static Vector3 operator-(Vector3 a,Vector3 b){return new Vector3{x=a.x-b.x,y=a.y-b.y};}
  public static implicit operator Vector2(Vector3 a){return new Vector2{x=a.x,y=a.y};}
 }
 class Transform{public Vector3 position;}
 class Component:Obj{public Transform transform=new Transform();public string name;public GameObject gameObject=new GameObject();}
 class Bounds{public Vector3 center,size=new Vector3{x=1,y=1};}
 class Rigidbody2D:Obj{public bool simulated=true;}
 class Collider2D:Component{
  public Bounds bounds=new Bounds();public bool enabled=true;
  public Rigidbody2D attachedRigidbody=new Rigidbody2D();public HealthManager owner;
  public T GetComponentInParent<T>() where T:class{return owner as T;}
  public Vector2 ClosestPoint(Vector3 p){return bounds.center;}
 }
}
class HeroController:Component{public static HeroController instance=new HeroController();}
class CombatFilter{public static bool Clear(Vector3 a,Vector3 b){return b.x>=0;}}
class HealthManager:Component{
 public Collider2D[] boxes;public Vector3 TargetPoint=new Vector3{x=9};
 public T[] GetComponentsInChildren<T>(bool all) where T:class{return boxes as T[];}
 public T GetComponent<T>() where T:class{return boxes[0] as T;}
}
class Test{
 static int n;
 static void C(bool ok){n++;if(!ok)throw new Exception("Slab test "+n);}
 static Collider2D Box(HealthManager e,string name,float x){
  var b=new Collider2D{name=name,owner=e};b.bounds.center=new Vector3{x=x};return b;
 }
 static void Main(){
  foreach(string suffix in new[]{""," (1)","(Clone)","(Clone) (2)"}){
   foreach(string species in new[]{"Slab Fly Mid","Slab Fly Large","Slab Fly Large Sleeping"}){
    var e=new HealthManager{name=species+suffix};C(SlabRules.Match(e.name));
    var root=Box(e,e.name,3);root.gameObject=e.gameObject;root.enabled=false;
    var head=Box(e,"Head Collider",1);var body=Box(e,"Idle Collider",2);
    var spit=Box(e,"Spit Collider",.8f);spit.gameObject.activeInHierarchy=false;
    e.boxes=new[]{root,body,head,spit,Box(e,"Body Damager",.2f),Box(e,"Spit Range",.3f),
     Box(e,"Slash 1",.4f),Box(e,"Terrain Collider",.5f),Box(new HealthManager(),"Head Collider",.1f)};
    C(SlabTargets.Box(e)==head);head.enabled=false;C(SlabTargets.Box(e)==body);
    spit.gameObject.activeInHierarchy=true;C(SlabTargets.Box(e)==spit);
    spit.enabled=false;body.attachedRigidbody.simulated=false;C(!SlabTargets.Box(e));
    root.enabled=true;C(SlabTargets.Box(e)==root);head.enabled=true;
    head.bounds.center=new Vector3{x=-.1f};C(SlabTargets.Box(e)==root);
    root.enabled=false;C(!SlabTargets.Box(e));
    SlabTargets.Reset(e);e.name="Slab Fly Glob(Clone)";C(SlabTargets.Projectile(e) && !SlabTargets.Box(e));
    SlabTargets.Reset(e);e.name="Other";C(SlabTargets.Box(e)==root && SlabTargets.Point(e).x==9);
   }
  }
  foreach(string part in new[]{"Fly Collider","SpitAntic Collider","Slash Collider","Run Collider","Grab Collider"}){
   C(SlabRules.Part(part,11));C(!SlabRules.Part(part,22));
  }
  foreach(string invalid in new[]{"Slab Fly Glob","Slab Fly Small","Slab Fly Large Projectile","Corpse Slab Fly Mid","Slab Fly Mid (fake)"})C(!SlabRules.Match(invalid));
  C(SlabRules.Rising(2,1,5));C(!SlabRules.Rising(2,1,-1));C(!SlabRules.Rising(5,3,1));
  Console.WriteLine(n+" Slab fly checks passed");
 }
}
