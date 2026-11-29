"""Wire number / colour / cross-section rules from fresh conn_out.tsv (EPLAN connections of try_wire).
Nets = union of connection endpoints (terminal levels and PLC sub-connector prefixes normalised);
names = BP/potential names of the drawing nets (out_eplan/nets.json) at those endpoints.
Writes wire_ops.txt (C|id|number|colour|cross|src>dst) and wire_nets.json (for the wiring sheets)."""
import io, re, json, collections
S8 = r'D:\work\epprj\_gen\s8'
rows = [l.rstrip('\n').split('\t') for l in io.open(S8 + r'\conn_out.tsv', encoding='utf-8')]
old = json.load(open(r'D:\work\_scratch\review\out_eplan\nets.json', encoding='utf-8'))

def norm(s):
    s = s.strip()
    m = re.match(r'^=(\w+)\.\1\+(\w+)\.(\w+)-(\w+)-\4:(.*)$', s)       # =A01.A01+B02.B02-G2-G2:N
    if m: s = '=%s+%s-%s:%s' % (m.group(1), m.group(2), m.group(4), m.group(5))
    if s.startswith('=A01'): s = s[4:]
    s = re.sub(r':-?X10:', ':', s)                                       # PLC front connector
    m = re.match(r'^(\+\w+-X\w*\d+:\d+):\d+$', s)                         # terminal level
    if m: s = m.group(1)
    return s

old_n = collections.defaultdict(set)
for i, n in enumerate(old):
    for p in n['pins'] + n['terms']:
        k = p[4:] if p.startswith('.A01') else p
        old_n[norm('=A01' + k) if not k.startswith('=') else norm(k)].add(i)
        old_n[norm(p)].add(i)

# EPLAN potential of each connection (connpot.cs, same host session as conn_dump)
potname = {}
try:
    for l in io.open(S8 + r'\connpot_out.tsv', encoding='utf-8'):
        r = l.rstrip('\n').split('\t')
        if len(r) < 7: continue
        m = re.search(r'POTENTIAL_NAME=([^;]*)', r[6])
        if m and m.group(1): potname[r[0]] = m.group(1)
except IOError: pass

def family(n):
    """potential family of a potential / BP name -> colour of every wire and line in it"""
    if not n: return None
    for rx, f in ((r'^(\d?L1|B|L)$', 'L1'), (r'^\d?L2$', 'L2'), (r'^\d?L3$', 'L3'), (r'^\d?N$', 'N'), (r'^0V', '0V'),
                  (r'^\+?24V', '24V'), (r'^\+?15V', '15V'), (r'^\+?5V', '5V'), (r'^-15V', '-15V')):
        if re.match(rx, n): return f
    return None
FAMCOL = {'L1': 'YE', 'L2': 'GN', 'L3': 'RD', 'N': 'BU', '0V': 'BU', '24V': 'RD', '15V': 'RD', '5V': 'RD', '-15V': 'BK'}
ACL = {'YE': 268, 'GN': 269, 'RD': 1, 'BU': 5, 'BK': 7}     # EPLAN colour index of the line graphic (268 = dark yellow)

# current interruption point names at their pins (potdump.cs, same session) - beat the old drawing-net names
curbp = collections.defaultdict(set)
bpvis = {}                                                   # (page, x, y) -> visible BP name (pgdump.cs)
for l in io.open(S8 + r'\pgdump_out.tsv', encoding='utf-8'):
    r = l.rstrip('\n').split('\t')
    if len(r) > 6 and r[1] == 'InterruptionPoint': bpvis[(r[0], r[5], r[6])] = r[4]
try:
    for l in io.open(S8 + r'\potdump_out.tsv', encoding='utf-8'):
        r = l.rstrip('\n').split('\t')
        if len(r) < 8 or r[0] != 'InterruptionPoint': continue
        m = re.search(r'DESTINATION=([^;]*)', r[7])
        vis = bpvis.get((r[1], r[4], r[5]))
        if m and ':' in m.group(1) and vis: curbp[norm(m.group(1))].add(vis)
except IOError: pass

