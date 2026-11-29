"""PLC I/O label ops (AD -> EPLAN). Below-style labels clone page-20 text, above-style clone page-23 text."""
import json, sys
sys.path.insert(0, r"D:\work\tmp_migrate\engine")
from run import write

BELOW_SRC = "56/30/31865/0"   # page 20, "灯丝风冷P"
ABOVE_SRC = "56/30/31998/0"   # page 23, Q1.0 text


def units(s):
    return sum(0.55 if ord(c) < 128 else 1.0 for c in s)


def below(px, text, page):
    L = 4.0 * units(text)
    return {"op": "cloneText", "page": page, "src": BELOW_SRC, "text": text,
            "x": round(px - 4 - (0.5 * L - 9), 1), "y": round(80 - 0.866 * L, 1)}


def above(px, text, page):
    return {"op": "cloneText", "page": page, "src": ABOVE_SRC, "text": text, "x": px, "y": 263}


ops = []
# page 20  -A2 pins 1..8 (x 40..110): AD A2 pins 1-8
for i in range(8):
    ops.append(below(40 + 10 * i, f"备份{i + 1}P", "=A01+B02/20"))

# page 23  -A5 (logical points 9..32 = Q1.0..Q3.7): overwrite with AD A4 pins 11-18, 21-28, 31-38
P23 = "=A01+B02/23"
settexts = {
    "56/30/31998/0": "帘栅压开通p", "56/30/31999/0": "预留1fromP", "56/30/32000/0": "预留2fromP",
    "56/30/32001/0": "风水正常P", "56/30/32002/0": "灯丝开机P", "56/30/32003/0": "调谐供电控制p",
    "56/30/32004/0": "PLC封锁激励",
    "56/30/32005/0": "栅压开通p", "56/30/32006/0": "栅压二档p", "56/30/32007/0": "PLC开高压p",
    "56/30/32008/0": "PLC开阳极复位p", "56/30/32009/0": "开关柜合闸p", "56/30/32010/0": "软启开p",
    "56/30/32011/0": "电压升p",
    "56/30/32012/0": "H1黄灯", "56/30/32013/0": "H1绿灯", "56/30/32014/0": "H1红灯",
    "56/30/32015/0": "灯丝联锁fromPLC", "56/30/32016/0": "总复位fromPLC", "56/30/32017/0": "驱高压计时",
}
for h, t in settexts.items():
    ops.append({"op": "settext", "page": P23, "ref": h, "text": t})
ops.append({"op": "remove", "page": P23, "ref": "56/30/32018/0"})      # Q3.6 spare in AD
ops.append(above(204, "发射机就绪", P23))                               # Q1.7 (point 16)
ops.append(above(300, "电压降p", P23))                                  # Q2.7 (point 24)

# page 25  -A7 channels 0..7 = points 1..8 (AD A6)
for i, t in enumerate(["灯丝电压", "灯丝电流", "栅压", "栅流", "负栅流", "阳压", "阳流", "帘栅压"]):
    ops.append(below(40 + 10 * i, t, "=A01+B02/25"))
# page 26  -A8 channel 0 = point 1 (AD A7)
ops.append(below(40, "帘栅流", "=A01+B02/26"))
# page 28  -A10 PQW0 / PQW2 (AD A8 ch0 / ch1)
ops.append(above(129, "驱阳压设置SMA", "=A01+B02/28"))
ops.append(above(149, "备份设置SMA", "=A01+B02/28"))

write("=A01+B02/20", ops, stop=False)
print(len(ops), "ops")
