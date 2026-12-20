using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BepInEx.Logging;

internal static class SeaRules {
 internal const string Antic="SF Downstab Antic", Strike="SF Downstab";
 internal static bool Equipped(string crest,string action){
  return crest=="Seafarer" && action=="SF DOWNSTAB";
 }
 internal static bool Hook(string state){
  return state!=null && (state.StartsWith("SF Hook",StringComparison.Ordinal) ||
   state.StartsWith("Hook",StringComparison.Ordinal) || state=="Snap To Box?");
 }
 internal static bool Active(string state){
  return Hook(state) || state==Antic || state==Strike || state=="SF Downstab End";
 }
 internal static bool Advance(string state,bool fast,bool sent,float age){
  return fast && !sent && state==Antic && age>=0 && age<=.12f;
 }
 internal static bool Eligible(float x,float depth,float w,float height,float range,float width){
  return depth>=.38f && depth-height<=range && Math.Abs(x)<=w+width+1.2f;
 }
 internal static bool Recover(bool fast,bool hit,bool bounce,int steps,bool busy,float age){
  return fast && hit && bounce && steps>=1 && !busy && age>=0 && age<.45f;
 }
 internal static bool Link(bool fast,bool hit,bool recovered,bool alive,float elapsed){
  return fast && hit && recovered && alive && elapsed>=0 && elapsed<.12f;
 }
 internal static bool Source(string node,string parent,bool owned,bool hero,bool nail){
  return owned && hero && nail && node=="Downstab" && parent=="Seafarer";
 }
}

