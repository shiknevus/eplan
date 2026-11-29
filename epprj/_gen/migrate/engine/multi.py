import sys
sys.path.insert(0, r"D:\work\tmp_migrate\engine")
import gen_pages as G
from run import write
ops = []
for k in sys.argv[1:]:
    pg = G.PAGES[k]()
    for o in pg.ops:
        if o.get("part", "x") is None:
            del o["part"]
        o["page"] = pg.name
    ops += pg.ops
write("=A01+B02/%s" % sys.argv[1], ops, stop=False)
print(len(ops), "ops")
