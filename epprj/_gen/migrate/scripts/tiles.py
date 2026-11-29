import sys, os, pymupdf

src, outdir = sys.argv[1], sys.argv[2]
cols, rows, zoom = int(sys.argv[3]), int(sys.argv[4]), float(sys.argv[5])
os.makedirs(outdir, exist_ok=True)
doc = pymupdf.open(src)
page = doc[0]
r = page.rect
print("page rect", r)
w, h = r.width / cols, r.height / rows
ov = 0.06
for j in range(rows):
    for i in range(cols):
        clip = pymupdf.Rect(max(0, (i - ov) * w), max(0, (j - ov) * h),
                            min(r.width, (i + 1 + ov) * w), min(r.height, (j + 1 + ov) * h))
        pix = page.get_pixmap(matrix=pymupdf.Matrix(zoom, zoom), clip=clip)
        pix.save(os.path.join(outdir, f"t_r{j}_c{i}.png"))
        print(f"t_r{j}_c{i}", pix.width, pix.height)
