using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BepInEx;
using BepInEx.Configuration;
using Dir=GlobalEnums.AttackDirection;
// HarmonyX 2.9 stores __state by declaring type FullName, without assembly.
using SpinAudit=SpinAuditChain;

internal static class AirChainRules {
 public static bool Tap(bool down,bool focused,ref bool held){
  bool fire=focused && down && !held;
  held=!focused || down;
  return fire;
 }
 public static bool Below(float x,float y,float reach){
  return y<-.38f && y>=-reach && Math.Abs(x)<=1.35f && Math.Abs(x)<=-y+.25f;
 }
 public static bool Trigger(bool ground,float speed,int frame,int lastAttackFrame){
  return !ground && speed<=1.5f && frame!=lastAttackFrame;
 }
}
[BepInPlugin("local.silksong.airchain","空中吸附连刺","1.21.0")]
[BepInDependency("local.silksong.face",BepInDependency.DependencyFlags.SoftDependency)]
public class AirChain:BaseUnityPlugin {
 const string ID="local.silksong.airchain";
 static ConfigEntry<float> radius,reach;
 static bool hooked,failed,forcing;
 static int lastAttackFrame=-1;
 static Action<HeroController> attack;
 static Func<HeroController,bool> canDown;
 static BepInEx.Logging.ManualLogSource log;
 static bool Active(){return hooked && !failed && chain!=null && chain.Value;}
 public static bool AllowNormal(){return !Active();}
 public static void Direction(HeroController __instance,ref Dir __0){
  if(!Active())return;
  if(!forcing){AutoPace.Stop();Blade.Stop("manual");SpinAudit.Finish("interrupt");BeastSpeed.Stop();}
  lastAttackFrame=Time.frameCount;
  if(!forcing && (IsBeast(__instance) || Blade.Equipped(__instance)))return;
  if(forcing || (locked && owner==__instance && CombatFilter.Exposed(enemy,((Component)__instance).transform.position) && !Blocked(__instance) && !__instance.cState.onGround && canDown(__instance)))__0=Dir.downward;
 }
 readonly StickGesture gesture=new StickGesture();
 float until;
 string message;
 GUIStyle style;
 void OnDisable(){AutoPace.Stop();Blade.Stop("disabled");SpinAudit.Finish("interrupt");}
 void Update(){
  SpinAudit.Poll();
  if(chain==null)return;
  var pad=InControl.InputManager.ActiveDevice;
  bool pressed=pad!=null && pad.RightStickButton!=null && pad.RightStickButton.IsPressed;
  if(gesture.Read(pressed,Application.isFocused,Time.unscaledTime)!=1)return;
  chain.Value=!chain.Value;
  if(chain.Value && !Active()){
   chain.Value=false;
   message="吸附连刺开启失败";
  }else message=chain.Value?"吸附连刺已开启":"吸附连刺已关闭";
  until=Time.unscaledTime+1.6f;
  Logger.LogInfo("R3: "+message);
 }
 void OnGUI(){
  if(message==null || Time.unscaledTime>=until)return;
  if(style==null){
   style=new GUIStyle(GUI.skin.box);
   style.font=Font.CreateDynamicFontFromOSFont(new string[]{"Microsoft YaHei","SimHei","Arial"},22);
   style.fontSize=22;
   style.alignment=TextAnchor.MiddleCenter;
   style.normal.textColor=Color.white;
  }
  GUI.Box(new Rect((Screen.width-270f)*.5f,Screen.height*.12f,270,48),message,style);
 }
 static ConfigEntry<bool> beast;
 static ConfigEntry<float> travel;
 static bool IsBeast(HeroController h){return beast.Value && Beast.Equipped(h);}
 void Awake(){
  beast=Config.Bind("野兽纹章","启用野兽适配",true,"装备野兽纹章时按前滚轨迹判断，下刺动作由游戏执行。");
  travel=Config.Bind("野兽纹章","前滚预判距离",2.25f,new ConfigDescription("调整预测范围，不改变游戏实际移动距离。",new AcceptableValueRange<float>(1f,3.5f)));

  log=Logger;
  Blade.Init(Logger);SlabTargets.Init(Logger);CrestReach.Init(Logger);
  SpinAudit.Init(Logger,"local.silksong.airchain");
  BeastSpeed.report=delegate(string msg){log.LogInfo(msg);};
  Logger.LogInfo("Warrior roll forecast v1 ready");
  Logger.LogInfo("SpinBall hunter pace enabled at multiplier >= 3");
  Logger.LogInfo("Target selection v3 ready");
  Logger.LogInfo("Beast follow smoothing and release checks ready");
  chain=Config.Bind("吸附连刺","启用吸附连刺",false,"短按右摇杆 R3 松开切换，长按切换极速下刺。开启后起跳追踪目标，冲刺取消。关闭后恢复普通下刺逻辑。");
  radius=Config.Bind("吸附连刺","感应距离",6.711957f,new ConfigDescription("寻找目标的范围。",new AcceptableValueRange<float>(1f,10f)));
  reach=Config.Bind("吸附连刺","下刺触发距离",3.6f,new ConfigDescription("脚下目标进入此距离时出手。",new AcceptableValueRange<float>(1f,6f)));
  follow=Config.Bind("吸附连刺","水平追踪速度",16f,new ConfigDescription("追踪时的最大速度。",new AcceptableValueRange<float>(5f,28f)));
  chain.SettingChanged+=delegate {Refresh();};
  Refresh();
 }
 void Refresh(){
  End(false);
  if(!chain.Value || hooked || failed)return;
  try{
  var t=typeof(HeroController);
  attack=(Action<HeroController>)Delegate.CreateDelegate(typeof(Action<HeroController>),AccessTools.Method(t,"DoAttack",Type.EmptyTypes));
  canDown=(Func<HeroController,bool>)Delegate.CreateDelegate(typeof(Func<HeroController,bool>),AccessTools.Method(t,"CanDownAttack",Type.EmptyTypes));
  var target=AccessTools.Method(t,"Attack",new Type[]{typeof(Dir)});

  CombatFilter.Install(ID+".life");
  var h=new Harmony(ID);
  BepInEx.PluginInfo normal;
  if(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.silksong.face",out normal)){
   var share=AccessTools.Method(normal.Instance.GetType(),"ExternalRoll");
   if(share!=null)sync=(Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>),share);
   var fastMethod=normal.Instance.GetType().GetMethod("ReaperFast",BindingFlags.Public|BindingFlags.Static);
   if(fastMethod!=null)reaperFast=(Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>),fastMethod);
   var factor=normal.Instance.GetType().GetMethod("GlobalMultiplier") ?? AccessTools.Method(normal.Instance.GetType(),"BeastMultiplier");
   if(factor!=null)speed=(Func<float>)Delegate.CreateDelegate(typeof(Func<float>),factor);
   var late=normal.Instance.GetType().GetMethod("TryDown",BindingFlags.Static|BindingFlags.NonPublic)
            ?? AccessTools.Method(normal.Instance.GetType(),"LateUpdate",Type.EmptyTypes);
   if(late==null)throw new Exception("Unknown FaceAssist version");
   h.Patch(late,prefix:new HarmonyMethod(typeof(AirChain),"AllowNormal"));
  }
  var pre=new HarmonyMethod(typeof(AirChain),"Direction");
  pre.after=new string[]{"local.silksong.face"};
  h.Patch(target,prefix:pre);
  h.Patch(AccessTools.Method(t,"FixedUpdate",Type.EmptyTypes),prefix:new HarmonyMethod(typeof(AirChain),"BeforeFrame"),postfix:new HarmonyMethod(typeof(AirChain),"Track"));
  h.Patch(AccessTools.Method(t,"TrySetCorrectFacing",new Type[]{typeof(bool)}),postfix:new HarmonyMethod(typeof(AirChain),"FaceRoll"));
  try{
   h.Patch(AccessTools.Method(t,"Update",Type.EmptyTypes),prefix:new HarmonyMethod(typeof(AirChain),"BeforeFrame"));
   log.LogInfo("Warrior early follow ready v2, combo v3, diagonal v1");
  }catch(Exception ex){log.LogWarning("Late recovery only: "+ex.Message);}
  hooked=true;
  }catch(Exception e){Suspend(e);}
 }
 static bool Blocked(HeroController h){
  var s=h.cState;
  return s==null || s.dead || s.isPaused || s.transitioning || s.wallSliding || s.wallClinging || s.wallScrambling || s.dashing || s.superDashing || s.isHarpoonDashing || s.isInCutsceneMovement || s.hazardDeath || s.hazardRespawning;
 }
 static void Suspend(Exception e){failed=true;log.LogWarning("Assist suspended: "+e);}
 static ConfigEntry<bool> chain;
 static ConfigEntry<float> follow;
 static HealthManager enemy;
 static HeroController owner;
 static int rollSign;
 static float steer,lead,filteredSpeed;
 static float flashSince=-1;
 static bool steering;
 static void ResetSteer(){steering=false;steer=lead=filteredSpeed=0;}

 static Func<bool> reaperFast;
 static Func<float> speed;
 static Action<bool> sync;
 static float Factor(){return speed==null?1f:speed();}
 static float rollingUntil;
 static bool Rolling(HeroController h){
  return IsBeast(h) && (Time.time<rollingUntil || h.cState.attacking || h.cState.isInCancelableFSMMove);
 }
 public static void FaceRoll(HeroController __instance){
  if(!forcing || !locked || !Active() || (!IsBeast(__instance) && !Blade.Equipped(__instance)) || !Live(enemy))return;
  if(rollSign>0 && !__instance.cState.facingRight)__instance.FaceRight();
  if(rollSign<0 && __instance.cState.facingRight)__instance.FaceLeft();
 }
 static bool armed,locked,spent;
 static float blockedSince=-1;
 static void End(bool used){
  AutoPace.Stop();
  if(!used || (enemy && enemy.hp>0 && !enemy.isDead))Blade.Stop("release");
  SpinAudit.BreakLink();
  flashSince=-1;ResetSteer();BeastSpeed.Stop();rollingUntil=0;rollSign=0;enemy=null;armed=locked=false;spent=used;blockedSince=-1;
 }
 static bool Busy(HeroControllerStates s){
  return s.isBinding || s.focusing || s.swimming || s.isUsingSilkSkill || s.isToolThrowing || s.recoiling || s.nailCharging || s.casting || s.mantling || s.parrying || s.floating || s.umbrellaFloating || s.isCaptured || s.inWalkZone || s.backDashing || s.evading || s.airDashing || s.shadowDashing;
 }
 internal static void Release(HealthManager dying){
  if(locked && (!enemy || enemy==dying || !CombatFilter.Alive(enemy,true)))End(true);
 }
 static bool Live(HealthManager e){return CombatFilter.Alive(e);}
 static bool Clear(Vector3 a,Vector3 b){return Physics2D.Linecast(a,b,1<<8).collider==null;}
 static HealthManager Find(Vector3 pos){
  float limit=radius.Value*radius.Value,best=float.MaxValue;
  int bestId=int.MaxValue,facing=owner.cState.facingRight?1:-1;
  bool warrior=IsBeast(owner),bladeMode=Blade.Equipped(owner);
  var low=warrior || bladeMode?null:CrestReach.Get(owner,2);
  HealthManager found=null;
  var all=HealthManager.EnumerateActiveEnemies();
  if(all==null)return null;
  foreach(var e in all){
   if(!e || !e.isActiveAndEnabled || e.hp<=0 || e.isDead || e.IsInvincible)continue;
   var pt=warrior || bladeMode?Beast.Point(e):SlabTargets.Point(e);var d=pt-pos;
   float dist=d.x*d.x+d.y*d.y;
   bool fly=SlabTargets.Special(e);
   if((!fly && d.y>.45f) || !CombatFilter.Enemy(e) || !CombatFilter.Visible(e,pos) || !Clear(pos,pt))continue;
   var part=SlabTargets.Box(e);if(!part)continue;
   var edge=part.ClosestPoint(pos)-(Vector2)pos;
   if(edge.sqrMagnitude>limit)continue;
   if(d.y>.45f && (!fly || !SlabRules.Rising(d.y,part.bounds.min.y-pos.y,owner.Body.linearVelocity.y) ||
      !CombatFilter.Clear(pos,pos+Vector3.up*(d.y+1f))))continue;
   float cost=Flow.TargetCost(dist,edge.sqrMagnitude,0,false,0,owner.move_input,d.x,facing);
   cost=Beast.MovingCost(e,owner,d,cost);
   if(d.y<-.4f && -d.y-part.bounds.extents.y<=reach.Value){
    bool ready=false;
    if(bladeMode){
     bool quick=reaperFast!=null && reaperFast();
     ready=Blade.Score(owner,e,pos,reach.Value,facing,quick)<float.MaxValue ||
           Blade.Score(owner,e,pos,reach.Value,-facing,quick)<float.MaxValue;
    }else if(warrior){
     ready=Beast.Score(owner,e,pos,reach.Value,travel.Value,BeastArc.Side(d.x,facing),Factor()>=3f)<float.MaxValue;
    }else if(low!=null)ready=low.Covers(part,pos,Vector2.zero,facing,.1f);
    if(ready)cost*=.78f;
   }
   int key=e.GetInstanceID();
   if(!Flow.Better(cost,key,best,bestId))continue;
   // Reject an obstructed initial stance before spending this jump's single lock.
   if(warrior){
    int side=BeastArc.Side(d.x,facing);
    float shift=d.x-side*Flow.Offset(travel.Value);
    if(!CombatFilter.Clear(pos,pos+Vector3.right*shift) || !Clear(pos,pos+Vector3.right*shift))continue;
   }
   best=cost;bestId=key;found=e;
  }
  return found;
 }
 public static void Track(HeroController __instance){
  try{
   var h=__instance;
   if(!h || !hooked || failed || !chain.Value){End(false);return;}
   if(owner!=h){owner=h;End(false);}
   var s=h.cState;
   if(s==null || s.onGround){End(false);return;}
   if(spent || s.isPaused || Time.timeScale<=0)return;
   if(Seafarer.Hooking(h)){End(true);return;}
   if(!Application.isFocused || Blocked(h) || Busy(s) || !h.Body){End(true);return;}
   if(locked && IsBeast(h) && Factor()>=3f)BeastSpeed.Tick(h,true);
   bool bladeMode=Blade.Equipped(h);
   if(locked && bladeMode && Blade.Confirmed(h)){
    bool quick=reaperFast!=null && reaperFast();
    Blade.Tick(h,quick);
    if(quick && Blade.CanLink(h) && Blade.Same(enemy) && lastAttackFrame!=Time.frameCount){
     TryDown(true);
     if(lastAttackFrame==Time.frameCount)return;
    }
   }
   if(locked && bladeMode && (Blade.Active(h) || s.downAttacking || s.downSpikeBouncing)){
    if(!CombatFilter.Exposed(enemy,((Component)h).transform.position,true))End(true);
    return;
   }
   if(locked && Rolling(h)){
    ResetSteer();
    if(!CombatFilter.Exposed(enemy,((Component)h).transform.position,true))End(true);
    return;
   }
   if(!h.acceptingInput && !s.downSpiking && !s.downSpikeAntic && !s.downSpikeBouncing && !s.attacking){End(true);return;}
   var v=h.Body.linearVelocity;
   if(!armed && (s.jumping || s.doubleJumping || s.wallJumping) && v.y>0)armed=true;
   if(!armed)return;
   var pos=((Component)h).transform.position;
   if(!locked){
    enemy=Find(pos);
    if(!enemy)return;
    locked=true;
    rollSign=BeastArc.Side((IsBeast(h)?Beast.Point(enemy):SlabTargets.Point(enemy)).x-pos.x,s.facingRight?1:-1);
   }
   if(!CombatFilter.Exposed(enemy,pos,IsBeast(h) || bladeMode)){End(true);return;}
   if((IsBeast(h) || bladeMode) && !Live(enemy)){
    if(flashSince<0)flashSince=Time.time;
    if(Time.time-flashSince>.14f)End(true);
    ResetSteer();return;
   }
   flashSince=-1;
   var pt=IsBeast(h) || bladeMode?Beast.Point(enemy):SlabTargets.Point(enemy);var d=pt-pos;
   float max=Math.Max(9f,radius.Value+3f);
   if(d.x*d.x+d.y*d.y>max*max || !Clear(pos,pt)){End(true);return;}
   bool warrior=IsBeast(h);
   if(warrior && Rolling(h))return;
   if(warrior){
    float offset=Flow.Offset(travel.Value);

    float speedNow=Flow.Cap(Beast.Velocity(enemy).x,follow.Value);
    if(!steering){steer=Flow.Cap(v.x,follow.Value);filteredSpeed=speedNow;steering=true;}
    filteredSpeed+=(speedNow-filteredSpeed)*Math.Min(1f,Time.fixedDeltaTime*24f);
    lead=Flow.Cap(filteredSpeed*.068f,.55f);
    rollSign=Flow.Side(rollSign,d.x,lead);
    float shift=d.x-rollSign*offset;
    if(CombatFilter.Clear(pos,pos+Vector3.right*shift) && Clear(pos,pos+Vector3.right*shift))d.x=shift;
    else {End(true);return;}
   }
   if(bladeMode){
    var ev=Beast.Velocity(enemy);
    d.x+=Mathf.Clamp(ev.x*.045f,-.4f,.4f);
   }
   float height=-d.y;
   float hover=warrior?Math.Min(1.95f,reach.Value*.8f):Mathf.Clamp(reach.Value*.79f,1.65f,3.05f);
   if(bladeMode){var box=SlabTargets.Box(enemy);if(!box){End(true);return;}hover=Blade.Hover(h,reach.Value,box.bounds.extents.y);}
   if(!warrior && !bladeMode){
    var low=CrestReach.Get(h,2);var box=SlabTargets.Box(enemy);
    if(low!=null && box)hover=ReachRules.Hover(low.length,box.bounds.extents.y,reach.Value);
   }
   bool diving=s.downSpiking || (s.downAttacking && !s.downSpikeAntic);
   float aimY=diving?.90f:hover;
   float x=Mathf.Clamp(d.x*14f,-follow.Value,follow.Value);
   if(warrior){
    steer=Flow.Axis(steer,d.x,filteredSpeed,Time.fixedDeltaTime,follow.Value);
    x=steer;
   }
   float y=Mathf.Clamp((aimY-height)*12f,-16f,16f);
   if(diving && height>1.1f)y=Mathf.Clamp(Math.Min(v.y,y),-Math.Min(24f,(height-.85f)/Time.fixedDeltaTime),0);
   if(!diving && height<hover && v.y>0 && (s.jumping || s.downSpikeBouncing))
    y=Math.Max(y,Math.Min(v.y,18f));
   if(warrior && !diving && !s.jumping && !s.downSpikeBouncing){
    float stepY=Time.fixedDeltaTime*180f;
    y=Mathf.MoveTowards(v.y,y,stepY);
    if(height<hover && y<0)y=Math.Max(y,-Math.Max(0f,height-.95f)/Time.fixedDeltaTime);
   }
   if((y>1f && !Clear(pos,pos+Vector3.up*1.15f)) || (Math.Abs(d.x)>1f && !Clear(pos,pos+Vector3.right*Math.Sign(x)*.85f))){
    if(blockedSince<0)blockedSince=Time.time;
    if(Time.time-blockedSince>.25f){End(true);return;}
   }else blockedSince=-1;
   if((warrior || bladeMode) && !CombatFilter.Clear(pos,pos+new Vector3(x,y,0)*Time.fixedDeltaTime)){End(true);return;}
   h.Body.linearVelocity=new Vector2(x,y);
   if(warrior && Factor()>=3f && BeastSpeed.Follow(h,true) && BeastSpeed.Same(enemy))TryDown(true);
  }catch(Exception e){End(true);Suspend(e);}
 }
 public static void BeforeFrame(HeroController __instance){
  if(!Active() || !locked || owner!=__instance)return;
  if(Blade.Confirmed(__instance)){
   if(Time.timeScale>0 && Application.isFocused && !Blocked(__instance) && !Busy(__instance.cState) && Blade.Same(enemy))
    Blade.Prime(__instance,reaperFast!=null && reaperFast());
   return;
  }
  if(!BeastSpeed.Running(__instance))return;
  try{
   if((!Time.inFixedTimeStep || SpinAudit.ExtraAllowed()) && Time.timeScale>0 && Application.isFocused && !Blocked(__instance) && !Busy(__instance.cState) &&
      IsBeast(__instance) && Factor()>=3f && BeastSpeed.Same(enemy))BeastSpeed.Prime(__instance,Time.inFixedTimeStep);
  }catch(Exception ex){BeastSpeed.Stop();log.LogWarning("Early recovery skipped: "+ex.Message);}
 }
 void LateUpdate(){TryDown(false);}
 static void TryDown(bool early){
  if(!hooked || failed || !chain.Value || Time.timeScale<=0 || !Application.isFocused)return;
  try{
   var h=HeroController.instance;
   if(!h || !h.isActiveAndEnabled || Blocked(h)){Blade.Stop("blocked");BeastSpeed.Stop();return;}
   RollForecast plan=new RollForecast();
   bool bladeMode=Blade.Equipped(h);
   float factor=Factor();
   AutoPace.Tick(h,factor);
   bool quick=bladeMode && reaperFast!=null && reaperFast();
   Blade.Tick(h,quick);
   if(bladeMode && (h.cState.downAttacking || h.cState.isInCancelableFSMMove || Blade.Active(h)))return;
   bool rapid=IsBeast(h) && Factor()>1f;
   BeastSpeed.Tick(h,rapid);
   if(!AutoPace.Ready(h,factor) || !h.acceptingInput)return;
   var s=h.cState;
   SpinAudit.Check("recovery_or_input");
   if(early && !(bladeMode?Blade.CanLink(h):BeastSpeed.Follow(h,true)))return;
   bool extra=early && !bladeMode && BeastSpeed.Extra(h);
   if(extra && !SpinAudit.ExtraAllowed())return;
   bool expired=extra && s.downSpikeRecovery;
   if(s.onGround || s.attacking || s.downSpiking || s.downSpikeAntic || s.downSpikeBouncing || (s.downSpikeRecovery && !expired) || Busy(s))return;
   bool commit=false;
   if(expired)s.downSpikeRecovery=false;
   try{
    if(!AirChainRules.Trigger(s.onGround,(rapid || quick || (!bladeMode && !IsBeast(h) && factor>1f))?0f:h.Body.linearVelocity.y,Time.frameCount,lastAttackFrame) || !h.CanAttack() || !canDown(h))return;
    {
     SpinAudit.Check("target");
     if(!locked || spent || owner!=h || !Live(enemy) || enemy.IsInvincible)return;
     var pos=((Component)h).transform.position;var pt=IsBeast(h)?Beast.Point(enemy):SlabTargets.Point(enemy);var d=pt-pos;
     if(bladeMode){
      bool exposed=Blade.CanLink(h) && Blade.Same(enemy)?CombatFilter.Exposed(enemy,pos):CombatFilter.Visible(enemy,pos);
      if(!exposed || h.CheckTouchingGround(true))return;
      float left=Blade.Score(h,enemy,pos,reach.Value,-1,quick,early);
      float right=Blade.Score(h,enemy,pos,reach.Value,1,quick,early);
      if(Math.Min(left,right)==float.MaxValue)return;
      rollSign=left==right?(s.facingRight?1:-1):(left<right?-1:1);
     }else if(IsBeast(h)){
      if(Factor()<3f && !Flow.Aligned(d.x,-d.y,travel.Value,Math.Min(1.95f,reach.Value*.8f),rollSign,lead))return;
      if(Rolling(h) || !CombatFilter.Exposed(enemy,pos))return;
      if(h.CheckTouchingGround(true)){SpinAudit.Check("ground");return;}
      if(Factor()>=3f){
       RollForecast opposite;
       float near=Beast.AutoScore(h,enemy,pos,reach.Value,travel.Value,rollSign,true,out plan,extra);
       float reverse=Beast.AutoScore(h,enemy,pos,reach.Value,travel.Value,-rollSign,true,out opposite,extra);
       if(extra){
        if(!plan.Stable())near=float.MaxValue;
        if(!opposite.Stable())reverse=float.MaxValue;
       }
       if(Math.Min(near,reverse)>.255f)return;
       int current=Flow.PathRank(plan.diagonal,plan.sweep || plan.reuse);
       int alternative=Flow.PathRank(opposite.diagonal,opposite.sweep || opposite.reuse);
       if(near>.255f || (reverse<=.255f && Flow.Prefer(reverse+.04f,alternative,0,near,current,0))){
        rollSign=-rollSign;plan=opposite;
       }
      }else if(d.x*rollSign<.35f || Beast.AutoScore(h,enemy,pos,reach.Value,travel.Value,rollSign,false,out plan)==float.MaxValue)return;
      rollingUntil=Time.time+Mathf.Clamp(h.Config.AttackDuration,.1f,.4f);
     }else{
      if(!CombatFilter.Visible(enemy,pos) || !Clear(pos,pt))return;
      var low=CrestReach.Get(h,2);
      if(low==null){
       if(Math.Abs(d.x)>.82f || !AirChainRules.Below(d.x,d.y,reach.Value))return;
      }else{
       var box=SlabTargets.Box(enemy);
       if(!box || d.y>=-.38f || -d.y-box.bounds.extents.y>reach.Value || Beast.IsEvading(enemy) || Beast.IsEvading(enemy.SendDamageTo))return;
       var cfg=h.Config;
       bool thrust=(int)cfg.DownSlashType==0 && cfg.DownspikeThrusts;
       int side=Flow.Intent(h.move_input,s.facingRight?1:-1);
       if(CrestReach.Down(low,box,pos,h.Body.linearVelocity,Beast.Velocity(enemy),side,
          thrust?cfg.DownSpikeAnticTime:0,thrust?Math.Abs(cfg.DownspikeSpeed):0,cfg.DownSpikeTime)==float.MaxValue)return;
      }
     }
    }
    commit=true;
   }finally{if(expired && !commit)s.downSpikeRecovery=true;}
   lastAttackFrame=Time.frameCount;
   forcing=true;
   bool roll=IsBeast(h);
   try{
    AutoPace.Begin(h,factor,!roll && !bladeMode);
    if(bladeMode)Blade.Arm(h,enemy,quick,rollSign,early);
    if(roll){SpinAudit.Begin(h,enemy,rollSign,Factor()>=3f,plan,early,extra);BeastSpeed.Arm(enemy);}
    if(sync!=null)sync(true);
    Cadence.Note(h,log);
    attack(h);
   }finally{forcing=false;if(sync!=null)sync(false);}
   AutoPace.Tick(h,factor);
   if(rapid){
    float gate=BeastSpeed.Start(h,Factor());
    if(gate>0)rollingUntil=Time.time+gate;
   }
   if(bladeMode)Blade.Tick(h,quick);
   if(roll)SpinAudit.RecordLaunch(h);
  }catch(Exception e){End(true);Suspend(e);}
 }
}

