# Pages 14-18 in the style of page 13
L=[]
R60="1.0471975511966"
def tx(x,y,t,h=3.5): L.append(f"TXR|{x}|{y}|{h}|{R60}|{t}")
def bp(var,x,y,name): L.append(f"PLC|InterruptionPoint|SPECIAL|BP|{var}|{x}|{y}|=A01-{name}")
def node(sym,var,x,y): L.append(f"PLC|SymbolReference|SPECIAL|{sym}|{var}|{x}|{y}|")
def term(var,x,y,name): L.append(f"PLC|Terminal|SPECIAL|PLCCP|{var}|{x}|{y}|{name}")

# ================= page 14 : -A3 DI2 =================
L.append("PAGE|=A01+B02/14")
p14 = {1425:40,1426:50,1427:60,1428:70,1429:80,1430:90,1431:100,1432:135,1433:155,1434:165,
       1435:231,1436:241,1437:251,1438:261,1439:271,1440:281,1441:291,1442:301,1443:330}
for i,x in p14.items(): L.append(f"MV|28/70/{i}/0|{x}|175")
L.append("RM|28/70/1920/0")          # duplicate P灯丝到位 (partner is on page 20)
L.append("RM|28/70/1758/0")          # 0V-PLC arrows sitting in the rail->pin20/40 drops
L.append("RM|28/70/1759/0")

# ================= page 15 : -A5 DQ32 =================
L.append("PAGE|=A01+B02/15")
# physical numbering: old 25..32 -> 31..38, 17..24 -> 21..28, 9..16 -> 11..18 (descending, no clashes)
for old in range(32,8,-1):
    new = old+6 if old>=25 else old+4 if old>=17 else old+2
    L.append(f"REN|28/17/{3342+old}/0|=A01+B02-A5:{new}")
# signal arrows from y236 (on the module) down to y200 (row of the loads), like p13
for i in range(1444,1469): pass
p15 = {1444:38,1445:48,1446:58,1447:68,1448:78,1449:88,1450:98,1451:108,1452:134,1453:144,1454:154,1455:164,
       1456:174,1457:194,1458:204,1459:230,1460:240,1461:250,1462:260,1463:270,1464:280,1465:290,1466:300,1467:356,1468:366}
for i,x in p15.items(): L.append(f"MV|28/70/{i}/0|{x}|200")
# 0V rail of the loads belongs to 0V-PLC (PDF: H1 0V -> 0V-PLC)
L.append("REN|28/70/1770/0|=A01-0V-PLC")
L.append("REN|28/70/1771/0|=A01-0V-PLC")
# supply pins 9/19/29/39 = nL+ , 10/20/30/40 = nM
pw = [(9,116,"1L+","24V-PLC"),(10,124,"1M","0V-PLC"),(19,212,"2L+","24V-PLC"),(20,220,"2M","0V-PLC"),
      (29,308,"3L+","24V-PLC"),(30,316,"3M","0V-PLC"),(39,404,"4L+","24V-PLC"),(40,411,"4M","0V-PLC")]
for pin,x,lab,net in pw:
    term(2,x,252,f"=A01+B02-A5:{pin}")
    bp(1,x,200,net)
    tx(x+1,263,lab)

