# Page =A01+B03/18 v2 (restored): page-20 style, one BP per used pin on every connector (no bundle line, no pin texts).
P = "=A01+B03-AP1"
L = ["PAGE|=A01+B03/18"]

for t in ("InterruptionPoint", "LocationBox", "Function", "Line"):
    L.append(f"RMTYPE|{t}")
L.append("RMG")

BX0, BX1, BY0, BY1 = 103, 319, 80, 236
L.append(f"MV|28/17/2712/0|{BX0}|{BY1}")
L.append(f"AREA|28/17/2712/0|{BX0}|{BY0}|{BX1}|{BY1}")

XP01_X = [125, 139, 153, 167, 181]
for n, x in zip((2713, 2715, 2716, 2717, 2718), XP01_X):
    L.append(f"MV|28/17/{n}/0|{x}|{BY1}")
for n, x, y in zip((2711, 6105, 6106, 6107, 6489), XP01_X, (257, 257, 257, 257, 263)):
    L.append(f"MV|28/17/{n}/0|{x}|{y}")
L.append("MV|28/17/2714/0|153|219")

def dcp(var, x, y, name):
    L.append(f"PL|SPECIAL|DCP|{var}|{x}|{y}|{P}-{name}")
def bp(var, x, y, name):
    L.append(f"PLC|InterruptionPoint|SPECIAL|BP|{var}|{x}|{y}|=A01-{name}|{name}")
def lb(x0, y0, x1, y1):
    L.append(f"LB|{x0}|{y0}|{x1}|{y1}")

# left: XP02 DB25
XP02 = {1: "灯丝电压to采集卡", 2: "灯丝电流to采集卡", 3: "栅压to采集卡", 4: "栅流to采集卡", 5: "负栅流to采集卡",
        6: "阳压to采集卡", 7: "阳流to采集卡", 8: "帘栅压to采集卡", 9: "帘栅流to采集卡", 10: "预留FV",
        11: "阳极电压给定", 12: "预留VF"}
for i in range(14, 26):
    XP02[i] = "采集卡GND"
Y0 = BY1 - 6
for pin in range(1, 26):
    y = Y0 - 6 * (pin - 1)
    dcp(1, BX0, y, f"XP02:{pin}")
    if pin in XP02:
        bp(2, BX0 - 40, y, XP02[pin])
lb(BX0, Y0 - 6 * 24 - 3, BX0 + 21, Y0 + 2)
L.append(f"TXR|{BX0 + 14}|{Y0}|2.5|4.71238898038469|XP02 DB25孔式(采集卡采集)")

# right: XP03 DB25
XP03 = {1: "灯丝电压toPLC", 2: "灯丝电流toPLC", 3: "栅压toPLC", 4: "栅流toPLC", 5: "负栅流toPLC",
        6: "阳压toPLC", 7: "阳流toPLC", 8: "帘栅压toPLC", 9: "帘栅流toPLC", 12: "触发toPLC+", 25: "触发toPLC-"}
for pin in range(1, 26):
    y = Y0 - 6 * (pin - 1)
    dcp(3, BX1, y, f"XP03:{pin}")
    if pin in XP03:
        bp(0, BX1 + 40, y, XP03[pin])
ybot = Y0 - 6 * 24
lb(BX1 - 21, ybot - 3, BX1, Y0 + 2)
L.append(f"TXR|{BX1 - 14}|{ybot - 1}|2.5|1.5707963267949|XP03 DB25孔式(PLC采集)")

# bottom: XP04 DB15 + XP08..XP16
YB_D, YB_B = BY0 + 4, 58
XP04 = {1: "入射电压1to采集卡", 2: "入射电压2to采集卡", 3: "反射电压1to采集卡", 4: "反射电压2to采集卡",
        5: "触发采集to采集卡", 6: "故障触发to采集卡"}
for i in range(9, 15):
    XP04[i] = "采集卡GND"
X4 = 131
for pin in range(1, 16):
    x = X4 + 6 * (pin - 1)
    dcp(2, x, YB_D, f"XP04:{pin}")
    if pin in XP04:
        bp(3, x, YB_B, XP04[pin])
lb(X4 - 3, BY0, X4 + 6 * 14 + 3, BY0 + 21)
L.append(f"TX|{X4 + 3}|{BY0 + 15}|2.5|XP04 DB15孔式(采集卡采集)")
ORIG = [("XP08", "固态入射to模拟量板"), ("XP09", "入射to保护"), ("XP10", "入射to模拟量板"), ("XP12", "固态反射to模拟量板"),
        ("XP13", "反射to保护"), ("XP14", "反射to模拟量板"), ("XP15", "触发from保护板"), ("XP16", "故障触发from保护板")]
X8 = 226
for k, (conn, name) in enumerate(ORIG):
    x = X8 + 6 * k
    dcp(2, x, YB_D, conn)
    bp(3, x, YB_B, name)
lb(X8 - 3, BY0, X8 + 6 * 7 + 3, BY0 + 21)
L.append(f"TX|{X8 - 1}|{BY0 + 15}|2.5|XP08~XP16 SMA")

# top: fibres + BNC
YT_D, YT_B = BY1 - 4, BY1 + 30
FV = ["驱动级灯丝电压FV", "驱动级灯丝电流FV", "驱动级栅压FV", "驱动级栅流FV", "驱动级负栅流采样FV", "驱动级阳极电压FV",
      "驱动级阳极电流FV", "驱动级帘栅压FV", "驱动级帘栅流FV", "预留采样FV", "驱动级阳极电压给定VF", "预留VF"]
XF = 200
for k, name in enumerate(FV):
    x = XF + 6 * k
    dcp(0, x, YT_D, f"V:{k + 1}")
    bp(1, x, YT_B, name)
lb(XF - 3, BY1 - 21, XF + 6 * 11 + 3, BY1)
L.append(f"TX|{XF}|{BY1 - 15}|2.5|光纤头V1~V12(对外接口)")
XB = 276
BNC = [("XP05", "阳压to保护板"), ("XP06", "阳流to保护板"), ("XP07", "固态入射to保护"), ("XP11", "固态反射to保护")]
for k, (conn, name) in enumerate(BNC):
    x = XB + 6 * k
    dcp(0, x, YT_D, conn)
    bp(1, x, YT_B, name)
lb(XB - 3, BY1 - 21, XB + 6 * 3 + 3, BY1)
L.append(f"TX|{XB - 2}|{BY1 - 15}|2.5|TO FPGA保护板(BNC)")
L.append(f"TX|127|{BY1 - 30}|2.5|XP01 MCV3.81-1.5/5P")

L.append("TX|165|165|3.5|模拟量接口板-AP1")
L.append("TX|140|150|2.5|XP02/XP04:DB25/DB15弯头孔式(印制板焊接用)  XP03:DB25弯头孔式(PLC采集)")
L.append("BPFIX|左,90°")

open(r'D:\work\epprj\_gen\s2\ops.txt', 'w', encoding='utf-8').write("\n".join(L) + "\n")
print(len(L))
