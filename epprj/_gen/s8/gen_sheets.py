"""Auto-generated device wiring sheets (one A3 page per device): drawn device face with the terminals in
their physical arrangement, every terminal annotated with wire number, colour, cross-section, destination
and signal. Data: devices.json (wiring_data.py, from the EPLAN project). Product photo from the EPLAN
image library where the part has one.
usage: python gen_sheets.py [out.pdf] [device-regex]
env ZB_EPLAN_PNG=<dir>: sheets for EPLAN pages (no own border/footer) + one PNG per sheet + index.json"""
import io, os, re, sys, json, datetime
import pymupdf as fitz

S8 = r'D:\work\epprj\_gen\s8'
OUT = sys.argv[1] if len(sys.argv) > 1 else r'D:\work\epprj\_renders\wire\接线图_器件.pdf'
SEL = re.compile(sys.argv[2]) if len(sys.argv) > 2 and sys.argv[2] else None
PRJ = os.environ.get('ZB_PRJ', 'ZB_Y011_wire')   # project name shown in the footer
EPL = os.environ.get('ZB_EPLAN_PNG', '')          # EPLAN mode: dir for one PNG per sheet (no own border/footer, the EPLAN frame has them)
IMG = r'D:\Users\Public\EPLAN\Data\Images\Company name\Siemens\Automation_Systems\S7-1500' + '\\'
PHOTO = {'SIE.6ES7521-1BL10-0AA0': 'product_picture_P_ST70_XX_06705P.png',
         'SIE.6ES7522-1BL10-0AA0': 'product_picture_P_ST70_XX_06711P.png',
         'SIE.6ES7531-7QF00-0AB0': 'product_picture_P_ST70_XX_08441P.png',
         'SIE.6ES7532-5HD00-0AB0': 'product_picture_P_ST70_XX_06280P.png'}
FONT = r'C:\Windows\Fonts\msyh.ttc'
FNT = fitz.Font(fontfile=FONT)
W, H = 1191, 842                      # A3 landscape, pt
COL = {'YE': (0.95, 0.80, 0.0), 'GN': (0.12, 0.62, 0.23), 'RD': (0.84, 0.15, 0.16), 'BU': (0.12, 0.37, 0.84),
       'BK': (0.13, 0.13, 0.13), 'WH': (1, 1, 1), 'BN': (0.55, 0.27, 0.07), 'GY': (0.55, 0.55, 0.55),
       'OG': (1, 0.5, 0), 'VT': (0.5, 0.2, 0.7), 'PK': (1, 0.6, 0.75), 'CAT6': (0.0, 0.55, 0.60)}
CN = {'YE': '黄', 'GN': '绿', 'RD': '红', 'BU': '蓝', 'BK': '黑', 'WH': '白', 'GNYE': '黄绿', 'BN': '棕', 'GY': '灰', 'CAT6': '网线'}
INK, MUTED, LINE, BODY = (0.1, 0.1, 0.12), (0.42, 0.42, 0.45), (0.55, 0.55, 0.58), (0.93, 0.94, 0.95)

devs = json.load(open(S8 + r'\devices.json', encoding='utf-8'))

def nkey(p):
    m = re.match(r'^([A-Za-z+\-]*)(\d+)(.*)$', p)
    return (m.group(1), int(m.group(2)), m.group(3)) if m else (p, 0, '')