internal static class CombatFilter {
 static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HealthManager,object> ended=new System.Runtime.CompilerServices.ConditionalWeakTable<HealthManager,object>();
 static readonly FieldInfo fired=AccessTools.Field(typeof(EnemyDeathEffects),"didFire");
 static readonly string[] debris={"corpse","ragdoll","death effect","dead body","deadbody","death fx","death anim","remains (clone)","尸体","残骸"};
 internal static void Install(string id){
  var patcher=new Harmony(id);
  patcher.Patch(AccessTools.Method(typeof(HealthManager),"OnEnable"),postfix:new HarmonyMethod(typeof(CombatFilter),"ResetLife"));
  patcher.Patch(AccessTools.Method(typeof(HealthManager),"SendDeathEvent"),prefix:new HarmonyMethod(typeof(CombatFilter),"Died"));
 }
 public static void ResetLife(HealthManager __instance){ended.Remove(__instance);seen.Remove(__instance);SlabTargets.Reset(__instance);SpinAudit.ResetTarget(__instance);Blade.ResetLife(__instance);Beast.Forget(__instance);}
 public static void Died(HealthManager __instance){
  seen.Remove(__instance);
  ended.GetValue(__instance,delegate(HealthManager unused){return new object();});
  AirChain.Release(__instance);
 }
 internal static bool Body(HealthManager e,bool allowFlash=false){
  object token;
  if(!e || !e.isActiveAndEnabled || e.hp<=0 || e.isDead || (!allowFlash && e.IsInvincible) || ended.TryGetValue(e,out token))return false;
  if(e.GetComponentInParent<Corpse>())return false;
  string name=e.name;
  foreach(var part in debris)if(name.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0)return false;
  var fx=e.GetComponent<EnemyDeathEffects>();
  if(fx && fired!=null && (bool)fired.GetValue(fx))return false;
  return true;
 }
 internal static HealthManager Owner(HealthManager target,bool allowFlash=false){
  var e=target;
  for(int i=0;i<8;i++){
   if(!Body(e,allowFlash))return null;
   var parent=e.SendDamageTo;
   if(object.ReferenceEquals(parent,null))return e;
   if(!parent || parent==e)return null;
   e=parent;
  }
  return null;
 }
 internal static bool Alive(HealthManager target,bool allowFlash=false){
  if(!Owner(target,allowFlash))return false;
  var c=SlabTargets.Box(target);
  if(!c && SlabTargets.Special(target))return false;
  if(c && (!c.enabled || (c.attachedRigidbody && !c.attachedRigidbody.simulated)))return false;
  var t=target.transform.parent;
  for(int i=0;i<4 && t;i++,t=t.parent){
   var other=t.GetComponent<HealthManager>();
   if(other && !Body(other,allowFlash))return false;
  }
  return true;
 }
 sealed class Sight {
  public float since,last;
  public int frame;
  public bool ready;
 }
 static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HealthManager,Sight> seen=new System.Runtime.CompilerServices.ConditionalWeakTable<HealthManager,Sight>();
 const int walls=(1<<8) | (1<<25) | (1<<28);
 static readonly RaycastHit2D[] hits=new RaycastHit2D[1];
 static readonly Collider2D[] overlap=new Collider2D[1];
 static ContactFilter2D Solid(){
  var f=new ContactFilter2D();f.SetLayerMask(walls);f.useTriggers=false;return f;
 }
 internal static bool Clear(Vector3 a,Vector3 b){
  return Physics2D.Linecast(a,b,Solid(),hits)==0 && Physics2D.OverlapPoint(b,Solid(),overlap)==0;
 }
 internal static bool Exposed(HealthManager e,Vector3 pos,bool allowFlash=false){
  if(!Alive(e,allowFlash))return false;
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled || e.gameObject.layer==26)return false;
  var bounds=box.bounds;
  if(bounds.size.x<.01f || bounds.size.y<.01f)return false;
  var renderer=e.GetComponent<Renderer>();
  if(!renderer)renderer=e.GetComponentInChildren<MeshRenderer>();
  if(!renderer)renderer=e.GetComponentInChildren<SpriteRenderer>();
  if(!renderer || !renderer.enabled || !renderer.isVisible || !renderer.gameObject.activeInHierarchy)return false;
  var sprite=renderer as SpriteRenderer;
  if(sprite && (!sprite.sprite || sprite.color.a<.08f))return false;
  var center=bounds.center;
  if(!Clear(pos,center) || (!SlabTargets.Special(e) && !Clear(pos,e.TargetPoint)))return false;
  if(center.y<pos.y-.3f){
   var top=center+Vector3.up*Math.Min(.6f,bounds.extents.y*.72f);
   if(!Clear(pos,top))return false;
   int count=Physics2D.Raycast(pos,Vector2.down,Solid(),hits,pos.y-center.y);
   if(count>0 && hits[0].point.y>=center.y-.03f)return false;
  }
  return true;
 }
 internal static bool Visible(HealthManager e,Vector3 pos){
  if(!e)return false;
  if(!Exposed(e,pos)){seen.Remove(e);return false;}
  var item=seen.GetValue(e,delegate(HealthManager unused){return new Sight{since=Time.time,frame=Time.frameCount};});
  if(Time.time-item.last>.16f){item.since=Time.time;item.ready=false;}
  if(!item.ready && Time.frameCount>item.frame && Time.time-item.since>=.05f)item.ready=true;
  item.last=Time.time;item.frame=Time.frameCount;
  return item.ready;
 }
 static readonly FieldInfo journal=AccessTools.Field(typeof(EnemyDeathEffects),"journalRecord");
 static readonly string[] scenery={"lantern","lamp","lightbulb","light bulb","hanging light","hanging bulb","chandelier","rope","cord switch","hanging chain","chain switch","pulley","breakable","rosary cache","silk spool","bell switch","lever","light fixture","灯泡","吊绳","吊灯"};
 internal static bool Valid(string name,bool prop,bool hasJournal,bool hurts,bool creature){
  if(prop)return false;
  if(hasJournal)return true;
  if(!hurts && !creature)return false;
  foreach(string part in scenery)
   if(name.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0)return false;
  return true;
 }
 internal static bool Enemy(HealthManager target){
  if(!Alive(target) || SlabTargets.Projectile(target))return false;
  var e=Owner(target);
  if(!e)return false;
  if(target.GetComponent<Breakable>() || e.GetComponent<Breakable>() || e.GetComponent<RosaryCacheHanging>())return false;
  var death=e.GetComponent<EnemyDeathEffects>();
  bool record=e.WillAwardJournalKill || (death && journal!=null && (journal.GetValue(death) as UnityEngine.Object)!=null);
  if(record || (SlabTargets.Special(target) && target==e && target.gameObject.layer==11))return true;
  var damage=e.GetComponent<DamageHero>();
  if(!damage && death)damage=e.GetComponentInChildren<DamageHero>(true);
  bool hurts=damage && damage.damageDealt>0;
  bool creature=death && (e.GetComponent<EnemyPusher>() || e.GetComponent<EnemyEdgeControl>() || e.GetComponent<EnemyHitEffectsRegular>());
  return Valid(e.name,false,false,hurts,creature);
 }
}


