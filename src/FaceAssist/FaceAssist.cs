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
using SpinAudit=SpinAuditFace;

public static class FaceRules {
 public static float RemainingPull(float now,float[] times,float[] distances){
  float left=.24f;
  for(int i=0;i<times.Length;i++)
   if(now>=times[i] && now-times[i]<.20f)left-=distances[i];
  return Math.Max(0,left);
 }
 public static float WanderPull(float dx,float input,float vx,float ex,float limit,float remaining){
  // Do not pull across center, against the stick, or away from an escaping player.
  if(!(limit>0 && remaining>0 && Math.Abs(dx)>.35f) || Math.Abs(dx)>2.8f)return 0;
  float sign=dx>0?1:-1;
  if(input*sign<-.15f || vx*sign< -2f)return 0;
  float gap=dx*sign+Math.Max(-.28f,Math.Min(.28f,(ex-vx)*sign*.025f));
  if(!(gap>.35f))return 0;
  float amount=Math.Min(Math.Min(limit,.18f),Math.Min(remaining,(gap-.35f)*.15f));
  return amount>=.01f?sign*amount:0;
 }
 public static bool Early(bool active,bool queued,bool waiting,bool eventSeen,bool diving){
  return active && queued && waiting && !eventSeen && diving;
 }
 public static bool Advance(bool fast,bool ours,bool airborne,float age){
  return fast && ours && airborne && age>=0 && age<.8f;
 }
 public static int Rebound(int count,int limit){
  return count>=1 && count<=limit ? limit+1 : count;
 }
 public static bool Follow(bool fast,bool fromAuto,bool seenAction,float age,bool allowed){
  return fast && fromAuto && seenAction && age>=0 && age<.8f && allowed;
 }
 public static int Direction(float x,float y,bool air,bool vertical,bool downAllowed){
  float ax=Math.Abs(x);
  if(vertical && Math.Abs(y)>ax && Math.Abs(y)>.35f){
   if(y>0)return 1;
   if(air && downAllowed)return 2;
   if(y < -1.4f || ax<.15f)return -1;
  }
  if(ax<.12f || Math.Abs(y)>2.4f)return -1;
  return 0;
 }
 // At the diagonal boundary, keep the last valid axis for a narrow band.
 public static int Aim(float x,float y,bool air,bool vertical,bool downAllowed,int previous){
  int dir=Direction(x,y,air,vertical,downAllowed);
  if(dir<0 || !vertical || Math.Abs(Math.Abs(x)-Math.Abs(y))>.14f)return dir;
  if(previous==0 && Math.Abs(x)>=.15f && Math.Abs(y)<=2.4f && (y>=-1.4f || (air && downAllowed)))return 0;
  if(previous==1 && y>.35f)return 1;
  if(previous==2 && air && downAllowed && y<-.35f)return 2;
  return dir;
 }
 public static bool Hit(float x,float depth,float halfW,float halfH,float vx,float vy,float ex,float ey,float reach,float windup,float speed,float duration,int sign,bool fast=false){
  return HitCost(x,depth,halfW,halfH,vx,vy,ex,ey,reach,windup,speed,duration,sign,fast)<float.MaxValue;
 }
 public static float HitCost(float x,float depth,float halfW,float halfH,float vx,float vy,float ex,float ey,float reach,float windup,float speed,float duration,int sign,bool fast){
  if(depth<.35f || depth-halfH>reach || (!fast && vy>1.5f))return float.MaxValue;
  float best=float.MaxValue;
  bool thrust=speed>0;
  float delay=thrust?Math.Min(.22f,windup):.055f;
  float dx=x+(ex-(thrust?0:vx))*delay;
  float dy=depth+((thrust?0:vy)-ey)*delay;
  float width=halfW+(thrust?.68f:.78f);
  float length=thrust?1.8f:2.25f;
  for(int i=0;i<=8;i++){
   float t=i*(thrust?Math.Min(.18f,duration):.045f)/8f;
   float gap=dy+((thrust?-speed:vy)-ey)*t;
   float side=dx+(ex-(thrust?sign*speed:vx))*t;
   if(gap>.22f && gap<=length+halfH && Math.Abs(side)<=width){
    float lateral=side/width;
    best=Math.Min(best,t+.16f*lateral*lateral+.012f*gap);
   }
  }
  return best;
 }
 public static bool Trigger(bool ground,float speed,int frame,int lastAttackFrame,bool fast=false){
  return !ground && (fast || speed<=1.5f) && frame!=lastAttackFrame;
 }
}
[BepInPlugin("local.silksong.face","普攻自动转向与下刺","3.25.0")]
public class FaceAssist:BaseUnityPlugin {
 static ConfigEntry<bool> enabledOpt,vertical,autoDown;
 static ConfigEntry<float> radius,reach,wanderPull;
 static float plannedShift;
 static readonly float[] pullTimes=new float[24],pullAmounts=new float[24];
 static int pullIndex,pullLogs;
 static void ApplyPull(HeroController h,HeroControllerStates s){
  float dx=plannedShift;plannedShift=0;
  if(dx==0 || s.shadowDashing || !s.downAttacking || s.onGround || Blocked(h) || !autoTarget || !Wanderer.Equipped(h) ||
     !h.acceptingInput || !h.Body || h.move_input*Math.Sign(dx)<-.15f || !CombatFilter.CanShift(h,dx))return;
  var body=h.Body;
  if(!CombatFilter.Exposed(autoTarget,((Component)h).transform.position,true))return;
  var before=body.position;
  body.position=before+Vector2.right*dx;
  pullTimes[pullIndex]=Time.time;pullAmounts[pullIndex]=Math.Abs(dx);
  pullIndex=(pullIndex+1)%pullTimes.Length;
  if(pullLogs++<16)log.LogInfo("WanderPull dx="+dx.ToString("F3")+" target="+autoTarget.name);
 }
 static bool hooked,failed,forcing;
 static int facing;
 static HealthManager selected;
 static FieldInfo anticipation,recovery,rebound,limit;
 static bool timing;
 static FieldInfo spike,burst,cancelRecovery;
 static bool immediate;
 static Downspike activeSpike;
 static void BeginNow(HeroController h,HeroControllerStates s){
  activeSpike=null;
  if(!immediate || !Quick() || !s.downSpikeAntic || s.onGround)return;
  var move=spike.GetValue(h) as Downspike;
  if(!move)return;
  var fx=burst.GetValue(h) as GameObject;
  if(h.Config.DownspikeBurstEffect && fx)fx.SetActive(true);
  anticipation.SetValue(h,0f);
  cancelRecovery.SetValue(h,false);
  s.downSpikeAntic=false;
  s.downSpiking=true;
  activeSpike=move;
  move.StartSlash();
 }
 public static void EarlyBounce(Downspike __instance,bool ___queuedBounce,bool ___waitForBounceTrigger,ref bool ___bounceTriggerHit,out bool __state){
  __state=false;
  if(!source || !activeSpike || activeSpike!=__instance || failed || !autoDown.Value || !fromAuto || !Quick())return;
  var s=source.cState;
  if(s==null || s.onGround || Blocked(source))return;
  __state=FaceRules.Early(Time.time-started<.8f,___queuedBounce,___waitForBounceTrigger,___bounceTriggerHit,s.downSpiking);
  if(__state)___bounceTriggerHit=true;
 }
 public static void AfterBounce(bool __state,ref bool ___queuedBounce,ref bool ___bounceTriggerHit){
  if(!__state)return;
  ___bounceTriggerHit=false;
  if(source && source.cState!=null && source.cState.downSpikeBouncing){
   ___queuedBounce=false;
   activeSpike=null;
   recovery.SetValue(source,source.Config.DownspikeRecoveryTime);
  }
 }

