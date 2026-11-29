"""Generate ops for the new migration pages (AD ZB3.624.XXXDLY011 -> ZB-26-001).

usage: gen_pages.py <page-key>    writes ops.json for that page
Designator mapping (AD -> EPLAN): AP1->AP4, AP2->AP5, AP3->AP6, AP4->AP7, AP7->AP8,
A24->A36, A26->A37, A28->A38, A35->A35, A29->A29, A40->A40, K3->K3, S1->S1, H1->H1, M1/M2(fans)->E1/E2.
"""
import json, sys
sys.path.insert(0, r"D:\work\tmp_migrate\engine")
from run import write

P = "=A01+B02"
NOTE = "56/30/28570/0"          # page-12 horizontal text style
TERM = "Eplan.EplApi.DataModel.EObjects.Terminal"


class Page:
    def __init__(self, counter, desc):
        self.name = "%s/%d" % (P, counter)
        self.ops = [{"op": "clearpage"},
                    {"op": "pageprop", "setn": {"PAGE_FORMPLOT": "ZB_GB_A3_001_H", "PAGE_NOMINATIOMN": desc}},
                    {"op": "pagenum", "prop": "PAGE_COUNTER"}]

    def box(self, dev, x0, ytop, x1, ybot, label=None, lx=None, ly=None):
        self.ops.append({"op": "place", "library": "SPECIAL", "symbol": "DC", "variant": 0, "x": x0, "y": ytop,
                         "x2": x1, "y2": ybot, "type": "BoxedDevice", "tag": "%s-%s" % (P, dev), "snap": False})
        if label:
            self.text(label, x0 if lx is None else lx, (ybot - 8) if ly is None else ly)

    def dcp(self, dev, conn, pin, side, x, y, vis=None):
        if vis is not None and " " in vis:          # description -> separate text inside the box
            short, desc = vis.split(" ", 1)
            self.text(desc, x - 54 if side == "R" else x + 16, y - 1)
            vis = short
        tag = "%s-%s-%s:%s" % (P, dev, conn, pin) if conn else "%s-%s:%s" % (P, dev, pin)
        if vis is None or not conn:
            vis = "-%s:%s" % (conn, pin) if conn else ""
        self.ops.append({"op": "place", "library": "SPECIAL", "symbol": "DCP", "variant": 1 if side == "L" else 3,
                         "x": x, "y": y, "tag": tag, "visibleName": vis, "snap": False})

    def ip(self, name, side, x, y):
        """side 'L': IP sits left of what it connects to; 'R': right of it."""
        if not name:
            return
        self.ops.append({"op": "place", "library": "SPECIAL", "symbol": "BP", "variant": 2 if side == "L" else 0,
                         "x": x, "y": y, "type": "InterruptionPoint", "tag": "=A01-" + name, "visibleName": name,
                         "allowMerge": True, "snap": False})

    def term(self, strip, n, x, y):
        self.ops.append({"op": "place", "library": "IEC_symbol", "symbol": "X", "variant": 1, "x": x, "y": y,
                         "type": TERM, "tag": "+B02-%s:%s" % (strip, n), "snap": False})

    def text(self, t, x, y):
        self.ops.append({"op": "cloneText", "src": NOTE, "text": t, "x": x, "y": y})


