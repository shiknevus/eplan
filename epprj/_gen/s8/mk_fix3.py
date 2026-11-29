import re,io,collections
nodes=[l.rstrip('\n').split('\t') for l in io.open(r'D:\work\_scratch\review\eplan_nodes.tsv',encoding='utf-8')]
mod={'A2':'A2','A3':'A3','A5':'A5','A6':'A7','A7':'A8','A8':'A10'}
pg={'11','12','13','14','15','16'}
over=set(n[3] for n in nodes if n[1]=='=A01+B02/3' and n[2]=='Terminal')
ops=[];seen=collections.Counter();rows=[]
for n in nodes:
    if n[1].split('/')[-1] not in pg or n[1].split('/')[0]!='=A01+B05': continue
    if n[2] in ('PLC',):
        m=re.search(r'-(A\d+)$',n[3]); new='=A01+B02-'+mod[m.group(1)]
        ops.append(f'NAME|{n[0]}|{new}'); ops.append(f'MAINF|{n[0]}|0'); rows.append((n[3],new,'box')); continue
    if n[2]!='Terminal' or n[5]!='PLCTerminal': continue
    m=re.search(r'B05(?:\.B02)?-(A\d+)[^:]*:(.+)$',n[3])
    if not m: rows.append((n[3],'??','skip')); continue
    new=f'=A01+B02-{mod[m.group(1)]}:{m.group(2)}'
    seen[new]+=1
    ops.append(f'NAME|{n[0]}|{new}')
    dup = (new.replace('=A01','') in over) or ('=A01'+new in over) or (new in over) or seen[new]>1
    if dup: ops.append(f'MAINF|{n[0]}|0')
    rows.append((n[3],new,'dupOverview' if dup else ''))
io.open(r'D:\work\epprj\_gen\s8\ops_plc.txt','w',encoding='utf-8').write('\n'.join(ops)+'\n')
with io.open(r'D:\work\_scratch\review\plc_map.txt','w',encoding='utf-8') as f:
    for r in rows: f.write('\t'.join(r)+'\n')
    f.write('over sample: '+' '.join(sorted(over)[:8])+'\n')
    f.write('dups within detail: '+str([k for k,v in seen.items() if v>1])+'\n')