internal static class Seafarer {
 static readonly FieldInfo cooldown=AccessTools.Field(typeof(HeroController),"attack_cooldown");
 static readonly FieldInfo recovery=AccessTools.Field(typeof(HeroController),"downSpikeRecoveryTimer");
 static readonly FieldInfo steps=AccessTools.Field(typeof(HeroController),"downspike_rebound_steps");
 static readonly FieldInfo limit=AccessTools.Field(typeof(HeroController),"DOWNSPIKE_REBOUND_STEPS");
 static readonly FieldInfo duration=AccessTools.Field(typeof(HeroController),"attackDuration");
 static ManualLogSource log;
 static HeroController actor;
 static HealthManager target,previous;
 static int id,prevId,budget=20;
 static float began,lastHit,hold;
 static bool fast,hit,advanced,recovered,early,warned;
 internal static void Init(ManualLogSource logger){log=logger;log.LogInfo("Seafarer Downstab v1 ready");}
 internal static bool Equipped(HeroController h){
  return h && h.playerData!=null && h.Config && SeaRules.Equipped(h.playerData.CurrentCrestID,h.Config.DownSlashEvent);
 }
 static string Phase(HeroController h){return h && h.crestAttacksFSM?h.crestAttacksFSM.ActiveStateName:"";}
 internal static bool Hooking(HeroController h){return Equipped(h) && SeaRules.Hook(Phase(h));}
 internal static bool Active(HeroController h){return Equipped(h) && SeaRules.Active(Phase(h));}
 internal static bool Watching(){return actor && target && !hit && Time.time-began<.55f;}
 internal static bool IsTarget(HealthManager e){return target && target==e;}
 internal static bool Same(HealthManager e){return target && e && CombatFilter.Owner(e)==target;}
 internal static bool Confirmed(HeroController h){return actor && actor==h && fast && hit && target && !target.isDead && target.hp>0;}
 internal static bool CanLink(HeroController h){
  return Confirmed(h) && Time.time>=hold && SeaRules.Link(fast,hit,recovered,true,Time.time-lastHit);
 }
 internal static void ResetLife(HealthManager e){if(previous==e)previous=null;if(target==e)Stop("respawn");}
 internal static float Hover(HeroController h,float reach,float height){
  var shape=CrestReach.Get(h,2);
  return ReachRules.Hover(shape==null?3.5f:shape.length,height,reach);
 }
 internal static float Score(HeroController h,HealthManager e,Vector3 pos,float range,int side,bool quick,bool link){
  if(Active(h) || (link && (!quick || !CanLink(h) || !Same(e))))return float.MaxValue;
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled || Beast.IsEvading(e) || Beast.IsEvading(e.SendDamageTo))return float.MaxValue;
  var b=box.bounds;var d=b.center-pos;
  var shape=CrestReach.Get(h,2);
  if(!SeaRules.Eligible(d.x,-d.y,b.extents.x,b.extents.y,range,shape==null?.6f:shape.width))return float.MaxValue;
  var ev=Beast.Velocity(e);var v=h.Body.linearVelocity;
  float delay=quick?0:.055f;
  float step=Mathf.Clamp(Time.fixedDeltaTime,.008f,.025f);
  // The launch action sets Y to -26. Check the blade at entry and
  // during descent, keeping at least two adjacent contact samples.
  int run=0;
  for(int i=0;i<=6;i++){
   float t=step*i*.5f;
   var origin=(Vector2)pos+v*delay+new Vector2(v.x*t,-26f*t);
   if(!CombatFilter.Clear(pos,origin))break;
   var lead=ev*(delay+t);
   bool ok;
   if(shape!=null){
    float inset=link?.14f:.09f;
    ok=shape.Covers(box,origin,lead,side,inset) && shape.Covers(box,origin,lead*.65f,side,inset);
   }else{
    if(link)return float.MaxValue;
    var p=box.ClosestPoint(origin+Vector2.down*1.95f-lead)+lead;
    ok=Math.Abs(p.x-origin.x)<.30f && origin.y-p.y>.65f && origin.y-p.y<2.75f && CombatFilter.Clear(origin,p);
   }
   if(!ok){run=0;continue;}
   if(++run>=2)return t+.035f*Math.Abs(d.x+.22f*side)+.014f*Math.Abs(d.y+1.9f);
  }
  return float.MaxValue;
 }
 internal static void Arm(HeroController h,HealthManager e,bool quick,int side,bool follow){
  Stop("next");actor=h;target=CombatFilter.Owner(e);began=Time.time;id++;fast=quick;early=follow;
  hit=advanced=recovered=false;
  log.LogInfo("SeaStart id="+id+" fast="+fast+" early="+early+" side="+side+" target="+(target?target.name:"-"));
 }
 internal static void Damage(HitInstance info,HealthManager paid,int before){
  if(!Watching() || !IsTarget(paid) || before<=0 || paid.hp>=before)return;
  var src=info.Source;var node=src?src.transform:null;
  bool owned=false;string part=null,parent=null;
  for(int i=0;i<10 && node;i++,node=node.parent){
   if(node==((Component)actor).transform){owned=true;break;}
   if(node.name=="Downstab" && node.parent){part=node.name;parent=node.parent.name;}
  }
  hit=SeaRules.Source(part,parent,owned,info.IsHeroDamage,info.IsNailTag || info.AttackType==AttackTypes.Nail);
  if(budget>0){budget--;log.LogInfo("SeaTrace id="+id+" source="+(src?src.name:"-")+" state="+Phase(actor)+" direct="+hit);}
  if(!hit)return;
  int gap=previous && previous==paid && prevId==id-1?(int)Math.Round((Time.time-lastHit)*1000):-1;
  prevId=id;previous=paid;lastHit=Time.time;
  log.LogInfo("SeaHit id="+id+" delay_ms="+(int)Math.Round((lastHit-began)*1000)+" direct_ms="+gap+" dead="+(paid.hp<=0 || paid.isDead)+" hp="+before+"->"+paid.hp);
 }
 internal static void Stop(string reason){
  if(object.ReferenceEquals(actor,null))return;
  if(early && !hit)hold=Time.time+.6f;
  log.LogInfo("SeaEnd id="+id+" direct="+hit+" accelerated="+advanced+" recovered="+recovered+" reason="+reason);
  actor=null;target=null;
 }
 internal static void Tick(HeroController h,bool quick){
  if(object.ReferenceEquals(actor,null))return;
  if(!h || h!=actor || !Equipped(h) || !h.isActiveAndEnabled){Stop("change");return;}
  var s=h.cState;float age=Time.time-began;
  if(age<0 || age>=.55f || s==null || s.onGround || s.dead || s.transitioning || s.dashing || s.evading ||
    s.recoiling || s.casting || s.isToolThrowing || s.isUsingSilkSkill || s.isBinding){Stop("exit");return;}
  if(!quick)fast=false;
  string phase=Phase(h);
  if(SeaRules.Hook(phase)){Stop("hook");return;}
  if(!fast || recovered)return;
  try{
   if(SeaRules.Advance(phase,fast,advanced,age)){
    advanced=true;h.crestAttacksFSM.SendEvent("FINISHED");
    if(id<=8)log.LogInfo("SeaLaunch id="+id+" state="+Phase(h));
    return;
   }
   if(!hit || !s.downSpikeBouncing || s.downAttacking || s.downSpiking || s.downSpikeAntic ||
      s.isInCancelableFSMMove || SeaRules.Active(phase) || steps==null || limit==null || cooldown==null || recovery==null)return;
   if(s.attacking && duration!=null && (float)duration.GetValue(h)>.001f)duration.SetValue(h,.001f);
   if(s.downSpikeRecovery)recovery.SetValue(h,h.Config.DownspikeRecoveryTime);
   if(!SeaRules.Recover(fast,hit,s.downSpikeBouncing,(int)steps.GetValue(h),s.attacking,age))return;
   if((float)cooldown.GetValue(h)>0)cooldown.SetValue(h,0f);
   steps.SetValue(h,(int)limit.GetValue(h)+1);s.downSpikeBouncing=false;s.downSpikeRecovery=false;
   recovered=true;
  }catch(Exception ex){if(!warned){warned=true;log.LogWarning("Seafarer fallback: "+ex.Message);}Stop("fallback");}
 }
}