internal sealed class StickGesture {
 bool ignore=true,down,longSent;
 float start;
 public int Read(bool pressed,bool focus,float now){
  if(!focus){ignore=true;down=false;return 0;}
  if(ignore){if(!pressed)ignore=false;return 0;}
  if(pressed && !down){down=true;start=now;longSent=false;}
  if(!down)return 0;
  int result=0;
  if(!longSent && now-start>=.55f){longSent=true;result=2;}
  if(!pressed){down=false;if(!longSent)result=1;}
  return result;
 }
}

internal static class BeastArc {
 internal static float Contact(float x,float depth,float width,float height,float vx,float vy,float ex,float ey,int sign,float reach,float duration,bool rage,float travel,bool instant,out float step){
  step=0;
  if(depth<.62f || depth-height>reach || x*sign < -width-.08f)return float.MaxValue;
  float span=Math.Max(.095f,Math.Min(.21f,duration*.62f));
  float forward=travel+Math.Max(-.32f,Math.Min(.32f,vx*sign*.024f));
  float r=rage?.51f:.40f,best=float.MaxValue;
  int run=0;
  float previous=float.MaxValue;
  for(int i=1;i<=16;i++){
   float u=i/16f,t=(instant?0f:.035f)+span*u;
   float dx=(x+ex*t)*sign-(.38f+forward*u);
   float dy=depth-ey*t+Math.Max(-.40f,Math.Min(.54f,vy*(instant?.015f:.042f)))-(.58f+1.68f*u*u);
   float a=Math.Max(0,Math.Abs(dx)-width),b=Math.Max(0,Math.Abs(dy)-height);
   float miss=a*a+b*b;
   if(miss>r*r){run=0;continue;}
   float cost=miss*5f+.085f*(dx*dx+dy*dy)+.36f*t;
   if(++run>=2){
    float score=(cost+previous)*.5f;
    if(score<best){best=score;step=u-.03125f;}
   }
   previous=cost;
  }
  return best;
 }

