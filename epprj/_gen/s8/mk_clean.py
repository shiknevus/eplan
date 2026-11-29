"""Cleanup ops for EPLAN-native device connection diagrams, from fdump2_out.tsv (dump and apply in the SAME host session).
1. odd tags      =A01.A01+B02.B02-G2-G2:N         -> =A01+B02-G2:N        (pins of G1-G3, A29, A40, XS01, AP7 black boxes)
2. encoders      unnamed =A01+B04 DCPP3 on B04/6..10 -> =A01+B04-M1..M5:编码器
3. sub-devices   =A01+B03-AP6-XP01:1 -> =A01+B03-AP6:1 + plug XP01; =A01+B03-AP5-XP05 -> =A01+B03-AP5:XP05;
                 =A01+B03-A35-A35:BNC1 -> =A01+B03-A35:BNC1 (only when the parent is a main function)
4. PLC cards     B02-A2..A10: unplaced duplicates of placed pins are deleted (their connection description copied to the
                 placed pin first); all card pins get plug X10
5. drive pins    SPECIAL/DCP2 -> SPECIAL/DCP where only one of the two points is wired (decided in clean.cs)
Writes clean_ops.txt + clean_log.txt"""
import io, re, collections
S8 = r'D:\work\epprj\_gen\s8'
H = 'id name vis pl cat page x y sym plugM plugA cd1 cd2 desc ftext main'.split()
R = [dict(zip(H, l.rstrip('\n').split('\t'))) for l in io.open(S8 + r'\fdump2_out.tsv', encoding='utf-8') if l.strip()]
mains = {r['name'] for r in R if r['main'] == 'True'}
ops, log = [], []
new = {}                                   # id -> (new name, plug)
def cur(r): return new.get(r['id'], (r['name'], r['plugM']))

# 1. odd tags
for r in R:
    m = re.match(r'^=A01\.\w*\+(\w*)\.\w+-(\w+)(?:-\w+)?(:.*)?$', r['name'])
    if not m: continue
    dt = '=A01+%s-%s' % (m.group(1), m.group(2))
    if dt not in mains: log.append('odd: no black box %s for %s' % (dt, r['name'])); continue
    new[r['id']] = (dt + (m.group(3) or ''), r['plugM'])
# 2. motor encoder sockets (then: DT from the motor black box, no designation -> nothing printed on the drawing)
enc = set()
for r in R:
    if r['name'] == '=A01+B04' and 'DCPP3' in r['sym']:
        k = int(re.search(r'/(\d+)$', r['page']).group(1)) - 5
        dt = '=A01+B04-M%d' % k
        if dt in mains: new[r['id']] = (dt + ':编码器', ''); enc.add(r['id'])
        else: log.append('encoder: no motor %s' % dt)
# 3. sub-devices folded into their main device (single-pin sub-devices: the sub name becomes the pin name)
npin = collections.Counter(re.sub(r':.*', '', r['name']) for r in R)
fold = set()
for r in R:
    if r['id'] in new or r['main'] == 'True': continue
    dt, _, pin = r['name'].partition(':')
    m = re.match(r'^(=A01\+B\d\d-[A-Z]+\d+)-([^:]+)$', dt)
    if not m or dt in mains: continue
    parent, sub = m.group(1), m.group(2)
    if parent not in mains: log.append('fold: parent %s not a main function (%s)' % (parent, r['name'])); continue
    if pin and (npin[dt] > 1 or r['plugM']):
        plug = r['plugM'] or ('' if sub == parent.rsplit('-', 1)[1] else sub)
        new[r['id']] = (parent + ':' + pin, plug)
    elif pin and sub == parent.rsplit('-', 1)[1]:
        new[r['id']] = (parent + ':' + pin, '')
    else:
        new[r['id']] = (parent + ':' + sub, '')
    fold.add(r['id'])
# 4. PLC cards
CARD = re.compile(r'^=A01\+B02-A([2-9]|10):')
by = collections.defaultdict(list)
for r in R:
    if CARD.match(r['name']) and r['cat'] == 'PLCTerminal': by[(r['name'].split(':')[0], r['cd1'])].append(r)
dele = set()
for (dev, cd), rs in by.items():
    placed = [r for r in rs if r['pl'] == 'P']; unpl = [r for r in rs if r['pl'] == 'U']
    if placed and unpl:
        for u in unpl:
            dele.add(u['id'])
for r in R:
    if CARD.match(r['name']) and r['cat'] == 'PLCTerminal' and r['id'] not in dele and r['plugM'] != 'X10':
        new[r['id']] = (cur(r)[0], 'X10')
# collisions after renaming (same name + plug on two placed/unplaced functions)
seen = collections.defaultdict(list)
for r in R:
    if r['id'] in dele or r['main'] == 'True': continue
    n, p = cur(r)
    if ':' in n: seen[(n, p)].append(r)
coll = {k: v for k, v in seen.items() if len(v) > 1}
for k, v in sorted(coll.items()):
    log.append('same name+plug %s plug=%s: %s' % (k[0], k[1], ', '.join('%s %s(%s)' % (r['pl'], r['page'], r['name']) for r in v)))
# ops
for i in sorted(dele): ops.insert(0, 'DEL|' + i)
cnt = collections.Counter()
for r in R:
    if r['id'] not in new: continue
    n, p = new[r['id']]
    if n != r['name']: ops.append('NAME|%s|%s' % (r['id'], n)); cnt['name'] += 1
    if p != r['plugM']: ops.append('PLUG|%s|%s' % (r['id'], p)); cnt['plug'] += 1
for r in R:                                   # folded pins / encoders: DT from the surrounding black box, only the pin is printed
    if r['id'] in fold: ops.append('VIS|%s||%s' % (r['id'], new[r['id']][0])); cnt['vis'] += 1
    if r['id'] in enc: ops.append('VIS|%s||%s' % (r['id'], new[r['id']][0])); ops.append('CD|%s|' % r['id']); cnt['enc'] += 1
for r in R:
    if r['sym'].startswith('SPECIAL/DCP2/'): ops.append('SYM1|%s|SPECIAL|DCP' % r['id']); cnt['sym1'] += 1
cnt['del'] = len(dele)
io.open(S8 + r'\clean_ops.txt', 'w', encoding='utf-8').write('\n'.join(ops) + '\n')
io.open(S8 + r'\clean_log.txt', 'w', encoding='utf-8').write('\n'.join(log) + '\n')
print(dict(cnt), 'ops', len(ops)); print('\n'.join(log[:60]))
# preview of renames
for r in R:
    if r['id'] in new and new[r['id']][0] != r['name'] and r['cat'] != 'PLCTerminal':
        k = re.sub(r':.*', '', r['name'])
        if cnt[k] < 2: print('  %s -> %s plug=%s' % (r['name'], new[r['id']][0], new[r['id']][1]))
        cnt[k] += 1
