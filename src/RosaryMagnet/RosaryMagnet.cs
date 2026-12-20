using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
[BepInPlugin("local.silksong.rosarymagnet","Rosary Magnet","1.0.0")]
public sealed class RosaryMagnet : BaseUnityPlugin {
 static ConfigEntry<bool> active;
 void Awake(){
  active=Config.Bind("General","Enabled",true,"Attract loose rosaries without equipping Magnetite Brooch.");
  var method=AccessTools.Method(typeof(CurrencyObjectBase),"MagnetToolIsEquipped");
  if(method==null || method.ReturnType!=typeof(bool)){Logger.LogError("Unsupported game version");return;}
  new Harmony("local.silksong.rosarymagnet").Patch(method,postfix:new HarmonyMethod(typeof(RosaryMagnet),"AfterCheck"));
  Logger.LogInfo("GeoControl magnet enabled: "+active.Value);
 }
 static void AfterCheck(CurrencyObjectBase __instance,ref bool __result){
  if(!__result && __instance is GeoControl && active.Value) __result=true;
 }
}
