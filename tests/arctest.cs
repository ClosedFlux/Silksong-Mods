using System;
class ArcTest {
 static int n;
 static void C(bool b){n++;if(!b)throw new Exception("case "+n);}
 static bool Hit(float x,float depth,int sign,bool rage,float velocity=0,float enemy=0){
  float step;
  return BeastArc.Hit(x,depth,.35f,.45f,velocity,0,enemy,0,sign,3.6f,rage?.18f:.29f,rage,2.25f,out step);
 }
 static void Main(){
  foreach(bool rage in new[]{false,true})foreach(int dir in new[]{-1,1}){
   C(BeastArc.Side(0,dir)==dir);
   C(BeastArc.Side(dir*2,-dir)==dir);
   C(Hit(dir*1.45f,1.95f,dir,rage));
   C(!Hit(-dir*1.45f,1.95f,dir,rage));
   C(!Hit(0,3.2f,dir,rage));
   C(!Hit(dir*2,-2,dir,rage));
   C(!Hit(dir*2,5,dir,rage));
   C(Hit(dir*2.3f,2,dir,rage,dir*6,-dir*2));
   C(!Hit(dir*2.3f,2,dir,rage,0,dir*16));
   for(int i=0;i<50;i++)C(Hit(i*.1f,2,1,rage,2,-3)==Hit(-i*.1f,2,-1,rage,-2,3));
  }
  Console.WriteLine(n+" beast checks passed");
 }
}

