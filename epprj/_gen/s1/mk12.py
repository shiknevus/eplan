# Page =A01+B02/12 : rebuild -AP6 原始信号采集板 ZB2.909.651 interface per PDF ZB3.624.XXXDLY011 AP6
L = ["PAGE|=A01+B02/12"]

# ---- remove old content (XS points, XP15 plug, dashed XP boxes + their labels) ----
for n in [28569, 28602, 28614, 28616, 28618, 28620, 28622, 28624, 28626, 28628]:
    L.append(f"RM|28/89/{n}/0")
for n in [28570, 28613, 28615, 28617, 28619, 28621, 28623, 28625, 28627, 28629]:
    L.append(f"RM|28/30/{n}/0")
xs = [2230, 2231, 2232, 2233] + list(range(2235, 2245)) + list(range(2246, 2258))
for n in xs:
    L.append(f"RM|28/17/{n}/0")
for n in (2037, 2038, 2039):
    L.append(f"RM|28/17/{n}/0")

XL, XR = 206, 338          # black box edges
def tx(x, y, t, h=2.5): L.append(f"TX|{x}|{y}|{h}|{t}")
def plug(x, y, conn, pin): L.append(f"PL|IEC_symbol|XBS|3|{x}|{y}|+B02-AP6-{conn}:{pin}")
def dcp(side, y, conn, ftext):
    var, x = (1, 210) if side == "L" else (3, 334)
    L.append(f"PL|SPECIAL|DCP|{var}|{x}|{y}|=A01+B02-AP6-{conn}|{ftext}")

# ---- left: XP01 power ----
tx(213, 265.5, "XP01 供电  插座MCV3.81-1.5/5P", 2.8)
xp01 = [(1, "+15V", "+15V1"), (2, "0V", "0V-PLC"), (3, "-15V", "-15V1"), (4, "+5V", "+5V1"), (5, "+24V", "24V-PLC")]
for i, (pin, inside, net) in enumerate(xp01):
    y = 259 - 6 * i
    plug(XL, y, "XP01", pin)
    tx(213, y - 1.2, inside)
    tx(182, y - 1.2, net)

# ---- left: XP02 / XP03 current sensor ports (PDF pin order 4,3,2,1 top->bottom) ----
def sensor(side, conn, title, sig, ytop):
    x = XL if side == "L" else XR
    tx(213 if side == "L" else 280, ytop + 6.5, title, 2.8)
    rows = [(4, "-15V out"), (3, "+15V out"), (2, sig), (1, "0V out")]
    for i, (pin, t) in enumerate(rows):
        y = ytop - 6 * i
        plug(x, y, conn, pin)
        tx(213 if side == "L" else 306, y - 1.2, t)
sensor("L", "XP02", "XP02 正栅流传感器 4*3.81弯座 (对外接口)", "正栅流(IN)", 218)
sensor("L", "XP03", "XP03 负栅流传感器 4*3.81弯座 (对外接口)", "负栅流(IN)", 183)
# right side Ys offset by 3 mm from left plug rows so XBS pins never share a Y across the box
sensor("R", "XP3", "XP3 帘栅流传感器 (对外接口)", "帘栅流(IN)", 221)
sensor("R", "XP4", "XP4 阳流传感器 (对外接口)", "阳流(IN)", 186)

# ---- left: XP13..XP20 SMA outputs ----
tx(213, 156, "XP13~XP20  SMA 输出", 2.8)
tx(150, 156, "去向", 2.5)
left_sma = [("XP13", "固态入射测量", "→ -A35:BNC5"),
            ("XP14", "固态入射(OUT-模拟量板)", "→ -AP1-XP08"),
            ("XP15", "固态反射测量", "→ -A35:BNC6"),
            ("XP16", "固态反射(OUT-模拟量板)", "→ -AP1-XP12"),
            ("XP17", "入射测量", "→ -A35:BNC7"),
            ("XP18", "入射(OUT-模拟量板)", "→ -AP1-XP10"),
            ("XP19", "反射测量", "→ -A35:BNC8"),
            ("XP20", "反射(OUT-模拟量板)", "→ -AP1-XP14")]
for i, (c, s, d) in enumerate(left_sma):
    y = 150 - 7 * i
    dcp("L", y, c, s)
    tx(150, y - 1.2, d)

# ---- right: XP05..XP08 SMA -> front panel BNC ; XP09..XP12 SMA inputs ----
tx(268, 157, "XP05~XP08  SMA同轴线 → 前面板BNC", 2.8)
right_bnc = [("XP05", "栅流测量", "→ -A35:BNC1"), ("XP06", "负栅流测量", "→ -A35:BNC2"),
             ("XP07", "帘栅流测量", "→ -A35:BNC4"), ("XP08", "阳流测量", "→ -A35:BNC3")]
for i, (c, s, d) in enumerate(right_bnc):
    y = 150 - 7 * i
    dcp("R", y, c, s)
    tx(345, y - 1.2, d)
tx(268, 119, "XP09~XP12  SMA 输入 (对外接口)", 2.8)
right_in = [("XP09", "固态入射(IN)"), ("XP10", "固态反射(IN)"), ("XP11", "驱动级入射(IN)"), ("XP12", "驱动级反射(IN)")]
for i, (c, s) in enumerate(right_in):
    y = 112 - 7 * i
    dcp("R", y, c, s)

# ---- notes inside box ----
tx(213, 72, "注: 接口定义按原理图ZB3.624.XXXDLY011 AP6 (原始信号采集板ZB2.909.651)", 2.3)
tx(213, 67, "XP02/03/3/4: 4=-15V 3=+15V 2=信号 1=0V", 2.3)
tx(213, 62, "XP14/16/18/20 → 驱动级模拟量板-AP1 (第11页)", 2.3)

open('ops.txt', 'w', encoding='utf-8').write("\n".join(L) + "\n")
print(len(L))