# ----------------------------------------------------------------------------------------------
def relay_board(counter, dev, kind, inputs, outputs, in_common, out_common, strip=None, extra_strip=None,
                ad_name="", note=""):
    """DI/DQ relay board: n connectors of 8 pins each side; channel c uses pins 2c-1 (+ / in) and 2c (- / out)."""
    pg = Page(counter, "%s -%s 接线" % (kind, dev))
    nconn = (len(inputs) + 3) // 4
    pitch, gap, ytop = 6, 6, 276
    bx0, bx1 = 150, 250
    ybot = ytop - nconn * (8 * pitch + gap) + gap - 8
    pg.box(dev, bx0, ytop + 8, bx1, ybot, "%s（原图%s）%s" % (kind, ad_name, note), bx0, ybot - 8)
    for k in range(nconn):
        y0 = ytop - k * (8 * pitch + gap)
        cin, cout = "XS%02d" % (k + 1), "XS%02d" % (k + 1 + nconn)
        pg.text("%s 插座MCV3.81-1.5/8P" % cin, bx0 + 22, y0 - 1)
        pg.text("%s 插座MCV3.81-1.5/8P" % cout, bx1 - 60, y0 - 19)
        for i in range(8):
            y = y0 - i * pitch
            ch = k * 4 + i // 2           # 0-based channel
            odd = (i % 2 == 0)
            pg.dcp(dev, cin, i + 1, "L", bx0, y)
            pg.dcp(dev, cout, i + 1, "R", bx1, y)
            if ch < len(inputs):
                pg.ip(inputs[ch] if odd else in_common, "L", bx0 - 40, y)
                if odd:
                    pg.ip(out_common, "R", bx1 + 60, y)
                elif strip:
                    pg.term(strip, ch + 1, bx1 + 40, y)
                    pg.ip(outputs[ch], "R", bx1 + 60, y)
                elif outputs[ch]:
                    pg.ip(outputs[ch], "R", bx1 + 60, y)
            elif not odd:
                pg.ip(in_common, "L", bx0 - 40, y)    # unused channel: common still bussed (as AD)
                if strip:
                    pg.term(strip, ch + 1, bx1 + 40, y)
            else:
                pg.ip(out_common, "R", bx1 + 60, y)
    if extra_strip:
        s, nums, name = extra_strip
        for j, n in enumerate(nums):
            y = ybot - 2 - j * pitch
            pg.term(s, n, bx1 + 40, y)
            pg.ip(name, "R", bx1 + 60, y)
    return pg


def p30():
    ins = ["固态供电反馈", "灯丝供电反馈", "栅极供电反馈", "帘栅供电反馈", "灯丝风冷反馈", "腔体风冷反馈",
           "气泵控制反馈", "相序检测NO", "帘栅水节点", "灯丝水节点", "阳极水节点", "固态水节点",
           "水负载节点", "水节点预留", "", ""]
    outs = ["固态供电反馈P", "灯丝供电反馈P", "栅极供电反馈P", "帘栅供电反馈P", "灯丝风冷反馈P", "腔体风冷反馈P",
            "气泵控制反馈P", "相序检测P", "帘栅水冷P", "灯丝水冷P", "阳极水冷P", "固态水冷P",
            "水负载水冷P", "预留水冷P", "", ""]
    return relay_board(30, "AP4", "DI板", ins, outs, "0V2", "24V-PLC", "XT09", ("XT09", [17, 18, 19, 20], "24V-PLC"),
                       "AP1", "  内部为光耦：奇数针为+/入，偶数针为-/出")


def p31():
    ins = ["备份%d" % i for i in range(1, 9)] + ["灯丝风冷", "腔体风冷", "灯丝到位", "灯丝故障",
                                               "机保断开状态反馈", "机保闭合状态反馈", "接地棒节点", "允许调谐反馈"]
    outs = ["备份%dP" % i for i in range(1, 9)] + ["灯丝风冷P", "腔体风冷P", "灯丝到位P", "灯丝故障P",
                                                 "机保断开状态反馈P", "机保闭合状态反馈P", "接地棒反馈P", "允许调谐反馈P"]
    return relay_board(31, "AP5", "DI板", ins, outs, "0V2", "24V-PLC", "XT10", ("XT10", [17, 18, 19, 20], "24V-PLC"),
                       "AP2", "  内部为光耦：奇数针为+/入，偶数针为-/出")


