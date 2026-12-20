"""Silksong local mod build, validation and explicit deployment. Python 3.11+."""
from pathlib import Path
from datetime import datetime
import sys, os, json, hashlib, subprocess, shutil, argparse, zipfile, tempfile
ROOT=Path(__file__).resolve().parent
SRC=ROOT/'src'
OUT=ROOT/'build'
MODS=json.loads((ROOT/'plugins.json').read_text(encoding='utf8'))
CSC=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def run(*args,cwd):subprocess.run(args,cwd=cwd,check=True)
def read(f):return f.read_text(encoding='utf-8-sig')
def build():
    OUT.mkdir(exist_ok=True)
    b=Path(json.loads((ROOT/'paths.json').read_text(encoding='utf8'))['steam'])
    m=b.parent/'Hollow Knight Silksong_Data/Managed'
    for n in MODS:
        refs=['mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule']
        if n!='RosaryMagnet':refs+=['UnityEngine.IMGUIModule','UnityEngine.TextRenderingModule']
        if n!='ConfigZh':refs+=['Assembly-CSharp','TeamCherry.SharedUtils','UnityEngine.Physics2DModule']
        if n in ('FaceAssist','AirChain'):refs+=['PlayMaker','TeamCherry.TK2D']
        if n=='FaceAssist':refs+=['UnityEngine.InputLegacyModule']
        paths=[m/(r+'.dll') for r in refs]+[b/'core/BepInEx.dll',b/'core/0Harmony.dll']
        args=['/noconfig','/nologo','/codepage:65001','/target:library','/nostdlib','/out:'+n+'.dll']
        if n=='ConfigZh':args+=['/resource:'+str(SRC/n/'zh.tsv')+',zh.tsv']
        sources=[SRC/n/(n+'.cs')]
        if n in ('FaceAssist','AirChain'):sources.extend([SRC/'Shared/Reaper.cs',SRC/'Shared/Wanderer.cs',SRC/'Shared/SlabTargets.cs',SRC/'Shared/CrestReach.cs',SRC/'Shared/AutoPace.cs',SRC/'Shared/Seafarer.cs'])
        run(CSC,*args,*['/r:'+str(r) for r in paths],*sources,cwd=OUT)
        print(n,sha(OUT/(n+'.dll')))
def test():
    t=OUT/'tests'; t.mkdir(parents=True,exist_ok=True)
    for f in (ROOT/'tests').iterdir():
        if f.is_file():shutil.copy2(f,t/f.name)
    for n in ('FaceAssist','AirChain'):shutil.copy2(SRC/n/(n+'.cs'),t)
    s=read(t/'FaceAssist.cs');a=read(t/'AirChain.cs')
    def section(text,start,end):return text[text.index(start):text.index(end,text.index(start)+len(start))].strip()
    for name,start,end in [('arc','internal static class BeastArc','internal static class Beast {'),('flow','internal static class Flow','internal static class Cadence'),('gesture','internal sealed class StickGesture','internal static class BeastArc'),('confidence','internal static class Confirm','internal static class SpinAudit')]:
        code=section(s,start,end)
        if code!=section(a,start,end):raise ValueError('Divergent shared code: '+name)
        (t/(name+'.cs')).write_text('using System;'+code,encoding='utf8')
    scythe=section(read(SRC/'Shared/Reaper.cs'),'internal static class ScytheRules','internal static class Reaper {')
    (t/'scythe.cs').write_text('using System;'+scythe,encoding='utf8')
    wander=section(read(SRC/'Shared/Wanderer.cs'),'internal static class WanderRules','internal static class Wanderer {')
    (t/'wander_rules.cs').write_text('using System;'+wander,encoding='utf8')
    shutil.copy2(SRC/'Shared/SlabTargets.cs',t/'SlabTargets.cs')
    shutil.copy2(SRC/'Shared/CrestReach.cs',t/'CrestReach.cs')
    shutil.copy2(SRC/'Shared/AutoPace.cs',t/'AutoPace.cs')
    shutil.copy2(SRC/'Shared/Seafarer.cs',t/'SeafarerLive.cs')
    (t/'sea_mock.cs').write_text(read(t/'reach_test.cs').split('class ReachTest{')[0],encoding='utf8')
    money=read(SRC/'KeepMoney/KeepMoney.cs')
    (t/'money.cs').write_text(read(t/'TestMoney.cs').split('public static void SetPool')[0]+money[money.index('public static void SetPool'):],encoding='utf8')
    run(sys.executable,'compare.py',cwd=t)
    run(sys.executable,'-X','utf8',ROOT/'tests/reaper_stats.py',cwd=ROOT)
    for names in ['arc contacttest','arc arctest','arc checks confidence','damage damage_hook confidence','arc rollforecast confidence','compare rules','gesture test','rules regress','flow flowtest','rules flow targeting','reaper scythe','wanderer wander_rules','seafarer sea_mock SeafarerLive CrestReach scythe','slab_targets SlabTargets','reach_test CrestReach scythe','AutoPace auto_pace','money']:
        run(CSC,'/nologo','/warn:0','/codepage:65001','/out:check.exe',*[x+'.cs' for x in names.split()],cwd=t)
        run(t/'check.exe',cwd=t)
if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=['build','test'])
    dict(build=build,test=test)[parser.parse_args().action]()
