using System;
using System.Reflection;
using UnityEngine;
using BepInEx.Logging;

internal static class ReachRules {
 internal static bool Alternate(bool alternate,int previous,int direction,float elapsed,float recovery){
  return alternate && previous==direction && elapsed>=0 && elapsed<=recovery;
 }
 internal static float Hover(float length,float halfHeight,float cap){
  return Math.Min(cap,Math.Max(1.15f,Math.Min(3.15f,.73f*length+.58f*Math.Min(halfHeight,1.5f))));
 }
 internal static int Axis(float x,float y,bool vertical,bool down,int preferred,bool horizontal,bool up,bool below){
  if(preferred==2 && down && below)return 2;
  if(preferred==1 && vertical && up && y>.35f)return 1;
  if(preferred==0 && horizontal && Math.Abs(x)>.12f)return 0;
  if(vertical && up && y>.35f)return 1;
  if(horizontal && Math.Abs(x)>.12f)return 0;
  return -1;
 }
}

internal static class CrestReach {
 const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 static FieldInfo Field(string name){return typeof(HeroController).GetField(name,Fields);}
 static readonly FieldInfo prev=Field("prevAttackDir"),last=Field("altAttackTime");
 static readonly FieldInfo[] slots={Field("normalSlash"),Field("alternateSlash"),Field("upSlash"),Field("altUpSlash"),Field("downSlash"),Field("altDownSlash"),Field("downSpike"),Field("altDownSpike")};
 static readonly Shape[] cache=new Shape[9];
 static Transform customRoot,customNode;
 static string customEvent;
 static Transform Custom(Transform root,string action){
  if(customRoot==root && customEvent==action && customNode)return customNode;
  string path;
  switch(action){
   case "WITCH DOWNSLASH":path="Attacks/Witch/DownSlash New";break;
   case "SHAMAN DOWNSLASH":path="Attacks/Shaman/DownSlash";break;
   case "TOOLMASTER DOWNSLASH":path="Attacks/Toolmaster/DownSlash New";break;
   case "SF DOWNSTAB":path="Attacks/Seafarer/Downstab";break;
   default:return null;
  }
  customRoot=root;customEvent=action;customNode=root.Find(path);
  return customNode;
 }
 static ManualLogSource logger;
 static bool warned;
 static int reports=20;
 internal static void Init(ManualLogSource l){logger=l;l.LogInfo("Crest reach v1 ready");}
 internal sealed class Shape {
  internal Component holder;
  internal PolygonCollider2D poly;
  internal Vector2[] path;
  internal float[] x,y;
  internal float length,width,cx,cy;
  internal int frame=-1,dir;
  internal bool Update(Transform root){
   if(Time.frameCount==frame)return length>.35f;
   frame=Time.frameCount;length=width=cx=cy=0;
   var t=poly.transform;
   var offset=poly.offset;
   for(int i=0;i<path.Length;i++){
    var local=root.InverseTransformPoint(t.TransformPoint(path[i]+offset));
    x[i]=-local.x;y[i]=local.y;
    cx+=x[i];cy+=y[i];
    width=Math.Max(width,Math.Abs(x[i]));
    length=Math.Max(length,dir==0?x[i]:dir==1?y[i]:-y[i]);
   }
   cx/=path.Length;cy/=path.Length;
   if(length>9)length=0;
   return length>.35f;
  }
  internal bool Covers(Collider2D box,Vector2 origin,Vector2 lead,int side,float inset){
   // Project the target onto several interior blade stations, including
   // the tip. ClosestPoint respects curved and asymmetric enemy bodies.
   for(int k=0;k<6;k++){
    float along=length*(.52f+(k==1?-.29f:k==2?.29f:k==3?.43f:k==4?-.43f:0));
    Vector2 aim=origin+(dir==0?new Vector2(side*along,0):new Vector2(0,dir==1?along:-along));
    if(k==5)aim=origin+new Vector2(cx*side,cy);
    var p=box.ClosestPoint(aim-lead)+lead;
    var d=p-origin;
    if(ScytheRules.Inside(x,y,d.x*side,d.y,inset) && CombatFilter.Clear(origin,p))return true;
   }
   return false;
  }
 }
 internal static Shape Get(HeroController h,int dir){
  if(!h || !h.Config || dir<0 || dir>2)return null;
  try{
   int kind=(int)h.Config.DownSlashType;
   var root=((Component)h).transform;
   int slot=dir==2 && kind==0?6:dir*2;
   Component obj;
   if(dir==2 && kind>1){
    slot=8;obj=Custom(root,h.Config.DownSlashEvent);
   }else{
    bool alt=h.cState.altAttack && prev!=null && last!=null &&
     ReachRules.Alternate(true,Convert.ToInt32(prev.GetValue(h)),dir,Time.timeSinceLevelLoad-(float)last.GetValue(h),h.Config.AttackRecoveryTime);
    var alternate=alt && slots[slot+1]!=null?slots[slot+1].GetValue(h) as Component:null;
    if(alternate){slot++;obj=alternate;}
    else obj=slots[slot]!=null?slots[slot].GetValue(h) as Component:null;
   }
   if(!obj)return null;
   var shape=cache[slot];
   if(shape==null || shape.holder!=obj || !shape.poly){
    var poly=obj.GetComponent<PolygonCollider2D>();
    if(!poly || poly.pathCount!=1 || !poly.transform.IsChildOf(root))return null;
    var path=poly.GetPath(0);
    if(path.Length<3 || path.Length>128)return null;
    shape=new Shape{holder=obj,poly=poly,path=path,x=new float[path.Length],y=new float[path.Length],dir=dir};
    cache[slot]=shape;
    if(shape.Update(root) && reports>0 && logger!=null && h.playerData!=null){
     reports--;logger.LogInfo("CrestReach crest="+h.playerData.CurrentCrestID+" dir="+dir+" blade="+obj.name+" length="+shape.length.ToString("F2"));
    }
   }
   return shape.Update(root)?shape:null;
  }catch(Exception ex){
   if(!warned && logger!=null){warned=true;logger.LogWarning("Reach fallback: "+ex.Message);}
   return null;
  }
 }
 internal static int Aim(HeroController h,Collider2D box,Vector3 pos,Vector3 d,bool vertical,bool down,int side,int preferred,bool special){
  if(preferred==2 && special)return 2;
  var flat=Get(h,0);var up=vertical && d.y>.35f?Get(h,1):null;
  bool canFlat=flat!=null?flat.Covers(box,pos,Vector2.zero,side,.025f):preferred==0;
  bool canUp=up!=null?up.Covers(box,pos,Vector2.zero,side,.025f):preferred==1;
  bool below=preferred==2;
  if(below && !special){
   var low=Get(h,2);
   if(low!=null){
    bool thrust=(int)h.Config.DownSlashType==0 && h.Config.DownspikeThrusts;
    below=thrust?Down(low,box,pos,h.Body.linearVelocity,Vector2.zero,side,h.Config.DownSpikeAnticTime,
          Math.Abs(h.Config.DownspikeSpeed),h.Config.DownSpikeTime)<float.MaxValue:low.Covers(box,pos,Vector2.zero,side,.025f);
   }
  }
  return ReachRules.Axis(d.x,d.y,vertical,down,preferred,canFlat,canUp,below);
 }
 internal static float Down(Shape shape,Collider2D box,Vector2 pos,Vector2 velocity,Vector2 enemy,int side,float delay,float speed,float duration){
  if(!box || !box.enabled || shape==null)return float.MaxValue;
  float wind=speed>0?Math.Min(.22f,delay):.055f;
  float span=speed>0?Math.Min(.18f,duration):.045f;
  float step=span/10f;
  var b=box.bounds;
  float drift=speed>0?speed*span:Math.Abs(velocity.x)*(wind+span);
  if(Math.Abs(b.center.x-pos.x)>b.extents.x+shape.width+drift+Math.Abs(enemy.x)*(wind+span))return float.MaxValue;
  int run=0;
  for(int i=0;i<=10;i++){
   float t=i*step;
   var at=pos+(speed>0?new Vector2(side*speed*t,-speed*t):velocity*(wind+t));
   if(!CombatFilter.Clear(pos,at))break;
   var lead=enemy*(wind+t);
   if(shape.Covers(box,at,lead,side,.09f) && shape.Covers(box,at,lead*.7f,side,.09f)){
    if(++run>=2)return t+.025f*Math.Abs(box.bounds.center.x-at.x);
   }else run=0;
  }
  return float.MaxValue;
 }
}
