import sys, json, pymupdf

src, out = sys.argv[1], sys.argv[2]
doc = pymupdf.open(src)
page = doc[0]
pieces = []
d = page.get_text("dict")
for b in d["blocks"]:
    for l in b.get("lines", []):
        vert = abs(l["dir"][0]) < 0.5
        for s in l["spans"]:
            t = s["text"]
            if not t.strip():
                continue
            x0, y0, x1, y1 = s["bbox"]
            pieces.append(dict(t=t, x=x0, y=y0, x1=x1, y1=y1, sz=s["size"], v=vert, color=s["color"]))

# merge horizontally adjacent pieces on the same baseline (non-vertical only)
pieces.sort(key=lambda p: (p["v"], round(p["y1"], 1), p["x"]))
merged = []
for p in pieces:
    if merged:
        m = merged[-1]
        if (not p["v"] and not m["v"] and abs(m["y1"] - p["y1"]) < 0.35 and abs(m["sz"] - p["sz"]) < 0.3
                and -0.3 < p["x"] - m["x1"] < 0.9 and not p["t"].startswith(("PI", "NL", "CO", "PO"))
                and not m["t"].startswith(("PI", "NL", "CO", "PO"))):
            m["t"] += p["t"]
            m["x1"] = max(m["x1"], p["x1"])
            continue
    merged.append(dict(p))
rows = [dict(t=m["t"].strip(), x=round(m["x"], 2), y=round(m["y"], 2), x1=round(m["x1"], 2), y1=round(m["y1"], 2),
             sz=round(m["sz"], 2), dir=[0, 1] if m["v"] else [1, 0], color=m["color"]) for m in merged]
with open(out, "w", encoding="utf-8") as f:
    json.dump(rows, f, ensure_ascii=False)
print(len(pieces), "->", len(rows))
