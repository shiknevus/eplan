import json,sys,re
s=open(sys.argv[1],encoding='utf-8').read()
i=s.find('{'); d=json.loads(s[i:])
r=d.get('results',d)
pls=r['placements']
print(r.get('placementCount'),len(pls))
for p in pls:
    t=p['clrType']
    if t in('PolyLine','Line','Rectangle'): continue
    loc=p.get('location'); sym=p.get('symbol') or {}
    pins=p.get('pins') or []
    pn=' '.join(f"{q.get('name')}@{(q.get('point') or {}).get('x','?')},{(q.get('point') or {}).get('y','?')}" for q in pins[:6])
    print(t,p['handle'],repr(p.get('name')),loc and (round(loc['x'],1),round(loc['y'],1)),sym.get('library'),sym.get('name'),sym.get('variantNr'),'|',pn)
