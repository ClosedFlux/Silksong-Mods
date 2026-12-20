using System;
class ScytheTests {
 static int count;
 static void C(bool value){if(!value)throw new Exception("Scythe test "+count);count++;}
 static void Main(){
  C(ScytheRules.Equipped(2,"RPR DOWNSLASH"));
  foreach(string evt in new[]{null,"","SpinBall","Hunter","Wanderer","RPR DOWNSLASH EXTRA"})
   C(!ScytheRules.Equipped(2,evt));
  C(!ScytheRules.Equipped(0,"RPR DOWNSLASH"));C(!ScytheRules.Equipped(1,"RPR DOWNSLASH"));
  foreach(string phase in new[]{null,"Idle","Rpr Downslash","Rpr Downslash Fall","Rpr Downslash Bounce","Rpr Downslash End","Rpr Downslash Thunk","SpinBall Antic"})
   C(!ScytheRules.Skip(phase,true,false,.01f));
  C(ScytheRules.Skip("Rpr Downslash Antic",true,false,.01f));
  C(!ScytheRules.Skip("Rpr Downslash Antic",true,true,.01f));
  C(!ScytheRules.Skip("Rpr Downslash Antic",false,false,.01f));
  C(!ScytheRules.Skip("Rpr Downslash Antic",true,false,.15f));
  for(int i=0;i<16;i++)C(ScytheRules.Source((i&1)>0,(i&2)>0,(i&4)>0,(i&8)>0)==(i==15));
  foreach(float rate in new[]{50f,60f,120f,165f}){
   for(int i=0;i<32;i++){
    float age=1/rate;
    C(ScytheRules.Recover((i&1)>0,(i&2)>0,(i&4)>0,(i&8)>0?1:0,(i&16)>0,age)==(i==15));
   }
  }
  C(!ScytheRules.Recover(true,true,true,1,false,.6f));
  C(!ScytheRules.Recover(true,true,true,1,false,-.01f));
  foreach(int side in new[]{-1,1}){
   C(ScytheRules.Target(0,1.55f,.5f,.5f,3.6f,side));
   C(ScytheRules.Target(1.8f*side,2,.5f,.5f,3.6f,side));
   C(!ScytheRules.Target(-1.8f*side,2,.5f,.5f,3.6f,side));
   C(!ScytheRules.Target(1.8f*side,-2,.5f,.5f,3.6f,side));
   C(!ScytheRules.Target(1.8f*side,4.5f,.5f,.5f,3.6f,side));
   C(!ScytheRules.Target(1.8f*side,.5f,.5f,.5f,3.6f,side));
  }
  C(ScytheRules.Hover(1,.7f)==1 && ScytheRules.Hover(4,3)<=2.6f);
  foreach(float hz in new[]{50f,60f,120f,165f}){
   for(int i=0;i<16;i++)C(ScytheRules.Link((i&1)>0,(i&2)>0,(i&4)>0,(i&8)>0,1f/hz)==(i==15));
   C(ScytheRules.InTime(.02f,1f/hz,1f/hz));
   C(!ScytheRules.InTime(.119f,0,1f/hz));
  }
  C(!ScytheRules.Link(true,true,true,true,.12f));
  C(!ScytheRules.Link(true,true,true,true,-.01f));
  C(!ScytheRules.InTime(.01f,.01f,0));
  C(!ScytheRules.InTime(.01f,.01f,.04f));
  for(int mask=0;mask<32;mask++)
   C(ScytheRules.MayClose((mask&1)>0,(mask&2)>0,(mask&4)>0,(mask&8)>0,(mask&16)>0,.02f)==(mask==7));
  C(!ScytheRules.MayClose(true,true,true,false,false,.13f));
  C(ScytheRules.Sprint(true,false,30,30,.02f,0));
  C(!ScytheRules.Sprint(false,false,30,30,.02f,0));
  C(!ScytheRules.Sprint(true,true,30,30,.02f,0));
  C(!ScytheRules.Sprint(true,false,30,30,.02f,.08f));
  C(!ScytheRules.Sprint(true,false,30,30,.033f,0));
  C(!ScytheRules.Sprint(true,false,20,30,.02f,0));
  C(ScytheRules.Rank(0,1.8f,1.5f,2)<ScytheRules.Rank(0,1.8f,1.5f,0));
  C(ScytheRules.Rank(0,1.8f,1.5f,0)<ScytheRules.Rank(.02f,1.8f,1.5f,2));
  C(ScytheRules.Rank(0,1,2,1)==ScytheRules.Rank(0,-1,2,1));
  // A synthetic concave blade tests the edge margin and the cut-out.
  float[] x={-2,2,2,1,1,-2},y={0,0,2,2,1,1};
  C(!ScytheRules.Inside(x,y,.1f,1.5f,.13f));
  C(ScytheRules.Inside(x,y,1.5f,1.5f,.13f));
  C(!ScytheRules.Inside(x,y,1.96f,1.5f,.13f));
  C(!ScytheRules.Inside(null,y,0,0,0));
  for(int i=-30;i<=30;i++)for(int j=-10;j<=30;j++){
   float px=i*.1f,py=j*.1f;
   bool a=ScytheRules.Inside(x,y,px,py,.13f);
   Array.Reverse(x);Array.Reverse(y);
   C(ScytheRules.Inside(x,y,px,py,.13f)==a);
  }
  Console.WriteLine(count+" Reaper geometry, timing and source checks passed");
 }
}