 static void AdvanceTimers(HeroController h,HeroControllerStates s){
  if(!timing || !FaceRules.Advance(Quick(),fromAuto && h==source,!s.onGround,Time.time-started))return;
  if(s.downSpikeAntic)anticipation.SetValue(h,h.Config.DownSpikeAnticTime);
  if(s.downSpikeRecovery)recovery.SetValue(h,h.Config.DownspikeRecoveryTime);
  if(s.downSpikeBouncing){
   int n=(int)rebound.GetValue(h);
   int done=FaceRules.Rebound(n,(int)limit.GetValue(h));
   if(n!=done){rebound.SetValue(h,done);if(immediate && !s.downSpiking && !s.downSpikeAntic)s.downSpikeBouncing=false;}
  }
 }
 static ConfigEntry<bool> fast;
 static bool fromAuto,seenAction;
 static HeroController source;
 static float started;
 static Func<HeroController,bool> canAct;
 static bool InAttack(HeroControllerStates s){
  return s.attacking || s.downAttacking || s.downSpiking || s.downSpikeAntic;
 }
 static int lastAttackFrame=-1;
 static Action<HeroController> attack;
 static Func<HeroController,bool> canDown;
 static BepInEx.Logging.ManualLogSource log;
 readonly StickGesture gesture=new StickGesture();
 ConfigEntry<KeyCode> speedKey;
 float until;
 string message;
 GUIStyle style;
 void OnDisable(){AutoPace.Stop();Blade.Stop("disabled");SpinAudit.Finish("interrupt");}
 void Update(){
  SpinAudit.Poll();
  // R3 suppresses LateUpdate, but normal attacks still need visibility history.
  if(hooked && !failed && Application.isFocused && Time.timeScale>0 && Time.frameCount%2==0){
   try{Observe(HeroController.instance);}catch(Exception ex){Suspend(ex);}
  }
  if(fast==null || speedKey==null)return;
  var pad=InControl.InputManager.ActiveDevice;
  bool pressed=pad!=null && pad.RightStickButton!=null && pad.RightStickButton.IsPressed;
  bool toggle=gesture.Read(pressed,Application.isFocused,Time.unscaledTime)==2;
  if(!Application.isFocused)return;
  if(!toggle && (speedKey.Value==KeyCode.None || !Input.GetKeyDown(speedKey.Value)))return;
  fast.Value=!fast.Value;AutoPace.Stop();Blade.Stop("toggle");
  fromAuto=false;seenAction=false;activeSpike=null;
  message=fast.Value?"全纹章极速 "+GlobalMultiplier().ToString("0.##")+" 倍":"全纹章极速已关闭";
  if(!autoDown.Value)message+="（自动下刺已关）";
  until=Time.unscaledTime+1.6f;
  Logger.LogInfo(message);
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
  GUI.Box(new Rect((Screen.width-340f)*.5f,Screen.height*.2f,340,48),message,style);
 }
 static ConfigEntry<float> globalFactor;
 static bool Quick(){return GlobalMultiplier()>1f;}
 public static bool ReaperFast(){return Quick();}
 public static float BeastMultiplier(){return GlobalMultiplier();}
 public static float GlobalMultiplier(){return fast!=null && fast.Value && globalFactor!=null ? globalFactor.Value : 1f;}
 static ConfigEntry<bool> beast;
 static ConfigEntry<float> travel;
 static bool IsBeast(HeroController h){return beast.Value && Beast.Equipped(h);}
 void Awake(){
  globalFactor=Config.Bind("空中下刺","全纹章极速倍率",10f,new ConfigDescription("1 关闭加速，2 至 10 缩短自动下攻的等待。普通和 R3 共用，保留各纹章动作及反弹保护。",new AcceptableValueRange<float>(1f,10f)));
  Logger.LogInfo("Global automatic pace ready multiplier="+globalFactor.Value);
  beast=Config.Bind("野兽纹章","启用野兽适配",true,"装备野兽纹章时按前滚轨迹判断，下刺动作由游戏执行。");
  travel=Config.Bind("野兽纹章","前滚预判距离",2.25f,new ConfigDescription("调整预测范围，不改变游戏实际移动距离。",new AcceptableValueRange<float>(1f,3.5f)));

  wanderPull=Config.Bind("漫游者纹章","下劈轻吸附距离",.10f,new ConfigDescription("普通模式自动下劈时向目标轻微横移，0 关闭。反向移动时不吸附，短按 R3 的追踪独立设置。",new AcceptableValueRange<float>(0f,.18f)));
  speedKey=Config.Bind("空中下刺","极速下刺快捷键",KeyCode.F7,"按键切换极速模式，手柄长按 R3 约半秒。");
  log=Logger;
  Blade.Init(Logger);SlabTargets.Init(Logger);CrestReach.Init(Logger);
  SpinAudit.Init(Logger,"local.silksong.faceassist");
  BeastSpeed.report=delegate(string msg){log.LogInfo(msg);};
  Logger.LogInfo("Warrior roll forecast v1 ready");
  Logger.LogInfo("SpinBall hunter pace enabled at multiplier >= 3");
  Logger.LogInfo("Target selection v3 ready");
  CombatFilter.Install("local.silksong.face.life");
  fast=Config.Bind("空中下刺","极速自动下刺",true,"自动下刺跳过前摇和空中收招等待，保留一次反弹物理更新。关闭可恢复原版节奏。");
  canAct=(Func<HeroController,bool>)Delegate.CreateDelegate(typeof(Func<HeroController,bool>),AccessTools.Method(typeof(HeroController),"CanAttackAction",Type.EmptyTypes));
  enabledOpt=Config.Bind("自动转向","启用普攻自动转向",true,"普通攻击时对准附近敌人。关闭后仍可单独使用自动下刺。");
  radius=Config.Bind("自动转向","感应距离",5f,new ConfigDescription("手动攻击时寻找目标的范围。",new AcceptableValueRange<float>(1f,10f)));
  vertical=Config.Bind("自动转向","上下方向锁定",true,"敌人在上方时上攻，空中可向下攻击。关闭后只辅助水平攻击。");
  autoDown=Config.Bind("空中下刺","自动触发下刺",true,"腾空时预测命中后自动下刺。");
  reach=Config.Bind("空中下刺","下刺触发距离",3.6f,new ConfigDescription("预测下刺能命中才出手。此值为检测距离上限，漫游者下劈轻吸附另设。",new AcceptableValueRange<float>(1f,6f)));
  var t=typeof(HeroController);
  anticipation=AccessTools.Field(t,"downSpikeTimer");
  recovery=AccessTools.Field(t,"downSpikeRecoveryTimer");
  rebound=AccessTools.Field(t,"downspike_rebound_steps");
  limit=AccessTools.Field(t,"DOWNSPIKE_REBOUND_STEPS");
  timing=anticipation!=null && recovery!=null && rebound!=null && limit!=null && anticipation.FieldType==typeof(float) && recovery.FieldType==typeof(float) && rebound.FieldType==typeof(int) && limit.FieldType==typeof(int);
  Logger.LogInfo("Rapid automatic downspike timers="+timing);
  attack=(Action<HeroController>)Delegate.CreateDelegate(typeof(Action<HeroController>),AccessTools.Method(t,"DoAttack",Type.EmptyTypes));
  canDown=(Func<HeroController,bool>)Delegate.CreateDelegate(typeof(Func<HeroController,bool>),AccessTools.Method(t,"CanDownAttack",Type.EmptyTypes));
  var target=AccessTools.Method(t,"Attack",new Type[]{typeof(Dir)});
  new Harmony("local.silksong.face").Patch(target,prefix:new HarmonyMethod(typeof(FaceAssist),"Choose"),transpiler:new HarmonyMethod(typeof(FaceAssist),"Inject"));
  try{
   var pace=new Harmony("local.silksong.face.pace");
   pace.Patch(AccessTools.Method(t,"Update",Type.EmptyTypes),prefix:new HarmonyMethod(typeof(FaceAssist),"BeforeFrame"));
   pace.Patch(AccessTools.Method(t,"FixedUpdate",Type.EmptyTypes),prefix:new HarmonyMethod(typeof(FaceAssist),"BeforeFrame"),postfix:new HarmonyMethod(typeof(FaceAssist),"AfterRebound"));
   Logger.LogInfo("Warrior early follow ready v2, combo v3, diagonal v1");
  }catch(Exception ex){Logger.LogWarning("Late follow only: "+ex.Message);}
  spike=AccessTools.Field(t,"currentDownspike");
  burst=AccessTools.Field(t,"downspikeBurstPrefab");
  cancelRecovery=AccessTools.Field(t,"allowAttackCancellingDownspikeRecovery");
  if(timing && spike!=null && burst!=null && cancelRecovery!=null){
   try{
    new Harmony("local.silksong.face").Patch(AccessTools.Method(typeof(Downspike),"TryDownBounce",Type.EmptyTypes),prefix:new HarmonyMethod(typeof(FaceAssist),"EarlyBounce"),postfix:new HarmonyMethod(typeof(FaceAssist),"AfterBounce"));
    immediate=true;
   }catch(Exception e){Logger.LogWarning("Fallback to 3.4 timing: "+e.Message);}
  }
  Logger.LogInfo("Immediate slash and bounce="+immediate);
  Logger.LogInfo("Wanderer horizontal assist max="+wanderPull.Value+"; predicted hit check, fast="+Quick()+". Four-way hook="+hooked+" lock="+enabledOpt.Value+" vertical="+vertical.Value+" autoDown="+autoDown.Value+" radius="+radius.Value+" reach="+reach.Value);
 }
 public static IEnumerable<CodeInstruction> Inject(IEnumerable<CodeInstruction> instructions){
  var list=new List<CodeInstruction>(instructions);
  for(int i=0;i+1<list.Count;i++){
   var m=list[i].operand as MethodInfo;
   if(m==null || m.Name!="TrySetCorrectFacing" || list[i+1].opcode!=OpCodes.Pop)continue;
   list.InsertRange(i+2,new CodeInstruction[]{new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(FaceAssist),"Turn"))});
   hooked=true;break;
  }
  return list;
 }
 static bool Blocked(HeroController h){
  var s=h.cState;
  return s==null || s.dead || s.isPaused || s.transitioning || s.wallSliding || s.wallClinging || s.wallScrambling || s.dashing || s.superDashing || s.isHarpoonDashing || s.isInCutsceneMovement || s.hazardDeath || s.hazardRespawning;
 }
 static void Observe(HeroController h){
  if(!h || !h.isActiveAndEnabled || Blocked(h) || (!enabledOpt.Value && (!autoDown.Value || h.cState.onGround)))return;
  var around=HealthManager.EnumerateActiveEnemies();
  if(around==null)return;
  var where=((Component)h).transform.position;
  bool warrior=IsBeast(h),bladeMode=Blade.Equipped(h);
  foreach(var e in around){
   if(!e || e.hp<=0 || e.isDead || (e.transform.position-where).sqrMagnitude>=121f)continue;
   bool visible=CombatFilter.Visible(e,where,warrior || bladeMode);
   if(visible)Beast.Sample(e);
   if(warrior && !h.cState.onGround && autoDown.Value){
    var d=Beast.Point(e)-where;
    if(Math.Abs(d.x)>=.24f && Math.Abs(d.x)<5f && d.y<-.35f && -d.y<reach.Value+1.6f && CombatFilter.Enemy(e))
     Watch(e,d,visible);
   }
  }
 }
 // Bounded diagnostics for airborne intervals with no RollStart event.
 static HealthManager watched;
 static float watchedSince,watchedAt,nextWait;
 static int waitBudget=36;
 static Vector2 watchedDelta;
 static bool watchedVisible;
 static void Watch(HealthManager e,Vector2 d,bool visible){
  if(waitBudget<=0)return;
  if(watchedAt==Time.time && watched && watchedDelta.sqrMagnitude<d.sqrMagnitude)return;
  if(watched!=e || Time.time-watchedAt>.09f)watchedSince=Time.time;
  watched=e;watchedDelta=d;watchedAt=Time.time;watchedVisible=visible;
 }
 static void WaitReason(string reason){
  if(waitBudget<=0 || !watched || Time.time-watchedAt>.09f || Time.time-watchedSince<.08f || Time.time<nextWait)return;
  nextWait=Time.time+.55f;waitBudget--;
  log.LogInfo("WarriorWait reason="+reason+" visible="+watchedVisible+" delta="+watchedDelta.ToString("F2")+" target="+watched.name);
 }
 static HealthManager recent;
 static float recentTime;
 static int recentDir;
 internal static void Forget(HealthManager e){if(e==recent)recent=null;}
 static void Remember(HealthManager e,int dir){recent=e;recentDir=dir;recentTime=Time.time;}
 static HealthManager autoTarget;
 static bool externalRoll;
 public static void ExternalRoll(bool on){externalRoll=on;}
 static int autoSide;
 static RollForecast autoPlan;
 static bool CanHit(HeroController h,bool early,bool extra){
  autoTarget=null;autoSide=0;plannedShift=0;
  bool pullOnly=false;
  float available=Wanderer.Equipped(h) && wanderPull.Value>0 && !h.cState.shadowDashing?FaceRules.RemainingPull(Time.time,pullTimes,pullAmounts):0;
  bool warrior=IsBeast(h),bladeMode=Blade.Equipped(h);
  float bestCost=float.MaxValue;int bestId=int.MaxValue;
  var pos=((Component)h).transform.position;
  var v=h.Body.linearVelocity;
  var cfg=h.Config;
  bool thrust=(int)cfg.DownSlashType==0 && cfg.DownspikeThrusts;
  var low=warrior || bladeMode?null:CrestReach.Get(h,2);
  int facingNow=h.cState.facingRight?1:-1;
  int sign=enabledOpt.Value?Flow.Intent(h.move_input,facingNow):(h.move_input>0?1:h.move_input<0?-1:facingNow);
  var all=HealthManager.EnumerateActiveEnemies();
  if(all==null)return false;
  foreach(var e in all){
   if(!e || !e.isActiveAndEnabled || e.isDead || e.hp<=0 || e.IsInvincible)continue;
   Vector3 pt=SlabTargets.Point(e);
   if(Math.Abs(pt.x-pos.x)>10 || Math.Abs(pt.y-pos.y)>reach.Value+5)continue;
   if(!CombatFilter.Enemy(e))continue;
   bool bladeLink=bladeMode && Quick() && Blade.CanLink(h) && Blade.Same(e);
   if(bladeMode && early && !bladeLink)continue;
   bool chain=bladeLink || (warrior && GlobalMultiplier()>=3f && SpinAudit.CanLink(h,e));
   if(!CombatFilter.Visible(e,pos,warrior || bladeMode) && !(chain && e==recent && CombatFilter.Exposed(e,pos,warrior || bladeMode)))continue;
   if(bladeMode){
    var center=Beast.Point(e)-pos;
    float shift=available>0?FaceRules.WanderPull(center.x,h.move_input,v.x,Beast.Velocity(e).x,wanderPull.Value,available):0;
    if(shift!=0 && (!CombatFilter.CanShift(h,shift) || !CombatFilter.Exposed(e,pos+Vector3.right*shift,true)))shift=0;
    for(int j=0;j<(enabledOpt.Value?2:1);j++){
     int side=j==0?sign:-sign;
     float cost=Blade.Score(h,e,pos,reach.Value,side,Quick(),early);
     bool assisted=cost==float.MaxValue;
     if(assisted && (shift==0 || (autoTarget && !pullOnly)))continue;
     float use=0;
     if(shift!=0){
      float aligned=Blade.Score(h,e,pos+Vector3.right*shift,reach.Value,side,Quick(),early);
      if(aligned<float.MaxValue && aligned<=cost){use=shift;if(assisted)cost=aligned;}
     }
     if(cost==float.MaxValue)continue;
     cost=Flow.Rank(cost+(side==sign?0:.02f),e==recent,Time.time-recentTime,h.move_input,center.x);
     if(bladeLink && !(Math.Abs(h.move_input)>.5f && h.move_input*center.x<-.3f))cost*=.72f;
     int key=e.GetInstanceID();
     if((pullOnly && !assisted) || Flow.Better(cost,key,bestCost,bestId)){
      autoTarget=e;autoSide=side;bestCost=cost;bestId=key;plannedShift=use;pullOnly=assisted;
     }
    }
    continue;
   }
   if(warrior){
    if(early && !BeastSpeed.Same(e))continue;
    var center=Beast.Point(e)-pos;
    int chosen=0,rank=int.MaxValue;
    float localBest=float.MaxValue;
    RollForecast localPlan=new RollForecast();
    for(int j=0;j<(enabledOpt.Value?2:1);j++){
     int side=j==0?sign:-sign;
     RollForecast plan;
     float score=Beast.AutoScore(h,e,pos,reach.Value,travel.Value,side,GlobalMultiplier()>=3f,out plan,extra);
     if(score>.42f || (extra && !plan.Stable()))continue;
     score=Flow.Rank(score+.006f*center.sqrMagnitude+(side==sign?0f:.035f),e==recent,Time.time-recentTime,h.move_input,center.x);
     if(chain && !(Math.Abs(h.move_input)>.5f && h.move_input*center.x<-.3f))score*=.70f;
     int path=Flow.PathRank(plan.diagonal,plan.sweep || plan.reuse);
     if(Flow.Prefer(score,path,0,localBest,rank,0)){
      chosen=side;rank=path;localBest=score;localPlan=plan;
     }
    }
    if(chosen==0)continue;
    int enemyId=e.GetInstanceID();
    // Only compare winners. A later side cannot evict an unrelated enemy.
    if(Flow.Prefer(localBest,localPlan.diagonal?1:0,enemyId,bestCost,autoTarget && autoPlan.diagonal?1:0,bestId)){
     autoTarget=e;autoSide=chosen;autoPlan=localPlan;bestCost=localBest;bestId=enemyId;
    }
    continue;
   }
   var c=SlabTargets.Box(e);
   float w=.28f,b=.32f;
   Vector2 ev=Vector2.zero;
   if(c && c.enabled){
    var box=c.bounds;
    if(box.extents.x>0 && box.extents.y>0 && box.extents.x<4 && box.extents.y<5){
     pt=box.center;w=box.extents.x;b=box.extents.y;
    }
    ev=Beast.Velocity(e);
   }
   if(low!=null && (pos.y-pt.y<.35f || pos.y-pt.y-b>reach.Value || !c || Beast.IsEvading(e) || Beast.IsEvading(e.SendDamageTo)))continue;
   float delay=thrust?(Quick() && timing?(immediate?0f:Time.deltaTime):cfg.DownSpikeAnticTime):0;
   float speed=thrust?Math.Abs(cfg.DownspikeSpeed):0;
   for(int j=0;j<(thrust && enabledOpt.Value?2:1);j++){
    int side=j==0?sign:-sign;
    float score=low!=null?CrestReach.Down(low,c,pos,v,ev,side,delay,speed,cfg.DownSpikeTime):FaceRules.HitCost(pt.x-pos.x,pos.y-pt.y,w,b,v.x,v.y,ev.x,ev.y,reach.Value,delay,speed,thrust?cfg.DownSpikeTime:0,side,Quick());
    if(score==float.MaxValue)continue;
    if(thrust){
     float distance=Math.Min(Math.Abs(pt.x-pos.x),Math.Max(0f,pos.y-pt.y-b-.8f));
     if(!CombatFilter.Clear(pos,pos+new Vector3(side*distance,-distance,0)))continue;
    }
    if(!CombatFilter.Clear(pos,pt))continue;
    if(!enabledOpt.Value)return true;
    float dx=pt.x-pos.x,dy=pt.y-pos.y;
    score=Flow.Rank(score+.006f*(dx*dx+dy*dy)+(side==sign?0:.035f),e==recent,Time.time-recentTime,h.move_input,dx);
    int key=e.GetInstanceID();
    if(Flow.Better(score,key,bestCost,bestId)){
     autoTarget=e;autoSide=thrust?side:0;bestCost=score;bestId=key;
    }
   }
  }
  return autoTarget!=null;
 }
 static int Pick(HeroController h,out int side){
  side=0;
  var origin=((Component)h).transform.position;
  bool air=!h.cState.onGround, down=air && canDown(h);

  bool warrior=IsBeast(h),bladeMode=Blade.Equipped(h);
  int facingNow=h.cState.facingRight?1:-1,bestId=int.MaxValue;
  float limit=radius.Value*radius.Value,best=float.MaxValue;
  int result=-1;
  var all=HealthManager.EnumerateActiveEnemies();
  if(all==null)return -1;
  foreach(var e in all){
   if(!e || !e.isActiveAndEnabled || e.hp<=0 || e.isDead || e.IsInvincible)continue;
   var pt=warrior || bladeMode?Beast.Point(e):SlabTargets.Point(e);var d=pt-origin;
   float dist=d.x*d.x+d.y*d.y;
   bool fly=SlabTargets.Special(e);
   if(!CombatFilter.Enemy(e) || !CombatFilter.Visible(e,origin,warrior || bladeMode))continue;
   var box=SlabTargets.Box(e);
   if(!box)continue;
   var edge=box.ClosestPoint(origin)-(Vector2)origin;
   if(edge.sqrMagnitude>limit)continue;
   int chosenSide=Math.Abs(d.x)<.15f?0:(d.x>0?1:-1);
   int previous=e==recent && Time.time-recentTime<.38f?recentDir:-1;
   int dir=FaceRules.Aim(d.x,d.y,air,vertical.Value,down,previous);
   if(fly && vertical.Value && d.y>.35f && edge.y>.12f && Math.Abs(edge.x)<Math.Abs(edge.y))dir=1;
   if(bladeMode && air && vertical.Value && down && (dir==2 || d.y< -1.05f)){
    // Manual input keeps the full windup.
    float left=Blade.Score(h,e,origin,reach.Value,-1,false);
    float right=Blade.Score(h,e,origin,reach.Value,1,false);
    if(Math.Min(left,right)<float.MaxValue){
     dir=2;chosenSide=left==right?Flow.Intent(h.move_input,facingNow):(left<right?-1:1);
    }else if(dir==2)dir=-1;
   }
   if(warrior && air && vertical.Value && down && (dir==2 || (d.y<-.48f && (d.y< -1.12f || Math.Abs(d.x)<.85f)))){
    bool instant=GlobalMultiplier()>=3f;
    float left=Beast.Score(h,e,origin,reach.Value,travel.Value,-1,instant);
    float right=Beast.Score(h,e,origin,reach.Value,travel.Value,1,instant);
    if(Math.Min(left,right)<float.MaxValue){dir=2;chosenSide=left==right?(h.cState.facingRight?1:-1):(left<right?-1:1);}
    else if(dir==2)dir=-1;
   }
   int aimSide=chosenSide==0?facingNow:chosenSide;
   dir=CrestReach.Aim(h,box,origin,d,vertical.Value,down,aimSide,dir,warrior || bladeMode);
   if(dir<0 || Physics2D.Linecast(origin,pt,1<<8).collider!=null)continue;
   float offAxis=dir==0?edge.y:(dir==2 && (warrior || bladeMode)?0:edge.x);
   float score=Flow.TargetCost(dist,edge.sqrMagnitude,offAxis,e==recent,Time.time-recentTime,h.move_input,d.x,facingNow);
   score=Beast.MovingCost(e,h,d,score);
   int key=e.GetInstanceID();
   if(!Flow.Better(score,key,best,bestId))continue;
   selected=e;result=dir;best=score;bestId=key;side=chosenSide;
  }
  return result;
 }
 public static void Choose(HeroController __instance,ref Dir __0){
  facing=0;selected=null;
  if(!hooked || failed)return;
  lastAttackFrame=Time.frameCount;
  if(!forcing){AutoPace.Stop();Blade.Stop("manual");}
  if(externalRoll){SpinAudit.Finish("interrupt");activeSpike=null;fromAuto=false;BeastSpeed.Stop();__0=Dir.downward;return;}
  if(forcing){__0=Dir.downward;if(autoTarget && enabledOpt.Value){selected=autoTarget;facing=autoSide;}return;}
  SpinAudit.Finish("interrupt");BeastSpeed.Stop();fromAuto=false;activeSpike=null;
  if(!enabledOpt.Value || (!vertical.Value && __0!=Dir.normal))return;
  try{
   if(Blocked(__instance) || Seafarer.Hooking(__instance))return;
   int side;int dir=Pick(__instance,out side);
   if(dir<0)return;
   __0=(Dir)dir;facing=side;Remember(selected,dir);
  }catch(Exception e){Suspend(e);}
 }
 public static void Turn(HeroController h){
  int side=facing;facing=0;
  if(side==0 || !CombatFilter.Exposed(selected,((Component)h).transform.position,IsBeast(h) || Blade.Equipped(h)))return;
  if(side>0 && !h.cState.facingRight)h.FaceRight();
  if(side<0 && h.cState.facingRight)h.FaceLeft();
 }
 static void Suspend(Exception e){failed=true;log.LogWarning("Assist suspended: "+e);}
 public static void BeforeFrame(HeroController __instance){
  if(fromAuto && (BeastSpeed.Running(__instance) || Blade.Confirmed(__instance)))TryDown(false,true);
 }
 public static void AfterRebound(HeroController __instance){
  if(fromAuto && (BeastSpeed.Running(__instance) || Blade.Confirmed(__instance)))TryDown(true,false);
 }
 void LateUpdate(){TryDown(false,false);}
 // AirChain suppresses this shared entry point during R3 pursuit.
 static void TryDown(bool early,bool prime){
  if(!hooked || failed || !autoDown.Value || Time.timeScale<=0 || !Application.isFocused)return;
  try{
   var h=HeroController.instance;
   if(!h || !h.isActiveAndEnabled || Blocked(h)){AutoPace.Stop();Blade.Stop("blocked");SpinAudit.BreakLink();fromAuto=false;return;}
   var s=h.cState;
   if(s.onGround || h!=source || s.recoiling || s.evading || s.isUsingSilkSkill || s.isToolThrowing){SpinAudit.BreakLink();fromAuto=false;}
   bool bladeMode=Blade.Equipped(h);
   if(!early && !prime)AutoPace.Tick(h,GlobalMultiplier());
   if(bladeMode && (early || prime)){
    if(!fromAuto || h!=source || !Quick() || !Blade.Confirmed(h))return;
    if(prime){Blade.Prime(h,Quick());return;}
    if(lastAttackFrame==Time.frameCount)return;
   }else if(early || prime){
    if(!fromAuto || h!=source || !IsBeast(h) || GlobalMultiplier()<3f || (early && lastAttackFrame==Time.frameCount))return;
    if(prime){
     if(!Time.inFixedTimeStep || SpinAudit.ExtraAllowed())BeastSpeed.Prime(h,Time.inFixedTimeStep);
     return;
    }
   }
   Blade.Tick(h,Quick());
   if(bladeMode){
    if(s.isInCancelableFSMMove || s.downSpikeBouncing || s.downSpikeRecovery || Blade.Active(h))return;
   }else if(!IsBeast(h))AdvanceTimers(h,s);else BeastSpeed.Tick(h,Quick() && GlobalMultiplier()>1f);
   SpinAudit.Check("recovery_or_input");
   if(early && !(bladeMode?Blade.CanLink(h):BeastSpeed.Follow(h,true)))return;
   bool extra=early && !bladeMode && BeastSpeed.Extra(h);
   if(extra && !SpinAudit.ExtraAllowed())return;
   bool observeWait=!early && IsBeast(h) && !s.onGround;
   if(!AutoPace.Ready(h,GlobalMultiplier()))return;
   if(!h.acceptingInput){if(observeWait)WaitReason("input");return;}
   if(fromAuto && InAttack(s))seenAction=true;
   if(s.onGround || s.evading || s.backDashing || s.airDashing || s.attacking || s.downSpiking || s.downSpikeAntic || (Quick()?s.downAttacking:(s.downSpikeBouncing || s.downSpikeRecovery)) || s.isBinding || s.focusing || s.swimming || s.isUsingSilkSkill || s.isToolThrowing || s.recoiling || s.nailCharging || s.casting || s.mantling || s.parrying || s.floating || s.umbrellaFloating || s.isCaptured || s.inWalkZone){if(observeWait)WaitReason("action");return;}
   if(!FaceRules.Trigger(s.onGround,h.Body.linearVelocity.y,Time.frameCount,lastAttackFrame,Quick()))return;
   // Only expose an already elapsed recovery to the game's attack checks.
   bool expired=extra && s.downSpikeRecovery;
   bool commit=false;
   if(expired)s.downSpikeRecovery=false;
   try{
    if(!h.CanAttack() && (bladeMode || IsBeast(h) || !FaceRules.Follow(Quick(),fromAuto,seenAction,Time.time-started,canAct(h)))){if(observeWait)WaitReason("cooldown");return;}
    if(IsBeast(h) && (s.isInCancelableFSMMove || (!Quick() && (s.downSpikeBouncing || s.downSpikeRecovery)))){if(observeWait)WaitReason("fsm");return;}
    if(!canDown(h)){if(observeWait)WaitReason("down_recovery");return;}
    SpinAudit.Check("target");
    if(!CanHit(h,early,extra)){if(observeWait)WaitReason(watchedVisible?"trajectory":"visibility");return;}
    // cState.onGround can clear before the feet leave the ground probes.
    if((bladeMode || IsBeast(h)) && h.CheckTouchingGround(true)){SpinAudit.Check("ground");if(observeWait)WaitReason("ground");return;}
    commit=true;
   }finally{if(expired && !commit)s.downSpikeRecovery=true;}
   watched=null;
   lastAttackFrame=Time.frameCount;
   if(autoTarget && enabledOpt.Value)Remember(autoTarget,2);
   AutoPace.Begin(h,GlobalMultiplier(),!bladeMode && !IsBeast(h));
   if(bladeMode)Blade.Arm(h,autoTarget,Quick(),autoSide,early);
   if(IsBeast(h))BeastSpeed.Arm(autoTarget);
   if(IsBeast(h))SpinAudit.Begin(h,autoTarget,autoSide,GlobalMultiplier()>=3f,autoPlan,early,extra);
   Cadence.Note(h,log);
   forcing=true;
   try{attack(h);}finally{forcing=false;}
   if(plannedShift!=0)ApplyPull(h,s);
   source=h;started=Time.time;fromAuto=true;seenAction=InAttack(s);
   if(bladeMode){activeSpike=null;Blade.Tick(h,Quick());}
   else if(!IsBeast(h)){AdvanceTimers(h,s);BeginNow(h,s);}else{if(Quick())BeastSpeed.Start(h,GlobalMultiplier());SpinAudit.RecordLaunch(h);}
  }catch(Exception e){Suspend(e);}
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
 public static void ResetLife(HealthManager __instance){ended.Remove(__instance);seen.Remove(__instance);SlabTargets.Reset(__instance);SpinAudit.ResetTarget(__instance);Blade.ResetLife(__instance);Beast.Forget(__instance);FaceAssist.Forget(__instance);}
 public static void Died(HealthManager __instance){
  seen.Remove(__instance);
  ended.GetValue(__instance,delegate(HealthManager unused){return new object();});
  
 }
 internal static bool Body(HealthManager e){
  object token;
  if(!e || !e.isActiveAndEnabled || e.hp<=0 || e.isDead || e.IsInvincible || ended.TryGetValue(e,out token))return false;
  if(e.GetComponentInParent<Corpse>())return false;
  string name=e.name;
  foreach(var part in debris)if(name.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0)return false;
  var fx=e.GetComponent<EnemyDeathEffects>();
  if(fx && fired!=null && (bool)fired.GetValue(fx))return false;
  return true;
 }
 internal static HealthManager Owner(HealthManager target){
  var e=target;
  for(int i=0;i<8;i++){
   if(!Body(e))return null;
   var parent=e.SendDamageTo;
   if(object.ReferenceEquals(parent,null))return e;
   if(!parent || parent==e)return null;
   e=parent;
  }
  return null;
 }
 internal static bool Alive(HealthManager target){
  if(!Owner(target))return false;
  var c=SlabTargets.Box(target);
  if(!c && SlabTargets.Special(target))return false;
  if(c && (!c.enabled || (c.attachedRigidbody && !c.attachedRigidbody.simulated)))return false;
  var t=target.transform.parent;
  for(int i=0;i<4 && t;i++,t=t.parent){
   var other=t.GetComponent<HealthManager>();
   if(other && !Body(other))return false;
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
 internal static bool CanShift(HeroController h,float shift){
  if(!h.Body || shift==0 || Math.Abs(shift)>.18f)return false;
  return h.Body.Cast(Vector2.right*Math.Sign(shift),Solid(),hits,Math.Abs(shift)+.035f)==0;
 }
 internal static bool Clear(Vector3 a,Vector3 b){
  return Physics2D.Linecast(a,b,Solid(),hits)==0 && Physics2D.OverlapPoint(b,Solid(),overlap)==0;
 }
 internal static bool Exposed(HealthManager e,Vector3 pos,bool warrior=false){
  if(!Alive(e))return false;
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
   // A ledge directly below the hero need not block a diagonal arc.
   // The center, target point, top and roll segments still have to be clear.
   if(!warrior || DiagonalArc.Underfoot(center.x-pos.x,bounds.extents.x)){
    int count=Physics2D.Raycast(pos,Vector2.down,Solid(),hits,pos.y-center.y);
    if(count>0 && hits[0].point.y>=center.y-.03f)return false;
   }
  }
  return true;
 }
 internal static bool Visible(HealthManager e,Vector3 pos,bool warrior=false){
  if(!e)return false;
  if(!Exposed(e,pos,warrior)){seen.Remove(e);return false;}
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
internal static class SpinAuditFace {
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
