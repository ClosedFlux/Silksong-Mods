using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BepInEx.Logging;

// Compiled into each plugin. No dependency on the other plugin or shared runtime DLL.
internal static class ScytheRules {
 internal const string Antic="Rpr Downslash Antic", Swing="Rpr Downslash";
 internal static bool Equipped(int kind,string action){
  return kind==2 && action=="RPR DOWNSLASH";
 }
 internal static bool Active(string phase){
  return phase!=null && phase.StartsWith("Rpr Downslash",StringComparison.Ordinal);
 }
 internal static bool Skip(string phase,bool fast,bool sent,float age){
  return fast && !sent && phase==Antic && age>=0 && age<=.12f;
 }
 internal static bool Recover(bool fast,bool hit,bool bounce,int steps,bool busy,float age){
  return fast && hit && bounce && steps>0 && !busy && age>=0 && age<.55f;
 }
 internal static bool MayClose(bool fast,bool direct,bool bouncing,bool busy,bool closed,float sinceHit){
  return fast && direct && bouncing && !busy && !closed && sinceHit>=0 && sinceHit<.12f;
 }
 internal static bool Link(bool fast,bool direct,bool recovered,bool alive,float sinceHit){
  return fast && direct && recovered && alive && sinceHit>=0 && sinceHit<.12f;
 }
 internal static bool InTime(float sinceHit,float eta,float dt){
  return sinceHit>=0 && eta>=0 && dt>0 && dt<=.034f && sinceHit+eta+dt<=.1201f;
 }
 internal const float Multiplier=1.4f;
 internal static bool Sprint(bool rapid,bool early,float forward,float down,float dt,float age){
  return rapid && !early && age>=0 && age<.04f && dt>=.005f && dt<=.021f &&
   Math.Abs(forward-30)<.01f && Math.Abs(down-30)<.01f;
 }
 internal static bool Target(float x,float depth,float w,float h,float reach,int side){
  if(depth<.42f || depth-h>reach || x*side < -Math.Max(.32f,w*.6f))return false;
  if(depth<.75f && Math.Abs(x)>w+1.2f)return false;
  return Math.Abs(x)-w<=4.5f && depth-h<=5.25f;
 }
 internal static float Rank(float time,float x,float depth,int margins){
  // Prefer a central cut over a rim contact when their ETA is similar.
  return time*6f+.03f*Math.Abs(x)+.02f*Math.Abs(depth-1.55f)+.024f*(2-margins);
 }
 // Odd-even polygon test with clearance from every edge.
 internal static bool Inside(float[] xs,float[] ys,float x,float y,float inset){
  if(xs==null || ys==null || xs.Length<3 || xs.Length!=ys.Length)return false;
  bool inside=false;
  for(int i=0,j=xs.Length-1;i<xs.Length;j=i++){
   float dx=xs[i]-xs[j],dy=ys[i]-ys[j],len=dx*dx+dy*dy;
   if(len<.000001f)continue;
   float t=Math.Max(0,Math.Min(1,((x-xs[j])*dx+(y-ys[j])*dy)/len));
   float ex=x-xs[j]-dx*t,ey=y-ys[j]-dy*t;
   if(ex*ex+ey*ey<inset*inset)return false;
   if((ys[i]>y)!=(ys[j]>y) && x<xs[j]+(y-ys[j])*dx/dy)inside=!inside;
  }
  return inside;
 }
 internal static bool Source(bool blade,bool owned,bool hero,bool nail){
  return owned && hero && nail && blade;
 }
 internal static float Hover(float reach,float halfHeight){
  return Math.Min(reach,Math.Min(2.6f,1.65f+Math.Min(.95f,halfHeight*.65f)));
 }
}