C = []
for r in rows:
    if len(r) < 7 or not r[0]: continue
    pr = dict(kv.split('=', 1) for kv in r[6].split(';') if '=' in kv)
    src, dst = pr.get('SOURCE', ''), pr.get('DESTINATION', '')
    C.append(dict(id=r[0], page=r[1], src=src, dst=dst, a=norm(src), b=norm(dst), pr=pr,
                  cable=pr.get('IS_CABLE') == '1'))

def real(e):   # a usable pin designation
    return ':' in e and not e.endswith(':')

par = {}
def f(x):
    while par.setdefault(x, x) != x:
        par[x] = par[par[x]]; x = par[x]
    return x
def u(x, y): par[f(x)] = f(y)
for c in C:
    ka = c['a'] if real(c['a']) else 'u:' + c['id'] + ':a'
    kb = c['b'] if real(c['b']) else 'u:' + c['id'] + ':b'
    c['ka'], c['kb'] = ka, kb
    u(ka, kb)

POWER = re.compile(r'^(\+?-?\d+V\d?|\+?\d+V-PLC|0V-PLC|0V\d|\+24V\d|24V\d|L[123]|N|[1-9]L[123]|[1-9]N|B|L|PE)$')
grp = collections.defaultdict(list)
for c in C: grp[f(c['ka'])].append(c)

def pgnum(p):
    m = re.search(r'/(\d+)', p or ''); return int(m.group(1)) if m else 999

seq = collections.Counter(); ops = []; summary = collections.Counter(); conflicts = []; netout = []
LANRE = re.compile(r'-A19:\d$|-A1:X\dP|:X150P\d$|-A2[0-3]:5$|-A18-LAN\d|-XS02:1$')
def is_lan(cs):
    re_ = [e for c in cs for e in (c['a'], c['b']) if real(e)]
    return bool(re_) and all(LANRE.search(e) for e in re_)
# keep existing wire numbers: a net whose (non-cable) connections carry exactly one generated number keeps it
keep = {}; used = set(); cnt = collections.Counter()
for root, cs in grp.items():
    ex = {c['pr'].get('DESIGNATION') for c in cs if c['pr'].get('DESIGNATION') and not c['cable']}
    if len(ex) == 1:
        x = ex.pop()
        if (re.match(r'^LAN\d+$', x) if is_lan(cs) else re.match(r'^\d{3,4}$', x)): cnt[x] += 1; keep[root] = x
for r_, x in list(keep.items()):
    if cnt[x] > 1: del keep[r_]          # same number on two nets -> renumber both
used = set(keep.values())
def next_free(key, fmt):
    while True:
        seq[key] += 1; n = fmt(seq[key])
        if n not in used: used.add(n); return n
