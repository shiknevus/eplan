# Build form F02_MX.f02 (MX 明细表) from F02_003.f02.  Idempotent: always starts from the pristine F02_003.
import re, sys, xml.dom.minidom

SRC = r'D:\Users\Public\EPLAN\Data\Forms\Company name\F02_003.f02'
DST = r'D:\work\epprj\_gen\s4\F02_DL4.f02'

s = open(SRC, encoding='utf-8').read()

def el(eid):
    """regex matching the whole element whose A1 attribute is eid"""
    return re.compile(r'<(O\d+)\b[^>]*\bA1="%s"[^>]*?(?:/>|>.*?</\1>)' % re.escape(eid), re.S)

def sub_el(eid, fn):
    global s
    m = el(eid).search(s)
    if not m:
        sys.exit('element %s not found' % eid)
    s = s[:m.start()] + fn(m.group(0)) + s[m.end():]

def delete(eid):
    sub_el(eid, lambda t: '')

def setattr_open(t, name, val):
    """set attribute on the OPENING tag of element text t"""
    m = re.match(r'<[^>]*?(/?)>', t, re.S)
    head = m.group(0)
    if re.search(r'\b%s="' % name, head):
        newhead = re.sub(r'(\b%s=")[^"]*(")' % name, lambda mm: mm.group(1) + val + mm.group(2), head, count=1)
    else:
        newhead = head[:-2] + ' %s="%s"/>' % (name, val) if head.endswith('/>') else head[:-1] + ' %s="%s">' % (name, val)
    return newhead + t[len(head):]

def setchild(t, name, val):
    """set attribute on the S54x505 child"""
    return re.sub(r'(<S54x505\b[^>]*\b%s=")[^"]*(")' % name, lambda mm: mm.group(1) + val + mm.group(2), t, count=1)

def ml(zh, en):
    return 'zh_CN@%s;en_US@%s;de_DE@%s;' % (zh, en, en)

# ---- names ------------------------------------------------------------------------------------------------------
s = s.replace('<EplanPxfRoot Name="F02_003"', '<EplanPxfRoot Name="F02_DL4"', 1)
s = s.replace('A902="F02_003"', 'A902="F02_DL4"', 1)
s = re.sub(r'P18000="[^"]*"', 'P18000="F02_DL4"', s, count=1)
s = re.sub(r'P18011="[^"]*"',
           'P18011="' + ml('明细表&#10;A3 横向&#10;1 栏&#10;28 行', 'Bill of materials (MX)&#10;DIN A3 Landscape&#10;1 Column&#10;28 Rows') + '"', s, count=1)
s = re.sub(r'P13003="[^"]*"', 'P13003="22056;0"', s, count=1)      # default sort: ERP number

# ---- title ------------------------------------------------------------------------------------------------------
sub_el('30/14408', lambda t: setattr_open(t, 'A511', ml('明细表', 'Bill of materials')))

# ---- columns: x boundaries -------------------------------------------------------------------------------------------
#   序号 12-36 | 代号 36-100 | 名称 100-292 | 数量 292-320 | 备注 320-408
# headers (O30 type 49)
def header(eid, zh, en, x, width):
    def f(t):
        t = setattr_open(t, 'A511', ml(zh, en))
        t = setattr_open(t, 'A501', '%s/266' % x)
        t = setchild(t, 'A967', str(width))
        return t
    sub_el(eid, f)

header('30/14421', '序号', 'No.', 16, 18)          # was 总价
header('30/14417', '代号', 'Code', 56, 56)          # was 订货编号
header('30/14416', '名称', 'Designation', 186, 180) # was 名称(x102)
header('30/14430', '数量', 'Qty', 297, 20)          # was 数量
header('30/14420', '备注', 'Remark', 356, 80)       # was 类型号
delete('30/14418')                                  # 单价
delete('30/14426')                                  # 供应商

# ---- vertical lines (O31): header + first body row --------------------------------------------------------------------
for eid in ('31/14409', '31/14411', '31/14422', '31/14424'):   # old x=216 / x=364
    delete(eid)
def moveline(eid, x):
    def f(t):
        t = re.sub(r'A531="[^/"]*/', 'A531="%s/' % x, t)
        t = re.sub(r'A532="[^/"]*/', 'A532="%s/' % x, t)
        return t
    sub_el(eid, f)
