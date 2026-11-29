import io,re,json,collections
rows=[l.rstrip('\n').split('\t') for l in io.open('conn_out.tsv',encoding='utf-8')]
nets=json.load(open(r'D:\work\_scratch\review\out_eplan\nets.json',encoding='utf-8'))
pin2net={}
for i,n in enumerate(nets):
    for p in n['pins']+n['terms']: pin2net.setdefault(p,i)
def norm(s): return s[4:] if s.startswith('=A01') else s
C=[]
for r in rows:
    if len(r)<7 or not r[0]: continue
    pr=dict(kv.split('=',1) for kv in r[6].split(';') if '=' in kv)
    src,dst=pr.get('SOURCE',''),pr.get('DESTINATION','')
    if not src or not dst: continue
    C.append(dict(id=r[0],page=r[1],src=src,dst=dst,pr=pr))
# net lookup: net containing both endpoints (drawing-based nets.json)
p2n=collections.defaultdict(set)
for i,n in enumerate(nets):
    for p in n['pins']+n['terms']: p2n[p].add(i)
grp=collections.defaultdict(list); amb=0
for c in C:
    a1,b1=p2n.get(norm(c['src']),set()),p2n.get(norm(c['dst']),set())
    both=a1&b1
    if len(both)==1: k=('n',min(both))
    elif len(a1)==1: k=('n',min(a1))
    elif len(b1)==1: k=('n',min(b1))
    else: k=('c',c['id']); amb+=1
    grp[k].append(c)
print('ambiguous',amb)
POWER=re.compile(r'^(\+?-?\d+V\d?|\+?\d+V-PLC|0V-PLC|0V\d|\+24V\d|24V\d|L[123]|N|[1-9]L[123]|[1-9]N|B|PE)$')
def pgnum(p):
    m=re.search(r'/(\d+)',p); return int(m.group(1)) if m else 0
seq=collections.Counter(); out=[]; summary=collections.Counter(); bad=[]
for k,cs in sorted(grp.items(), key=lambda kv: min(pgnum(c['page']) for c in kv[1])):
    ends=set(); 
    for c in cs: ends|={c['src'],c['dst']}
    names=set(nets[k[1]]['bps']) if k[0]=='n' else set()
    for e in ends:
        m=re.match(r'\+B01-X3:(\d+)$',norm(e))
        if m: names.add('24V-PLC' if int(m.group(1))<=19 else '0V-PLC')
    pw=[n for n in names if POWER.match(n)]
    name=sorted(pw)[0] if pw else None
    if len(set(pw))>1: bad.append((pw,list(ends)[:4]))
    existing=[c['pr'].get('WIRENUMBER') for c in cs if c['pr'].get('WIRENUMBER')]
    cable=all(c['pr'].get('IS_CABLE')=='1' for c in cs)
    isPE = name=='PE' or any(re.search(r'-PE(\d)?(:|$)|:PE\d?$',e) for e in ends)
    acdev = any(re.search(r'-(QF\d|KM\d|Z1|X1|A39|E[12]|A29)(:|$)',e) and not re.search(r'KM\d:(13|14|A1|A2)',e) for e in ends)
    if isPE: num,col,cross='PE','GNYE','2.5'
    elif name and re.match(r'^(\d?L1|B|L)$',name): num,col,cross=name,'YE','1.5'
    elif name and re.match(r'^\d?L2$',name): num,col,cross=name,'GN','1.5'
    elif name and re.match(r'^\d?L3$',name): num,col,cross=name,'RD','1.5'
    elif name and re.match(r'^\d?N$',name): num,col,cross=name,'BU','1.5'
    elif name and re.match(r'^0V',name): num,col,cross=name,'BU','0.75'
    elif name and re.match(r'^\+?24V',name): num,col,cross=name,'RD','0.75'
    elif name and re.match(r'^\+(15|5)V',name): num,col,cross=name,'RD','0.5'
    elif name and re.match(r'^-15V',name): num,col,cross=name,'BK','0.5'
    else:
        p=min(pgnum(c['page']) for c in cs); seq[p]+=1; num=f'{p}{seq[p]:02d}'
        if acdev: col,cross=(existing[0] if existing else 'BK'),'1.5'
        else: col,cross='WH','0.5'
    if existing and not isPE: col=existing[0]
    if cable: col,cross='',''
    kind='cable' if cable else (name or ('AC' if acdev else 'sig'))
    summary[(col,cross)]+=len(cs)
    for c in cs: out.append(f"C|{c['id']}|{num}|{col}|{cross}|{c['src']}>{c['dst']}")
io.open('wire_ops.txt','w',encoding='utf-8').write('\n'.join(out)+'\n')
print('connections',len(C),'nets',len(grp)); print(summary.most_common()); print('multi-power',bad[:5])
