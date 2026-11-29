"""clip.py src.pdf out.png x0 y0 x1 y1 zoom   (PDF points)"""
import sys, pymupdf
src, out = sys.argv[1], sys.argv[2]
x0, y0, x1, y1, z = map(float, sys.argv[3:8])
pymupdf.open(src)[0].get_pixmap(matrix=pymupdf.Matrix(z, z), clip=pymupdf.Rect(x0, y0, x1, y1)).save(out)
