using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BepInEx.Logging;

// Both plugins compile this source. Only one attack family owns a pending hit.
internal static class Blade {
 internal static void Init(ManualLogSource l){Reaper.Init(l);Wanderer.Init(l);Seafarer.Init(l);}
 internal static bool Equipped(HeroController h){return Seafarer.Equipped(h)||Reaper.Equipped(h)||Wanderer.Equipped(h);}
 internal static bool Active(HeroController h){return Seafarer.Active(h)||Reaper.Active(h)||(Wanderer.Equipped(h) && h.cState.downAttacking);}
 internal static bool Confirmed(HeroController h){return Seafarer.Confirmed(h)||Reaper.Confirmed(h)||Wanderer.Confirmed(h);}
 internal static bool CanLink(HeroController h){return Seafarer.Equipped(h)?Seafarer.CanLink(h):Wanderer.Equipped(h)?Wanderer.CanLink(h):Reaper.CanLink(h);}
 internal static bool Same(HealthManager e){return Seafarer.Same(e)||Reaper.Same(e)||Wanderer.Same(e);}
 internal static bool Watching(){return Seafarer.Watching()||Reaper.Watching()||Wanderer.Watching();}
 internal static bool IsTarget(HealthManager e){return Seafarer.IsTarget(e)||Reaper.IsTarget(e)||Wanderer.IsTarget(e);}
 internal static void ResetLife(HealthManager e){Reaper.ResetLife(e);Wanderer.ResetLife(e);Seafarer.ResetLife(e);}
 internal static void Stop(string reason){Reaper.Stop(reason);Wanderer.Stop(reason);Seafarer.Stop(reason);}
 internal static void Damage(HitInstance info,HealthManager paid,int before){
  if(Seafarer.Watching())Seafarer.Damage(info,paid,before);else if(Wanderer.Watching())Wanderer.Damage(info,paid,before);else Reaper.Damage(info,paid,before);
 }
 internal static void Prime(HeroController h,bool fast){
  if(Seafarer.Confirmed(h))Seafarer.Tick(h,fast);else if(Wanderer.Confirmed(h))Wanderer.Tick(h,fast);else Reaper.Prime(h,fast);
 }
 internal static void Tick(HeroController h,bool fast){Reaper.Tick(h,fast);Wanderer.Tick(h,fast);Seafarer.Tick(h,fast);}
 internal static float Hover(HeroController h,float reach,float height){
  return Seafarer.Equipped(h)?Seafarer.Hover(h,reach,height):Wanderer.Equipped(h)?WanderRules.Hover(reach,height):ScytheRules.Hover(reach,height);
 }
 internal static void Arm(HeroController h,HealthManager e,bool fast,int side,bool early){
  if(Seafarer.Equipped(h)){Reaper.Stop("change");Wanderer.Stop("change");Seafarer.Arm(h,e,fast,side,early);return;}
  Seafarer.Stop("change");
  if(Wanderer.Equipped(h)){Reaper.Stop("change");Wanderer.Arm(h,e,fast,side,early);}
  else{Wanderer.Stop("change");Reaper.Arm(h,e,fast,side,early);}
 }
 internal static float Score(HeroController h,HealthManager e,Vector3 pos,float range,int side,bool fast,bool early=false){
  if(Seafarer.Equipped(h))return Seafarer.Score(h,e,pos,range,side,fast,early);
  return Wanderer.Equipped(h)?Wanderer.Score(h,e,pos,range,side,fast,early):Reaper.Score(h,e,pos,range,side,fast,early);
 }
}

