"""Per-device pin wiring data from conn_out.tsv + wire_ops.txt (+ device list dev_out.tsv).
Result: devices.json {device: {part, page, kind, text, board, pins: {pin: [ {num,col,cross,to,sig,cable} ]}}}
Sub-devices are folded into their main device: =A01+B03-AP5-XP02:20 -> AP5 pin XP02:20,
=A01+B03-AP1-AP02:3+ -> AP1 pin AP02:3+, =A01+B03-A35-A35:BNC3 -> A35 pin BNC3, single-pole DCP
=A01+B03-AP5-XP07 -> AP5 pin XP07. Boards (AP.., adapter boards) also list their placed but unwired pins."""
import io, re, json, collections
S8 = r'D:\work\epprj\_gen\s8'
ops = {}
for l in io.open(S8 + r'\wire_ops.txt', encoding='utf-8'):
    a = l.rstrip('\n').split('|')
    if len(a) >= 5: ops[a[1]] = (a[2], a[3], a[4])
nets = json.load(open(S8 + r'\wire_nets.json', encoding='utf-8'))
num2sig = {}
for n in nets:
    if n['name'] and n['num'] != n['name']: num2sig[n['num']] = n['name']

def split(e):
    """'=A01+B01-QF1:2' -> ('=A01+B01-QF1','2'); terminals '+B01-X3:5:1' -> ('+B01-X3','5')"""
    e = e.strip()
    m = re.match(r'^=(\w+)\.\w+\+(\w+)\.\w+-(\w+)-\w+:(.*)$', e)
    if m: e = '=%s+%s-%s:%s' % (m.group(1), m.group(2), m.group(3), m.group(4))
    e = re.sub(r'^(=A01\+B02-A1)-K1:X80:', r'\1:', e)
    e = re.sub(r':-?X10:', ':', e)
    m = re.match(r'^(\+\w+-X\w*\d+):(\d+):\d+$', e)
    if m: return m.group(1), m.group(2)
    if ':' not in e:
        return ('=A01' + e if e.startswith('+') else e), ''
    d, p = e.split(':', 1)
    if not d.startswith('='): d = '=A01' + d
    return d, p

def short(e):
    d, p = split(e)
    d = re.sub(r'^=A01', '', d)
    d = re.sub(r'^\+B0\d', '', d) if d.startswith('+B01') or d.startswith('+B02') else d
    return d + (':' + p if p else '')

dev = {}
for l in io.open(S8 + r'\dev_out.tsv', encoding='utf-8'):
    r = l.rstrip('\n').split('\t')
    if len(r) < 10 or r[4] != 'True': continue
    t = re.sub(r'^\?\?_\?\?@|;$', '', r[6])
    dev[r[1]] = dict(part=r[9].split(' ')[0] if r[9] else '', page=r[3], kind=r[5], text=t,
                     board=bool(re.search(r'-(AP\d+|A28|A35|A42|A43)$', r[1])), pins=collections.defaultdict(list))

# boards drawn only as pins (no black box / main function, e.g. AP8 protection board) -> device from the page dump
try:
    for l in io.open(S8 + r'\pgdump_all.tsv', encoding='utf-8'):
        r = l.rstrip('\n').split('\t')
        m = re.match(r'^(=A01\+B0\d-AP\d+)(?=[:-]|$)', r[3]) if len(r) > 4 and r[1] == 'Function' else None
        if m and m.group(1) not in dev:
            dev[m.group(1)] = dict(part='', page=r[0], kind='Board', text='', board=True, pins=collections.defaultdict(list))
except IOError: pass

def resolve(e):
    """endpoint -> (main device, pin) with sub-devices folded into the main device"""
    d, p = split(e)
    if d in dev: return d, p
    cur, subs = d, []
    while True:
        m = re.match(r'^(.*\w)-([^-:+=]+)$', cur)
        if not m: return d, p
        cur = m.group(1); subs.insert(0, m.group(2))
        if cur in dev:
            last = cur.rsplit('-', 1)[1]
            if subs and subs[0] == last: subs = subs[1:]          # =A01+B03-A35-A35:BNC3 -> BNC3
            pin = '-'.join(subs)
            return cur, (pin + ':' + p if pin and p else (pin or p))

for l in io.open(S8 + r'\conn_out.tsv', encoding='utf-8'):
    r = l.rstrip('\n').split('\t')
    if len(r) < 7: continue
    pr = dict(kv.split('=', 1) for kv in r[6].split(';') if '=' in kv)
    src, dst = pr.get('SOURCE', ''), pr.get('DESTINATION', '')
    cable = pr.get('IS_CABLE') == '1'
    num, col, cross = ops.get(r[0], ('', '', ''))
    if cable:
        num = pr.get('DESIGNATION', ''); col = pr.get('WIRENUMBER', ''); cross = pr.get('WIRECROSSSECTION', '')
    if split(src) == split(dst): continue            # internal link inside one terminal (e.g. lamp 0V chain)
    for me, other in ((src, dst), (dst, src)):
        d, p = resolve(me)
        if d in dev and p:
            dev[d]['pins'][p].append(dict(num=num, col=col, cross=cross, to=short(other),
                                          sig=num2sig.get(num, ''), cable=cable, page=r[1]))
# boards: placed pins without a wire are listed too (shown as "空")
try:
    for l in io.open(S8 + r'\pgdump_all.tsv', encoding='utf-8'):
        r = l.rstrip('\n').split('\t')
        if len(r) < 5 or r[1] not in ('Function', 'Terminal', 'PLCTerminal', 'Plug') or not r[3]: continue
        d, p = resolve(r[3])
        if d in dev and dev[d]['board'] and p and p not in dev[d]['pins'] and not p.endswith(('VHDCI', 'SCSI')):
            dev[d]['pins'][p] = []
except IOError: pass
# open ends (signal leaves the drawing, see mk_ext.py)
try: ext = json.load(io.open(S8 + r'\ext_ends.json', encoding='utf-8'))
except IOError: ext = {}
for dn, pins in ext.items():
    for p, sig in pins.items():
        d, pp = resolve(dn + (':' + p if p else ''))
        if d not in dev or dev[d]['pins'].get(pp): continue
        lan = 'LAN' in sig
        dev[d]['pins'][pp].append(dict(num='', col='CAT6' if lan else '', cross='', to='柜外/无对端', sig=sig, cable=False, page=dev[d]['page'], ext=True))
json.dump(dev, io.open(S8 + r'\devices.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
for k in sorted(dev):
    print(k, dev[k]['part'], len(dev[k]['pins']), sum(len(v) for v in dev[k]['pins'].values()))
