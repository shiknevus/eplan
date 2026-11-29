# Page =A01+B03/18 v4: DB connectors XP02/XP03/XP04 as PLUG pins (XBS) like page 23 (插头DB15弯头孔式),
# interleaved pin order (1,14,2,15,.. / 1,9,2,10,..), signal name = pin function text, one BP per used pin.
P = "=A01+B03-AP1"
S = "+B03-AP1"            # plug name prefix as used on page 23 (+B03-AP4-XP01:1)
L = ["PAGE|=A01+B03/18"]

for t in ("InterruptionPoint", "LocationBox", "Function", "Line"):
    L.append(f"RMTYPE|{t}")
for c in ("XP02", "XP03", "XP04"):
    L.append(f"RMPLUG|-{c}")
L.append("RMG")

BX0, BX1, BY0, BY1 = 103, 319, 80, 236
L.append(f"MV|28/17/2712/0|{BX0}|{BY1}")
L.append(f"AREA|28/17/2712/0|{BX0}|{BY0}|{BX1}|{BY1}")

XP01_X = [125, 141, 157, 173, 189]
for n, x in zip((2713, 2715, 2716, 2717, 2718), XP01_X):
    L.append(f"MV|28/17/{n}/0|{x}|{BY1 + 2.5}")
for n, x, y in zip((2711, 6105, 6106, 6107, 6489), XP01_X, (259.5, 259.5, 259.5, 259.5, 265.5)):
    L.append(f"MV|28/17/{n}/0|{x}|{y}")
L.append("MV|28/17/2714/0|127|205")

def dcp(var, x, y, name):
    L.append(f"PL|SPECIAL|DCP|{var}|{x}|{y}|{P}-{name}")
def bp(var, x, y, name):
    L.append(f"PLC|InterruptionPoint|SPECIAL|BP|{var}|{x}|{y}|=A01-{name}|{name}")
def lb(x0, y0, x1, y1):
    L.append(f"LB|{x0}|{y0}|{x1}|{y1}")
def plug(var, x, y, conn, pin, text=""):
    L.append(f"PLP|Plug|IEC_symbol|XBS|{var}|{x}|{y}|{S}-{conn}:{pin}|{text}")
def strip(x, y, conn):
    L.append(f"PLP|PlugStrip|SPECIAL|PDEF|0|{x}|{y}|{S}-{conn}|")

def db(side, conn, order, names, ytop, caption, bpname_var, bp_x):
    """vertical column of XBS plugs, pitch 5; right column shifted by 2.5 mm so inner pin ends do not autoconnect
    across the page; names live on the BPs (no FUNC_TEXT: it would be drawn on top of the plug)."""
    var = 3 if side == "L" else 1
    px = BX0 + 3 if side == "L" else BX1 - 3
    off = 0 if side == "L" else -2.5
    strip(px + (5 if side == "L" else -5), ytop + 3, conn)
    ys = []
    for i, pin in enumerate(order):
        y = ytop - 5 * i + off
        ys.append(y)
        plug(var, px, y, conn, pin)
        if pin in names:
            bp(bpname_var, bp_x, y, names[pin] if names[pin] != "GND" else "采集卡GND")
    x0, x1 = (BX0, BX0 + 21) if side == "L" else (BX1 - 21, BX1)
    lb(x0, ys[-1] - 4, x1, ytop + 5)
    if side == "L":
        L.append(f"TXR|{BX0 + 15}|{ytop + 4}|2.5|4.71238898038469|{caption}")
    else:
        L.append(f"TXR|{BX1 - 15}|{ys[-1] - 2}|2.5|1.5707963267949|{caption}")

def interleave(n_total, split):
    out = []
    for i in range(1, split + 1):
        out.append(i)
        if i + split <= n_total:
            out.append(i + split)
    return out

XP02 = {1: "灯丝电压to采集卡", 2: "灯丝电流to采集卡", 3: "栅压to采集卡", 4: "栅流to采集卡", 5: "负栅流to采集卡",
        6: "阳压to采集卡", 7: "阳流to采集卡", 8: "帘栅压to采集卡", 9: "帘栅流to采集卡", 10: "预留FV",
        11: "阳极电压给定", 12: "预留VF"}
for i in range(14, 26):
    XP02[i] = "GND"
XP03 = {1: "灯丝电压toPLC", 2: "灯丝电流toPLC", 3: "栅压toPLC", 4: "栅流toPLC", 5: "负栅流toPLC",
        6: "阳压toPLC", 7: "阳流toPLC", 8: "帘栅压toPLC", 9: "帘栅流toPLC", 12: "触发toPLC+", 25: "触发toPLC-"}
ord25 = list(range(1, 26))        # ascending 1..25 (user request)
db("L", "XP02", ord25, XP02, BY1 - 12, "插座DB25弯头孔式(印制板焊接用)", 2, BX0 - 40)
db("R", "XP03", ord25, XP03, BY1 - 12, "插座DB25弯头孔式(印制板焊接用)", 0, BX1 + 40)

# bottom: XP04 DB15 plugs (vertical, no in-frame text - names are on the BPs below) + SMA XP08..XP16
YB_D, YB_B = BY0 + 4, 58
XP04 = {1: "入射电压1to采集卡", 2: "入射电压2to采集卡", 3: "反射电压1to采集卡", 4: "反射电压2to采集卡",
        5: "触发采集to采集卡", 6: "故障触发to采集卡"}
for i in range(9, 15):
    XP04[i] = "GND"
X4 = 130
ord15 = list(range(1, 16))        # ascending 1..15
strip(X4 - 1, BY0 + 12, "XP04")
for k, pin in enumerate(ord15):
    x = X4 + 6 * k
    plug(0, x, BY0, "XP04", pin)
    if pin in XP04:
        bp(3, x, YB_B, XP04[pin] if XP04[pin] != "GND" else "采集卡GND")
lb(X4 - 3, BY0 - 6, X4 + 6 * 14 + 3, BY0 + 21)
L.append(f"TX|{X4 + 3}|{BY0 + 15}|2.5|插头DB15弯头孔式(印制板焊接用)")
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
lb(124, BY1 - 40, 194, BY1)
L.append(f"TX|127|{BY1 - 37}|2.5|XP01 MCV3.81-1.5/5P")
# XP01: pin numbers below each plug inside the frame (net names stay left of the plugs); hide the cross-ref text of plug 1
for n in (2713, 2715, 2716, 2717, 2718):
    L.append(f"PPSET|28/17/{n}/0|0|1.2|-6.5|0|MiddleLeft|1")
L.append("PPSET|28/17/2713/0|2|||||0")
L.append("TX|165|165|3.5|模拟量接口板-AP1")
L.append("BPFIX|左,90°")

open(r'D:\work\epprj\_gen\s2\ops.txt', 'w', encoding='utf-8').write("\n".join(L) + "\n")
print(len(L))
