using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using BepInEx.Logging;

internal static class SlabRules {
 internal static bool Match(string name){
  if(String.IsNullOrEmpty(name))return false;
  int cut=name.LastIndexOf('(');
  if(cut>=0){
   string suffix=name.Substring(cut);
   if(suffix!="(Clone)" && !(suffix.EndsWith(")") && Numeric(suffix)))return false;
   name=name.Substring(0,cut).TrimEnd();
   if(name.EndsWith("(Clone)",StringComparison.Ordinal))name=name.Substring(0,name.Length-7).TrimEnd();
  }
  return name=="Slab Fly Mid" || name=="Slab Fly Large" || name=="Slab Fly Large Sleeping";
 }
 static bool Numeric(string suffix){
  if(suffix.Length<3)return false;
  for(int i=1;i<suffix.Length-1;i++)if(suffix[i]<'0' || suffix[i]>'9')return false;
  return true;
 }
 internal static bool Part(string name,int layer){
  if(layer!=11)return false;
  switch(name){
   case "Idle Collider":case "Fly Collider":case "Run Collider":
   case "Spit Collider":case "SpitAntic Collider":case "Slash Collider":
   case "Head Collider":case "Grab Collider":return true;
   default:return false;
  }
 }
 internal static bool Rising(float center,float bottom,float vy){
  return vy>0 && center>.45f && center<=3.4f && bottom<=1.6f;
 }
}
internal static class SlabTargets {
 sealed class Parts {
  internal bool special,glob;
  internal Collider2D[] boxes;
  internal string last;
  internal Parts(HealthManager e){
   string name=e.name;
   glob=name.StartsWith("Slab Fly Glob",StringComparison.Ordinal);
   special=SlabRules.Match(name);
   if(!special)return;
   var list=new System.Collections.Generic.List<Collider2D>();
   foreach(var box in e.GetComponentsInChildren<Collider2D>(true)){
    if(!box || box.gameObject.layer!=11)continue;
    if(box.gameObject!=e.gameObject && !SlabRules.Part(box.name,box.gameObject.layer))continue;
    if(box.GetComponentInParent<HealthManager>()==e)list.Add(box);
   }
   boxes=list.ToArray();
  }
 }
 static readonly ConditionalWeakTable<HealthManager,Parts> cache=new ConditionalWeakTable<HealthManager,Parts>();
 static Parts Create(HealthManager e){return new Parts(e);}
 static Parts Get(HealthManager e){Parts p;return cache.TryGetValue(e,out p)?p:cache.GetValue(e,Create);}
 static ManualLogSource log;
 static int budget=32;
 internal static void Init(ManualLogSource l){log=l;log.LogInfo("Slab fly targeting v1 ready");}
 internal static void Reset(HealthManager e){cache.Remove(e);}
 internal static bool Projectile(HealthManager e){return e && Get(e).glob;}
 internal static bool Special(HealthManager e){return e && Get(e).special;}
 internal static Collider2D Box(HealthManager e){
  if(!e)return null;
  var parts=Get(e);
  if(parts.glob)return null;
  if(!parts.special)return e.GetComponent<Collider2D>();
  var hero=HeroController.instance;
  if(!hero)return null;
  Vector3 pos=((Component)hero).transform.position;
  Collider2D chosen=null;
  float best=float.MaxValue;
  foreach(var c in parts.boxes){
   if(!c || !c.enabled || !c.gameObject.activeInHierarchy || c.gameObject.layer!=11 ||
      (c.attachedRigidbody && !c.attachedRigidbody.simulated))continue;
   var b=c.bounds;
   if(b.size.x<.01f || b.size.y<.01f)continue;
   Vector2 edge=c.ClosestPoint(pos);
   float score=(edge-(Vector2)pos).sqrMagnitude+.025f*(b.center-pos).sqrMagnitude;
   if(score>=best || !CombatFilter.Clear(pos,b.center) || !CombatFilter.Clear(pos,edge))continue;
   chosen=c;best=score;
  }
  if(budget>0 && log!=null && (chosen || parts.last!=null)){
   string part=chosen?chosen.name:"none";
   if(part!=parts.last){parts.last=part;budget--;log.LogInfo("SlabBody enemy="+e.name+" part="+part);}
  }
  return chosen;
 }
 internal static Vector3 Point(HealthManager e){
  if(Special(e)){var c=Box(e);if(c)return c.bounds.center;}
  return e.TargetPoint;
 }
}
