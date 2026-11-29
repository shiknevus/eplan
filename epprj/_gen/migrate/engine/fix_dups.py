"""From an inspect result, remove every copy of the new labels, then recreate each once (below-style 6mm lower)."""
import json, sys
sys.path.insert(0, r"D:\work\tmp_migrate\engine")
sys.stdout.reconfigure(encoding="utf-8")
from run import write
import gen_plc_data as G

res = json.load(open(r"D:\work\tmp_migrate\engine\result.json", encoding="utf-8"))
assert res["ops"][0]["op"] == "inspect", "result.json is not the inspect run"
new_labels = G.labels()          # list of (page, kind, px, text)
by_page = {}
for p, k, px, t in new_labels:
    by_page.setdefault(p, set()).add(t)

ops = []
counts = {}
for o in res["ops"]:
    page = o["page"]
    for row in o["rows"]:
        c = (row.get("Contents") or "").replace("??_??@", "").rstrip(";").strip()
        if c in by_page.get(page, ()):
            # page-23 settext targets are original user texts edited in place: keep them
            if page == "=A01+B02/23" and row["handle"] in G.SETTEXT_HANDLES:
                continue
            ops.append({"op": "remove", "page": page, "ref": row["handle"]})
            counts[(page, c)] = counts.get((page, c), 0) + 1
for p, k, px, t in new_labels:
    ops.append(G.below(px, t, p, dy=-6) if k == "below" else G.above(px, t, p))
print("removing", sum(counts.values()), "copies;", "dups:", {k: v for k, v in counts.items() if v != 2})
write("=A01+B02/20", ops, stop=False)
print(len(ops), "ops")