def p32():
    ins = ["固态供电控制p", "灯丝供电控制p", "栅极供电控制p", "帘栅供电控制p", "灯丝风冷控制p", "腔体风冷控制p",
           "气泵控制p", "充放气控制p", "风水正常p", "灯丝开机p", "", ""]
    outs = ["固态供电控制", "灯丝供电控制", "栅极供电控制", "帘栅供电控制", "灯丝风冷控制", "腔体风冷控制",
            "气泵控制", "充放气控制", "风水正常", "灯丝开机", "", ""]
    return relay_board(32, "AP6", "DQ板", ins, outs, "0V-PLC", "+24V2", None, None,
                       "AP3", "  内部为继电器：1、2为控制端，入、出为常开")


# ----------------------------------------------------------------------------------------------
def connector(pg, dev, conn, pins, side, x, ytop, pitch, ipx, title):
    """pins: list of (pin, net-or-''). Returns y after the connector."""
    pg.text(title, x + (4 if side == "L" else -80), ytop + 4)
    y = ytop
    for pin, net in pins:
        pg.dcp(dev, conn, pin, side, x, y)
        if net:
            pg.ip(net, side, ipx, y)
        y -= pitch
    return y


def p33():
    """电源接口板 AP7 (AD AP4, ZB2.909.648)."""
    pg = Page(33, "电源接口板 -AP7 接线")
    bx0, bx1 = 130, 270
    pg.box("AP7", bx0, 288, bx1, 40, None)
    pg.text("电源接口板ZB2.909.648（原图AP4）", bx0, 32)
    xp01 = [(1, "正栅流过流toPLC"), (9, "负栅流过流toPLC"), (2, "栅压正常toPLC"), (10, "阳极故障汇总toPLC"),
            (3, "阳极过流toPLC"), (11, "阳压正常toPLC"), (4, "软启开关合分闸状态toPLC"), (12, "开关柜合闸状态toPLC"),
            (5, "帘栅压正常toPLC"), (13, "帘栅流过流toPLC"), (6, "预留1toPLC"), (14, "预留2toPLC"),
            (7, "0V-PLC"), (15, "0V-PLC"), (8, "0V-PLC")]
    xp04 = [(1, "栅压开通p"), (9, "栅压二档p"), (2, "PLC开高压p"), (10, "阳联锁fromPLC"), (3, "PLC开阳极复位p"),
            (11, "开关柜合闸p"), (4, "软启开p"), (12, "电压升p"), (5, "电压降p"), (13, "帘栅压开通p"), (6, ""),
            (14, "预留1fromP"), (7, "预留2fromP"), (15, "0V-PLC"), (8, "0V-PLC")]
    xp03 = [(1, "栅级总故障OUT"), (6, "栅级联锁IN"), (2, "阳极总故障OUT"), (7, "阳极联锁IN"), (3, "帘栅总故障OUT"),
            (8, "帘栅联锁IN"), (4, "帘栅快速关断fromFPGA"), (9, "GND"), (5, "GND")]
    y = connector(pg, "AP7", "XP01", xp01, "L", bx0, 278, 5, bx0 - 44, "XP01 DB15（toPLC）")
    y = connector(pg, "AP7", "XP04", xp04, "L", bx0, y - 8, 5, bx0 - 44, "XP04 DB15（fromPLC）")
    y = connector(pg, "AP7", "XP03", xp03, "L", bx0, y - 8, 5, bx0 - 44, "XP03 DB9")
    # right: external (对外接口) V1..V25, then power socket XP02
    vs = [("V1", "栅压开-OUT", "栅压开/关ST"), ("V2", "栅压二档-OUT", "栅压二档ST"), ("V3", "正栅流过流-IN", "正栅流过流ST"),
          ("V4", "负栅流过流-IN", "负栅流过流ST"), ("V5", "栅压正常反馈-IN", "栅压正常ST"), None,
          ("V6", "高压开-OUT", "阳极高压开通ST"), ("V7", "阳联锁-OUT", "阳极快速保护ST"), ("V8", "阳极复位-OUT", "阳极复位ST"),
          ("V9", "阳软启开-OUT", "阳极软启开ST"), ("V10", "合10kV-OUT", "合10kVST"), ("V11", "阳远程升-OUT", "阳极电压上升ST"),
          ("V12", "阳远程降-OUT", "阳极电压下降ST"), None,
          ("V13", "阳总故障-IN", "阳极总故障ST"), ("V14", "阳过流-IN", "阳极过流保护ST"), ("V15", "阳正常-IN", "阳压正常ST"),
          ("V16", "阳软启反馈-IN", "阳极软启状态反馈ST"), ("V17", "10kV反馈-IN", "合10kV反馈ST"), None,
          ("V18", "帘栅开通-OUT", "帘栅开ST"), ("V19", "帘栅快速关断-OUT", "帘栅关断ST"), ("V20", "帘栅压正常-IN", "帘栅压正常ST"),
          ("V21", "帘栅过流-IN", "帘栅流过流ST"), None,
          ("V22", "预留1-OUT", ""), ("V23", "预留2-OUT", ""), None, ("V24", "预留1-IN", ""), ("V25", "预留2-IN", "")]
    pg.text("对外接口", bx1 + 44, 286)
    y = 278
    for v in vs:
        if v is None:
            y -= 4
            continue
        pin, desc, net = v
        pg.dcp("AP7", None, pin, "R", bx1, y, vis="%s %s" % (pin, desc))
        pg.ip(net, "R", bx1 + 40, y)
        y -= 5
    y -= 6
    pg.text("XP02 MCV3.81-1.5/5P（板内电源）", bx1 - 70, y + 4)
    for pin, desc in [(1, "+15V"), (2, "0V"), (3, "-15V"), (4, "5V"), (5, "+24V-PLC")]:
        pg.dcp("AP7", "XP02", pin, "R", bx1, y, vis="-XP02:%d %s" % (pin, desc))
        y -= 5
    return pg