internal static class Reaper {
 static readonly FieldInfo duration=AccessTools.Field(typeof(HeroController),"attackDuration");
 static readonly FieldInfo cooldown=AccessTools.Field(typeof(HeroController),"attack_cooldown");
 static readonly FieldInfo recovery=AccessTools.Field(typeof(HeroController),"downSpikeRecoveryTimer");
 static readonly FieldInfo steps=AccessTools.Field(typeof(HeroController),"downspike_rebound_steps");
 static readonly FieldInfo limit=AccessTools.Field(typeof(HeroController),"DOWNSPIKE_REBOUND_STEPS");
 static HeroController cached,actor;
 static HealthManager target,previous;
 static PolygonCollider2D shape;
 static float[] xs,ys;
 static float forward,down,started,previousHit;
 static int id,lastHitId,traceBudget=20;
 static bool sent,hit,fast,logged,shortened,warned,earlyAttempt;
 static float holdUntil,retiredAt,boostHold;
 static bool boost,applied;
 static HutongGames.PlayMaker.Actions.SetVelocityByScale launch;
 static bool retired,needsStep;
 // The same NailSlash object is reused by each scythe attack. End the
 // previous hit list through its owner before starting the next animation.
 static void CloseSwing(HeroController h){
  var s=h.cState;
  bool busy=s.downAttacking || s.downSpiking || s.downSpikeAntic || s.isInCancelableFSMMove || Active(h);
  if(!ScytheRules.MayClose(fast,hit,s.downSpikeBouncing,busy,retired,Time.time-previousHit) || !shape)return;
  var slash=shape.GetComponent<NailSlash>();
  if(!slash || slash.animName!="v3 Down Slash Effect")return;
  var animator=shape.GetComponent<tk2dSpriteAnimator>();
  bool playing=animator && animator.IsPlaying(slash.animName);
  bool active=slash.IsDamagerActive || shape.enabled || (slash.EnemyDamager && slash.EnemyDamager.DidHitEnemy);
  retired=true;
  if(active)slash.CancelAttack();
  if(playing)animator.Stop();
  needsStep=active || playing;
  retiredAt=Time.fixedTime;
  if(id<=20)log.LogInfo("ScytheRearm id="+id+" active="+active+" playing="+playing+" enabled="+shape.enabled);
 }
 internal static bool Ready(HeroController h){
  return !actor || actor!=h || !needsStep || (Time.fixedTime>retiredAt && (!shape || !shape.enabled));
 }
 static ManualLogSource log;
 internal static void Init(ManualLogSource source){
  log=source;log.LogInfo("Reaper scythe v3 ready");
 }
 internal static bool Equipped(HeroController h){
  return h && h.Config && ScytheRules.Equipped((int)h.Config.DownSlashType,h.Config.DownSlashEvent);
 }
 static string Phase(HeroController h){return h && h.crestAttacksFSM?h.crestAttacksFSM.ActiveStateName:"";}
 internal static bool Active(HeroController h){return Equipped(h) && ScytheRules.Active(Phase(h));}
 static void Warn(Exception e){
  if(!warned){warned=true;log.LogWarning("Reaper fallback: "+e.Message);}
 }
 static void Load(HeroController h){
  if(cached==h && shape && xs!=null)return;
  if(cached==h && Time.frameCount%60!=0)return;
  cached=h;xs=ys=null;shape=null;launch=null;forward=down=0;
  try{
   var root=((Component)h).transform;
   var fsm=h.crestAttacksFSM;
   var slot=fsm?fsm.FsmVariables.FindFsmGameObject("Rpr DownSlash"):null;
   var blade=slot!=null && slot.Value?slot.Value.transform:root.Find("Attacks/Scythe/DownSlash New");
   if(blade && blade.IsChildOf(root))shape=blade.GetComponent<PolygonCollider2D>();
   var state=fsm?fsm.Fsm.GetState(ScytheRules.Swing):null;
   if(state!=null)foreach(var action in state.Actions){
    var speed=action as HutongGames.PlayMaker.Actions.SetVelocityByScale;
    if(speed==null || !speed.Enabled)continue;
    launch=speed;
    if(speed.speed!=null && !speed.speed.IsNone)forward=Mathf.Clamp(-speed.speed.Value,0,38);
    if(speed.ySpeed!=null && !speed.ySpeed.IsNone)down=Mathf.Clamp(-speed.ySpeed.Value,0,38);
   }
   if(shape && shape.pathCount==1){
    var points=shape.GetPath(0);
    if(points.Length>=3 && points.Length<=128){
     var x=new float[points.Length];var y=new float[points.Length];
     for(int i=0;i<points.Length;i++){
      var p=root.InverseTransformPoint(blade.TransformPoint(points[i]+shape.offset));
      x[i]=-p.x;y[i]=-p.y;
     }
     xs=x;ys=y;
    }
   }
   if(!logged){logged=true;log.LogInfo("Reaper geometry vertices="+(xs==null?0:xs.Length)+" forward="+forward+" down="+down);}
  }catch(Exception e){Warn(e);}
 }
 static bool Contains(float x,float depth){
  if(xs!=null)return ScytheRules.Inside(xs,ys,x,depth,.13f);
  // Conservative fallback for another build or a missing attack prefab.
  return depth>.24f && depth<2.4f && Math.Abs(x)<1.12f;
 }
 internal static float Score(HeroController h,HealthManager e,Vector3 pos,float reach,int side,bool rapid,bool early=false){
  if(early && (!rapid || !CanLink(h) || !Same(e)))return float.MaxValue;
  if(!Ready(h))return float.MaxValue;
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled || Beast.IsEvading(e) || Beast.IsEvading(e.SendDamageTo))return float.MaxValue;
  var b=box.bounds;var d=b.center-pos;
  if(!ScytheRules.Target(d.x,-d.y,b.extents.x,b.extents.y,reach,side))return float.MaxValue;
  Load(h);
  if(early && (xs==null || !shape))return float.MaxValue;
  var ev=Beast.Velocity(e);
  var v=h.Body.linearVelocity;
  float delay=rapid?0:Mathf.Clamp(h.Config.DownSpikeAnticTime,.04f,.14f);
  float drift=Mathf.Clamp(v.x*delay*.45f,-.48f,.48f);
  float dt=Mathf.Clamp(Time.fixedDeltaTime,.008f,.025f);
  // Check both normal travel and partial braking; do not change velocity.
  for(int i=0;i<=3;i++){
   float t=i*dt;
   if(early && (i>1 || !ScytheRules.InTime(Time.time-previousHit,t,Time.fixedDeltaTime)))break;
   bool ok=true;int margins=0;
   for(int j=0;j<2 && ok;j++){
    float u=t+j*dt*.5f,scale=j==0?1f:.75f;
    Vector2 origin=(Vector2)pos+new Vector2(drift+side*forward*u*scale,-down*u*scale);
    Vector2 aim=origin+new Vector2(side*.35f,-1.42f);
    Vector2 lead=ev*((delay+u)*scale);
    var contact=box.ClosestPoint(aim-lead)+lead;
    var local=contact-origin;
    if(!Contains(local.x*side,-local.y) || !CombatFilter.Clear(pos,origin) ||
       !CombatFilter.Clear(origin,contact))ok=false;
    else if(xs==null || ScytheRules.Inside(xs,ys,local.x*side,-local.y,.32f))margins++;
   }
   // An early request must also remain inside the blade one tick later,
   // both at full speed and if the target brakes during the rebound.
   if(ok && early){
    float u=t+dt;
    for(int k=0;k<2 && ok;k++){
     float scale=k==0?1f:.65f;
     Vector2 at=(Vector2)pos+new Vector2(side*forward*u*scale,-down*u*scale);
     Vector2 lead=ev*(u*(k==0?1f:.45f));
     Vector2 contact=box.ClosestPoint(at+new Vector2(side*.35f,-1.42f)-lead)+lead;
     Vector2 local=contact-at;
     ok=ScytheRules.Inside(xs,ys,local.x*side,-local.y,.21f)
        && CombatFilter.Clear(pos,at) && CombatFilter.Clear(at,contact);
    }
   }
   if(ok)return ScytheRules.Rank(t,d.x,-d.y,margins);
  }
  return float.MaxValue;
 }
 internal static bool Confirmed(HeroController h){
  return actor && h==actor && fast && hit && target && !target.isDead && target.hp>0;
 }
 internal static bool Same(HealthManager e){return target && e && CombatFilter.Owner(e)==target;}
 internal static bool CanLink(HeroController h){
  if(!actor || h!=actor || Time.time<holdUntil || !Ready(h))return false;
  bool alive=target && target.hp>0 && !target.isDead;
  return ScytheRules.Link(fast,hit,shortened,alive,Time.time-previousHit);
 }
 internal static void Prime(HeroController h,bool enabled){
  if(!enabled || !Confirmed(h) || shortened || !Equipped(h) || duration==null || recovery==null)return;
  var s=h.cState;
  if(s==null || s.onGround || s.dead || s.transitioning || s.recoiling || s.evading || s.dashing ||
     s.isToolThrowing || s.isUsingSilkSkill || s.casting || s.isBinding || !s.downSpikeBouncing ||
     s.downAttacking || s.downSpiking || s.downSpikeAntic || s.isInCancelableFSMMove || Active(h))return;
  float age=Time.time-previousHit;
  if(age<0 || age>=.12f)return;
  // Let the normal Update finish the animation. Never cancel the bounce here.
  try{
   CloseSwing(h);
   if(s.attacking && (float)duration.GetValue(h)>.001f)duration.SetValue(h,.001f);
   if(s.downSpikeRecovery)recovery.SetValue(h,h.Config.DownspikeRecoveryTime);
  }catch(Exception ex){Warn(ex);Stop("fallback");}
 }
 // Only boost a swing which actually needs travel. Re-test with the
 // same nine-point blade at full speed and with early deceleration.
 internal static bool Boostable(HeroController h,HealthManager e,int side){
  if(!e || !shape || xs==null || launch==null || !launch.Enabled || launch.speed==null || launch.ySpeed==null)return false;
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled)return false;
  Vector2 pos=((Component)h).transform.position;
  Vector2 axis=new Vector2(side*forward,-down);
  Vector2 aim=new Vector2(side*.35f,-1.42f);
  Vector2 edge=box.ClosestPoint(pos+aim)-pos;
  if(Contains(edge.x*side,-edge.y))return false;
  var ev=Beast.Velocity(e);
  float dt=Time.fixedDeltaTime;
  for(int i=1;i<=4;i++){
   bool ok=true;
   for(int k=0;k<3 && ok;k++){
    float t=i*dt,brake=1f-.125f*k;
    var at=pos+axis*(t*ScytheRules.Multiplier*brake);
    var lead=ev*(t*(1f-.25f*k));
    var contact=box.ClosestPoint(at+aim-lead)+lead;
    var local=contact-at;
    ok=ScytheRules.Inside(xs,ys,local.x*side,-local.y,.20f) &&
       CombatFilter.Clear(pos,at) && CombatFilter.Clear(at,contact);
   }
   if(ok)return true;
  }
  return false;
 }
 static void LaunchSwing(HeroController h,float age){
  var fsm=h.crestAttacksFSM;
  var action=launch;
  if(!boost || !ScytheRules.Sprint(fast,earlyAttempt,forward,down,Time.fixedDeltaTime,age) ||
     action==null || !action.Enabled || action.speed==null || action.ySpeed==null ||
     action.speed.IsNone || action.ySpeed.IsNone || action.speed.Value!=-forward || action.ySpeed.Value!=-down){
   fsm.SendEvent("FINISHED");return;
  }
  // Supply launch parameters only during entry. Do not edit the shared
  // variables themselves, the hero's body, or later manual attacks.
  var x=action.speed;var y=action.ySpeed;
  try{
   action.speed=x.Value*ScytheRules.Multiplier;
   action.ySpeed=y.Value*ScytheRules.Multiplier;
   fsm.SendEvent("FINISHED");
   applied=Phase(h)==ScytheRules.Swing;
   if(applied){
    var velocity=h.Body.linearVelocity;
    log.LogInfo("ScytheLaunch id="+id+" vx="+velocity.x.ToString("F2")+" vy="+velocity.y.ToString("F2"));
   }
  }finally{action.speed=x;action.ySpeed=y;}
 }
 internal static void Arm(HeroController h,HealthManager e,bool rapid,int side,bool early=false){
  Stop("next");actor=h;target=CombatFilter.Owner(e);started=Time.time;
  id++;fast=rapid;sent=hit=shortened=retired=needsStep=false;earlyAttempt=early;
  boost=applied=false;
  if(Time.time>=boostHold && ScytheRules.Sprint(rapid,early,forward,down,Time.fixedDeltaTime,0)){
   try{boost=Boostable(h,e,side);}catch(Exception ex){Warn(ex);}
  }
  Vector2 delta=e?Beast.Point(e)-((Component)h).transform.position:new Vector3();
  log.LogInfo("ScytheStart id="+id+" fast="+rapid+" early="+early+" boost="+boost+" side="+side+" delta="+delta.ToString("F2")+" target="+(target?target.name:"-"));
 }
 internal static bool Watching(){return actor && Time.time-started<.55f && target && !hit;}
 internal static void ResetLife(HealthManager e){
  if(e==previous)previous=null;
  if(e==target)Stop("respawn");
 }
 internal static bool IsTarget(HealthManager paid){return target && paid==target;}
 internal static void Damage(HitInstance info,HealthManager paid,int before){
  if(!Watching() || !paid || paid.hp>=before || !IsTarget(paid))return;
  var src=info.Source;
  var node=src?src.transform:null;
  bool owned=false,blade=false;
  for(int i=0;i<10 && node;i++,node=node.parent){
   if(node==((Component)actor).transform){owned=true;break;}
   if((shape && node==shape.transform) ||
      (node.parent && node.name=="DownSlash New" && node.parent.name=="Scythe"))blade=true;
  }
  string name=src?src.name:"-";
  hit=ScytheRules.Source(blade,owned,info.IsHeroDamage,info.IsNailTag || info.AttackType==AttackTypes.Nail);
  if(traceBudget>0){traceBudget--;log.LogInfo("ScytheTrace id="+id+" source="+name+" owned="+owned+" type="+info.AttackType+" phase="+Phase(actor)+" direct="+hit);}
  if(!hit)return;
  int interval=lastHitId==id-1 && previous && previous==paid?(int)Math.Round((Time.time-previousHit)*1000):-1;
  lastHitId=id;previous=paid;previousHit=Time.time;
  log.LogInfo("ScytheHit id="+id+" delay_ms="+(int)((Time.time-started)*1000)+" direct_ms="+interval+" dead="+(paid.hp<=0 || paid.isDead)+" hp="+before+"->"+paid.hp);
 }
 internal static void Stop(string why){
  if(!object.ReferenceEquals(actor,null) && applied && !hit)boostHold=Time.time+.6f;
  if(!object.ReferenceEquals(actor,null) && earlyAttempt && !hit)holdUntil=Time.time+.6f;
  if(!object.ReferenceEquals(actor,null))log.LogInfo("ScytheEnd id="+id+" direct="+hit+" accelerated="+sent+" boosted="+applied+" recovered="+shortened+" retired="+retired+" reason="+why);
  actor=null;target=null;earlyAttempt=false;
 }
 internal static void Tick(HeroController h,bool rapid){
  if(object.ReferenceEquals(actor,null))return;
  if(!h || h!=actor || !Equipped(h) || !h.crestAttacksFSM || !h.isActiveAndEnabled){Stop("change");return;}
  var s=h.cState;float age=Time.time-started;
  if(age<0 || age>=.55f || s==null || s.onGround || s.dead || s.transitioning || s.dashing || s.recoiling || s.evading || s.casting || s.isToolThrowing || s.isUsingSilkSkill || s.isBinding){Stop("exit");return;}
  if(!rapid)fast=false;
  if(!fast)return;
  try{
   string phase=Phase(h);
   if(ScytheRules.Skip(phase,rapid,sent,age)){
    sent=true;
    LaunchSwing(h,age);
    if(id<=6)log.LogInfo("ScytheAdvance id="+id+" phase="+Phase(h));
    return;
   }
   if(hit && !retired)CloseSwing(h);
   if(shortened || !hit || steps==null || limit==null || recovery==null || duration==null || cooldown==null)return;
   bool busy=s.downAttacking || s.downSpiking || s.downSpikeAntic || s.isInCancelableFSMMove || ScytheRules.Active(phase);
   if(!ScytheRules.Recover(fast,hit,s.downSpikeBouncing,(int)steps.GetValue(h),busy,age))return;
   if(s.attacking && (float)duration.GetValue(h)>Time.fixedDeltaTime)duration.SetValue(h,Time.fixedDeltaTime);
   if((float)cooldown.GetValue(h)>0)cooldown.SetValue(h,0f);
   if(s.downSpikeRecovery){
    recovery.SetValue(h,h.Config.DownspikeRecoveryTime);
    // Original Update would clear this flag on its next pass.
    s.downSpikeRecovery=false;
   }
   steps.SetValue(h,(int)limit.GetValue(h)+1);
   s.downSpikeBouncing=false;
   shortened=true;
   if(id<=12)log.LogInfo("ScytheReady id="+id+" after_hit_ms="+(int)Math.Round((Time.time-previousHit)*1000)+" phase="+phase);
  }catch(Exception ex){Warn(ex);Stop("fallback");}
 }
}
