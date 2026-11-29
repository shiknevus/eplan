import json, sys
sys.stdout.reconfigure(encoding="utf-8")
r = json.load(open(r"D:\work\tmp_migrate\engine\result.json", encoding="utf-8"))
print({k: v for k, v in r.items() if k not in ("ops", "labels", "page_after")})
verbose = len(sys.argv) > 1
for o in r.get("ops", []):
    if o.get("success") and not verbose:
        continue
    pl = o.get("placed") if isinstance(o.get("placed"), dict) else {}
    pins = [(p.get("index"), p.get("direction"), p.get("point")) for p in pl.get("pins", [])]
    print(o["index"], o["op"], o.get("success"), (o.get("error") or "")[:400], o.get("route"), o.get("name"),
          pl.get("clrType"), pl.get("location"), pins)