 internal static int Side(float dx,int facing){return Math.Abs(dx)<.24f?facing:dx>0?1:-1;}
 internal static float Aim(float x,float depth,float width,float height,float vx,float vy,float ex,float ey,int sign,float reach,float duration,bool rage,float travel,out float step){
  step=0;
  if(depth<.55f || depth-height>reach || x*sign < -width-.12f)return float.MaxValue;
  float span=Math.Max(.095f,Math.Min(.21f,duration*.62f));
  float forward=travel+Math.Max(-.42f,Math.Min(.42f,vx*sign*.035f));
  float r=rage?.72f:.57f,best=float.MaxValue;
  for(int i=1;i<=14;i++){
   float u=i/14f,t=.035f+span*u;
   float dx=(x+ex*t)*sign-(.38f+forward*u);
   float dy=depth-ey*t+Math.Max(-.60f,Math.Min(.65f,vy*.05f))-(.58f+1.68f*u*u);
   float a=Math.Max(0,Math.Abs(dx)-width),b=Math.Max(0,Math.Abs(dy)-height);
   float miss=a*a+b*b;
   if(miss>r*r)continue;
   float cost=miss*5f+.11f*(dx*dx+dy*dy)+.3f*t;
   if(cost<best){best=cost;step=u;}
  }
  return best;
 }
 internal static bool Hit(float x,float depth,float width,float height,float vx,float vy,float ex,float ey,int sign,float reach,float duration,bool rage,float travel,out float step){
  return Aim(x,depth,width,height,vx,vy,ex,ey,sign,reach,duration,rage,travel,out step)<float.MaxValue;
 }
}
internal static class Beast {
 internal static bool IsEvading(HealthManager e){return SpinAudit.Evading(e);}
 internal sealed class Reading {
  internal Collider2D sampledBox;
  internal Vector2 last,velocity,anchor,extent;
  internal float uncertainty;
  internal float at;
  internal bool sampled;
 }
 static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HealthManager,Reading> motion=new System.Runtime.CompilerServices.ConditionalWeakTable<HealthManager,Reading>();
 internal static void Forget(HealthManager e){motion.Remove(e);}
 internal static void Sample(HealthManager e){
  var c=SlabTargets.Box(e);if(!c || !c.enabled)return;
  Vector2 pt=c.bounds.center,anchor=c.transform.position,extent=c.bounds.extents;
  var m=motion.GetValue(e,delegate(HealthManager unused){return new Reading();});
  if(m.sampledBox!=c){m.sampledBox=c;m.sampled=false;}
  float dt=Time.time-m.at;
  if(dt>=0 && dt<.012f && m.sampled)return;
  Vector2 rigid=c.attachedRigidbody?c.attachedRigidbody.linearVelocity:Vector2.zero;
  var change=pt-m.last;
  // Resizing a collider changes its center even for a stationary enemy.
  if(m.sampled && (extent-m.extent).sqrMagnitude>.0225f)change=anchor-m.anchor;
  if(!m.sampled || dt<=0 || dt>.12f || change.sqrMagnitude>2.25f){m.velocity=rigid;m.uncertainty=0;}
  else{
   var estimated=Vector2.ClampMagnitude(change/dt,20f);
   if(rigid.sqrMagnitude>.04f)estimated=Vector2.Lerp(estimated,rigid,.72f);
   m.uncertainty=Mathf.Lerp(m.uncertainty,(m.velocity-estimated).magnitude,.45f);
   if(Vector2.Dot(m.velocity,estimated)<0)m.velocity=estimated;
   else m.velocity=Vector2.Lerp(m.velocity,estimated,Mathf.Clamp01(dt*32f));
  }
  m.last=pt;m.anchor=anchor;m.extent=extent;m.at=Time.time;m.sampled=true;
 }
 internal static Vector2 Velocity(HealthManager e){
  Sample(e);Reading m;return motion.TryGetValue(e,out m)?m.velocity:Vector2.zero;
 }

