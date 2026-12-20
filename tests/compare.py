from pathlib import Path
s=Path('FaceAssist.cs').read_text(encoding='utf8')
air=Path('AirChain.cs').read_text(encoding='utf8')
# HarmonyX keys __state by FullName; both plugins patch the same method.
for code,name in [(s,'SpinAuditFace'),(air,'SpinAuditChain')]:
    assert 'using SpinAudit='+name+';' in code and 'internal static class '+name+' {' in code
    assert 'h.CheckTouchingGround(true)' in code
assert s[s.index('internal static class Beast {'):s.index('internal static class BeastTiming')]==air[air.index('internal static class Beast {'):air.index('internal static class BeastTiming')]
logic=s[s.index('internal static class BeastTiming'):s.index('internal static class Flow')]
assert logic==air[air.index('internal static class BeastTiming'):air.index('internal static class Flow')]
t=Path('timing.cs').read_text().split('class Test{')[0].replace('public static float time;','public static float time,fixedDeltaTime;').replace('class HeroController{','''class SpinFsm{
 public static implicit operator bool(SpinFsm f){return f!=null;}
 public string ActiveStateName="SpinBall Antic";
 public int sent;
 public HeroController hero;
 public void SendEvent(string v){
  if(v!="FINISHED")throw new Exception();
  sent++;
  switch(ActiveStateName){
   case "SpinBall Antic":ActiveStateName="Spinball Launch Start";break;
   case "Spinball Launch Start":ActiveStateName="SpinBall Launch";break;
   case "SpinBall Launch":ActiveStateName="SpinBall Air";break;
   case "SpinBall Grind":ActiveStateName="SpinBall Bounce";hero.attack_cooldown=.15f;hero.downSpikeBouncing=true;hero.downSpikeRecovery=true;break;
   default:throw new Exception("unexpected");
  }
 }
}
class HeroController{
 public bool downSpikeAntic,downSpiking;
 public SpinFsm crestAttacksFSM=new SpinFsm();
''')
Path('compare.cs').write_text(t+logic+'''
class Test{
 static int n;
 static void C(bool value){n++;if(!value)throw new Exception("failed "+n);}
 static void Main(){
 foreach(float rate in new[]{50f,60f,120f}){
 float step=Time.fixedDeltaTime=1f/rate;
 // A late hit is followed by one real rebound step. In the early path
 // the next request can precede that tick's collision simulation.
 foreach(int factor in new[]{2,3,4,5,6,8,10}){
  Time.time=0;var h=new HeroController();var e=new HealthManager();
  var f=h.crestAttacksFSM;f.hero=h;
  BeastSpeed.Stop();BeastSpeed.Arm(e);BeastSpeed.Start(h,factor);
  Time.time=.75f*step;f.ActiveStateName="SpinBall Grind";
  BeastSpeed.Prime(h);C(!BeastSpeed.Follow(h) && h.attackDuration==.3f);
  e.hp--;BeastSpeed.Prime(h);
  if(factor<3){C(h.attackDuration==.3f && !BeastSpeed.Follow(h));continue;}
  C(f.sent==4 && h.attackDuration==.001f && h.downSpikeRecoveryTimer==h.DownspikeRecoveryTime);
  C(!BeastSpeed.Follow(h) && BeastSpeed.Same(e) && !BeastSpeed.Same(new HealthManager()));
  h.attacking=false;h.downSpikeRecovery=false;
  Time.time=1.75f*step;BeastSpeed.Tick(h,true);
  C(!BeastSpeed.Follow(h) && h.downSpikeBouncing);
  h.downspike_rebound_steps=1;BeastSpeed.Tick(h,true);
  C(BeastSpeed.Follow(h) && !h.downSpikeBouncing && h.attack_cooldown==0);
  C(!FaceRules.Trigger(false,0,22,22,true) && FaceRules.Trigger(false,0,23,22,true));
  h.dashing=true;C(!BeastSpeed.Follow(h));h.dashing=false;
  h.recoiling=true;C(!BeastSpeed.Follow(h));h.recoiling=false;
  h.isInCancelableFSMMove=true;C(!BeastSpeed.Follow(h));h.isInCancelableFSMMove=false;
  e.isDead=true;C(!BeastSpeed.Follow(h));e.isDead=false;
  Time.time=.25f;C(!BeastSpeed.Follow(h));
  BeastSpeed.Stop();C(!BeastSpeed.Running(h) && !BeastSpeed.Follow(h));
 }
 // Two physics ticks in a single update cycle. Only the second may
 // complete the original bounce. Simulate the recovery flag still set.
 foreach(int factor in new[]{3,4,5,6,8,10})foreach(bool native in new[]{false,true}){
  var h=new HeroController();var f=h.crestAttacksFSM;f.hero=h;
  var e=new HealthManager();
  Time.time=0;BeastSpeed.Stop();BeastSpeed.Arm(e);BeastSpeed.Start(h,factor);
  Time.time=step;f.ActiveStateName=native?"SpinBall Bounce":"SpinBall Grind";
  BeastSpeed.Prime(h,true);C(!BeastSpeed.Follow(h,true));
  e.hp--;h.attacking=false;
  if(native){h.downSpikeRecovery=true;h.downSpikeBouncing=true;}
  BeastSpeed.Prime(h,true);
  C(!BeastSpeed.Follow(h,true));
  h.downspike_rebound_steps=1;
  BeastSpeed.Tick(h,true);
  C(!BeastSpeed.Follow(h) && BeastSpeed.Follow(h,true) && BeastSpeed.Extra(h));
  C(BeastSpeed.Same(e) && !BeastSpeed.Same(new HealthManager()));
  h.downSpikeRecoveryTimer=0;C(!BeastSpeed.Follow(h,true));
  h.downSpikeRecoveryTimer=h.DownspikeRecoveryTime;
  h.isInCancelableFSMMove=true;C(!BeastSpeed.Follow(h,true));h.isInCancelableFSMMove=false;
  h.attacking=true;C(!BeastSpeed.Follow(h,true));h.attacking=false;
  h.downSpikeAntic=true;C(!BeastSpeed.Follow(h,true));h.downSpikeAntic=false;
  h.recoiling=true;C(!BeastSpeed.Follow(h,true));h.recoiling=false;
  h.onGround=true;C(!BeastSpeed.Follow(h,true));h.onGround=false;
  if(native){f.ActiveStateName="SpinBall Land";C(!BeastSpeed.Follow(h,true));}
  e.hp=0;C(!BeastSpeed.Follow(h,true));BeastSpeed.Stop();
 }
 foreach(float dur in new[]{.18f,.29f,.4f})foreach(int mult in new[]{1,2,3,4,5,6,8,10}){
 Time.time=0;var h=new HeroController{attackDuration=dur};var f=h.crestAttacksFSM;f.hero=h;var e=new HealthManager();
 BeastSpeed.Stop();BeastSpeed.Arm(e);float gate=BeastSpeed.Start(h,mult);
 C(h.attackDuration==dur);
 if(mult<3){C(f.sent==0);continue;}
 C(f.sent==3 && f.ActiveStateName=="SpinBall Air");
 C(Math.Abs(gate-step*(5f/Math.Max(5,mult)))<.000001f);Time.time=.05f;BeastSpeed.Tick(h,true);
 C(f.sent==3 && h.attackDuration==dur && h.attack_cooldown==.45f);
 f.ActiveStateName="SpinBall Grind";BeastSpeed.Tick(h,true);C(f.sent==3);
 e.hp--;BeastSpeed.Tick(h,true);C(f.sent==4 && h.attack_cooldown==0 && h.downSpikeBouncing);
 h.downspike_rebound_steps=1;Time.time+=step;BeastSpeed.Tick(h,true);
 C(!h.downSpikeBouncing && FaceRules.Rebound(1,8)>8 && h.attackDuration==gate);
 C(f.sent==4);
 }
 C(SpinPace.Delay(.3f,10,step)==step*.5f);
 C(SpinPace.Delay(.3f,12,step)==SpinPace.Delay(.3f,10,step));
 Console.WriteLine(rate+"Hz: 5x timer "+(step*1000)+"ms, 10x timer "+(SpinPace.Delay(.3f,10,step)*1000)+"ms");
 }
 foreach(string state in new[]{"SpinBall Land","SpinBall Wall L","SpinBall Tink","SpinBall End","Idle","SpinBall Air","Hunter","SpinBall Bounce"})C(SpinPace.Signal(state,true)==0);
 Console.WriteLine(n+" checks passed");
 }}
''')
Path('rules.cs').write_text('using System;'+s[s.index('public static class FaceRules'):s.index('[BepInPlugin')])

def damage_logic(text):
    return (text[text.index(' internal struct Snapshot {'):text.index(' internal static bool Repeat(')]
            +text[text.index(' static HealthManager lastDrop,lastDirect;'):text.index(' static bool linkOpen,lethal,')])
assert damage_logic(s)==damage_logic(air)
Path('damage_hook.cs').write_text('using System; partial class DamageTest {'+damage_logic(s)+'}')
