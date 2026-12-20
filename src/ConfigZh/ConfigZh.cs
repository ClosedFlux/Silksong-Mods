using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using BepInEx;
using UnityEngine;
[BepInPlugin("local.silksong.configzh","模组设置简体中文","1.1.0")]
[BepInDependency("com.bepis.bepinex.configurationmanager")]
public class ConfigZh : BaseUnityPlugin {
 static Dictionary<string,string> words=new Dictionary<string,string>(StringComparer.Ordinal);
 static Font cn;
 static PropertyInfo showing;
 public static string Tr(string key){
  string v;
  if(key==null)return null;
  if(words.TryGetValue(key.Replace("\r",""),out v))return v;
  return key;
 }
 public static void Before(object __instance, out GUISkin __state){
  __state=null;
  if(!(bool)showing.GetValue(__instance,null))return;
  if(!cn)cn=Font.CreateDynamicFontFromOSFont(new string[]{"Microsoft YaHei","SimHei","Arial"},20);
  if(cn){__state=GUI.skin; if(!skin){skin=UnityEngine.Object.Instantiate(__state);skin.font=cn;
    foreach(var style in new GUIStyle[]{skin.label,skin.button,skin.toggle,skin.textField,skin.textArea,skin.box,skin.window}){
     style.font=cn;style.fontSize=20;
     if(style.fixedHeight>0 && style.fixedHeight<32)style.fixedHeight=32;
    }
    skin.window.padding.top=Math.Max(32,skin.window.padding.top);
    skin.label.wordWrap=true;
    skin.label.padding.top=Math.Max(3,skin.label.padding.top);
    skin.label.padding.bottom=Math.Max(3,skin.label.padding.bottom);
    skin.button.wordWrap=true;
    skin.button.padding.top=Math.Max(4,skin.button.padding.top);
    skin.button.padding.bottom=Math.Max(4,skin.button.padding.bottom);
}GUI.skin=skin;}
 }
 static GUISkin skin;
 public static void After(GUISkin __state){if(__state)GUI.skin=__state;}
 public static IEnumerable<CodeInstruction> Translate(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod){
  foreach(var i in instructions){
   if(i.opcode==OpCodes.Ldstr)i.operand=Tr((string)i.operand);
   if(i.opcode==OpCodes.Ldc_I4_S){
    if(__originalMethod.Name=="DrawCategoryHeader" && Convert.ToInt32(i.operand)==14)i.operand=(sbyte)22;
    if(__originalMethod.Name=="DrawPluginHeader" && Convert.ToInt32(i.operand)==15)i.operand=(sbyte)23;
   }
   if(__originalMethod.Name=="DrawRangeField" && i.opcode==OpCodes.Ldc_R4 && (float)i.operand==50f)i.operand=72f;
   yield return i;
   var m=i.operand as MethodInfo;
   if(m==null || m.ReturnType!=typeof(string))continue;
   if(m.Name=="get_Name" || m.Name=="get_DispName" || m.Name=="get_Description" || m.Name=="get_Category" || m.Name=="ToProperCase")
    yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ConfigZh),"Tr"));
  }
 }
 void Awake(){
  using(var r=new StreamReader(typeof(ConfigZh).Assembly.GetManifestResourceStream("zh.tsv"))){
   string s;while((s=r.ReadLine())!=null){var a=s.Split('\t');words[a[0].Replace("\\n","\n")]=a[1];}
  }
  var t=AccessTools.TypeByName("ConfigurationManager.ConfigurationManager");
  showing=AccessTools.Property(t,"DisplayingWindow");
  var h=new Harmony("local.silksong.configzh");
  var tr=new HarmonyMethod(typeof(ConfigZh),"Translate");
  int total=0;
  foreach(var type in t.Assembly.GetTypes()){
   foreach(var m in AccessTools.GetDeclaredMethods(type)){
    if(m.ContainsGenericParameters || m.GetMethodBody()==null)continue;
    var name=m.Name;
    bool gui=type==t && name=="OnGUI";
    if(!gui && name!="DrawRangeField" && name!="DrawCategoryHeader" && name!="DrawPluginHeader" && name!="DrawWindowHeader" && name!="DrawTips" && name!="DrawSinglePlugin" && name!="DrawSettingName" && name!="SettingsWindow" && name!="DrawDefaultButton" && name!="DrawBoolField" && name!="DrawKeyCode" && name!="DrawKeyboardShortcut" && name!="DrawColor" && name!="ContainsSearchString" && name!="ObjectToGuiContent" && !name.StartsWith("<BuildFilteredSettingList>"))continue;
    try{
     h.Patch(m,gui?new HarmonyMethod(typeof(ConfigZh),"Before"):null,gui?new HarmonyMethod(typeof(ConfigZh),"After"):null,tr);
     total++;
    }catch(Exception e){Logger.LogWarning(name+" "+e.Message);}
   }
  }
  Logger.LogInfo("Chinese labels: "+words.Count+"; UI methods: "+total);
 }
}