 internal static float MovingCost(HealthManager e,HeroController h,Vector3 delta,float cost){
  var v=Velocity(e);
  if(h.Body)v-=h.Body.linearVelocity;
  Reading r;float uncertainty=motion.TryGetValue(e,out r)?r.uncertainty:0f;
  return Flow.MotionCost(cost,delta.x,delta.y,v.x,v.y,uncertainty);
 }
 internal static bool Equipped(HeroController h){
  return h && (h.Config is HeroControllerConfigWarrior || (h.playerData!=null && h.playerData.CurrentCrestID=="Warrior"));
 }
 internal static Vector3 Point(HealthManager e){
  var c=SlabTargets.Box(e);return c && c.enabled?c.bounds.center:e.TargetPoint;
 }
 internal static float Score(HeroController h,HealthManager e,Vector3 pos,float range,float travel,int side,bool instant=false){
  RollForecast unused;
  return Evaluate(h,e,pos,range,travel,side,instant,false,out unused);
 }
 internal static float AutoScore(HeroController h,HealthManager e,Vector3 pos,float range,float travel,int side,bool instant,out RollForecast plan,bool extra=false){
  float original=ExistingScore(h,e,pos,range,travel,side,instant,out plan,extra);
  if(original<float.MaxValue || extra || !SpinAudit.ExtraAllowed())return original;
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled || !h.Config || SpinAudit.Evading(e) || SpinAudit.Evading(e.SendDamageTo))return original;
  var b=box.bounds;Vector2 d=b.center-pos;
  if(d.x*side<.24f || d.y>-.48f || SpinAudit.Repeat(e,d))return original;
  var v=h.Body.linearVelocity;var ev=Velocity(e);
  Reading m;float noise=motion.TryGetValue(e,out m)?m.uncertainty:0;
  var arc=new DiagonalArc();
  if(!arc.Init(d.x,-d.y,b.extents.x,b.extents.y,v.x,v.y,ev.x,ev.y,side,range,travel,h.Config.AttackDuration,
     Time.fixedDeltaTime,noise,instant,h.WarriorState.IsInRageMode))return original;
  for(int i=0;i<=20;i++){
   float t;
   if(!arc.Candidate(i,d.x,-d.y,b.extents.x,b.extents.y,ev.x,ev.y,out t))continue;
   float gap=0;bool valid=true;
   for(int k=-1;k<=1 && valid;k++){
    float sample=t+k*arc.spacing,px,py;
    arc.Point(sample,out px,out py);
    var point=(Vector2)pos+new Vector2(px,py);
    for(int j=0;j<3;j++){
     var q=point-ev*(sample*(1-j*.25f));
     gap=Math.Max(gap,(box.ClosestPoint(q)-q).sqrMagnitude);
     if(gap>arc.radius*arc.radius){valid=false;break;}
    }
   }
   if(!valid)continue;
   float step=(t+arc.spacing-arc.delay)/arc.span;
   var a=pos;
   for(int k=1;k<=4;k++){
    float u=step*k*.25f;
    var z=pos+new Vector3(side*arc.forward*u,-1.68f*u*u,0);
    if(!CombatFilter.Clear(a,z))return original;
    a=z;
   }
   if(!CombatFilter.Clear(pos,b.center))return original;
   plan=new RollForecast{diagonal=true,time=t,span=arc.span,step=(t-arc.delay)/arc.span,advance=arc.forward,
     gap=gap,guard=gap,ex=ev.x,ey=ev.y,score=.202f+.15f*t+.3f*gap};
   return plan.score;
  }
  return original;
 }
 static float ExistingScore(HeroController h,HealthManager e,Vector3 pos,float range,float travel,int side,bool instant,out RollForecast plan,bool extra){
  float original=Evaluate(h,e,pos,range,travel,side,instant,true,out plan);
  if(!instant || (original<float.MaxValue && (!extra || plan.Stable())))return original;
  // Only retry the previously hit body, never acquire a new enemy this way.
  if(!SpinAudit.CanLink(h,e) || SpinAudit.Evading(e) || SpinAudit.Evading(e.SendDamageTo))return original;
  SpinAudit.Check("trajectory");
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled || !h.Config)return original;
  var bounds=box.bounds;Vector2 d=bounds.center-pos;
  if(SpinAudit.Repeat(e,d))return original;
  var ev=Velocity(e);var v=h.Body.linearVelocity;
  Reading reading;
  float noise=motion.TryGetValue(e,out reading)?reading.uncertainty:0;
  var probe=new LinkProbe();
  float age=SpinAudit.LinkAge();
  for(int mode=0;mode<2;mode++){
   bool sweep=mode==1;
   if(sweep && SpinAudit.Reuse(h,box,pos,ev,side,range,noise)){
    float tHit=Time.fixedDeltaTime;
    var ahead=pos+new Vector3(side*.38f,-.58f,0);
    if(CombatFilter.Clear(pos,ahead) && CombatFilter.Clear(pos,bounds.center)){
     plan=new RollForecast{link=true,reuse=true,contactIndex=SpinAudit.UsedPoint(),time=tHit,ex=ev.x,ey=ev.y,score=.14f};
     return plan.score;
    }
   }
   // A bounding box can overlap well before the curved collider does.
   float after=-1f;
   for(int retry=0;retry<3;retry++){
    if(!probe.Find(d.x,-d.y,bounds.extents.x,bounds.extents.y,v.x,v.y,ev.x,ev.y,side,range,travel,
       h.Config.AttackDuration,Time.fixedDeltaTime,age,noise,sweep,after))break;
    after=probe.at+probe.spacing*.5f;
    if(!Matches(box,pos,ev,noise,probe,sweep))continue;
    float u=(probe.at+probe.spacing)/probe.span;
    var mid=pos+new Vector3(side*probe.advance*u*.5f,-.42f*u*u,0);
    var end=pos+new Vector3(side*probe.advance*u,-1.68f*u*u,0);
    if(!CombatFilter.Clear(pos,mid) || !CombatFilter.Clear(mid,end) || !CombatFilter.Clear(pos,bounds.center))return original;
    plan=new RollForecast{link=true,sweep=sweep,retry=retry,time=probe.at,span=probe.span,advance=probe.advance,
     step=probe.at/probe.span,ex=ev.x,ey=ev.y,score=sweep?.15f:.09f+.5f*probe.at};
    return plan.score;
   }
  }
  return original;
 }
 static bool Matches(Collider2D box,Vector3 pos,Vector2 ev,float noise,LinkProbe probe,bool sweep){
  // Validate the actual shape under full and reduced lead.
  for(int k=-1;k<=1;k++){
   float t=probe.at+probe.spacing*k;
   float x,y;probe.Point(t,out x,out y);
   Vector2 point=(Vector2)pos+new Vector2(x,y);
   if(sweep){
    float radius=Recontact.Radius(t,noise);
    for(int j=0;j<3;j++){
     var at=point-ev*(t*(1f-j*.275f));
     if((box.ClosestPoint(at)-at).sqrMagnitude>radius*radius)return false;
    }
   }else if(!box.OverlapPoint(point-ev*t) || !box.OverlapPoint(point-ev*(.45f*t)))return false;
  }
  return true;

 }
 static float Evaluate(HeroController h,HealthManager e,Vector3 pos,float range,float travel,int side,bool instant,bool automatic,out RollForecast plan){
  plan=new RollForecast();
  var box=SlabTargets.Box(e);
  if(!box || !box.enabled || !h.Config)return float.MaxValue;
  var b=box.bounds;var d=b.center-pos;
  if(SpinAudit.Evading(e) || SpinAudit.Evading(e.SendDamageTo))return float.MaxValue;
  var ev=Velocity(e);
  var v=h.Body.linearVelocity;
  float step;
  float score=BeastArc.Contact(d.x,-d.y,Math.Min(3.8f,b.extents.x),Math.Min(4f,b.extents.y),v.x,v.y,ev.x,ev.y,side,range,h.Config.AttackDuration,h.WarriorState.IsInRageMode,travel,instant,out step);
  if(score==float.MaxValue)return score;
  float span=Mathf.Clamp(h.Config.AttackDuration*.62f,.095f,.21f);
  float t=(instant?0f:.035f)+step*span;
  float advance=travel+Mathf.Clamp(v.x*side*.024f,-.32f,.32f);
  Vector2 probe=(Vector2)pos+new Vector2(side*(.38f+advance*step),-(.58f+1.68f*step*step)+Mathf.Clamp(v.y*(instant?.015f:.042f),-.4f,.54f))-ev*t;
  float gap=(box.ClosestPoint(probe)-probe).sqrMagnitude;
  if(gap>(h.WarriorState.IsInRageMode?.26f:.16f))return float.MaxValue;
  Reading reading;float uncertainty=motion.TryGetValue(e,out reading)?reading.uncertainty:0f;
  float spread=0;
  for(int k=-1;k<=1;k+=2){
   float dt=k*Math.Min(.018f,t*.4f);
   float u=Mathf.Clamp01(step+dt/span);
   Vector2 offset=new Vector2(side*advance*(u-step),-1.68f*(u*u-step*step));
   Vector2 sample=probe+offset-ev*dt;
   spread=Math.Max(spread,(box.ClosestPoint(sample)-sample).sqrMagnitude);
  }
  score=Confirm.Confidence(score,t,spread,gap,uncertainty,SpinAudit.Repeat(e,d));
  if(score==float.MaxValue)return score;
  if(automatic){
   plan.time=t;plan.advance=advance;plan.span=span;plan.step=step;plan.gap=plan.guard=gap;
   if(plan.Prepare(d.x,-d.y,b.extents.x,side,ev.x,ev.y,uncertainty)){
    float phase=Math.Min(Time.fixedDeltaTime*.5f,.012f);
    for(int k=-1;k<=1;k+=2){
     float dx,dy;plan.Offset(side,k*phase,out dx,out dy);
     var check=probe+new Vector2(dx,dy);
     plan.Sample((box.ClosestPoint(check)-check).sqrMagnitude);
    }
    score=plan.Adjust(score,h.WarriorState.IsInRageMode);
    if(score==float.MaxValue)return score;
   }
   plan.score=score;
  }
  var mid=pos+new Vector3(side*advance*step*.5f,-.42f*step*step,0);
  var end=pos+new Vector3(side*advance*step,-1.68f*step*step,0);
  return CombatFilter.Clear(pos,mid) && CombatFilter.Clear(mid,end) && CombatFilter.Clear(pos,b.center)?score:float.MaxValue;
 }
 internal static bool Reach(HeroController h,HealthManager e,Vector3 pos,float range,float travel,int side){
  return Score(h,e,pos,range,travel,side)<float.MaxValue;
 }
}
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
 static bool confirmed,rebounded,fixedGrind;
 static int sent;
 static bool turbo;
 internal static Action<string> report;
 static int samples;
 static void AdvanceSpin(HeroController h){
  if(!turbo || !h.crestAttacksFSM)return;
  var fsm=h.crestAttacksFSM;
  for(int i=0;i<4;i++){
   string phase=fsm.ActiveStateName;
   int bit=SpinPace.Signal(phase,confirmed);
   if(bit==0 || (sent&bit)!=0)return;
   sent|=bit;
   fsm.SendEvent("FINISHED");
   if(samples<=5 && report!=null)report("Spin "+phase+" -> "+fsm.ActiveStateName+" at "+((int)((Time.time-began)*1000))+" ms");
   if(bit==8 || !actor || !h || !fsm || fsm.ActiveStateName==phase)return;
  }
 }

 internal static void Arm(HealthManager e){
  victim=e?CombatFilter.Owner(e):null;
  hpBefore=victim?victim.hp:0;confirmed=rebounded=fixedGrind=false;
 }
 internal static bool Available(){return duration!=null && cooldown!=null && recovery!=null && steps!=null && limit!=null;}
 internal static void Stop(){actor=null;}
 internal static bool Running(HeroController h){return actor && actor==h && turbo;}
 // Consume the grind only after an actual HP change. The normal Update can
 // then finish its own recovery timers before the next physics tick.
 internal static void Prime(HeroController h,bool fixedPhase=false){
  if(!Running(h) || !victim || victim.isDead || victim.hp<=0 || victim.hp>=hpBefore)return;
  if(!h.crestAttacksFSM || h.crestAttacksFSM.ActiveStateName!="SpinBall Grind")return;
  bool fresh=(sent&8)==0;
  Tick(h,true);
  if(fixedPhase && fresh && Running(h) && (sent&8)!=0)fixedGrind=true;
  if(Running(h) && confirmed && (sent&8)!=0 && h.cState.attacking && (float)duration.GetValue(h)>.001f)
   duration.SetValue(h,.001f);
 }
 internal static bool Follow(HeroController h,bool extended=false){
  if(!Running(h) || !confirmed || !victim || victim.hp<=0 || victim.isDead)return false;
  var s=h.cState;
  if(extended && fixedGrind && !rebounded)return false;
  if((sent&8)==0){
   // A native bounce may have completed before the grind was observed.
   if(!extended || !rebounded || !h.crestAttacksFSM)return false;
   string phase=h.crestAttacksFSM.ActiveStateName;
   if(phase!="Idle" && phase!="SpinBall Bounce")return false;
  }
  if(s.downSpikeRecovery && (!extended || !rebounded || (float)recovery.GetValue(h)<h.Config.DownspikeRecoveryTime))return false;
  float age=Time.time-began;
  return age+.0001f>=gate && age<=.24f && !s.dead && !s.transitioning && !s.dashing && !s.recoiling && !s.onGround && !s.downSpikeBouncing &&
   !s.attacking && !s.downSpiking && !s.downSpikeAntic && !s.isInCancelableFSMMove;
 }
 internal static bool Extra(HeroController h){return fixedGrind || !Follow(h);}
 internal static bool Same(HealthManager e){return victim && e && CombatFilter.Owner(e)==victim;}
 internal static float Start(HeroController h,float multiplier){
  if(!Available() || multiplier<=1 || !h || h.cState.onGround)return 0;
  actor=h;began=Time.time;sent=0;samples++;turbo=SpinPace.HunterPace(multiplier);
  if(turbo && report!=null && h.crestAttacksFSM)report("Spin attempt #"+samples+" state="+h.crestAttacksFSM.ActiveStateName);
  float original=h.cState.attacking?(float)duration.GetValue(h):h.Config.AttackDuration;
  gate=SpinPace.Delay(Math.Max(.085f,original),multiplier,Time.fixedDeltaTime);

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
   AdvanceSpin(h);
   if(!actor)return;
   if(!victim || hpBefore<=0 || (victim.hp>=hpBefore && !victim.isDead))return;
   confirmed=true;
   if(report!=null)report("Spin #"+samples+" target HP fell at "+((int)(age*1000))+" ms");
   if(s.attacking && (float)duration.GetValue(h)>gate)duration.SetValue(h,gate);
  }
  AdvanceSpin(h);
  if(!actor)return;
  float left=Math.Max(0f,gate-age);
  if(turbo && left<.0001f)left=0;
  if((float)cooldown.GetValue(h)>left)cooldown.SetValue(h,left);
  if(s.downSpikeRecovery)recovery.SetValue(h,h.Config.DownspikeRecoveryTime);
  if(s.downSpikeBouncing && (int)steps.GetValue(h)>0){
   rebounded=true;
   steps.SetValue(h,(int)limit.GetValue(h)+1);
   if(turbo && !s.downSpiking && !s.downSpikeAntic)s.downSpikeBouncing=false;
  }
  if((!turbo || (sent&8)!=0 || age>.35f) && age>gate && !s.attacking && !s.isInCancelableFSMMove && !s.downSpikeBouncing && !s.downSpikeRecovery && age>gate+.06f)Stop();
 }
}

