import json,sys
P=8
Y0={'XP02':260,'XP03':258,'XP04':262}
def yc(c,n): return Y0[c]-P*(n-1)
XP02={1:"灯丝电压to采集卡",2:"灯丝电流to采集卡",3:"栅压to采集卡",4:"栅流to采集卡",5:"负栅流to采集卡",6:"阳压to采集卡",7:"阳流to采集卡",8:"帘栅压to采集卡",9:"帘栅流to采集卡",10:"预留FV",11:"阳极电压给定",12:"预留VF"}
for i in range(14,26): XP02[i]="GND"
XP03={1:"灯丝电压toPLC",2:"灯丝电流toPLC",3:"栅压toPLC",4:"栅流toPLC",5:"负栅流toPLC",6:"阳压toPLC",7:"阳流toPLC",8:"帘栅压toPLC",9:"帘栅流toPLC",12:"触发toPLC+",25:"触发toPLC-"}
XP04={1:"入射电压1to采集卡",2:"入射电压2to采集卡",3:"反射电压1to采集卡",4:"反射电压2to采集卡",5:"触发采集to采集卡",6:"故障触发to采集卡"}
for i in range(9,15): XP04[i]="GND"
COL={"XP02":80,"XP03":228,"XP04":364}
def build(page, ap, stage, remove, plugs, bps, dest, newplugs, titles):
    ops=[]
    if remove: ops.append({"op":"remove","refs":remove})
    for conn,n,h in plugs:
        ops.append({"op":"move","ref":h,"x":COL[conn],"y":yc(conn,n)})
    for conn,n in newplugs:
        ops.append({"op":"place","library":"IEC_symbol","symbol":"XBS","variant":3,"x":COL[conn],"y":yc(conn,n),"tag":f"+B02-{ap}-{conn}:{n}","snap":False})
    for conn,n,h in bps:
        ops.append({"op":"move","ref":h,"x":COL[conn]-24,"y":yc(conn,n)})
    for conn,tab,cnt in (("XP02",XP02,25),("XP03",XP03,25),("XP04",XP04,15)):
        x=COL[conn]
        t=titles[conn]
        ops.append({"op":"text","x":x-56,"y":279,"text":t[0],"height":3.2})
        ops.append({"op":"text","x":x-56,"y":274.5,"text":t[1],"height":2.5})
        ops.append({"op":"text","x":x-8,"y":267.5,"text":"针","height":2.5})
        ops.append({"op":"text","x":x+8,"y":267.5,"text":"信号名称","height":2.5})
        if any(k[0]==conn for k in dest): ops.append({"op":"text","x":x+46,"y":267.5,"text":"去向","height":2.5})
        for n in range(1,cnt+1):
            s=tab.get(n,"空")
            ops.append({"op":"text","x":x+8,"y":yc(conn,n)-1.2,"text":s,"height":2.8})
            d=dest.get((conn,n))
            if d: ops.append({"op":"text","x":x+46,"y":yc(conn,n)-1.2,"text":d,"height":2.5})
    return ops