moveline('31/14427', 36)                           # header line x=48 -> 36
# add a body line at x=36 by cloning the body line at x=100
m = el('31/14414').search(s)
clone = m.group(0)
clone = clone.replace('A1="31/14414"', 'A1="31/99001"')
clone = re.sub(r'A531="[^/"]*/', 'A531="36/', clone)
clone = re.sub(r'A532="[^/"]*/', 'A532="36/', clone)
s = s[:m.end()] + '\n ' + clone + s[m.end():]

# ---- placeholders (O52 / data fields) -------------------------------------------------------------------------------
def field(eid, prop, pid, x, y=248, width=None, clear_fmt=False):
    def f(t):
        t = setattr_open(t, 'A941', str(prop))
        t = setattr_open(t, 'A943', str(pid))
        t = setattr_open(t, 'A501', '%s/%s' % (x, y))
        if clear_fmt:
            t = setattr_open(t, 'A950', '')
        if width is not None:
            t = setchild(t, 'A967', str(width))
        return t
    sub_el(eid, f)

field('52/14438', 20487, 10001, 14, 256)            # 序号  (was supplier, 2nd line)  -> row number
field('52/14435', 22056, 117, 38)                   # 代号 = ERP number (was order number)
field('52/14434', 22004, 117, 102, width=186)       # 名称 = designation 1
field('52/14439', 20499, 10001, 297, clear_fmt=True)# 数量 = total quantity (was formatted qty/packaging)
field('52/14433', 22009, 117, 322, width=84)        # 备注 = article note
delete('52/14436')                                  # total price
delete('52/14437')                                  # unit price


# ---- single-line records: drop body band 1 (y244-252), keep band 2 (y252-260) as the only row ---------------------------
delete('128/14415'); delete('89/14419')
sub_el('128/14429', lambda t: setattr_open(t, 'A2096', '1'))
for eid in ('31/14414', '31/99001', '31/14423', '31/14432'):
    def mv(t):
        t = re.sub(r'(A531="[^/"]*/)[^"]*"', lambda m: m.group(1) + '259.85"', t)
        t = re.sub(r'(A532="[^/"]*/)[^"]*"', lambda m: m.group(1) + '252.15"', t)
        return t
    sub_el(eid, mv)
for eid in ('52/14435','52/14434','52/14439','52/14433'):
    sub_el(eid, lambda t: re.sub(r'(A501="[^/"]*/)[^"]*"', lambda m: m.group(1) + '256"', t))


# ---- pre-printed row numbers 1..28 (like the paper form): static texts cloned from the 序号 header ----------------------
m = el('30/14421').search(s)
tmpl = m.group(0)
nums = ''
for n in range(1, 1):   # static numbers disabled: use dynamic Pos. (20487)
    t = tmpl.replace('A1="30/14421"', 'A1="30/%d"' % (90000 + n))
    t = setattr_open(t, 'A511', ml(str(n), str(n)))
    t = setattr_open(t, 'A501', '14/%s' % (256 - 8 * (n - 1)))
    t = re.sub(r'<S54x505[^>]*/>', '<S54x505 A961="2.5" A962="0" A963="0" A964="L" A965="0" A966="5" A967="0" A968="0" A969="0" A4000="L" A4001="L" A4013="0"/>', t)
    nums += chr(10) + ' ' + t
s = s[:m.end()] + nums + s[m.end():]


# ---------------- DL tweaks ----------------
sub_el('30/14408', lambda t: setattr_open(t, 'A511', ml('元件表', 'Component list')))
sub_el('P11/0', lambda t: t) if False else None
header('30/14421', '项目代号', 'Ref. des.', 36, 44)
header('30/14417', '代号', 'Code', 84, 44)
header('30/14416', '名称、型号、规格', 'Designation', 185, 180)
moveline('31/14427', 60); moveline('31/99001', 60); moveline('31/14414', 108); moveline('31/14410', 108)
field('52/14438', 20008, 7, 36, 256, width=44)
field('52/14433', 22009, 117, 322, 256, width=84)
field('52/14435', 22056, 117, 62, 256, width=44)
field('52/14434', 22004, 117, 110, 256, width=180)
s = re.sub(r'(A531="108/)[^"]*"', lambda m: m.group(1)+'259.85"', s)
open(DST, 'w', encoding='utf-8', newline='').write(s)
xml.dom.minidom.parseString(s.encode('utf-8'))      # well-formedness check
print('written', DST, len(s))
