using System;
class PlayerData{public int geo,HeroCorpseMoneyPool;}
class Test{
 static bool oldGuard;
 class Flag{public bool Value=true;}
 static Flag enabledOpt=new Flag();
 static void Main(){
 int count=0;
 foreach(int carried in new[]{0,1,100,5001,16777217})
 foreach(int held in new[]{0,carried/2})
 foreach(int previous in new[]{0,79})
 foreach(int pending in new[]{0,37})
 foreach(bool blue in new[]{false,true}){
  oldGuard=blue;var d=new PlayerData{geo=held,HeroCorpseMoneyPool=previous};
  int rest=carried+pending-held;
  SetPool(d,(int)(float)rest,rest);
  if(blue)d.HeroCorpseMoneyPool+=previous;
  if(d.geo!=carried+pending||d.HeroCorpseMoneyPool!=previous)throw new Exception();
  d.geo=0;SetPool(d,carried+pending,carried+pending);
  if(blue)d.HeroCorpseMoneyPool+=previous;
  if(d.geo!=carried+pending||d.HeroCorpseMoneyPool!=previous)throw new Exception();
  count++;
 }
 enabledOpt.Value=false;var off=new PlayerData{geo=12};SetPool(off,55,55);
 if(off.geo!=12||off.HeroCorpseMoneyPool!=55)throw new Exception();
 Console.WriteLine(count+" repeated-death scenarios plus disabled mode passed");
 } public static void SetPool(PlayerData data,int vanilla,int remainder){
  if(!enabledOpt.Value){data.HeroCorpseMoneyPool=vanilla;return;}
  int old=oldGuard?0:Math.Max(0,data.HeroCorpseMoneyPool);
  long sum=(long)data.geo+remainder;
  data.geo=(int)Math.Min(int.MaxValue,sum);
  data.HeroCorpseMoneyPool=(int)Math.Min(int.MaxValue,old+Math.Max(0L,sum-int.MaxValue));
 }
}