def p34():
    """保护板 AP8 (AD AP7)."""
    pg = Page(34, "保护板 -AP8 接线")
    bx0, bx1 = 130, 270
    pg.box("AP8", bx0, 288, bx1, 40, None)
    pg.text("保护板（原图AP7）", bx0, 32)
    xs01 = [(1, ""), (2, ""), (3, ""), (4, ""), (5, "")]
    pg.text("XS01 MCV3.81-1.5/5P（原图AP8）", bx0 + 4, 282)
    y = 276
    for pin, d in zip(range(1, 6), ["+15V", "0V", "-15V", "5V", "+24V"]):
        pg.dcp("AP8", "XS01", pin, "L", bx0, y, vis="-XS01:%d %s" % (pin, d))
        y -= 5
    xp01 = [(1, "打火故障1toPLC"), (9, "灯丝联锁fromPLC"), (2, "打火故障2toPLC"), (10, "reset from PLC"),
            (3, "固态驻波保护toPLC"), (11, ""), (4, "驻波保护toPLC"), (12, ""), (5, "外送使能toPLC"), (13, ""),
            (6, "固态正常toPLC"), (14, "GND"), (7, "PLC封锁激励"), (15, "GND"), (8, "发射机就绪")]
    y = connector(pg, "AP8", "XP01", xp01, "L", bx0, y - 10, 5, bx0 - 44, "XP01 DB15（原图AP8）")
    xs = [(1, "栅级总故障OUT"), (6, "栅级联锁IN"), (2, "阳极总故障OUT"), (7, "阳极联锁IN"), (3, "帘栅总故障OUT"),
          (8, "帘栅联锁IN"), (4, "帘栅快速关断fromFPGA"), (9, "GND"), (5, "GND")]
    y = connector(pg, "AP8", "XS02", xs, "L", bx0, y - 8, 5, bx0 - 44, "XS02 DB9（原图XS?）")
    # right: SMA inputs from analog board, outputs, external ST
    pg.text("SMA（from模拟量板）", bx1 + 44, 286)
    y = 278
    for i, net in enumerate(["固态入射", "末级入射", "固态反射", "末级反射", "阳压", "阳流"]):
        pg.dcp("AP8", "XS%02d" % (i + 3), 1, "R", bx1, y)
        pg.ip(net, "R", bx1 + 40, y)
        y -= 6
    y -= 6
    pg.text("to模拟量接口板", bx1 + 44, y + 4)
    for pin, desc, net in [("XP31", "故障to采集卡（SMA）", "故障触发from保护板"), ("XP33", "触发to采集卡（SMA）", "触发from保护板")]:
        pg.dcp("AP8", None, pin, "R", bx1, y, vis="%s %s" % (pin, desc))
        pg.ip(net, "R", bx1 + 40, y)
        y -= 6
    y -= 6
    pg.text("对外接口", bx1 + 12, y + 4)
    for pin, desc in [("V5", "驱动级打火故障1（ST）"), ("V4", "驱动级打火故障2（ST）"), ("V8", "固态预警使能OUT（ST）"),
                      ("V7", "固态正常IN（ST）"), ("V6", "发射机就绪OUT（ST）"), ("V9", "外送使能IN（ST）"),
                      ("SMA1", "低电平使能OUT（SMA）"), ("SMA2", "故障汇总OUT（SMA）")]:
        pg.dcp("AP8", None, pin, "R", bx1, y, vis="%s %s" % (pin, desc))
        y -= 6
    return pg


