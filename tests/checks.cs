using System;
class Checks{
 static void C(bool ok){if(!ok)throw new Exception();}
 static void Main(){
 C(Confirm.Debited(336,328) && Confirm.Debited(5,-3));
 C(!Confirm.Debited(1,1) && !Confirm.Debited(0,-3) && !Confirm.Debited(10,11));
 C(Confirm.SpinName("SpinSlashRage") && Confirm.SpinName("SpinSlashRage(Clone)"));
 C(!Confirm.SpinName("SpinSlashRageEffect") && !Confirm.SpinName("OtherSpinSlashRage"));
 C(Confirm.Ended(true,0,false) && Confirm.Ended(true,-2,false) && Confirm.Ended(true,7,true));
 C(!Confirm.Ended(false,0,false) && !Confirm.Ended(true,1,false));
 C(Confirm.SpinName("Spin Slash(Clone)") && Confirm.SpinName("spin_slash"));
 C(!Confirm.SpinName("SpinSlashEffect") && !Confirm.SpinName("SpinBall"));
 C(Confirm.Attribution(true,true,true,true,true)=="roll");
 C(Confirm.Attribution(false,true,true,true,true)=="unknown");
 C(Confirm.Attribution(true,false,true,true,true)=="unknown");
 C(Confirm.Attribution(true,true,false,true,true)=="unknown");
 C(Confirm.Attribution(true,true,true,false,true)=="unknown");
 C(Confirm.Attribution(false,false,false,false,false)=="unknown");
 C(Confirm.Attribution(false,false,false,false,true)=="external");
 C(Confirm.Evidence(true,true,true,true,true)=="roll");
 C(Confirm.Evidence(false,true,true,false,false)=="external");
 C(Confirm.Evidence(false,false,true,true,false)=="unknown");
 C(Confirm.Evidence(false,false,false,true,false)=="other_enemy");
 C(Confirm.Evidence(false,false,false,false,true)=="interrupted");
 C(Confirm.Evidence(false,false,false,false,false)=="unconfirmed");
 C(Confirm.Outcome(true,true,false)=="target_damage");
 C(Confirm.Outcome(false,false,true)=="other_only");
 C(Confirm.Outcome(true,false,true)=="target_hp_only");
 C(Confirm.Outcome(false,false,false)=="unconfirmed");
 C(Confirm.Confidence(.15f,.06f,0,0,0,false)<1);
 C(Confirm.Confidence(.15f,.06f,0,0,0,true)>1);
 C(Confirm.Confidence(.06f,.06f,.23f,0,0,false)>1);
 int old=0,now=0,core=0,coreKept=0;
 foreach(float travel in new[]{1.380435f,2.25f})foreach(int sign in new[]{-1,1})foreach(float vel in new[]{-6f,0,6f})foreach(bool rage in new[]{false,true})
 for(int i=0;i<=40;i++)for(int j=0;j<=36;j++){
 float x=i*.1f*sign,y=j*.1f,step,duration=rage?.18f:.29f;
 float score=BeastArc.Contact(x,y,.32f,.4f,0,0,vel,0,sign,3.6f,duration,rage,travel,true,out step);
 if(score>1)continue;
 float span=Math.Max(.095f,Math.Min(.21f,duration*.62f)),t=step*span;
 float gap=0,spread=0;
 for(int k=-1;k<=1;k++){
 float dt=k*Math.Min(.018f,t*.4f),u=Math.Min(1,Math.Max(0,step+dt/span));
 float dx=Math.Max(0,Math.Abs((x+vel*(t+dt))*sign-(.38f+travel*u))-.32f);
 float dy=Math.Max(0,Math.Abs(y-(.58f+1.68f*u*u))-.4f);
 if(k==0)gap=dx*dx+dy*dy;else spread=Math.Max(spread,dx*dx+dy*dy);
 }
 bool prev=score+gap*2<=.42f,keep=Confirm.Confidence(score,t,spread,gap,0,false)<=.255f;
 if(prev)old++;if(keep)now++;if(prev && gap==0 && spread<.02f){core++;if(keep)coreKept++;}
 }
 Console.WriteLine("synthetic windows old="+old+" new="+now+" core="+coreKept+"/"+core);C(now<old && coreKept>.94f*core);
 }}
