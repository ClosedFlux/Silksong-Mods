using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
[BepInPlugin("local.silksong.keepmoney","死亡保留念珠","1.0.0")]
[BepInDependency("com.blueraja.rosaries_never_permanently_lost",BepInDependency.DependencyFlags.SoftDependency)]
public class KeepMoney:BaseUnityPlugin{
 static ConfigEntry<bool> enabledOpt;
 static bool oldGuard,installed;
 void Awake(){
  enabledOpt=Config.Bind("念珠保护","死亡保留全部念珠",true,"死亡时随身念珠全部保留。原有虫茧内的念珠仍需回收。");
  oldGuard=BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.blueraja.rosaries_never_permanently_lost");
  foreach(Type t in typeof(HeroController).GetNestedTypes(BindingFlags.NonPublic|BindingFlags.Public)){
   if(!t.Name.StartsWith("<Die>d__"))continue;
   var m=AccessTools.Method(t,"MoveNext");
   if(m==null)continue;
   new Harmony("local.silksong.keepmoney").Patch(m,transpiler:new HarmonyMethod(typeof(KeepMoney),"PatchDeath"));
   break;
  }
  if(!installed)Logger.LogWarning("Unsupported death routine. Original behavior retained.");
  else Logger.LogInfo("KeepMoney active="+enabledOpt.Value+" old cocoon plugin="+oldGuard);
 }
 public static IEnumerable<CodeInstruction> PatchDeath(IEnumerable<CodeInstruction> instructions){
  var code=new List<CodeInstruction>(instructions);
  int at=-1;
  for(int i=3;i<code.Count;i++){
   var f=code[i].operand as FieldInfo;
   if(code[i].opcode!=OpCodes.Stfld || f==null || f.DeclaringType!=typeof(PlayerData) || f.Name!="HeroCorpseMoneyPool")continue;
   if(at>=0 || code[i-1].opcode!=OpCodes.Call || ((MethodInfo)code[i-1].operand).Name!="RoundToInt" || code[i-2].opcode!=OpCodes.Conv_R4 || !code[i-3].opcode.Name.StartsWith("ldloc"))return code;
   at=i;
  }
  if(at<0)return code;
  code[at].opcode=OpCodes.Call;
  code[at].operand=AccessTools.Method(typeof(KeepMoney),"SetPool");
  code.Insert(at,new CodeInstruction(code[at-3].opcode,code[at-3].operand));
  installed=true;
  return code;
 }
 public static void SetPool(PlayerData data,int vanilla,int remainder){
  if(!enabledOpt.Value){data.HeroCorpseMoneyPool=vanilla;return;}
  int old=oldGuard?0:Math.Max(0,data.HeroCorpseMoneyPool);
  long sum=(long)data.geo+remainder;
  data.geo=(int)Math.Min(int.MaxValue,sum);
  data.HeroCorpseMoneyPool=(int)Math.Min(int.MaxValue,old+Math.Max(0L,sum-int.MaxValue));
 }
}
