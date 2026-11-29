"""Interruption-point and potential fixes from a fresh potdump_out.tsv (same host session!) -> ops.txt for fix.cs
1. renames: QF3 output "1L2" -> "3L2" (p1 + p17; was shorted to KM1 output 1L2), the 4 unnamed fibre BPs on B02/4.
2. star source for every same-name group with >2 members on more than one page: the member on the first page
   (supply side) becomes star source, all others then reference it (EPLAN default pairs 1-2, 3-4, ...).
3. potential definition points: colour (CONNECTION_WIRENUMBER) + line colour (CONNECTION_ACL_COLOR) per potential."""
import io, re, collections
S8 = r'D:\work\epprj\_gen\s8'
rows = [l.rstrip('\n').split('\t') for l in io.open(S8 + r'\potdump_out.tsv', encoding='utf-8')]
def props(r): return dict(kv.split('=', 1) for kv in r[7].split(';') if '=' in kv)
order = []                                  # page order as dumped (= project page order)
for r in rows:
    if r[1] not in order: order.append(r[1])
ops, log = [], []
bps = []
for r in rows:
    if r[0] != 'InterruptionPoint': continue
    p = props(r)
    bps.append(dict(id=r[2], page=r[1], name=r[3], x=float(r[4] or 0), y=float(r[5] or 0), dest=p.get('DESTINATION', ''),
                    star=p.get('STAR') == 'True'))
# 1. renames
RENAME = {('=A01+B01/1', '=A01-1L2', 215): '=A01-3L2', ('=A01+B06/17', '=A01-1L2', 31): '=A01-3L2',
          ('=A01+B06/17', '=A01-1L2', 401): '=A01-3L2'}
FIBRE = {'A20:3': '阳极电源TX', 'A20:4': '阳极电源RX', 'A21:3': '集成总控TX', 'A21:4': '集成总控RX'}
for b in bps:
    k = (b['page'], b['name'], round(b['x']))
    new = RENAME.get(k)
    if b['page'] == '=A01+B02/4' and b['name'] == '=A01':
        m = re.search(r'-(A2[01]:[34])$', b['dest'])
        new = '=A01-' + FIBRE[m.group(1)] if m else None
        if not m: log.append('fibre BP without known destination: %s %s' % (b['id'], b['dest']))
    if new:
        ops.append('NAME|%s|%s' % (b['id'], new)); log.append('rename %s %s (%g,%g) %s -> %s' % (b['page'], b['name'], b['x'], b['y'], b['dest'], new))
        b['name'] = new
# 2. star sources (supply side; the board voltages enter on B03/19 via -X5 -> AP6-XP01)
SRCPAGE = {'=A01-+15V1': '=A01+B03/19', '=A01-15V1': '=A01+B03/19', '=A01-+5V1': '=A01+B03/19'}
grp = collections.defaultdict(list)
for b in bps: grp[b['name']].append(b)
for name, g in sorted(grp.items()):
    pages = {b['page'] for b in g}
    if len(g) <= 2 or len(pages) < 2 or any(b['star'] for b in g): continue
    src = min(g, key=lambda b: (order.index(b['page']), -b['y'], b['x']))
    if name in SRCPAGE: src = [b for b in g if b['page'] == SRCPAGE[name]][0]
    ops.append('STAR|%s|1' % src['id'])
    log.append('star %-12s %2d members on %d pages, source %s (%g,%g) %s' % (name, len(g), len(pages), src['page'], src['x'], src['y'], src['dest']))
# 3. potential definition points
POT = {'L1': ('YE', 268), 'L2': ('GN', 269), 'L3': ('RD', 1), 'N': ('BU', 5), '24V': ('RD', 1), '0V': ('BU', 5),
       '15V': ('RD', 1), '5V': ('RD', 1), '-15V': ('BK', 7)}
for r in rows:
    if r[0] != 'PotentialDefinition': continue
    p = props(r); n = p.get('POTENTIAL_NAME', r[3])
    if n not in POT: log.append('potential without colour rule: ' + n); continue
    col, acl = POT[n]
    if p.get('CONNECTION_WIRENUMBER') != col: ops.append('PSET|%s|CONNECTION_WIRENUMBER|%s' % (r[2], col))
    if p.get('CONNECTION_ACL_COLOR') != str(acl): ops.append('PSET|%s|CONNECTION_ACL_COLOR|%d|i' % (r[2], acl))
io.open(S8 + r'\ops.txt', 'w', encoding='utf-8').write('\n'.join(ops) + '\n')
io.open(S8 + r'\bpfix_log.txt', 'w', encoding='utf-8').write('\n'.join(log) + '\n')
print(len(ops), 'ops'); print('\n'.join(log))
