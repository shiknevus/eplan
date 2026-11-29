# Page =A01+B02/12 redone in the format of page 30 (DI板-AP1):
# narrow black box, every pin a DCP "-XPnn:m", one dash-dot LocationBox per connector with a
# rotated label, every pin wired straight to an interruption point carrying the signal name.
L = ["PAGE|=A01+B02/12"]

# ---- clear the previous attempt and the duplicate A35 (A35 lives on page 35) ----
for n in range(6133, 6170):                 # XBS plugs + SMA DCPs placed earlier today
    L.append(f"RM|28/17/{n}/0")
for n in range(6125, 6133):                 # A35:BNC1..8 copy on this page
    L.append(f"RM|28/17/{n}/0")
L.append("RM|28/17/6124/0")                 # A35 box copy
for n in range(1777, 1785):                 # its BPs (partners now come from AP6)
    L.append(f"RM|28/70/{n}/0")
L.append("RM|28/83/28568/0")                # path text 原始信号采集板ZB2.909.651
L.append("RMG")                             # all free texts on the page

# ---- black box like page 30: x 150..250 ----
BX0, BX1, BY0, BY1 = 150, 250, 112, 284
L.append(f"MV|28/17/2036/0|{BX0}|{BY1}")
L.append(f"AREA|28/17/2036/0|{BX0}|{BY0}|{BX1}|{BY1}")

def dcp(side, y, conn, pin):
    var, x = (1, BX0) if side == "L" else (3, BX1)
    L.append(f"PL|SPECIAL|DCP|{var}|{x}|{y}|=A01+B02-AP6-{conn}:{pin}")
def bp(side, y, name):
    var, x = (2, 110) if side == "L" else (0, 290)
    L.append(f"PLC|InterruptionPoint|SPECIAL|BP|{var}|{x}|{y}|=A01-{name}|{name}")
def group(side, conn_rows, ytop, label):
    """conn_rows: list of (conn, pin, bpname). 6 mm pitch, frame 2 above / 3 below like page 30."""
    ys = [ytop - 6 * i for i in range(len(conn_rows))]
    for y, (conn, pin, name) in zip(ys, conn_rows):
        dcp(side, y, conn, pin)
        bp(side, y, name)
    top, bot = ys[0] + 2, ys[-1] - 3
    if side == "L":
        L.append(f"LB|{BX0}|{bot}|{BX0 + 21}|{top}")
        L.append(f"TXR|164|{ys[0]}|2.5|4.71238898038469|{label}")
    else:
        L.append(f"LB|{BX1 - 21}|{bot}|{BX1}|{top}")
        L.append(f"TXR|236|{bot + 2}|2.5|1.5707963267949|{label}")
    return ys[-1] - 12

def sensor(conn, s):   # PDF pin order 4,3,2,1 top->bottom
    return [(conn, 4, f"{s}传感器负15V"), (conn, 3, f"{s}传感器正15V"), (conn, 2, f"{s}传感器信号"), (conn, 1, f"{s}传感器0V")]

# left side (PDF: XP01, XP02, XP03, XP13..XP20)
y = 271
y = group("L", [("XP01", 1, "正15V1"), ("XP01", 2, "0V-PLC"), ("XP01", 3, "负15V1"), ("XP01", 4, "正5V1"), ("XP01", 5, "24V-PLC")],
          y, "XP01 MCV3.81/5P")
y = group("L", sensor("XP02", "正栅流"), y, "XP02 4*3.81")
y = group("L", sensor("XP03", "负栅流"), y, "XP03 4*3.81")
y = group("L", [("XP13", 1, "固态入射测量"), ("XP14", 1, "固态入射to模拟量板"),
                ("XP15", 1, "固态反射测量"), ("XP16", 1, "固态反射to模拟量板"),
                ("XP17", 1, "入射测量"), ("XP18", 1, "入射to模拟量板"),
                ("XP19", 1, "反射测量"), ("XP20", 1, "反射to模拟量板")], y, "XP13~XP20 SMA")

# right side (PDF: XP3, XP4, XP05..XP08, XP09..XP12)
y = 271
y = group("R", sensor("XP3", "帘栅流"), y, "XP3 4*3.81")
y = group("R", sensor("XP4", "阳流"), y, "XP4 4*3.81")
y = group("R", [("XP05", 1, "栅流测量"), ("XP06", 1, "负栅流测量"), ("XP07", 1, "帘栅流测量"), ("XP08", 1, "阳流测量")],
          y, "XP05~XP08 SMA")
y = group("R", [("XP09", 1, "固态入射IN"), ("XP10", 1, "固态反射IN"), ("XP11", 1, "驱动级入射IN"), ("XP12", 1, "驱动级反射IN")],
          y, "XP09~XP12 SMA")

# centre caption + note under the box, like page 30
L.append("TX|180|200|3.5|原始信号采集板-AP6")
L.append("TX|186|193|2.5|ZB2.909.651")
L.append(f"TX|{BX0}|{BY0 - 8}|2.5|原始信号采集板  接口按原理图ZB3.624.XXXDLY011 AP6；XP01为插座MCV3.81-1.5/5P，XP05~XP20为SMA同轴座")
L.append(f"TX|{BX0}|{BY0 - 13}|2.5|XP02/XP03/XP3/XP4为4*3.81弯座，接电流传感器(对外接口)：4脚-15V  3脚+15V  2脚信号  1脚0V")

open('ops.txt', 'w', encoding='utf-8').write("\n".join(L) + "\n")
print(len(L))

# ---- page 11: partner arrows under -AP1 "from 原始信号板" inputs ----
L2 = ["PAGE|=A01+B02/11"]
for x, name in ((40, "固态入射to模拟量板"), (56, "入射to模拟量板"), (64, "固态反射to模拟量板"), (80, "反射to模拟量板")):
    L2.append(f"PLC|InterruptionPoint|SPECIAL|BP|3|{x}|166|=A01-{name}|{name}")
open('ops.txt', 'a', encoding='utf-8').write("\n".join(L2) + "\n")