# ================= page 16/17 : -A6/-A7 AI8xU/I/R/RTD BA =================
# Siemens 6ES7531-7QF00 manual fig.3-2: CHn U+ = pin 2n+1, U- = pin 2n+2, MANA = 18 ; PDF: 41 L+ (24V-PLC), 44 M (0V-PLC)
def ai_page(page, dt, ids_1_8, ids_9_16, ids_21_28, ids_29_36, bps, texts, used):
    L.append(f"PAGE|{page}")
    old_x = [40+10*i for i in range(8)]
    keep = ids_21_28[:3]
    for i in ids_21_28[3:]+ids_29_36: L.append(f"RM|28/17/{i}/0")
    allk = ids_1_8+ids_9_16+keep
    for k,i in enumerate(allk): L.append(f"REN|28/17/{i}/0|{dt}:T{k+100}")       # temp names first
    for n in range(8):
        xp, xm = 40+20*n, 48+20*n
        L.append(f"REN|28/17/{ids_1_8[n]}/0|{dt}:{2*n+1}");  L.append(f"MV|28/17/{ids_1_8[n]}/0|{xp}|84")
        L.append(f"REN|28/17/{ids_9_16[n]}/0|{dt}:{2*n+2}"); L.append(f"MV|28/17/{ids_9_16[n]}/0|{xm}|84")
        L.append(f"PROP|28/17/{ids_9_16[n]}/0|FUNC_PLCADDRESS|")
    for (i,pin,x) in zip(keep,(18,41,44),(205,231,241)):
        L.append(f"REN|28/17/{i}/0|{dt}:{pin}"); L.append(f"MV|28/17/{i}/0|{x}|84"); L.append(f"PROP|28/17/{i}/0|FUNC_PLCADDRESS|")
    for n,(bid,tid,tx_old) in enumerate(zip(bps,texts,[t[1] for t in texts_x(texts)])):
        pass
    for n in range(len(bps)):
        L.append(f"MV|28/70/{bps[n]}/0|{40+20*n}|175")
    for n,(tid,ox,oy) in enumerate(texts):
        L.append(f"MV|28/30/{tid}/0|{40+20*n+(ox-old_x[n])}|{oy}")
    # U- bus to MANA at y=105 : ┌ at first used U-, ┬ at the others, ┐ at MANA(205)
    xs = [48+20*n for n in range(used)]
    node("CO",0,xs[0],105)
    for x in xs[1:]: node("TLRU",0,x,105)
    node("CO",3,205,105)
    bp(3,231,175,"24V-PLC"); bp(3,241,175,"0V-PLC")
    tx(204,68,"MANA"); tx(230,64,"L+(24V-PLC)"); tx(240,64,"M(0V-PLC)")
    L.append(f"TX|258|140|2.5|"+("U0-" if used==1 else f"U0-~U{used-1}-")+"与MANA(18)短接(6ES7531-7QF00手册图3-2)，屏蔽层在-AP1侧接GND")
    if used<8: L.append(f"TX|258|134|2.5|CH{used}~CH7 备用(未接线)")

def texts_x(t): return [(a,b) for a,b,c in t]
ai_page("=A01+B02/16","=A01+B02-A6", list(range(3433,3441)), list(range(3425,3433)), list(range(3417,3425)), list(range(3409,3417)),
        list(range(1717,1725)), [(37465,37,60.1),(37466,47,60.1),(37467,61,67.1),(37468,71,67.1),(37469,79,63.6),(37470,91,67.1),(37471,101,67.1),(37472,109,63.6)], 8)
ai_page("=A01+B02/17","=A01+B02-A7", list(range(3466,3474)), list(range(3458,3466)), list(range(3450,3458)), list(range(3442,3450)),
        [1725], [(37473,39,63.6)], 1)

# ================= page 18 : -A8 AQ4xU/I ST =================
# 6ES7532-5HD00: CHn QVn=4n+1, S+n=4n+2, S-n=4n+3, MANA=4n+4 ; PDF: 2-wire, QV+S+ bridged, S-+MANA bridged ; 41 L+, 44 M
L.append("PAGE|=A01+B02/18")
ids = list(range(3575,3583))
xs  = [60,70,80,90,130,140,150,160]
for i,x in zip(ids,xs): L.append(f"MV|28/17/{i}/0|{x}|252")
for k,i in enumerate(ids):
    L.append(f"PROP|28/17/{i}/0|FUNC_PLCADDRESS|" + ("PQW0" if k==0 else "PQW2" if k==4 else ""))
term(2,200,252,"=A01+B02-A8:41"); term(2,210,252,"=A01+B02-A8:44")
bp(1,200,200,"24V-PLC"); bp(1,210,200,"0V-PLC")
for base,sig,ret in ((60,"驱阳压设置SMA","驱阳压SMA地线"),(130,"备份设置SMA","备份SMA地线")):
    node("TOUR",0,base,230);    node("CO",2,base+10,230)     # QV + S+  -> signal
    node("TOUR",0,base+20,222); node("CO",2,base+30,222)     # S- + MANA -> return
    bp(1,base,200,sig); bp(1,base+20,200,ret)
L.append("RMTXT|驱阳压设置SMA"); L.append("RMTXT|备份设置SMA")
for ch,base,sig in ((0,60,"驱阳压设置SMA"),(1,130,"备份设置SMA")):
    tx(base+1,263,f"QV{ch} {sig}"); tx(base+11,263,f"S+{ch}"); tx(base+21,263,f"S-{ch}"); tx(base+31,263,"MANA")
tx(201,263,"L+(24V-PLC)"); tx(211,263,"M(0V-PLC)")
L.append("TX|60|160|2.5|AQ 2线制电压输出：QVn与S+n短接、S-n与MANA短接(按原理图A8)")
L.append("TX|60|155|2.5|CH2/CH3 (针9~16) 备用")

open('ops.txt','w',encoding='utf-8').write("\n".join(L)+"\n")
print(len(L))
