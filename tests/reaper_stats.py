from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'scripts'))
from stats import reaper_metrics

def check(ms,dead='False',closed=True,fast='True'):
    starts={'1':dict(fast='True'),'2':dict(fast=fast,early='True')}
    hits={'1':dict(dead=dead,direct_ms='-1',hp='10->5')}
    if ms is not None:hits['2']=dict(direct_ms=str(ms),hp='5->0')
    if dead is None:del hits['1']['dead']
    ends={'1':{}}
    if closed:ends['2']={}
    return reaper_metrics(starts,hits,ends,'True')

assert check(120)['linked']==check(20,None)['linked']==1
assert check(121)['gaps']==[2] and check(-1)['linked']==0
assert check(40,'True')['eligible']==0 and check(40,fast='False')['eligible']==0
assert check(None)['eligible']==1 and check(None)['early_hits']==0
assert check(20,closed=False)['eligible']==0 and check(20)['early_hits']==1
print('Reaper metrics checks passed')

# Different crests and modes may reuse the same numeric attempt IDs.
from contextlib import redirect_stdout
from io import StringIO
from tempfile import TemporaryDirectory
from stats import analyze
with TemporaryDirectory(dir=Path(__file__).resolve().parents[1]/'build') as tmp:
    fixture=Path(tmp)/'mixed.log'
    lines=[]
    for mode in ['普攻自动转向','空中吸附连刺']:
        for family in ['Scythe','Wander','Sea']:
            for i in (1,2,3):
                lines.append(f'{mode} {family}Start id={i} fast=True early={i>1}')
                if i==3:continue
                lines.append(f'{mode} {family}Hit id={i} direct_ms={-1 if i==1 else 20} dead=False')
                lines.append(f'{mode} {family}End id={i} direct=True recovered=True')
    fixture.write_text('\n'.join(lines),encoding='utf8')
    output=StringIO()
    with redirect_stdout(output):analyze(fixture)
    text=output.getvalue()
    for name in ['Wanderer','Reaper','Seafarer']:
        assert text.count(name+' direct follow-up within 120 ms 1/1')==2
        assert text.count(name+' same-target direct interval n= 1 median_ms= 20')==2
    assert text.count("Seafarer thresholds: incomplete sample")==2
    assert text.count("open IDs ['3']")==6
print('Separate Reaper / Wanderer / Seafarer and normal / R3 log tests passed')