# ---------------------------------------------------------------- drawing helpers
class Sheet:
    def __init__(self, doc):
        self.pg = doc.new_page(width=W, height=H)
        self.pg.insert_font(fontname='cn', fontfile=FONT)
    def fit(self, x, y, s, maxw, size=9.5, color=INK, minsize=6):
        while size > minsize and FNT.text_length(s, fontsize=size) > maxw: size -= 0.25
        self.pg.insert_text((x, y), s, fontname='cn', fontsize=size, color=color)
    def t(self, x, y, s, size=9, color=INK, align=0, w=None):
        if w is None:
            self.pg.insert_text((x, y), s, fontname='cn', fontsize=size, color=color)
        else:
            while size > 5 and FNT.text_length(s, fontsize=size) > w: size -= 0.25
            tw = FNT.text_length(s, fontsize=size)
            xx = x + (w - tw) / 2 if align == 1 else (x + w - tw if align == 2 else x)
            self.pg.insert_text((xx, y), s, fontname='cn', fontsize=size, color=color)
    def rect(self, r, fill=None, color=LINE, width=0.8, radius=None):
        self.pg.draw_rect(fitz.Rect(r), color=color, fill=fill, width=width, radius=radius)
    def line(self, a, b, color=LINE, width=0.7, dashes=None):
        self.pg.draw_line(a, b, color=color, width=width, dashes=dashes)
    def band(self, x, y, col, w=26, h=9):
        r = fitz.Rect(x, y - h + 1.5, x + w, y + 1.5)
        if col == 'GNYE':
            self.pg.draw_rect(r, color=None, fill=COL['YE'])
            for i in range(0, int(w), 6):
                self.pg.draw_rect(fitz.Rect(x + i, r.y0, min(x + i + 3, x + w), r.y1), color=None, fill=COL['GN'])
            self.pg.draw_rect(r, color=LINE, width=0.5)
        elif col in COL:
            self.pg.draw_rect(r, color=LINE, fill=COL[col], width=0.5)
        else:
            self.pg.draw_rect(r, color=LINE, width=0.5, dashes='[2] 0')
    def screw(self, x, y, used):
        self.pg.draw_circle((x, y), 6.5, color=INK, fill=(1, 1, 1) if used else (0.85, 0.85, 0.85), width=0.9)
        self.pg.draw_line((x - 4, y - 4), (x + 4, y + 4), color=INK if used else MUTED, width=0.8)

CUR = ['']
def dest(to):
    me = CUR[0]
    if me and to.startswith(me + ':'): return '本体' + to[len(me):]
    return to

def wire_lines(wires):
    """one text line per wire: (colour, text, signal)"""
    out, seen = [], set()
    for w in wires:
        k = (w['num'], w['to'])
        if k in seen: continue
        seen.add(k)
        cs = (w['cross'] + 'mm²') if w['cross'] else ''
        txt = '%s  %s  %s →%s' % (w['num'] or '—', CN.get(w['col'], w['col'] or ''), cs, dest(w['to']))
        if w['cable']: txt = '电缆芯 ' + txt
        out.append((w['col'], re.sub(r'\s+', ' ', txt), w['sig']))
    return out

def label_h(lines):
    sig = any(s for _, _, s in lines)
    return 18 + 13 * max(1, len(lines)) + (12 if sig else 0)

def label(sh, x, y, w, pin, desc, lines):
    """label box with top-left (x,y)"""
    h = label_h(lines)
    used = bool(lines)
    sh.rect((x, y, x + w, y + h), fill=(1, 1, 1) if used else (0.97, 0.97, 0.97), color=INK if used else LINE,
            width=0.8 if used else 0.5, radius=0.08)
    sh.rect((x, y, x + 34, y + 14), fill=INK if used else LINE, color=None)
    sh.t(x + 2, y + 10.5, pin, 9.5, (1, 1, 1), align=1, w=30)
    if desc: sh.t(x + 38, y + 10.5, desc, 7.5, MUTED)
    if not used:
        sh.t(x + 38 + (len(desc) * 5 + 6 if desc else 0), y + 10.5, '空', 8, MUTED)
        return h
    yy = y + 27
    sigs = []
    for col, txt, sig in lines:
        sh.band(x + 4, yy, col)
        sh.fit(x + 34, yy, txt, w - 38, 10)
        if sig and sig not in sigs: sigs.append(sig)
        yy += 13
    if sigs: sh.fit(x + 4, yy, '信号: ' + ' / '.join(sigs), w - 8, 9, (0.1, 0.35, 0.65))
    return h

# ---------------------------------------------------------------- layout primitives
def row(sh, pins, d, x0, x1, y_edge, side, desc=None):
    """terminals on a horizontal body edge, labels stacked above (side='top') or below"""
    n = len(pins)
    if not n: return
    sp = (x1 - x0) / n
    bw = min(sp - 8, 210)
    for i, p in enumerate(pins):
        cx = x0 + sp * (i + 0.5)
        lines = wire_lines(d['pins'].get(p, []))
        sh.screw(cx, y_edge + (12 if side == 'top' else -12), bool(lines))
        h = label_h(lines)
        if side == 'top':
            by = y_edge - 40 - h
            sh.line((cx, y_edge + 5), (cx, by + h), INK if lines else LINE)
        else:
            by = y_edge + 40
            sh.line((cx, y_edge - 5), (cx, by), INK if lines else LINE)
        label(sh, cx - bw / 2, by, bw, p, (desc or {}).get(p, ''), lines)

