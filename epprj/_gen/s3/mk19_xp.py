# Page =A01+B03/19: rename ports per ZB3.624.XXXDLY011 AP6 (XP05..XP20), extras XP21..XP30, one BP per port.
P = "=A01+B03-AP3"
H = "28/17/%d/0"
# (handle, xp, definition text, bp name)
RIGHT = [  # x=272 var3 -> BP var0 @ 316
 (6497,"XP05","栅流测量","栅流测量",174),(6498,"XP06","负栅流测量","负栅流测量",166),
 (6499,"XP07","帘栅流测量","帘栅流测量",158),(6500,"XP08","阳流测量","阳流测量",150),
 (6501,"XP21","驱动栅流测量","驱动栅流测量",142),(6502,"XP22","驱动负栅流测量","驱动负栅流测量",134),
 (6503,"XP23","驱动帘栅流测量","驱动帘栅流测量",126),(6504,"XP24","驱动阳流测量","驱动阳流测量",118),
 (6506,"XP09","固态入射(IN)","固态入射(IN)",102),(6507,"XP10","固态反射(IN)","固态反射(IN)",94),
 (6508,"XP11","驱动级入射(IN)","驱动级入射(IN)",86),(6509,"XP12","驱动级反射(IN)","驱动级反射(IN)",78),
 (6510,"XP29","末级入射(IN)","末级入射(IN)",70),(6505,"XP30","末级反射(IN)","末级反射(IN)",62)]
LEFT = [  # x=148 var1 -> BP var2 @ 104
 (6511,"XP13","固态入射测量","固态入射测量",150),(6512,"XP14","固态入射(OUT-模拟量板)","固态入射to模拟量板",142),
 (6513,"XP15","固态反射测量","固态反射测量",134),(6514,"XP16","固态反射(OUT-模拟量板)","固态反射to模拟量板",126),
 (6515,"XP17","入射测量","入射测量",118),(6516,"XP18","入射(OUT-模拟量板)","入射to模拟量板",110),
 (6517,"XP19","反射测量","反射测量",102),(6518,"XP20","反射(OUT-模拟量板)","反射to模拟量板",94),
 (6519,"XP25","驱动级入射测量","驱动级入射测量",86),(6520,"XP26","驱动级入射(OUT-模拟量板)","驱动级入射to模拟量板",78),
 (6521,"XP27","驱动级反射测量","驱动级反射测量",70),(6522,"XP28","驱动级反射(OUT-模拟量板)","驱动级反射to模拟量板",62)]
L = ["PAGE|=A01+B03/19", "RMPLUG|XP15", "RMG"]
for side, rows in (("R", RIGHT), ("L", LEFT)):
    for h, xp, txt, bpn, y in rows:
        L.append(f"REN|{H % h}|{P}-{xp}")
        L.append(f"VN|{H % h}|-{xp}")
        L.append(f"FT|{H % h}|{txt}")
        if side == "R":
            L.append(f"PLC|InterruptionPoint|SPECIAL|BP|0|316|{y}|=A01-{bpn}|{bpn}")
        else:
            L.append(f"PLC|InterruptionPoint|SPECIAL|BP|2|104|{y}|=A01-{bpn}|{bpn}")
L.append("BPFIX|左,90°")
L.append("DCPFMTALL|28/17/6497/0|FTBP")
open(r"D:\work\epprj\_gen\s2\ops.txt", "w", encoding="utf8").write("\n".join(L) + "\n")
print(len(L))