def p35():
    """采集卡 A36 + 端子台 A37/A38 + 前面板BNC A35."""
    pg = Page(35, "采集卡 接线")
    # A36 card
    pg.box("A36", 30, 280, 90, 250, "神电测控PG-785xR采集卡（原图A24，板卡插在工控机里）", 30, 288)
    pg.dcp("A36", None, "VHDCI", "R", 90, 272)
    pg.dcp("A36", None, "SCSI", "R", 90, 258)
    # A38 VHDCI terminal block
    pg.box("A38", 200, 284, 300, 120, None)
    pg.text("端子台HL-VHDCI68-RA（原图A28，采集卡赠送）", 200, 112)
    pg.dcp("A38", None, "VHDCI", "L", 200, 272)
    pg.text("数据线HL-VHDCI68-M/M-3M", 120, 275)
    left = [(10, "驱动级帘栅流to采集卡"), (9, ""), (44, "固态入射to采集卡"), (43, ""), (12, "固态反射to采集卡"), (11, ""),
            (46, "驱动级入射to采集卡"), (45, ""), (14, "驱动级反射to采集卡"), (13, ""), (48, ""), (47, ""), (16, ""),
            (15, ""), (50, ""), (49, ""), (34, ""), (33, "")]
    right = [(2, "灯丝电压to采集卡"), (1, ""), (36, "灯丝电流to采集卡"), (35, ""), (4, "负栅流to采集卡"), (3, ""),
             (38, "栅压to采集卡"), (37, ""), (6, "栅流to采集卡"), (5, ""), (40, "阳压to采集卡"), (39, ""),
             (8, "阳流to采集卡"), (7, ""), (42, "帘栅压to采集卡"), (41, "")]
    y = 262
    for pin, net in left:
        pg.dcp("A38", None, pin, "L", 200, y)
        pg.ip(net, "L", 160, y)
        y -= 7
    y = 272
    for pin, net in right:
        pg.dcp("A38", None, pin, "R", 300, y)
        pg.ip(net, "R", 340, y)
        y -= 7
    # A37 SCSI terminal
    pg.box("A37", 30, 220, 90, 170, "端子台HL-SCSI-26P(CN)-MINI+3米数据线（原图A26）", 20, 162)
    pg.dcp("A37", None, "SCSI", "L", 30, 212)
    for i, (pin, wire) in enumerate([(2, "871"), (14, "872"), (3, "903"), (15, "904")]):
        pg.dcp("A37", None, pin, "R", 90, 204 - 8 * i)
        pg.text(wire, 96, 205 - 8 * i)
    pg.text("2/14：13触发；3/15：14故障触发（原图第二个“14”按SCSI线对应为15）", 20, 156)
    # A35 BNC
    pg.box("A35", 200, 96, 260, 44, "前面板BNC测量接口", 200, 36)
    for i, net in enumerate(["栅流测量", "负栅流测量", "阳流测量", "帘栅流测量", "固态入射测量", "固态反射测量", "入射测量", "反射测量"]):
        y = 90 - 6 * i
        pg.dcp("A35", None, "BNC%d" % (i + 1), "R", 260, y)
        pg.ip(net, "R", 290, y)
    return pg