def column(sh, pins, d, x_edge, y0, y1, side, bw=330, desc=None):
    """terminals on a vertical body edge, labels left or right"""
    n = len(pins)
    if not n: return
    sp = (y1 - y0) / n
    for i, p in enumerate(pins):
        cy = y0 + sp * (i + 0.5)
        lines = wire_lines(d['pins'].get(p, []))
        lines_c = lines[:max(1, int((sp - 18) // 12))] if sp < label_h(lines) + 2 else lines
        sh.screw(x_edge + (10 if side == 'left' else -10), cy, bool(lines))
        h = min(label_h(lines_c), sp - 2)
        if side == 'left':
            bx = x_edge - 30 - bw
            sh.line((bx + bw, cy), (x_edge + 4, cy), INK if lines else LINE)
        else:
            bx = x_edge + 30
            sh.line((x_edge - 4, cy), (bx, cy), INK if lines else LINE)
        compact_label(sh, bx, cy - h / 2, bw, h, p, (desc or {}).get(p, ''), lines_c, extra=len(lines) - len(lines_c))

def compact_label(sh, x, y, w, h, pin, desc, lines, extra=0):
    """one-line label for dense columns (PLC front connector)"""
    used = bool(lines)
    sh.rect((x, y, x + w, y + h), fill=(1, 1, 1) if used else (0.97, 0.97, 0.97), color=INK if used else LINE,
            width=0.7 if used else 0.4, radius=0.1)
    sh.rect((x, y, x + 26, y + h), fill=INK if used else LINE, color=None)
    sh.t(x + 1, y + h / 2 + 3.5, pin, 9, (1, 1, 1), align=1, w=24)
    if not used:
        sh.t(x + 32, y + h / 2 + 3, (desc + '  ' if desc else '') + '空', 7.5, MUTED); return
    col, txt, sig = lines[0]
    xx = x + 30
    if desc:
        sh.t(xx, y + h / 2 + 3.5, desc, 8, MUTED); xx += 26
    sh.band(xx, y + h / 2 + 3.5, col, w=20, h=8)
    s = txt + ('   ' + sig if sig else '')
    if len(lines) > 1 or extra: s += '  (共%d根)' % (len(lines) + extra)
    sh.fit(xx + 24, y + h / 2 + 3.5, s, x + w - xx - 28, 9.5)

def body(sh, r, title, sub=''):
    sh.rect(r, fill=BODY, color=INK, width=1.2, radius=0.03)
    x0, y0, x1, y1 = r
    sh.t(x0, (y0 + y1) / 2 - 2, title, 15, INK, align=1, w=x1 - x0)
    if sub: sh.t(x0, (y0 + y1) / 2 + 16, sub, 9, MUTED, align=1, w=x1 - x0)

# ---------------------------------------------------------------- device templates
def t_mcb(sh, d, tag):
    nums = [int(p) for p in d['pins'] if p.isdigit()]
    poles = max(1, (max(nums) + 1) // 2) if nums else 2
    poles = {'A9F19310': 3, 'A9F19206': 2, 'A9F18203': 2, 'A9F18202': 2}.get(d['part'], poles)
    bw = poles * 150; x0 = (W - bw) / 2
    r = (x0, 330, x0 + bw, 560)
    body(sh, r, tag, 'Schneider iC65  ' + d['part'])
    for i in range(poles):      # toggles
        cx = x0 + 150 * (i + 0.5)
        sh.rect((cx - 12, 420, cx + 12, 470), fill=(0.25, 0.25, 0.28), color=None, radius=0.2)
    row(sh, [str(2 * i + 1) for i in range(poles)], d, x0, x0 + bw, 330, 'top')
    row(sh, [str(2 * i + 2) for i in range(poles)], d, x0, x0 + bw, 560, 'bottom')

def t_contactor(sh, d, tag):
    top, bot = ['A1', '1', '3', '5', '13'], ['A2', '2', '4', '6', '14']
    extra = sorted([p for p in d['pins'] if p not in top + bot], key=nkey)
    top += extra[::2]; bot += extra[1::2]
    bw = 150 * max(len(top), len(bot)); x0 = (W - bw) / 2
    body(sh, (x0, 330, x0 + bw, 560), tag, 'Schneider TeSys D  ' + d['part'] + '   线圈 A1-A2')
    desc = {'1': 'L1', '3': 'L2', '5': 'L3', '2': 'T1', '4': 'T2', '6': 'T3', '13': 'NO', '14': 'NO', 'A1': '线圈', 'A2': '线圈'}
    row(sh, top, d, x0, x0 + bw, 330, 'top', desc)
    row(sh, bot, d, x0, x0 + bw, 560, 'bottom', desc)

def t_relay(sh, d, tag):
    top, bot = ['13', '14', '9', '12'], ['1', '4', '5', '8']
    extra = [p for p in d['pins'] if p not in top + bot]
    top += extra
    bw = 150 * len(top); x0 = (W - bw) / 2
    body(sh, (x0, 330, x0 + bw, 560), tag, 'Omron ' + d['part'] + '  + 底座 PYF08A (端子号以底座标识为准)')
    desc = {'13': '线圈', '14': '线圈', '9': 'COM', '12': 'COM'}
    row(sh, top, d, x0, x0 + bw, 330, 'top', desc)
    row(sh, bot, d, x0, x0 + bw, 560, 'bottom', desc)

def t_psu(sh, d, tag):
    inp = [p for p in ['L', 'N', 'FG', 'PE'] if p in d['pins']] or ['L', 'N', 'FG']
    out = sorted([p for p in d['pins'] if p not in inp], key=lambda p: (p.startswith('-'), p)) or ['+Vo', '-Vo']
    bw = 160 * max(len(inp), len(out)); x0 = (W - bw) / 2
    body(sh, (x0, 330, x0 + bw, 560), tag, 'MEAN WELL ' + d['part'].replace('MWP.', ''))
    sh.t(x0 + 6, 346, '输出 DC', 9, MUTED); sh.t(x0 + 6, 552, '输入 AC', 9, MUTED)
    row(sh, out, d, x0, x0 + bw, 330, 'top')
    row(sh, inp, d, x0, x0 + bw, 560, 'bottom', {'FG': 'PE'})

def plc_desc(part):
    d = {}
    if '521-1BL' in part or '522-1BL' in part:
        for i in range(8):
            d[str(1 + i)] = 'a%d' % i; d[str(11 + i)] = 'b%d' % i; d[str(21 + i)] = 'c%d' % i; d[str(31 + i)] = 'd%d' % i
        if '522' in part:
            d.update({'9': '1L+', '10': '1M', '19': '2L+', '20': '2M', '29': '3L+', '30': '3M', '39': '4L+', '40': '4M'})
        else:
            d.update({'20': '1M', '40': '2M'})
    elif '531-7QF' in part:
        d.update({'41': 'L+', '42': 'L+', '43': 'M', '44': 'M'})
        for i in range(8): d[str(1 + 2 * i)] = 'CH%d+' % i; d[str(2 + 2 * i)] = 'CH%d−' % i
    elif '532-5HD' in part:
        d.update({'41': 'L+', '42': 'L+', '43': 'M', '44': 'M'})
    return d

def t_plc(sh, d, tag):
    n = 44 if ('531' in d['part'] or '532' in d['part']) else 40
    left = [str(i) for i in range(1, 21)]; right = [str(i) for i in range(21, 41)]
    if n == 44: right += ['41', '42', '43', '44']
    x0, x1 = 455, 655
    body(sh, (x0, 108, x1, 800), '', '')
    sh.t(x0, 130, tag, 15, INK, align=1, w=x1 - x0)
    sh.t(x0, 146, d['part'].replace('SIE.', ''), 8.5, MUTED, align=1, w=x1 - x0)
    sh.rect((x0 + 30, 160, x1 - 30, 790), fill=(0.80, 0.90, 0.92), color=LINE, width=0.6)
    sh.t(x0 + 30, 176, '前连接器 X10 (40针)', 8, MUTED, align=1, w=x1 - x0 - 60)
    desc = plc_desc(d['part'])
    column(sh, left, d, x0, 215, 795, 'left', bw=400, desc=desc)
    column(sh, right, d, x1, 215, 795, 'right', bw=400, desc=desc)
    for p in left + right:
        if p in desc: pass

def t_drive(sh, d, tag):
    pins = list(d['pins'])
    top = [p for p in ['L1', 'L2', 'L3', 'DCP', 'R1', 'R2'] if p in pins]
    bot = [p for p in ['U', 'V', 'W'] if p in pins] + sorted([p for p in pins if p.startswith('PE')])
    side = sorted([p for p in pins if p not in top + bot], key=nkey)
    bw = 175 * max(len(top), len(bot), 4); x0 = 50
    body(sh, (x0, 330, x0 + bw, 560), tag, 'SINAMICS V90  ' + d['part'])
    row(sh, top, d, x0, x0 + bw, 330, 'top', {'L1': '电源', 'L2': '电源', 'L3': '电源', 'DCP': '制动', 'R1': '制动', 'R2': '制动'})
    row(sh, bot, d, x0, x0 + bw, 560, 'bottom', {'U': '电机', 'V': '电机', 'W': '电机'})
    if side:
        column(sh, side, d, x0 + bw, 340, 340 + 34 * len(side), 'right', bw=W - (x0 + bw) - 70,
               desc={'+24V': '24V', 'M': '0V'})

def t_generic(sh, d, tag):
    pins = sorted(d['pins'], key=nkey)
    if len(pins) > 10:
        half = (len(pins) + 1) // 2
        x0, x1 = 455, 655
        body(sh, (x0, 108, x1, 800), tag, d['part'])
        column(sh, pins[:half], d, x0, 150, 790, 'left', bw=400)
        column(sh, pins[half:], d, x1, 150, 790, 'right', bw=400)
        return
    half = (len(pins) + 1) // 2
    top, bot = pins[:half], pins[half:]
    bw = 160 * max(len(top), len(bot), 2); x0 = (W - bw) / 2
    body(sh, (x0, 330, x0 + bw, 560), tag, d['part'])
    row(sh, top, d, x0, x0 + bw, 330, 'top')
    row(sh, bot, d, x0, x0 + bw, 560, 'bottom')

# ---------------------------------------------------------------- boards (AP.., adapter boards): connector tables
RH, HH, GAP = 13.5, 18, 8
TOP = 100
def BOT(): return H - (28 if EPL else 48)

def board_groups(d):
    groups = {}
    for p in d['pins']:
        if ':' in p: g, pin = p.split(':', 1)
        else: g, pin = ('单针接口' if re.match(r'^[A-Z]+\d+$', p) else '接口'), p
        groups.setdefault(g, []).append((pin, p))
    order = sorted(groups, key=lambda g: (g in ('单针接口', '接口'), nkey(g)))
    return [(g, sorted(groups[g], key=lambda x: nkey(x[0]))) for g in order]

def board_layout(groups, nc):
    """flow connector blocks into nc columns per page -> pages[cols[entries]]"""
    pages, cols, col, y = [], [], [], TOP
    def brk():
        nonlocal cols, col, y, pages
        cols.append(col); col = []; y = TOP
        if len(cols) == nc: pages.append(cols); cols = []
    for g, pins in groups:
        if y + HH + RH > BOT(): brk()
        col.append(('H', g, False, len(pins))); y += HH
        for pin, key in pins:
            if y + RH > BOT():
                brk(); col.append(('H', g, True, len(pins))); y += HH
            col.append(('P', g, pin, key)); y += RH
        y += GAP
    if col: cols.append(col)
    if cols: pages.append(cols)
    return pages

def board_pages(d):
    gr = board_groups(d)
    for nc in (2, 3, 4):
        pg = board_layout(gr, nc)
        if len(pg) == 1: return pg, nc
    return pg, 4

def t_board(sh, d, tag, cols=None, nc=2):
    cw = (W - 40 - (nc - 1) * 14) / nc
    for i, col in enumerate(cols or []):
        x, y = 20 + i * (cw + 14), TOP
        for e in col:
            if e[0] == 'H':
                sh.rect((x, y, x + cw, y + HH - 4), fill=(0.25, 0.27, 0.32), color=None, radius=0.15)
                sh.t(x + 6, y + 10, '%s-%s%s' % (tag.lstrip('-'), e[1], ' (续)' if e[2] else ''), 9.5, (1, 1, 1))
                sh.t(x + cw - 66, y + 10, '%d 针' % e[3], 8, (0.85, 0.85, 0.88), align=2, w=60)
                y += HH
            else:
                lines = wire_lines(d['pins'].get(e[3], []))
                compact_label(sh, x, y, cw, RH - 1.5, e[2], '', lines)
                y += RH
        y += GAP

def template(tag, d):
    p = d['part']
    if re.match(r'A9F', p): return t_mcb
    if p.startswith('LC1D'): return t_contactor
    if 'MY2N' in p: return t_relay
    if p.startswith('MWP.'): return t_psu
    if p.startswith('SIE.6ES75') and not p.startswith('SIE.6ES751'): return t_plc
    if p.startswith('6SL3210'): return t_drive
    return t_generic

# ---------------------------------------------------------------- page frame
def frame(sh, full, d, n, total, suffix=''):
    tag = '-' + full.split('-', 1)[1]
    if not EPL: sh.rect((20, 20, W - 20, H - 20), color=INK, width=1)
    sh.t(36, 52, '器件接线图', 20, INK)
    sh.t(160, 52, '%s   %s%s' % (tag, d['text'] or '', suffix), 16, INK)
    sh.t(36, 72, '设备标识 %s    型号 %s    原理图页 %s' % (full, d['part'] or '—', d['page']), 9.5, MUTED)
    sh.line((20, 84), (W - 20, 84), INK, 0.8)
    # legend
    x = W - 520; y = 52
    for c in ['RD', 'BU', 'BK', 'WH', 'YE', 'GN', 'GNYE', 'CAT6']:
        sh.band(x, y, c, 18, 8); sh.t(x + 21, y, CN[c], 8, MUTED); x += 50
    sh.t(W - 520, 72, '标签: 端子号 | 颜色 线号 颜色 截面 → 对端 | 信号', 8, MUTED)
    ph = PHOTO.get(d['part'])
    if ph:
        r = fitz.Rect(W - 150, 90, W - 36, 205)
        sh.pg.insert_image(r, filename=IMG + ph, keep_proportion=True)
        sh.t(W - 300, 200, '产品照片 (EPLAN 部件库)', 7.5, MUTED, align=2, w=140)
    if EPL: return
    sh.line((20, H - 40), (W - 20, H - 40), LINE, 0.6)
    sh.t(36, H - 26, '由 EPLAN 项目数据自动生成 · %s · %s · 线号/颜色/截面取自连接属性，对端取自连接目标' %
         (PRJ, datetime.date.today().isoformat()), 8, MUTED)
    sh.t(W - 140, H - 26, '第 %d / %d 页' % (n, total), 8.5, MUTED, align=2, w=100)

def main():
    keep = [k for k in sorted(devs, key=lambda k: (k.split('-')[0], nkey(k.split('-', 1)[1])))
            if devs[k]['pins'] and (SEL.search(k) if SEL else True)]
    jobs = []                                   # (device, page part, layout)
    for k in keep:
        if devs[k].get('board'):
            pages, nc = board_pages(devs[k])
            for j, cols in enumerate(pages):
                jobs.append((k, ' (%d/%d)' % (j + 1, len(pages)) if len(pages) > 1 else '', (cols, nc)))
        else: jobs.append((k, '', None))
    doc = fitz.open(); index = []
    for i, (k, suf, lay) in enumerate(jobs, 1):
        d = devs[k]; sh = Sheet(doc); CUR[0] = re.sub(r'^=A01', '', k).replace('+B01-', '-').replace('+B02-', '-')
        frame(sh, k, d, i, len(jobs), suf)
        tag = '-' + k.split('-', 1)[1]
        if lay: t_board(sh, d, tag, lay[0], lay[1])
        else: template(k, d)(sh, d, tag)
        index.append(dict(dev=k, tag=tag, text=d['text'] or '', part=d['part'], suffix=suf))
    doc.save(OUT, garbage=3, deflate=True)
    if EPL:
        os.makedirs(EPL, exist_ok=True)
        for i, pg in enumerate(doc):
            f = os.path.join(EPL, 'JX%03d.png' % (i + 1))
            pg.get_pixmap(dpi=180).save(f); index[i]['png'] = f
        json.dump(index, io.open(os.path.join(EPL, 'index.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print('pages', len(jobs), OUT)

if __name__ == '__main__':
    main()
