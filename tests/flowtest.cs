using System;
class SmoothTests{
 static void Check(bool ok){if(!ok)throw new Exception("failed");}
 static void Main(){
 Check(Flow.Rank(1.1f,true,.25f,0,1)<Flow.Rank(1,false,0,0,-1));
 Check(Flow.Rank(1.1f,true,.25f,-1,1)>Flow.Rank(1,false,0,-1,-1));
 Check(Flow.Rank(1.1f,true,.45f,0,1)>1);
 Check(Flow.Side(1,-.28f,0)==1 && Flow.Side(1,-.62f,-.25f)==-1);
 Check(Flow.Side(-1,.64f,-.5f)==-1);
 foreach(float dt in new[]{.02f,1f/60,1f/120}){
 float x=0,v=0,oldX=0,oldV=0,peak=0,oldPeak=0,err=0,oldErr=0,sm=0;
 int count=0;
 for(int i=0;i<6/dt;i++){
 float t=i*dt;float target=3*(float)Math.Sin(2*t);float vel=6*(float)Math.Cos(2*t);
 sm+=(vel-sm)*Math.Min(1,dt*24);
 float next=Flow.Axis(v,target-x,sm,dt,16);
 float before=Flow.Cap((target-oldX+vel*.085f)*14,16);
 peak=Math.Max(peak,Math.Abs(next-v));oldPeak=Math.Max(oldPeak,Math.Abs(before-oldV));
 v=next;oldV=before;
 if(t>.5){err+=Math.Abs(x-target);oldErr+=Math.Abs(oldX-target);count++;}
 x+=v*dt;oldX+=oldV*dt;
 Check(Math.Abs(v)<=16);
 }
 Console.WriteLine("Hz={0:F0} peakDelta old={1:F3} new={2:F3} positionError old={3:F3} new={4:F3}",1/dt,oldPeak,peak,oldErr/count,err/count);
 Check(peak<=135*dt+.001f && peak<oldPeak && err/count<.08f);
 }
 }}
