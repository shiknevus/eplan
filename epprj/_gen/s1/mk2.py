import json,sys
sys.path.insert(0,'.')
from db import *
def tolines(page, ops):
    L=["PAGE|"+page,"RMG"]
    for o in ops:
        if o["op"]=="remove":
            for r in o["refs"]:
                if r.startswith("28/17/"): L.append("RM|"+r)
        elif o["op"]=="move": L.append(f"MV|{o['ref']}|{o['x']}|{o['y']}")
        elif o["op"]=="place": L.append(f"PL|{o['library']}|{o['symbol']}|{o['variant']}|{o['x']}|{o['y']}|{o['tag']}")
        elif o["op"]=="text": L.append(f"TX|{o['x']}|{o['y']}|{o['height']}|{o['text']}")
    return L
which=sys.argv[1]
ops=json.load(open(f'p{which}.json',encoding='utf-8'))
L=tolines(f"=A01+B02/{which}",ops)
open('ops.txt','w',encoding='utf-8').write("\n".join(L)+"\n")
print(len(L)); print("\n".join(L[:6]))