def p36():
    """杂项：S1 急停, H1 三色灯, K3 驱高压计时, 风扇E1/E2, A29 PDU, XS01/XS02 穿墙, A40 键鼠."""
    pg = Page(36, "急停/指示灯 接线")
    ops = pg.ops
    # S1 emergency stop: two NC contacts 1-2 / 3-4 (vertical symbols: pin0 up, pin1 down)
    ops.append({"op": "place", "label": "s1a", "library": "IEC_symbol", "symbol": "SONOT1", "variant": 0, "x": 60,
                "y": 252, "tag": P + "-S1", "properties": {"FUNC_CONNECTIONDESIGNATION[1]": "1", "FUNC_CONNECTIONDESIGNATION[2]": "2"}})
    ops.append({"op": "place", "label": "s1b", "library": "IEC_symbol", "symbol": "SONOT1", "variant": 0, "x": 84,
                "y": 252, "tag": P + "-S1", "allowMerge": True,
                "properties": {"FUNC_CONNECTIONDESIGNATION[1]": "3", "FUNC_CONNECTIONDESIGNATION[2]": "4"}})
    ops.append({"op": "place", "library": "SPECIAL", "symbol": "BP", "variant": 3, "x": 60, "y": 268, "type": "InterruptionPoint",
                "tag": "=A01-24V-PLC", "visibleName": "24V-PLC", "allowMerge": True})
    ops.append({"op": "place", "library": "SPECIAL", "symbol": "BP", "variant": 1, "x": 60, "y": 236, "type": "InterruptionPoint",
                "tag": "=A01-急停入", "visibleName": "急停入", "allowMerge": True})
    pg.text("急停按钮Y090E-22TS（原图S1）", 44, 222)
    # H1 three-colour lamp as box
    pg.box("H1", 140, 270, 190, 236, "方形LED三色报警指示灯（九家）E05-02-0074", 120, 222)
    for i, (pin, net) in enumerate([("黄", "H1黄灯"), ("绿", "H1绿灯"), ("红", "H1红灯"), ("0V", "0V-PLC")]):
        pg.dcp("H1", None, pin, "L", 140, 264 - 8 * i)
        pg.ip(net, "L", 116, 264 - 8 * i)
    # K3 relay MY2N-GS 24VDC: coil 14/13, contacts 1-9-5 and 4-12-8 (pin0 left-top=NC, pin1 right=common, pin2 left-bottom=NO)
    ops.append({"op": "place", "label": "k3", "library": "IEC_symbol", "symbol": "KP", "variant": 5, "x": 260, "y": 272,
                "tag": P + "-K3", "part": "OMR.MY2N-GS_DC24",
                "properties": {"FUNC_CONNECTIONDESIGNATION[1]": "14", "FUNC_CONNECTIONDESIGNATION[2]": "13"}})
    pg.ip("驱高压计时", "L", 236, 272)
    pg.ip("0V", "R", 284, 272)
    ops.append({"op": "place", "label": "k3a", "library": "IEC_symbol", "symbol": "W2", "variant": 5, "x": 300, "y": 248,
                "tag": P + "-K3", "allowMerge": True,
                "properties": {"FUNC_CONNECTIONDESIGNATION[1]": "1", "FUNC_CONNECTIONDESIGNATION[2]": "9", "FUNC_CONNECTIONDESIGNATION[3]": "5"}})
    pg.ip("L", "R", 320, 248)
    ops.append({"op": "place", "label": "k3b", "library": "IEC_symbol", "symbol": "W2", "variant": 5, "x": 300, "y": 228,
                "tag": P + "-K3", "allowMerge": True,
                "properties": {"FUNC_CONNECTIONDESIGNATION[1]": "4", "FUNC_CONNECTIONDESIGNATION[2]": "12", "FUNC_CONNECTIONDESIGNATION[3]": "8"}})
    pg.ip("N", "R", 320, 228)
    pg.text("K3 MY2N-GS 24VDC（驱高压计时）", 250, 210)
    # fans (x chosen so no pin lines up with S1 / IPs above)
    for i, (tag, w1, w2) in enumerate([("E1", "78", "79"), ("E2", "80", "81")]):
        ops.append({"op": "place", "library": "IEC_symbol", "symbol": "M2W_VE", "variant": 0, "x": 32 + 72 * i,
                    "y": 172, "tag": "%s-%s" % (P, tag)})
        pg.text("风扇BT15050B2HL（配网罩，原图M%d）" % (i + 1), 20 + 72 * i, 142)
        pg.text("线号%s/%s" % (w1, w2), 20 + 72 * i, 136)
    # A29 PDU
    pg.box("A29", 230, 200, 290, 130, "PDU机柜插座E06-02-0570", 230, 122)
    pg.dcp("A29", None, "L", "L", 230, 192)
    pg.dcp("A29", None, "N", "L", 230, 184)
    pg.dcp("A29", None, "GND", "L", 230, 176)
    pg.ip("3L3", "L", 200, 192)
    pg.ip("3N", "L", 200, 184)
    for i, net in enumerate(["适配器1", "适配器2", "工控机", "交换机供电", "", "", "", ""]):
        y = 192 - 8 * i
        pg.dcp("A29", None, "插座%d" % (i + 1), "R", 290, y)
        pg.ip(net, "R", 320, y)
    # XS01 USB pass-through, XS02 RJ45, A40 keyboard/mouse (each on its own row)
    pg.box("XS01", 60, 116, 100, 102, "USB穿墙端子", 60, 96)
    pg.dcp("XS01", None, "A", "L", 60, 110)
    pg.dcp("XS01", None, "B", "R", 100, 110)
    pg.ip("USB面板", "L", 44, 110)
    pg.box("XS02", 60, 88, 100, 74, "DZ-RJ45-CAT6网络插座模块（面板安装）", 60, 68)
    pg.dcp("XS02", None, "A", "L", 60, 82)
    pg.dcp("XS02", None, "B", "R", 100, 82)
    pg.ip("工控机通信", "L", 44, 82)
    pg.box("A40", 160, 64, 200, 44, "键鼠套装", 160, 38)
    pg.dcp("A40", None, "键盘", "L", 160, 58)
    pg.dcp("A40", None, "鼠标", "L", 160, 50)
    pg.ip("USB键盘", "L", 144, 58)
    pg.ip("USB鼠标", "L", 144, 50)
    return pg


PAGES = {"30": p30, "31": p31, "32": p32, "33": p33, "34": p34, "35": p35, "36": p36}

if __name__ == "__main__":
    pg = PAGES[sys.argv[1]]()
    for o in pg.ops:                 # drop None parts
        if o.get("part", "x") is None:
            del o["part"]
    write(pg.name, pg.ops, stop=False)
    print(pg.name, len(pg.ops), "ops")