for root, cs in sorted(grp.items(), key=lambda kv: (min(pgnum(c['page']) for c in kv[1]), kv[0])):
    ends = set()
    for c in cs:
        ends |= {c['a'], c['b']}
    names = collections.Counter()
    for e in ends:
        on = old_n.get(e, ())
        for i in on:
            if len(on) > 1: break          # ambiguous pin name in the drawing nets -> ignore
            for b in old[i]['bps']: names[b] += 12
        if not real(e) and POWER.match(e): names[e] += 5          # endpoint is a potential point itself
        for b in curbp.get(e, ()): names[b] += 30                    # BP at this pin in the current project
        m = re.match(r'^\+B01-X3:(\d+)$', e)
        if m and int(m.group(1)) <= 44: names['24V-PLC' if int(m.group(1)) <= 19 else '0V-PLC'] += 10
    pw = [n for n in names if POWER.match(n)]
    if len(pw) > 1 and sorted(names[n] for n in pw)[-2] >= 1: conflicts.append((sorted(pw), sorted(e for e in ends if real(e))[:6]))
    name = max(pw, key=lambda n: names[n]) if pw else None
    sig = None if pw else (max(names, key=lambda n: names[n]) if names else None)
    existing = [c['pr'].get('WIRENUMBER') for c in cs if c['pr'].get('WIRENUMBER')]
    isPE = name == 'PE' or any(re.search(r'-PE\d?:|:PE\d?$', e) for e in ends)
    acdev = any(re.search(r'-(QF\d|KM\d|Z1|X1|A39|E[12]|A29)(:|$)', e) and not re.search(r'KM\d:(13|14)', e) for e in ends)
    lan = is_lan(cs)
    prefab = all(re.match(r'^ENC-', c['pr'].get('DESIGNATION', '')) for c in cs)   # prefabricated encoder cables (ENC-Mn): untouched
    if prefab:
        num, col, cross = cs[0]['pr']['DESIGNATION'], '', ''
    elif lan:
        num = keep.get(root) or next_free('LAN', lambda k: 'LAN%02d' % k); col, cross = 'CAT6', ''
    elif isPE: num, col, cross = 'PE', 'GNYE', '2.5'
    elif name and re.match(r'^(\d?L1|B|L)$', name): num, col, cross = name, 'YE', '1.5'
    elif name and re.match(r'^\d?L2$', name): num, col, cross = name, 'GN', '1.5'
    elif name and re.match(r'^\d?L3$', name): num, col, cross = name, 'RD', '1.5'
    elif name and re.match(r'^\d?N$', name): num, col, cross = name, 'BU', '1.5'
    elif name and re.match(r'^0V', name): num, col, cross = name, 'BU', '0.75'
    elif name and re.match(r'^\+?24V', name): num, col, cross = name, 'RD', '0.75'
    elif name and re.match(r'^\+(15|5)V', name): num, col, cross = name, 'RD', '0.5'
    elif name and re.match(r'^-15V', name): num, col, cross = name, 'BK', '0.5'
    else:
        p = min(pgnum(c['page']) for c in cs)
        num = keep.get(root) or next_free(p, lambda k, p=p: '%d%02d' % (p, k))
        motor = any(re.search(r'-M\d:[UVW]\d?$', e) for e in ends)
        col, cross = ('BK', '1.5') if acdev else (('BK', '0.75') if motor else ('WH', '0.5'))
        if any(re.search(r'-G\d:\+V', e) for e in ends): col, cross = 'RD', '0.75'      # PSU DC+ output
        elif any(re.search(r'-G\d:-V', e) for e in ends): col, cross = 'BU', '0.75'    # PSU DC- output
        elif any(re.search(r'-QF[2-6]:[34]$', e) for e in ends): col, cross = 'BU', '1.5'  # N pole of 2P MCBs
    if existing and not isPE and not lan and not prefab: col = existing[0]
    pots = {potname[c['id']] for c in cs if c['id'] in potname}
    fam = family(sorted(pots)[0]) if len(pots) == 1 else None
    fam = fam or family(name)
    if fam and not lan: col = FAMCOL[fam]             # wire colour = colour of the potential (also over older colours)
    acl = ACL[col] if fam and not lan else -16002     # line colour on the drawing; other wires: from layer
    netout.append(dict(num=num, name=name or sig or '', col=col, cross=cross, fam=fam or '', ends=sorted(e for e in ends if real(e))))
    for c in cs:
        if c['cable'] or prefab:
            summary[('cable' if c['cable'] else 'prefab', '')] += 1; continue          # cable cores / prefab cables: leave untouched
        summary[(col, cross)] += 1
        ops.append('C|%s|%s|%s|%s|%s>%s|%d' % (c['id'], num, col, cross, c['src'], c['dst'], acl))
io.open(S8 + r'\wire_ops.txt', 'w', encoding='utf-8').write('\n'.join(ops) + '\n')
json.dump(netout, io.open(S8 + r'\wire_nets.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=0)
with io.open(S8 + r'\wire_report.txt', 'w', encoding='utf-8') as fo:
    fo.write('connections %d nets %d ops %d\n' % (len(C), len(grp), len(ops)))
    fo.write(repr(summary.most_common()) + '\n')
    fo.write('CONFLICTS (several supply names in one net):\n')
    for c in conflicts: fo.write('  %s  %s\n' % c)
print(open(S8 + r'\wire_report.txt', encoding='utf-8').read()[:3000])
