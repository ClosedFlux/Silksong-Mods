"""Analyze one BepInEx log at a time, splitting sessions, modes and incomplete records."""
from pathlib import Path
from collections import Counter,defaultdict
import sys,re,json,statistics
ROOT=Path(__file__).resolve().parents[1]
config=ROOT/'paths.json'
paths=json.loads(config.read_text(encoding='utf8')) if config.exists() else {}
def combos(starts,results,window=120):
    # Consecutive IDs only. A nonnegative direct_ms is produced only for
    # two direct damage events against the same HealthManager owner.
    pairs=[]
    for k,prev in results.items():
        nxt=str(int(k)+1)
        if k not in starts or nxt not in starts or nxt not in results:continue
        if prev.get('evidence')!='roll' or prev.get('dead')!='False':continue
        if starts[k].get('fast')!=starts[nxt].get('fast'):continue
        later=results[nxt]
        ms=int(later.get('direct_ms','-1'))
        pairs.append((nxt,later.get('evidence')=='roll' and 0<=ms<=window))
    return sum(ok for _,ok in pairs),len(pairs),sorted(int(k) for k,ok in pairs if not ok)

def reaper_metrics(starts,hits,ends,fast,window=120):
    closed=[k for k in starts if k in ends and starts[k].get('fast')==fast]
    # The prior hit must be nonlethal. The next request must itself
    # have been concluded; a miss or a new target breaks the chain.
    pairs=[]
    for k in closed:
        prev=hits.get(k,{})
        nxt=str(int(k)+1)
        if nxt not in starts or nxt not in ends or starts[nxt].get('fast')!=fast:continue
        dead=prev.get('dead')
        if dead is None: # v1 stored post-hit HP but no explicit lethal flag.
            m=re.fullmatch(r'-?\d+->(-?\d+)',prev.get('hp',''))
            if not m:continue
            dead=str(int(m[1])<=0)
        if dead!='False':continue
        ms=int(hits.get(nxt,{}).get('direct_ms','-1'))
        pairs.append((nxt,0<=ms<=window))
    early=[k for k in closed if starts[k].get('early')=='True']
    return dict(direct=sum(k in hits for k in closed),closed=len(closed),
                linked=sum(ok for _,ok in pairs),eligible=len(pairs),
                early=len(early),early_hits=sum(k in hits for k in early),
                gaps=sorted(int(k) for k,ok in pairs if not ok))

