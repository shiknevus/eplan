"""crop.py in.png out.png fx0 fy0 fx1 fy1 [zoom]  (fractions of width/height), via PyMuPDF."""
import sys, pymupdf
src, out = sys.argv[1], sys.argv[2]
fx0, fy0, fx1, fy1 = map(float, sys.argv[3:7])
zoom = float(sys.argv[7]) if len(sys.argv) > 7 else 1.0
pix = pymupdf.Pixmap(src)
w, h = pix.width, pix.height
doc = pymupdf.open()
page = doc.new_page(width=w, height=h)
page.insert_image(page.rect, filename=src)
clip = pymupdf.Rect(fx0 * w, fy0 * h, fx1 * w, fy1 * h)
page.get_pixmap(matrix=pymupdf.Matrix(zoom, zoom), clip=clip).save(out)
print(w, h)
