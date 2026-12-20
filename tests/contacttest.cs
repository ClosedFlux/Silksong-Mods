using System;
class ContactTest{
 static int n;
 static void C(bool ok){n++;if(!ok)throw new Exception(n.ToString());}
 static bool Hit(float x,float y,int side,float ex,float travel,bool rage){
  float step;return BeastArc.Contact(x,y,.32f,.4f,0,0,ex,0,side,3.6f,rage?.18f:.29f,rage,travel,true,out step)<=.42f;
 }
 static void Main(){
 int old=0,now=0;
 foreach(float travel in new[]{1.380435f,2.25f})foreach(int side in new[]{-1,1})foreach(bool rage in new[]{true,false}){
  C(Hit((.38f+.62f*travel)*side,1.3f,side,0,travel,rage));
  C(!Hit(side*1.6f,1.8f,-side,0,travel,rage));
  C(!Hit(side*1.6f,1.8f,side,side*18,travel,rage));
  C(!Hit(0,3.2f,side,0,travel,rage));
  C(!Hit(0,-1,side,0,travel,rage));
  for(int k=0;k<42;k++)for(int j=0;j<36;j++){
   float x=k*.1f*side,y=j*.1f,t;
   bool a=Hit(x,y,side,0,travel,rage);
   C(a==Hit(-x,y,-side,0,travel,rage));
   if(a)now++;
   if(BeastArc.Aim(x,y,.32f,.4f,0,0,0,0,side,3.6f,rage?.18f:.29f,rage,travel,out t)<float.MaxValue)old++;
  }
 }
 Console.WriteLine("grid previously accepted="+old+" now="+now+" checks="+n);
 }
}
