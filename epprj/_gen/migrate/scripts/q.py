"""Query spans: q.py spans.json x0 y0 x1 y1  [regex]  -> sorted by y then x (pt coords)"""
import sys, json, re
sys.stdout.reconfigure(encoding="utf-8")
rows = json.load(open(sys.argv[1], encoding="utf-8"))
x0, y0, x1, y1 = map(float, sys.argv[2:6])
pat = re.compile(sys.argv[6]) if len(sys.argv) > 6 else None
sel = [r for r in rows if x0 <= r["x"] <= x1 and y0 <= r["y"] <= y1 and (not pat or pat.search(r["t"]))]
sel = [r for r in sel if not re.match(r"^(PI|NL|CO|PO)", r["t"])]
sel.sort(key=lambda r: (round(r["y"], 0), r["x"]))
for r in sel:
    print(f'{r["x"]:7.2f} {r["y"]:7.2f} sz{r["sz"]:<5} {"V" if r["dir"][0] == 0 else " "} {r["t"]}')