internal static class WanderRules {
 internal static bool Equipped(int type,string crest){return type==1 && crest=="Wanderer";}
 internal static float Hover(float reach,float height){return Math.Min(reach,Math.Min(2.4f,1.48f+.65f*height));}
 internal static bool Eligible(float x,float depth,float w,float h,float reach,int side){
  return depth>=.4f && depth-h<=reach && x*side>=-Math.Max(.28f,w*.55f)
    && Math.Abs(x)-w<=2.8f && depth-h<=3.8f;
 }
 internal static float Windup(int trigger,float fps,float elapsed){
  if(trigger<0 || fps<=0 || elapsed<0)return 0;
  float dt=(trigger+.01f)/fps-elapsed;
  return dt>0 && dt<=.15f?dt:0;
 }
 internal static bool Follow(bool fast,bool hit,bool bounced,bool alive,float age){
  return fast && hit && bounced && alive && age>=0 && age<.12f;
 }
 internal static bool Finish(bool fast,bool hit,bool bounce,int steps,float age){
  return fast && hit && bounce && steps>=1 && age>=0 && age<.45f;
 }
 internal static bool Source(bool owned,bool blade,bool hero,bool nail){return owned && blade && hero && nail;}
}

internal static class Wanderer {
 static readonly FieldInfo current=AccessTools.Field(typeof(HeroController),"_slashComponent");
 static readonly FieldInfo cooldown=AccessTools.Field(typeof(HeroController),"attack_cooldown");
 static readonly FieldInfo recovery=AccessTools.Field(typeof(HeroController),"downSpikeRecoveryTimer");
 static readonly FieldInfo steps=AccessTools.Field(typeof(HeroController),"downspike_rebound_steps");
 static readonly FieldInfo limit=AccessTools.Field(typeof(HeroController),"DOWNSPIKE_REBOUND_STEPS");
 static HeroController actor,cached;
 static HealthManager target,previous;
 static ManualLogSource log;
 static int id,prevId,budget=24,loadFrame=-100;
 static bool fast,hit,advanced,closed,recovered,early,warned;
 static float started,hitTime,hold;
 static NailSlash actual;
 sealed class Shape {
  internal NailSlash blade;
  internal float[] x,y;
  internal bool Contains(float dx,float depth,float margin){
   return ScytheRules.Inside(x,y,dx,depth,margin);
  }
 }
 static Shape normal,alternate;
 internal static void Init(ManualLogSource l){log=l;log.LogInfo("Wanderer downslash v1 ready");}
 internal static bool Equipped(HeroController h){
  return h && h.Config && h.playerData!=null && WanderRules.Equipped((int)h.Config.DownSlashType,h.playerData.CurrentCrestID);
 }
 static void Warn(Exception ex){if(!warned){warned=true;log.LogWarning("Wanderer fallback: "+ex.Message);}}
 static Shape Read(Transform root,string name){
  var node=root.Find("Attacks/Wanderer/"+name);
  if(!node)return null;
  var box=node.GetComponent<PolygonCollider2D>();
  var blade=node.GetComponent<NailSlash>();
  if(!blade || !box || box.pathCount!=1)return null;
  var path=box.GetPath(0);
  if(path.Length<3 || path.Length>128)return null;
  var result=new Shape{blade=blade,x=new float[path.Length],y=new float[path.Length]};
  for(int i=0;i<path.Length;i++){
   var p=root.InverseTransformPoint(node.TransformPoint(path[i]+box.offset));
   result.x[i]=-p.x;result.y[i]=-p.y;
  }
  return result;
 }
 static void Load(HeroController h){
  if(cached==h && normal!=null && normal.blade && alternate!=null && alternate.blade)return;
  if(cached==h && Time.frameCount-loadFrame<60)return;
  loadFrame=Time.frameCount;
  cached=h;normal=alternate=null;
  try{
   var root=((Component)h).transform;
   normal=Read(root,"DownSlash");alternate=Read(root,"DownSlashAlt");
   log.LogInfo("WanderGeometry normal="+(normal==null?0:normal.x.Length)+" alt="+(alternate==null?0:alternate.x.Length));
  }catch(Exception ex){Warn(ex);}
 }
 static bool Own(NailSlash blade){
  return blade && ((normal!=null && blade==normal.blade)||(alternate!=null && blade==alternate.blade));
 }
 internal static float Score(HeroController h,HealthManager e,Vector3 pos,float range,int side,bool rapid,bool link){
  if(link && (!rapid || !CanLink(h) || !Same(e)))return float.MaxValue;
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled || Beast.IsEvading(e) || Beast.IsEvading(e.SendDamageTo))return float.MaxValue;
  var b=box.bounds;var d=b.center-pos;
  if(!WanderRules.Eligible(d.x,-d.y,b.extents.x,b.extents.y,range,side))return float.MaxValue;
  Load(h);
  bool geometry=normal!=null && alternate!=null && normal.blade && alternate.blade;
  if(link && !geometry)return float.MaxValue;
  var v=h.Body.linearVelocity;var ev=Beast.Velocity(e);
  float dt=Mathf.Clamp(Time.fixedDeltaTime,.008f,.025f);
  float delay=rapid && geometry?0:.055f;
  float worst=0;
  for(int j=0;j<3;j++){
   float t=delay+dt*j*.5f;
   var origin=(Vector2)pos+v*t;
   var lead=ev*(t*(j==1?.60f:1f));
   var aim=origin+new Vector2(.12f*side,-1.4f);
   var pt=box.ClosestPoint(aim-lead)+lead;
   float x=(pt.x-origin.x)*side,y=origin.y-pt.y;
   float margin=link?.19f:.12f;
   // Alternation is resolved inside HeroController.Attack, after aiming.
   if(geometry){
    if(!normal.Contains(x,y,margin) || !alternate.Contains(x,y,margin))return float.MaxValue;
   }else if(Math.Abs(x)>.75f || y<.45f || y>2.15f)return float.MaxValue;
   if(!CombatFilter.Clear(pos,origin) || !CombatFilter.Clear(origin,pt))return float.MaxValue;
   worst=Math.Max(worst,x*x+.32f*(y-1.45f)*(y-1.45f));
  }
  return .07f*worst+.013f*Math.Abs(d.x)+.012f*Math.Abs(d.y+1.5f);
 }
 internal static bool Watching(){return actor && target && !hit && Time.time-started<.45f;}
 internal static bool IsTarget(HealthManager e){return target && e==target;}
 internal static bool Same(HealthManager e){return target && e && CombatFilter.Owner(e)==target;}
 internal static bool Confirmed(HeroController h){return actor && actor==h && fast && hit && target && !target.isDead && target.hp>0;}
 internal static bool CanLink(HeroController h){
  return Confirmed(h) && Time.time>=hold && WanderRules.Follow(fast,hit,recovered,true,Time.time-hitTime);
 }
 internal static void ResetLife(HealthManager e){if(previous==e)previous=null;if(target==e)Stop("respawn");}
 internal static void Arm(HeroController h,HealthManager e,bool quick,int side,bool follow){
  Stop("next");actor=h;target=CombatFilter.Owner(e);id++;started=Time.time;fast=quick;early=follow;
  actual=null;hit=advanced=closed=recovered=false;
  Vector2 delta=Beast.Point(e)-((Component)h).transform.position;
  log.LogInfo("WanderStart id="+id+" fast="+fast+" early="+early+" side="+side+" delta="+delta.ToString("F2")+" target="+(target?target.name:"-"));
 }
 internal static void Damage(HitInstance info,HealthManager paid,int before){
  if(!Watching() || !IsTarget(paid) || before<=0 || paid.hp>=before)return;
  var src=info.Source;var node=src?src.transform:null;
  bool owned=false,blade=false;
  for(int i=0;i<10 && node;i++,node=node.parent){
   if(node==((Component)actor).transform){owned=true;break;}
   if((actual && node==actual.transform) || (node.parent && node.parent.name=="Wanderer" &&
      (node.name=="DownSlash" || node.name=="DownSlashAlt")))blade=true;
  }
  hit=WanderRules.Source(owned,blade,info.IsHeroDamage,info.IsNailTag || info.AttackType==AttackTypes.Nail);
  if(budget>0){
   budget--;
   log.LogInfo("WanderTrace id="+id+" source="+(src?src.name:"-")+" owned="+owned+" direct="+hit);
  }
  if(!hit)return;
  int gap=prevId==id-1 && previous && previous==paid?(int)Math.Round((Time.time-hitTime)*1000):-1;
  prevId=id;previous=paid;hitTime=Time.time;
  log.LogInfo("WanderHit id="+id+" delay_ms="+(int)Math.Round((hitTime-started)*1000)+" direct_ms="+gap+" dead="+(paid.hp<=0 || paid.isDead)+" hp="+before+"->"+paid.hp);
 }
 internal static void Stop(string reason){
  if(object.ReferenceEquals(actor,null))return;
  if(early && !hit)hold=Time.time+.6f;
  log.LogInfo("WanderEnd id="+id+" direct="+hit+" accelerated="+advanced+" recovered="+recovered+" reason="+reason);
  actor=null;target=null;actual=null;
 }
 internal static void Tick(HeroController h,bool rapid){
  if(object.ReferenceEquals(actor,null))return;
  if(!h || h!=actor || !Equipped(h) || !h.isActiveAndEnabled){Stop("change");return;}
  var s=h.cState;float age=Time.time-started;
  if(age<0 || age>=.45f || s==null || s.onGround || s.dead || s.transitioning || s.dashing || s.recoiling || s.evading || s.casting || s.isToolThrowing || s.isUsingSilkSkill || s.isBinding){Stop("exit");return;}
  if(!rapid)fast=false;
  if(!fast || recovered || current==null)return;
  try{
   var slash=current.GetValue(h) as NailSlash;
   if(!actual && s.downAttacking && Own(slash)){
    actual=slash;
    if(id<=12)log.LogInfo("WanderBlade id="+id+" alternate="+(alternate!=null && slash==alternate.blade)+" starting="+slash.IsStartingSlash);
   }
   if(!actual || (slash && slash!=actual))return;
   var anim=actual.GetComponent<tk2dSpriteAnimator>();
   if(!advanced && !hit && age<.08f && actual.IsStartingSlash && anim && anim.IsPlaying(actual.animName)){
    var clip=anim.CurrentClip;
    if(clip!=null && clip.frames!=null)for(int i=0;i<clip.frames.Length;i++){
     var frame=clip.frames[i];if(!frame.triggerEvent)continue;
     if(frame.eventInfo=="Bounce")break;
     float skip=WanderRules.Windup(i,anim.ClipFps,anim.ClipTimeSeconds);
     if(skip>0){advanced=true;anim.UpdateAnimation(skip);}
     break;
    }
   }
   if(!hit || !s.downSpikeBouncing || s.downSpiking || s.downSpikeAntic || s.isInCancelableFSMMove)return;
   if(!closed){
    closed=true;
    if(s.attacking || s.downAttacking)h.CancelAttackNotDownspikeBounce();
    else if(actual.IsDamagerActive)actual.CancelAttack();
    if(anim && anim.IsPlaying(actual.animName))anim.Stop();
   }
   if(steps==null || limit==null || recovery==null || cooldown==null ||
      !WanderRules.Finish(fast,hit,s.downSpikeBouncing,(int)steps.GetValue(h),age))return;
   if(s.attacking || s.downAttacking)return;
   if((float)cooldown.GetValue(h)>0)cooldown.SetValue(h,0f);
   if(s.downSpikeRecovery){recovery.SetValue(h,h.Config.DownspikeRecoveryTime);s.downSpikeRecovery=false;}
   steps.SetValue(h,(int)limit.GetValue(h)+1);s.downSpikeBouncing=false;recovered=true;
  }catch(Exception ex){Warn(ex);fast=false;}
 }
}