internal static class SpinPace {
 internal static int Signal(string state,bool hit){
  switch(state){
   case "SpinBall Antic":return 1;
   case "Spinball Launch Start":return 2;
   case "SpinBall Launch":return 4;
   case "SpinBall Grind":return hit?8:0;
   default:return 0;
  }
 }
 internal static bool HunterPace(float factor){return factor>=3f;}
 internal static float Delay(float duration,float factor,float step){
  if(!HunterPace(factor))return BeastTiming.Window(duration,factor);
  // Keep the old 3–5 settings. Above 5 shorten only the post-hit timer.
  // The independent physical bounce and input checks still apply.
  float scale=5f/Math.Max(5f,Math.Min(10f,factor));
  return Math.Max(.001f,step*scale);
 }
}

internal static class Flow {
 internal static float Cap(float x,float bound){return Math.Max(-bound,Math.Min(bound,x));}
 internal static float Axis(float previous,float error,float speed,float dt,float limit){
  float wanted=Cap(error*13f+Cap(speed,limit*.8f),limit);
  if(Math.Abs(error)<.035f && Math.Abs(speed)<.25f)wanted=0;
  return Cap(previous+Cap(wanted-previous,Math.Max(.001f,dt)*135f),limit);
 }
 internal static float Rank(float score,bool same,float age,float input,float dx){
  if(!(score>=0 && score<float.MaxValue))return float.MaxValue;
  bool reverse=Math.Abs(input)>.5f && dx*input<-.3f;
  if(same && !reverse && age>=0 && age<.38f)
   score*=.76f+.24f*Math.Max(0,(age-.20f)/.18f);
  if(reverse)score*=1.45f;
  return score;
 }
 // Range is checked separately. Blend the actual hitbox edge with distance
 // to the aim point so a large target cannot win solely by overlapping us.
 internal static float TargetCost(float centerSq,float edgeSq,float offAxis,bool same,float age,float input,float dx,int facing){
  float cost=.55f*centerSq+.45f*Math.Min(centerSq,edgeSq)+.9f*offAxis*offAxis;
  if(Math.Abs(input)<=.5f && dx*facing<-.3f)cost*=1.06f;
  return Rank(cost,same,age,input,dx);
 }
 // Use a short look-ahead only to break close contests. A prediction
 // never brings an out-of-range or obstructed target into consideration.
 internal static float MotionCost(float cost,float x,float y,float vx,float vy,float uncertainty){
  if(!(cost>=0 && cost<float.MaxValue))return float.MaxValue;
  float sq=x*x+y*y;
  if(sq<.09f || uncertainty>=8f)return cost;
  float radial=(x*vx+y*vy)/Math.Max(1f,sq);
  float bias=Cap(radial*.055f,.12f)*(1f-Math.Max(0,uncertainty)/8f);
  return cost*(1f+bias);
 }
 internal static int PathRank(bool diagonal,bool secondary){return diagonal?2:secondary?1:0;}
 internal static bool Prefer(float cost,int rank,int id,float best,int bestRank,int bestId){
  if(!(cost>=0 && cost<float.MaxValue))return false;
  return rank<bestRank || (rank==bestRank && Better(cost,id,best,bestId));
 }
 internal static bool Better(float cost,int id,float best,int bestId){
  return cost>=0 && cost<float.MaxValue && (cost<best || (cost==best && id<bestId));
 }
 internal static int Intent(float input,int facing){
  return Math.Abs(input)>.5f?Math.Sign(input):facing;
 }
 internal static int Side(int sign,float x,float lead){
  return x*sign<-.54f && (x+lead)*sign<-.34f?-sign:sign;
 }
 internal static float Offset(float travel){return Math.Max(.68f,Math.Min(1.95f,.38f+.58f*travel));}
 internal static bool Aligned(float x,float height,float travel,float hover,int sign,float lead){
  return x*sign>.28f && Math.Abs((x+lead)*sign-Offset(travel))<=.64f && Math.Abs(height-hover)<=.65f;
 }
}

internal static class Cadence{
 static float last=-5;
 static string crest;
 static int count;
 static float sum;
 internal static void Note(HeroController h,BepInEx.Logging.ManualLogSource log){
  if(h.playerData==null)return;
  var id=h.playerData.CurrentCrestID;
  float now=Time.time,dt=now-last;
  if(id!=crest){count=0;sum=0;crest=id;}
  if(dt>0 && dt<.7f){
   count++;sum+=dt;
   if(count<=4 || count%10==0)log.LogInfo("Auto cadence "+id+" requests="+count+" last_ms="+(int)(dt*1000)+" avg_ms="+(int)(sum*1000/count));
  }
  last=now;
 }
}

