"""Open ends for the wiring sheets: pins that have NO connection in conn_out.tsv but sit on a line ending in an
interruption point whose name occurs only once in the whole project (= signal leaves the drawing, e.g. field
cable / network cable to equipment outside the cabinet).  Geometry from pgdump_all.tsv (all pages):
Pins = functions/terminals/plugs with a pin designation and single-pole board connectors (-APn-XPnn).
Same page, BP straight below/above (same x) or left/right (same y) of the pin, nearest one, within 45 mm.
Writes ext_ends.json {device: {pin: signalName}}."""
import io, re, json, collections
S8 = r'D:\work\epprj\_gen\s8'
POWER = re.compile(r'^(\+?-?\d+V\d?|\+?\d+V-PLC|0V-PLC|0V\d|\+24V\d|24V\d|L[123]|N|[1-9]L[123]|[1-9]N|B|L|PE|PWR\d)$')
rows = [l.rstrip('\n').split('\t') for l in io.open(S8 + r'\pgdump_all.tsv', encoding='utf-8')]
bps, pins = [], []
for r in rows:
    if len(r) < 8 or r[5] == '' or r[6] == '': continue
    x, y = float(r[5]), float(r[6])
    if r[1] == 'InterruptionPoint':
        bps.append((r[0], x, y, r[3], r[4] or (r[3].split('-', 1)[1] if '-' in r[3] else '')))   # visible name, else full name
    elif r[1] in ('Function', 'Terminal', 'PLCTerminal', 'Plug') and (':' in r[3] or re.search(r'-AP\d+-X[PS]\d+$', r[3])):
        pins.append((r[0], x, y, r[3]))
cnt = collections.Counter(b[3] for b in bps)
connected = set()
for l in io.open(S8 + r'\conn_out.tsv', encoding='utf-8'):
    r = l.rstrip('\n').split('\t')
    if len(r) < 7: continue
    pr = dict(kv.split('=', 1) for kv in r[6].split(';') if '=' in kv)
    for e in (pr.get('SOURCE', ''), pr.get('DESTINATION', '')): connected.add(e.strip())
ext = collections.defaultdict(dict); log = []
for pg, x, y, name in pins:
    if name in connected: continue
    best = None
    for b in bps:
        if b[0] != pg or cnt[b[3]] != 1 or not b[4] or POWER.match(b[4]): continue
        if abs(b[1] - x) < 0.6 and 0 < abs(b[2] - y) <= 45: d = abs(b[2] - y)
        elif abs(b[2] - y) < 0.6 and 0 < abs(b[1] - x) <= 45: d = abs(b[1] - x)
        else: continue
        # nothing else (another pin) between the pin and the BP on that line
        between = [p for p in pins if p[0] == pg and p[3] != name and (
            (abs(b[1] - x) < 0.6 and abs(p[1] - x) < 0.6 and min(y, b[2]) < p[2] < max(y, b[2])) or
            (abs(b[2] - y) < 0.6 and abs(p[2] - y) < 0.6 and min(x, b[1]) < p[1] < max(x, b[1])))]
        if between: continue
        if best is None or d < best[0]: best = (d, b)
    if best:
        dname, pin = name.split(':', 1) if ':' in name else (name, '')
        ext[dname][pin] = best[1][4]
        log.append('%s  %s  -> %s' % (pg, name, best[1][4]))
json.dump(ext, io.open(S8 + r'\ext_ends.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
io.open(S8 + r'\ext_ends.txt', 'w', encoding='utf-8').write('\n'.join(log) + '\n')
print(len(log), 'open ends ->', S8 + r'\ext_ends.txt')
