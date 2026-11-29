import sys, os, pymupdf

src, outdir, zoom = sys.argv[1], sys.argv[2], float(sys.argv[3])
os.makedirs(outdir, exist_ok=True)
doc = pymupdf.open(src)
for i, page in enumerate(doc):
    pix = page.get_pixmap(matrix=pymupdf.Matrix(zoom, zoom))
    pix.save(os.path.join(outdir, f"p{i+1:02d}.png"))
    with open(os.path.join(outdir, f"p{i+1:02d}.txt"), "w", encoding="utf-8") as f:
        f.write(page.get_text())
print(len(doc), "pages")
