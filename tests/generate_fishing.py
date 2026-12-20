import os,sys,json,csv
from pathlib import Path
base=Path.cwd()
os.environ['PYTHONPATH']=str(base.parent/'quest-audit')
f=Path(sys.argv[1]);os.chdir(f);sys.path.insert(0,str(f))
from analyze import *
P=json.load(open('points.json'))
rows=list(csv.reader(next((f.parent.parent/'outputs').glob('*265*csv')).open(encoding='utf-8-sig')))[1:]
groups={}
items={}
for r in A:
 groups[r['name']]=r['othercatch']
 if r['once']:
  t=D[contents(D[r['once']])[0]]
  it=get(t['collectibleItem'])['displayName']
  items[t['m_Name']]=loc(it['Sheet'])[it['Key']]
items.update({'Bay Kelp Psalm Cylinder':'圣咏音筒','Rosary Small':'小念珠','Rosary Medium':'中念珠','Rosary Large':'大念珠','Boss Blue Angel':'生质迪娅','Junk Lava Rock':'熔岩石','Junk Shakra Master Bead':'大师念珠'})
zones=dict(zip('Bay Bell Citadel Grey Lava Moss Peak Pilgrim Shellwood Swamp'.split(),'纺络湾 钟心镇 圣堡 灰沼 熔岩 苔藓 雪灵山 朝圣者 壳木林 腐汁泽'.split()))
zones.update({'Bay Deep Cave':'深海','Bay Kelp Cave':'海藻洞','Citadel Cauldron':'熔炉'})
lines=[];pools=[];junk=set()
for r,o in zip(rows,P['spots'],strict=True):
 assert r[0]==o['id'] and r[11]==o['group'] and r[7:10]==['、'.join(fs) for fs in o['fs']]
 o.update(l=r[4],u=r[5],y=r[6],a=r[1],s=r[2],fs=[x.split('、') if x else [] for x in r[7:10]])
for o in P['spots']+P['extra']:
 i,a,s,l,u,y,g=[o[k] for k in ('id','a','s','l','u','y','group')]
 if s=='Room_Caravan_Spa':a=loc('UI')['KEY_CARAVAN']
 if i in ['074','259','262','263','264'] or g=='No Reelbugs':continue
 if i=='265':l,u,y=0,60,338.96
 w,h=P['rooms'][s][2:4]
 one=''
 if o['once']:
  z,=[r for r in A if r['sc']==s.lower() and r['once']]
  name=D[contents(D[z['once']])[0]]['m_Name']
  one=f', "{name}", "{z["path"].split("/")[-1]}", {int(z["chance"])}'
  junk.add(name)
 other=groups[g]+(['Boss Blue Angel'] if i=='043' else ['Bay Kelp Psalm Cylinder'] if i=='040' else [])
 junk.update(other)
 pool=tuple('|'.join(x) for x in o['fs']+[other])
 if pool not in pools:pools.append(pool)
 lines.append(f'        new("{i}", "{a}", "{s}", {w}, {h}, {l}f, {u}f, {y}f, Pools[{pools.index(pool)}]{one}),')
with (base/'FishingData.cs').open('w',encoding='utf8') as out:
 def emit(*a):print(*a,file=out)
 emit('// Generated from 丝之歌-265段钓点明细.csv, points.json and native ReelbugGroup tables.\nnamespace BetterCompass;\n\npublic static partial class FishingCatalog\n{')
 emit('    private static readonly FishInfo[] Species =\n    {')
 for k,n in fish.items():emit(f'        new("{n}", "{get(D[k]["collectibleItem"])["m_Name"]}"),')
 emit('    };\n\n    private static readonly FishingCatch[] Other =\n    {')
 for n in sorted(junk):
  if n not in items:items[n]=zones[n[5:-2]]+'杂物'+n[-1]
  emit(f'        new("{items[n]}", "{n}"),')
 emit('    };\n\n    private static readonly CatchPool[] Pools =\n    {')
 for p in pools:emit('        new("'+ '", "'.join(p)+'"),')
 emit('    };\n\n    private static readonly FishingSpot[] Waters =\n    {')
 print(*lines,sep='\n',file=out)
 emit('    };\n}')
print(len(lines),len(pools),len(junk))