internal static class Confirm {
 internal static float Confidence(float score,float time,float spread,float gap,float uncertainty,bool repeat){
  if(score==float.MaxValue || time>.225f || gap>.115f || spread>.185f)return float.MaxValue;
  float risk=score+gap*1.6f+spread*.48f+Math.Min(.12f,time*uncertainty*.12f);
  if(time>.095f)risk+=(time-.095f)*.88f;
  return risk>(repeat?.135f:.255f)?float.MaxValue:risk;
 }
 // Never promote a generic hero hit or a SpinBall state alone to a direct match.
 internal static bool SpinName(string name){
  string key=name.Replace(" ","").Replace("_","").Replace("-","");
  return key.Equals("SpinSlashRage",StringComparison.OrdinalIgnoreCase) ||
         key.Equals("SpinSlashRage(Clone)",StringComparison.OrdinalIgnoreCase) ||
         key.Equals("SpinSlash",StringComparison.OrdinalIgnoreCase) ||
         key.Equals("SpinSlash(Clone)",StringComparison.OrdinalIgnoreCase);
 }
 internal static string Attribution(bool owned,bool spin,bool hero,bool needle,bool known){
  if(!known)return "unknown";
  if(owned && spin && hero && needle)return "roll";
  return !hero && !owned && !needle?"external":"unknown";
 }
 // TakeDamage writes the immediate recipient's HP for forwarded hits.
 internal static bool Debited(int before,int after){
  return before>0 && after<before;
 }
 internal static bool Ended(bool root,int after,bool dead){
  return root && (after<=0 || dead);
 }
 internal static string Evidence(bool roll,bool external,bool hp,bool elsewhere,bool interrupted){
  return roll?"roll":external?"external":hp?"unknown":elsewhere?"other_enemy":interrupted?"interrupted":"unconfirmed";
 }
 internal static string Outcome(bool hp,bool direct,bool other){
  return direct?"target_damage":hp?"target_hp_only":other?"other_only":"unconfirmed";
 }
}
// A diagonal roll can touch a flank long before its center gets close
// to the target center. Test the actual curve over a physics step.
internal struct DiagonalArc {
 internal float span,forward,rise,delay,spacing,radius;
 internal int sign;
 internal static bool Underfoot(float x,float halfWidth){
  return Math.Abs(x)<=halfWidth+.16f;
 }
 internal bool Init(float x,float depth,float w,float h,float vx,float vy,float ex,float ey,int side,
                    float reach,float travel,float duration,float dt,float noise,bool instant,bool rage){
  if(depth<.48f || depth-h>reach || x*side<.24f || w<.04f || h<.04f || dt<=0 || dt>.034f)return false;
  if(depth<.85f && Math.Abs(x)>w+.64f)return false;
  sign=side;
  span=Math.Max(.095f,Math.Min(.21f,duration*.62f));
  forward=travel+Math.Max(-.32f,Math.Min(.32f,vx*side*.024f));
  rise=Math.Max(-.40f,Math.Min(.54f,vy*(instant?.015f:.042f)));
  delay=instant?0:.035f;
  spacing=Math.Max(.005f,dt*.5f);
  radius=(rage?.35f:.29f)-Math.Min(.09f,noise*.018f);
  return Math.Abs(x)-w<=.38f+forward+radius+Math.Min(1.15f,Math.Max(0,-ex*side)*(span+delay))
   && depth-h<=2.26f-rise+radius+Math.Min(1.15f,Math.Max(0,ey)*(span+delay));
 }
 internal void Point(float t,out float px,out float py){
  float u=(t-delay)/span;
  px=sign*(.38f+forward*u);
  py=rise-.58f-1.68f*u*u;
 }
 internal bool Candidate(int index,float x,float depth,float w,float h,float ex,float ey,out float time){
  time=delay+spacing+index*(span-2*spacing)/20f;
  if((ex*ex+ey*ey)*time*time>1.44f)return false;
  for(int k=-1;k<=1;k++){
   float t=time+k*spacing,px,py;
   Point(t,out px,out py);
   float a=Math.Max(0,Math.Max(Math.Abs(px-x-ex*t),Math.Abs(px-x-ex*t*.5f))-w);
   float b=Math.Max(0,Math.Max(Math.Abs(py+depth-ey*t),Math.Abs(py+depth-ey*t*.5f))-h);
   if(a*a+b*b>radius*radius)return false;
  }
  return true;
 }
}
internal static class Recontact {
 internal static bool Valid(float x,float depth,float halfH,float range,int side,float age,float noise,float ox,float oy){
  return age>=0 && age<.10f && depth>=.48f && depth-halfH<=range && x*side>=-.12f &&
   ox*side>=-.1f && oy<-.15f && ox*ox+oy*oy<=6.25f && noise<4f;
 }
 // Use a small fraction of the 0.40 roll radius. Require consecutive
 // samples and margin for velocity error even if the enemy slows down.
 internal static float Radius(float t,float noise){
  return Math.Max(0,.165f-t*noise*.5f);
 }
}
// Short continuous overlap can be safe even when the center of a wide
// enemy lies outside the best-scoring arc. No scene queries in this filter.
internal struct LinkProbe {
 internal float at,spacing,span,advance;
 float rise;
 int direction;
 internal void Point(float t,out float x,out float y){
  float u=t/span;
  x=direction*(.38f+advance*u);y=rise-.58f-1.68f*u*u;
 }
 internal bool Find(float x,float depth,float w,float h,float vx,float vy,float ex,float ey,int side,
                    float range,float travel,float duration,float dt,float age,float noise,bool sweep=false,float after=-1f){
  if(age<0 || age>=.12f || depth<.48f || depth-h>range || x*side<-.15f || w<=.08f || h<=.08f)return false;
  if(depth<1.05f && Math.Abs(x)>w+.35f)return false;
  direction=side;
  span=Math.Max(.095f,Math.Min(.21f,duration*.62f));
  advance=travel+Math.Max(-.32f,Math.Min(.32f,vx*side*.024f));
  rise=Math.Max(-.4f,Math.Min(.54f,vy*.015f));
  spacing=Math.Max(.006f,Math.Min(.012f,dt*.5f));
  float until=Math.Min(.12f-age,Math.Min(span,.105f));
  int run=0;
  for(int i=0;i<=18;i++){
   float t=i*spacing;
   if(t>until)break;
   float px,py;Point(t,out px,out py);
   float margin=.055f+Math.Min(.16f,t*noise);
   float dx=Math.Max(Math.Abs(px-x-ex*t),Math.Abs(px-x-ex*t*.45f));
   float dy=Math.Max(Math.Abs(py+depth-ey*t),Math.Abs(py+depth-ey*t*.45f));
   if(sweep){
    float a=Math.Max(0,dx-w),b=Math.Max(0,dy-h),rad=Recontact.Radius(t,noise);
    if(rad<=0 || a*a+b*b>rad*rad){run=0;continue;}
   }else if(dx+margin>w || dy+margin>h){run=0;continue;}
   if(++run>=3 && t-spacing>after){at=t-spacing;return true;}
  }
  return false;
 }
}
// Recheck only automatic attacks. All gaps are squared distances to the collider.
internal struct RollForecast {
 internal float time,advance,span,step,leadLoss,margin,gap,guard,ex,ey,score;
 internal bool shallow,cross,link,sweep,reuse,diagonal;
 internal int contactIndex,retry;
 internal bool Prepare(float x,float depth,float width,int side,float vx,float vy,float uncertainty){
  ex=vx;ey=vy;
  shallow=depth<1.05f && Math.Abs(x)>width+.55f;
  cross=x*side<-.18f;
  float leadSq=(vx*vx+vy*vy)*time*time;
  if(!shallow && !cross && leadSq<.09f && uncertainty*time<.18f)return false;
  // Test a shorter lead if the enemy brakes before contact.
  leadLoss=Math.Min(.6f,(cross?.42f:.30f)+.035f*uncertainty);
  guard=float.MaxValue;
  margin=shallow?Math.Min(.14f,(1.05f-depth)*.4f):0;
  return true;
 }
 internal void Offset(int side,float dt,out float dx,out float dy){
  float u=Math.Max(0,Math.Min(1,step+dt/span));
  float actual=(u-step)*span;
  float lost=time*leadLoss-actual*(1-leadLoss);
  dx=side*advance*(u-step)+ex*lost;
  dy=-1.68f*(u*u-step*step)+ey*lost-margin;
 }
 // Braking can shift contact to either side of the expected tick.
 internal void Sample(float distanceSq){guard=Math.Min(guard,distanceSq);}
 internal float Adjust(float original,bool rage){
  if(original==float.MaxValue || guard>(rage?.26f:.16f))return float.MaxValue;
  // At long leads, reject a marginal intercept if braking alone removes
  // most of the hit radius. Immediate contacts keep the existing gates.
  if(time>.10f && Math.Abs(ex)*time>1.5f && guard>(rage?.16f:.10f))return float.MaxValue;
  // Only charge for additional exposure beyond the nominal closest point.
  float penalty=Math.Max(0,guard-gap-.01f)*(cross?.85f:.6f);
  float result=original+penalty;
  return result>.255f?float.MaxValue:result;
 }
 // Extra opportunities require a central contact even with reduced lead.
 internal bool Stable(){
  return time>0 && time<=.14f && !shallow && !cross && score<=.16f && gap<=.015f && guard<=.03f;
 }
 internal string Details(){
  return " forecast=1 diagonal="+diagonal+" link="+link+" sweep="+sweep+" reuse="+reuse+" retry="+retry+" contact_index="+(reuse?contactIndex:-1)+" predicted_ms="+(int)(time*1000)+" shallow="+shallow+" cross="+cross+
   " score="+score.ToString("F3")+" gap_sq="+gap.ToString("F3")+" guard_sq="+guard.ToString("F3")+
   " enemy_vx="+ex.ToString("F2")+" enemy_vy="+ey.ToString("F2");
 }
}
internal static class SpinAuditChain {
 static HealthManager victim;
 static float start;
 static int hp,id;
 static bool pending,hpDrop,direct,other,rapid;
 static Vector2 initial;
 static float noHitUntil;
 static HealthManager missed;
 static Vector2 missedAt;
 static BepInEx.Logging.ManualLogSource logger;
 static readonly FieldInfo evade=AccessTools.Field(typeof(HealthManager),"evasionByHitRemaining");
 internal static bool Evading(HealthManager e){
  return evade!=null && e && (float)evade.GetValue(e)>0;
 }
 internal static void Init(BepInEx.Logging.ManualLogSource l,string key){
  logger=l;
  try{
   var m=AccessTools.Method(typeof(HealthManager),"TakeDamage",new Type[]{typeof(HitInstance)});
   new Harmony(key+".audit").Patch(m,prefix:new HarmonyMethod(typeof(SpinAudit),"Before"),postfix:new HarmonyMethod(typeof(SpinAudit),"After"));
   logger.LogInfo("Spin audit v3 ready state="+typeof(SpinAudit).FullName);
  }catch(Exception ex){logger.LogWarning("HP-only audit: "+ex.Message);}
 }
 static HeroController actor;
 static int budget=64, samples, unknownBudget=16;
 static bool external,elsewhere,legacyDirect,legacyHp,warned;
 static string launch;
 internal static void RecordLaunch(HeroController h){
  if(!pending || actor!=h)return;
  try{if(h.crestAttacksFSM)launch=Token(h.crestAttacksFSM.ActiveStateName);}
  catch(Exception ex){Warn(ex);}
 }
 internal struct Snapshot {
  internal int attempt,before,partBefore;
  internal HealthManager recipient;
  internal bool target,bladeMode;
  internal string part,owner;
 }
 static string Token(string value){
  return String.IsNullOrEmpty(value)?"-":value.Replace(' ','_').Replace('\n','_').Replace('\r','_').Replace('\t','_');
 }
 static void Warn(Exception ex){
  if(!warned){warned=true;logger.LogWarning("Spin audit fallback: "+ex.Message);}
 }
 public static void Before(HealthManager __instance,out Snapshot __state){
  __state=new Snapshot();
  if(!__instance)return;
  if(Blade.Watching()){
   var recipient=__instance.SendDamageTo;
   if(!recipient)recipient=__instance;
   if(Blade.IsTarget(recipient))__state=new Snapshot{bladeMode=true,recipient=recipient,before=recipient.hp};
   return;
  }
  if(!pending || Time.time-start>.32f)return;
  try{
   // Resolve before a lethal hit invalidates CombatFilter.Owner.
   var root=__instance;
   for(int i=0;i<8 && root.SendDamageTo && root.SendDamageTo!=root;i++)root=root.SendDamageTo;
   var paid=__instance.SendDamageTo;
   if(!paid)paid=__instance;
   __state=new Snapshot{attempt=id,before=paid.hp,partBefore=__instance.hp,recipient=paid,
    target=victim && root==victim && paid==victim,
    part=Token(__instance.name),owner=Token(root.name)};
  }catch(Exception ex){Warn(ex);}
 }
 public static void After(HealthManager __instance,HitInstance __0,Snapshot __state){
  if(__state.bladeMode){
   try{Blade.Damage(__0,__state.recipient,__state.before);}catch(Exception ex){Warn(ex);}
   return;
  }
  if(!pending || __state.attempt!=id || __state.before<=0 || Time.time-start>.32f)return;
  try{
   var paid=__state.recipient;
   if(object.ReferenceEquals(paid,null))return;
   int after=paid.hp;
   bool fell=Confirm.Debited(__state.before,after);
   bool viaPart=!object.ReferenceEquals(paid,__instance);
   bool target=__state.target && object.ReferenceEquals(paid,victim);
   if(target && Confirm.Ended(true,after,paid.isDead))lethal=true;
   if(fell && target){
    legacyHp=true;
    if(__0.Source && __0.Source.name.IndexOf("SpinSlash",StringComparison.OrdinalIgnoreCase)>=0)legacyDirect=true;
   }
   if(fell && target){hpDrop=true;Interval(ref lastDrop,ref dropId,ref dropAt,ref dropMs);}
   if(fell && !target)elsewhere=true;
   if(!fell && (budget<=0 || samples>=4))return;
   var src=__0.Source;
   bool spin=false,owned=false;
   string path="";
   var node=src?src.transform:null;
   for(int i=0;i<10 && node;i++,node=node.parent){
    if(actor && node==actor.transform){owned=true;break;}
    spin|=Confirm.SpinName(node.name);
    path+=(i==0?"":"/")+Token(node.name);
   }
   string kind=Confirm.Attribution(owned,spin,__0.IsHeroDamage,__0.IsNailTag || __0.AttackType==AttackTypes.Nail,src);
   if(fell){
    if(kind=="roll"){
     if(target){
      if(!direct)forwarded=viaPart;
      direct=true;linkOpen=!lethal;
      if(src && src.name.IndexOf("SpinSlashRage",StringComparison.OrdinalIgnoreCase)>=0)rageSource=true;
      Interval(ref lastDirect,ref directId,ref directAt,ref directMs);
      RememberContact(src,__instance);
     }
     else other=true;
    }
    if(target && kind=="external")external=true;
   }
   bool diagnostic=fell && target && kind=="unknown" && unknownBudget>0;
   if((budget>0 || diagnostic) && samples<4){
    if(budget>0)budget--;else unknownBudget--;
    samples++;
    var fsm=actor?actor.crestAttacksFSM:null;
    logger.LogInfo("RollTrace id="+id+" target="+target+" part="+__state.part+" owner="+__state.owner+
     " source="+Token(path)+" owned="+owned+" type="+__0.AttackType+" hero="+__0.IsHeroDamage+
     " nail="+__0.IsNailTag+" state="+Token(fsm?fsm.ActiveStateName:null)+" hp="+__state.before+"->"+after+
     " forwarded="+viaPart+" part_hp="+__state.partBefore+"->"+__instance.hp+" kind="+kind+" elapsed_ms="+(int)((Time.time-start)*1000));
   }
  }catch(Exception ex){Warn(ex);}
 }
 internal static bool Repeat(HealthManager e,Vector2 pos){
  return missed && Time.time<noHitUntil && CombatFilter.Owner(e)==missed && (pos-missedAt).sqrMagnitude<.16f;
 }
 // First target HP event per attempt; source-confirmed rolls are timed separately.
 static HealthManager lastDrop,lastDirect;
 static float dropAt,directAt;
 static int dropId,directId,dropMs,directMs;
 static void Interval(ref HealthManager prior,ref int attempt,ref float at,ref int ms){
  if(attempt==id)return;
  float now=Time.time;
  if(attempt==id-1 && prior && prior==victim)ms=(int)Math.Round((now-at)*1000);
  attempt=id;prior=victim;at=now;
 }
 static bool linkOpen,lethal,contact,rageAtStart,rageSource,forwarded;
 static string lastCheck;
 static int noted,diagnostics=32;
 internal static void Check(string reason){
  if(linkOpen && !lethal && directId==id && Time.time-directAt<=.12f)lastCheck=reason;
 }
 static void Review(){
  if(diagnostics<=0 || directId!=id || noted==id || lethal || !direct || Time.time-directAt<=.12f)return;
  noted=id;diagnostics--;
  logger.LogInfo("RollGap id="+id+" last_check="+(lastCheck??"none")+" sampled="+contact);
 }
 static Vector2 origin;
 static readonly Vector2[] footprint=new Vector2[5];
 static int points,pointUsed=-1;
 static int direction;
 static Collider2D part;
 // A point shared by both colliders on the first physics tick can be
 // reused only on the very next roll of the same side and against that part.
 static void RememberContact(GameObject src,HealthManager hit){
  if(!actor || !src || !hit || lethal || !rapid || contact)return;
  float elapsed=Time.time-start;
  if(elapsed<-.001f || elapsed>Math.Min(.022f,Time.fixedDeltaTime+.002f))return;
  var slash=src.GetComponent<Collider2D>();var body=SlabTargets.Box(hit);
  if(!slash || !body || !slash.enabled || !body.enabled)return;
  Vector2 a=slash.ClosestPoint(body.bounds.center);
  Vector2 b=body.ClosestPoint(slash.bounds.center);
  var shared=(a+b)*.5f;
  // Record only points belonging to both live colliders. Retain the
  // midpoint first, then nearby interior points for the rebound.
  CapturePoint(slash,body,shared);
  CapturePoint(slash,body,Vector2.Lerp(a,b,.22f));
  CapturePoint(slash,body,Vector2.Lerp(a,b,.78f));
  CapturePoint(slash,body,shared+Vector2.right*.15f);
  CapturePoint(slash,body,shared-Vector2.right*.15f);
  part=body;contact=points>0;
 }
 static void CapturePoint(Collider2D slash,Collider2D body,Vector2 at){
  if(points>=footprint.Length || !slash.OverlapPoint(at) || !body.OverlapPoint(at))return;
  Vector2 local=at-origin;
  for(int i=0;i<points;i++)if((local-footprint[i]).sqrMagnitude<.0016f)return;
  footprint[points++]=local;
 }
 internal static int UsedPoint(){return pointUsed;}
 internal static bool Reuse(HeroController h,Collider2D box,Vector2 pos,Vector2 ev,int side,float range,float noise){
  if(!contact || box!=part || side!=direction || h.WarriorState.IsInRageMode!=rageAtStart)return false;
  Vector2 d=(Vector2)box.bounds.center-pos;
  float dt=Time.fixedDeltaTime;
  float age=LinkAge();
  if(dt>.024f || age+dt>.12f)return false;
  float half=box.bounds.extents.y;
  for(int i=0;i<points;i++){
   var offset=footprint[i];
   if(!Recontact.Valid(d.x,-d.y,half,range,side,age,noise,offset.x,offset.y))continue;
   if(!StillInside(box,pos,ev,dt,offset))continue;
   pointUsed=i;return true;
  }
  return false;
 }
 static bool StillInside(Collider2D box,Vector2 pos,Vector2 ev,float dt,Vector2 offset){
  var point=pos+offset;
  if(!CombatFilter.Clear(pos,point))return false;
  for(int i=0;i<3;i++){
   var future=point-ev*(i*.5f*dt);
   if(!box.OverlapPoint(future) || !box.OverlapPoint(future+Vector2.up*.08f) ||
      !box.OverlapPoint(future-Vector2.up*.08f) || !box.OverlapPoint(future+Vector2.right*.08f) ||
      !box.OverlapPoint(future-Vector2.right*.08f))return false;
  }
  return true;
 }
 internal static void BreakLink(){Check("interrupt");linkOpen=false;}
 internal static void ResetTarget(HealthManager e){
  if(e==lastDirect){linkOpen=false;lastDirect=null;}
  if(e==lastDrop)lastDrop=null;
  if(e==previous)previous=null;
 }
 internal static float LinkAge(){return Time.time-directAt;}
 internal static bool CanLink(HeroController h,HealthManager e){
  if(!linkOpen || lethal || !rapid || actor!=h || directId!=id || !lastDirect || !ExtraAllowed())return false;
  float age=LinkAge();
  return age>=0 && age<.12f && CombatFilter.Owner(e)==lastDirect;
 }
 static float cautionUntil;
 static bool extraAttempt;
 internal static bool ExtraAllowed(){return Time.time>=cautionUntil;}
 static string HalfSize(HealthManager e){
  var c=SlabTargets.Box(e);return c?c.bounds.extents.ToString("F2"):"-";
 }
 static HealthManager previous;
 static float previousAt;
 internal static void Begin(HeroController h,HealthManager e,int side,bool fast,RollForecast plan,bool early,bool extra){
  Finish("next");Review();lastCheck=null;
  victim=CombatFilter.Owner(e);
  if(!victim)return;
  initial=Beast.Point(e)-((Component)h).transform.position;
  origin=((Component)h).transform.position;direction=side;part=null;
  contact=lethal=rageSource=forwarded=false;points=0;pointUsed=-1;rageAtStart=h.WarriorState.IsInRageMode;
  linkOpen=false;extraAttempt=extra || plan.link || plan.diagonal;launch="-";actor=h;samples=0;external=elsewhere=legacyDirect=legacyHp=false;
  start=Time.time;hp=victim.hp;id++;hpDrop=direct=other=false;rapid=fast;pending=true;
  dropMs=directMs=-1;
  int interval=previous && previous==victim?(int)Math.Round((start-previousAt)*1000):-1;
  previous=victim;previousAt=start;
  logger.LogInfo("RollStart id="+id+" fast="+rapid+" early="+early+" extra="+extra+" request_ms="+interval+" room="+Token(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)+" audit=3 rage="+h.WarriorState.IsInRageMode+" side="+side+" delta="+initial.ToString("F2")+plan.Details()+" hero_v="+h.Body.linearVelocity.ToString("F2")+" half="+HalfSize(e)+" target="+victim.name);
 }
 internal static void Poll(){
  Review();
  if(!pending)return;
  if(victim && (victim.hp<hp || victim.isDead))legacyHp=hpDrop=true;
  if(legacyDirect || Time.time-start>=.32f)Finish("window");
 }
 internal static void Finish(string why){
  if(why=="interrupt")BreakLink();
  if(!pending)return;
  pending=false;
  if(victim && (victim.hp<hp || victim.isDead))legacyHp=hpDrop=true;
  if(extraAttempt && !direct && why!="interrupt")cautionUntil=Time.time+.6f;
  if(!legacyHp && why!="interrupt"){missed=victim;missedAt=initial;noHitUntil=Time.time+.3f;}
  logger.LogInfo("RollResult id="+id+" status="+Confirm.Outcome(hpDrop,direct,other)+" evidence="+Confirm.Evidence(direct,external,hpDrop,elsewhere,why=="interrupt")+" launch="+launch+" drop_ms="+dropMs+" direct_ms="+directMs+" external="+external+" elsewhere="+elsewhere+" dead="+(lethal || (victim && (victim.hp<=0 || victim.isDead)))+" dead_flag="+(victim && victim.isDead)+" forwarded="+forwarded+" rage_source="+rageSource+" sampled="+contact+" contact_count="+points+" other="+other+" reason="+why+" elapsed_ms="+(int)((Time.time-start)*1000));
 }
}