def analyze(file):
    sessions=0
    groups=defaultdict(lambda:dict(start={},result={},waits=Counter(),attempt=set(),hp={},duplicates=0))
    for line in file.read_text(encoding='utf-8-sig',errors='replace').splitlines():
        if 'BepInEx] BepInEx ' in line:sessions+=1
        if '普攻自动转向' in line:mode='normal'
        elif '空中吸附连刺' in line:mode='R3'
        else:continue
        scythe=re.search(r'(Scythe|Wander|Sea)(Start|Hit|End) id=(\d+) (.*)',line)
        if scythe:
            family,op,key,details=scythe.groups()
            g=groups[sessions,mode]
            table=g.setdefault(family+op,{})
            if key in table:g['duplicates']+=1
            table[key]=dict(re.findall(r'(\w+)=(\S+)',details))
            continue
        match=re.search(r'Roll(Start|Result) id=(\d+) (.*)',line)
        spin=re.search(r'Spin (attempt )?#(\d+) (?:state=|target HP fell at (\d+))',line)
        wait=re.search(r'WarriorWait reason=(\w+)',line)
        if wait:groups[sessions,mode]['waits'][wait[1]]+=1
        if not match and not spin:continue
        g=groups[sessions,mode]
        if match:
            op,key,details=match.groups()
            table=g[op.lower()]
            if key in table:g['duplicates']+=1
            table[key]=dict(re.findall(r'(\w+)=(\S+)',details))
        elif spin[1]:g['attempt'].add(spin[2])
        else:g['hp'][spin[2]]=int(spin[3])
    print(file)
    if not groups:print('No matching crest records.');return
    for (session,mode),g in groups.items():
        print('Session',session,mode)
        if g['waits']:print('Sampled diagonal waits',dict(g['waits']))
        if g['duplicates']:raise ValueError('Duplicate IDs. Split log by game launch.')
        for family,crest in [('Scythe','Reaper'),('Wander','Wanderer'),('Sea','Seafarer')]:
            if family+'Start' not in g:continue
            starts,hits,ends=(g.get(family+op,{}) for op in ('Start','Hit','End'))
            for fast in sorted({x.get('fast','?') for x in starts.values()}):
                ids=[k for k in starts if starts[k].get('fast')==fast]
                closed=[k for k in ids if k in ends]
                print(crest+' fast='+fast,'requests',len(ids),'completed',len(closed),
                      'direct hits on completed',sum(k in hits for k in closed),
                      'shortened recovery',sum(ends[k].get('recovered')=='True' for k in closed),
                      'open IDs',[k for k in ids if k not in ends])
                m=reaper_metrics(starts,hits,ends,fast)
                if m['closed']:
                    print(crest+' direct hit rate %.2f%%'%(100*m['direct']/m['closed']),
                          'early direct %d/%d'%(m['early_hits'],m['early']))
                if m['eligible']:
                    print(crest+' direct follow-up within 120 ms %d/%d (%.2f%%)'%(
                          m['linked'],m['eligible'],100*m['linked']/m['eligible']),'missed next IDs',m['gaps'])
                boosted=[k for k in closed if ends[k].get('boosted')=='True']
                if boosted:
                    delays=[int(hits[k]['delay_ms']) for k in boosted if k in hits]
                    print(crest+' boosted launches',len(boosted),'direct',len(delays),
                          'median delay ms',statistics.median(delays) if delays else 'n/a')
                dt=[int(hits[k]['direct_ms']) for k in closed if k in hits
                    and starts.get(str(int(k)-1),{}).get('fast')==fast and 0<int(hits[k]['direct_ms'])<700]
                if dt:print(crest+' same-target direct interval n=',len(dt),'median_ms=',statistics.median(dt))
                if family=='Sea':
                    if not m['closed'] or not m['eligible'] or not dt or len(ids)!=m['closed']:
                        print('Seafarer thresholds: incomplete sample')
                    else:
                        meets=(100*m['direct']>=99*m['closed'] and 100*m['linked']>=95*m['eligible']
                               and statistics.median(dt)<=20)
                        print('Seafarer thresholds in this sample:',meets,
                              'completed',m['closed'],'eligible',m['eligible'],'intervals',len(dt))
        ids=g['attempt']; paired=ids & g['hp'].keys()
        if ids:
            print('Legacy HP confirmation %d/%d (%.2f%%)'%(len(paired),len(ids),100*len(paired)/len(ids)))
            if paired: print('Legacy median delay (ms)',statistics.median(g['hp'][k] for k in paired))
        a,r=g['start'],g['result']
        if not a:continue
        print('Starts',len(a),'missing results',sorted(a.keys()-r.keys()),'orphan results',sorted(r.keys()-a.keys()))
        count,total,gaps=combos(a,r)
        if total:
            print('Same-owner direct follow-up within 120 ms: %d/%d (%.2f%%)'%(count,total,100*count/total),
                  'missed next IDs',gaps)
        if any('dead_flag' in row for row in r.values()):
            if any('forwarded' in row for row in r.values()):
                prior={k:dict(row,evidence='unknown' if row.get('forwarded')=='True' else row.get('evidence'))
                       for k,row in r.items()}
                n,d,_=combos(a,prior)
                if d:print('3.13.0 rules: %d/%d (%.2f%%)'%(n,d,100*n/d))
                print('Forwarded direct hits',sum(v.get('forwarded')=='True' for v in r.values()))
                for label in ('contact_index','retry'):
                    subset=[k for k in a if k in r and int(a[k].get(label,'-1'))>0]
                    print(label,'additional n=',len(subset),dict(Counter(r[k].get('evidence') for k in subset)))
            # Comparable to 3.12.0: only SpinSlash, previous death flag.
            legacy={k:dict(row,dead=row.get('dead_flag',row.get('dead')),
                           evidence='unknown' if row.get('rage_source')=='True' or row.get('forwarded')=='True' else row.get('evidence'))
                    for k,row in r.items()}
            n,d,_=combos(a,legacy)
            if d:print('3.12.0 rules: %d/%d (%.2f%%)'%(n,d,100*n/d))
            for field in ('reuse','sweep'):
                flagged=[k for k in a if k in r and a[k].get(field)=='True']
                print(field,'n=',len(flagged),'direct hits',sum(r[k].get('evidence')=='roll' for k in flagged),
                      'within 120 ms',sum(0<=int(r[k].get('direct_ms','-1'))<=120 for k in flagged))
            print('Shared contact points recorded',sum(row.get('sampled')=='True' for row in r.values()))
        diagonal=[k for k in a if k in r and a[k].get('diagonal')=='True']
        if diagonal:print('Diagonal fallback',len(diagonal),dict(Counter(r[k].get('evidence','missing') for k in diagonal)))
        linked=[k for k in a if k in r and a[k].get('link')=='True']
        if linked:
            print('Overlap follow-ups',len(linked),dict(Counter(r[k].get('evidence','missing') for k in linked)))
        for fast in sorted({v.get('fast','?') for v in a.values()}):
            keys=[k for k in a if k in r and a[k].get('fast','?')==fast]
            c=Counter(r[k]['status'] for k in keys)
            n=len(keys)
            if not n:continue
            hits=c['target_damage']+c['target_hp_only']
            print('fast='+fast,dict(c),'Target HP confirmation %d/%d (%.2f%%)'%(hits,n,100*hits/n))
            print('Direct source matches',c['target_damage'],'Unconfirmed IDs',[k for k in keys if r[k]['status']=='unconfirmed'])
            v3=[k for k in keys if a[k].get('audit')=='3']
            for rage in sorted({a[k].get('rage','?') for k in v3}):
                subset=[k for k in v3 if a[k].get('rage','?')==rage]
                evidence=Counter(r[k].get('evidence','missing') for k in subset)
                print('Audit v3 rage='+rage,'n=',len(subset),dict(evidence),
                      'deaths observed',sum(r[k].get('dead')=='True' for k in subset),
                      'interruptions',sum(r[k].get('reason')=='interrupt' for k in subset),
                      'other enemy damage',sum(r[k].get('elsewhere')=='True' for k in subset))
                forecast=[k for k in subset if a[k].get('forecast')=='1']
                if forecast:
                    for early in ('True','False'):
                        for label,table in [('request_ms',a),('drop_ms',r),('direct_ms',r)]:
                            timings=[int(table[k][label]) for k in forecast
                                     if a[k].get('early')==early and 0<int(table[k].get(label,'-1'))<700]
                            if timings:
                                print('Same target',label,'early='+early,'n=',len(timings),
                                      'median_ms=',statistics.median(timings))
                    extra=[k for k in forecast if a[k].get('extra')=='True']
                    if extra:
                        print('Extra follow-ups',len(extra),dict(Counter(r[k].get('evidence','missing') for k in extra)))
                        for label,table in [('request_ms',a),('drop_ms',r),('direct_ms',r)]:
                            times=[int(table[k][label]) for k in extra if 0<int(table[k].get(label,'-1'))<700]
                            if times:print('Extra',label,'n=',len(times),'median_ms=',statistics.median(times))
                    print('Launch states',dict(Counter(r[k].get('launch','-') for k in forecast)))
                    for label in ('shallow','cross'):
                        cases=[k for k in forecast if a[k].get(label)=='True']
                        if cases:
                            print(label,'n=',len(cases),dict(Counter(r[k].get('evidence','missing') for k in cases)))
if __name__=='__main__':
    for token in sys.argv[1:] or ['steam']:
        f=Path(paths[token])/'LogOutput.log' if token in paths else Path(token)
        analyze(f)
