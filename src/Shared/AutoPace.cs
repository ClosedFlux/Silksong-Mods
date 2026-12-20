using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// Both modes share the selected multiplier, but own their own attack state.
internal static class PaceRules {
 internal static float Gate(float factor){
  return factor>1f?.15f/Math.Min(10f,factor):0;
 }
 internal static bool Ready(float age,float factor){
  return age>=0 && age+.0001f>=Gate(factor);
 }
 internal static float Advance(float duration,float factor){
  return duration*(1f-1f/Math.Max(1f,Math.Min(10f,factor)));
 }
}
internal static class AutoPace {
 static readonly FieldInfo antic=AccessTools.Field(typeof(HeroController),"downSpikeTimer");
 static readonly FieldInfo recovery=AccessTools.Field(typeof(HeroController),"downSpikeRecoveryTimer");
 static readonly FieldInfo cooldown=AccessTools.Field(typeof(HeroController),"attack_cooldown");
 static readonly FieldInfo steps=AccessTools.Field(typeof(HeroController),"downspike_rebound_steps");
 static readonly FieldInfo limit=AccessTools.Field(typeof(HeroController),"DOWNSPIKE_REBOUND_STEPS");
 static HeroController actor;
 static string crest;
 static float began;
 static bool generic,prepared;
 internal static void Stop(){actor=null;}
 internal static void Begin(HeroController h,float factor,bool standard){
  Stop();
  if(factor<=1 || !h || h.playerData==null || Beast.Equipped(h))return;
  actor=h;crest=h.playerData.CurrentCrestID;began=Time.time;generic=standard;prepared=false;
 }
 static bool Valid(HeroController h,float factor){
  if(!actor)return false;
  if(!h || h!=actor || h.playerData==null || h.playerData.CurrentCrestID!=crest || factor<=1 || Time.time-began>.55f){Stop();return false;}
  var s=h.cState;
  if(s==null || s.dead || s.onGround || s.transitioning || s.dashing || s.evading || s.recoiling || s.isBinding || s.isUsingSilkSkill || s.isToolThrowing || s.casting){Stop();return false;}
  return true;
 }
 internal static bool Ready(HeroController h,float factor){
  return !Valid(h,factor) || PaceRules.Ready(Time.time-began,factor);
 }
 internal static void Tick(HeroController h,float factor){
  if(!Valid(h,factor) || !generic)return;
  var s=h.cState;
  if(!prepared && s.downSpikeAntic && antic!=null){
   float wanted=PaceRules.Advance(h.Config.DownSpikeAnticTime,factor);
   if((float)antic.GetValue(h)<wanted)antic.SetValue(h,wanted);
   prepared=true;
  }
  if(!s.downSpikeBouncing || steps==null || limit==null || cooldown==null || recovery==null ||
     s.downSpiking || s.downSpikeAntic || s.isInCancelableFSMMove || (int)steps.GetValue(h)<1)return;
  float left=Math.Max(0,PaceRules.Gate(factor)-(Time.time-began));
  if((float)cooldown.GetValue(h)>left)cooldown.SetValue(h,left);
  if(s.downSpikeRecovery)recovery.SetValue(h,h.Config.DownspikeRecoveryTime);
  steps.SetValue(h,(int)limit.GetValue(h)+1);
  s.downSpikeBouncing=false;
 }
}
