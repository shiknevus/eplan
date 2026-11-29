import json,sys
sys.path.insert(0,'.')
from db import *
def tweak(ops):
    return ops
# page 39
rm39=["28/30/%d/0"%i for i in list(range(38959,38960))+list(range(38961,38989))+list(range(38990,38989+14))]
rm39=["28/30/38959/0"]+["28/30/%d/0"%i for i in range(38961,38989)]+["28/30/%d/0"%i for i in range(38990,39003)]+["28/89/38960/0","28/89/38989/0","28/17/5975/0","28/17/5976/0"]
plugs39=[("XP02",n,"28/17/%d/0"%(5949+n)) for n in range(1,26)]+[("XP04",n,"28/17/%d/0"%(5976+n)) for n in range(1,16)]
bpmap={1:1736,2:1737,3:1739,4:1738,5:1740,6:1741,7:1742,8:1743,9:1744}
bps39=[("XP02",n,"28/70/%d/0"%h) for n,h in bpmap.items()]
dest39={("XP02",1):"-A38:2",("XP02",2):"-A38:36",("XP02",3):"-A38:38",("XP02",4):"-A38:6",("XP02",5):"-A38:4",("XP02",6):"-A38:40",("XP02",7):"-A38:8",("XP02",8):"-A38:42",("XP02",9):"预留"}
t39={"XP02":("-AP2-XP02  → 采集卡端子台 -A38","插座DB25弯头孔式(印制板焊接用)"),
     "XP03":("-AP2-XP03  → PLC (末级, 预留未接)","插座DB25弯头孔式(印制板焊接用)"),
     "XP04":("-AP2-XP04  → 采集卡 (入射/反射/触发)","插头DB15弯头孔式(印制板焊接用)")}
ops=build("=A01+B02/39","AP2","末级",rm39,plugs39,bps39,dest39,[("XP03",n) for n in range(1,26)],t39)
ops.append({"op":"text","x":20,"y":285.5,"text":"模拟量接口板 -AP2(末级) DB接头逐针线序 —— 针脚定义按原理图ZB3.624.XXXDLY011 AP1/XP02~XP04，与第11页 -AP2 对应","height":3})
json.dump(ops,open('p39.json','w',encoding='utf-8'),ensure_ascii=False)
print(len(ops))
