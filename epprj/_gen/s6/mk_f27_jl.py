# Build form F27_JL1 (接线表) from pristine F27_003 (connection list).  Single column, 6 columns of data.
import re, sys, xml.dom.minidom
NAME = 'F27_JL3'
SRC = r'D:\Users\Public\EPLAN\Data\Forms\Company name\F27_003.f27'
DST = r'D:\work\epprj\_gen\s6\%s.f27' % NAME
s = open(SRC, encoding='utf-8').read()

ATTR = r'(?:[^>"]|"[^"]*")*?'
def el(eid):
    return re.compile(r'<(O\d+)' + ATTR + r'\bA1="' + re.escape(eid) + r'"' + ATTR + r'(?:/>|>.*?</\1>)\s*', re.S)
def sub_el(eid, fn):
    global s
    m = el(eid).search(s)
    if not m: sys.exit('element %s not found' % eid)
    s = s[:m.start()] + fn(m.group(0)) + s[m.end():]
def delete(eid): sub_el(eid, lambda t: '')
def setattr_open(t, name, val):
    m = re.match(r'<(?:[^>"]|"[^"]*")*?(/?)>', t, re.S); head = m.group(0)
    if re.search(r'\b%s="' % name, head):
        nh = re.sub(r'(\b%s=")[^"]*(")' % name, lambda mm: mm.group(1) + val + mm.group(2), head, count=1)
    else:
        nh = head[:-2] + ' %s="%s"/>' % (name, val) if head.endswith('/>') else head[:-1] + ' %s="%s">' % (name, val)
    return nh + t[len(head):]
def setchild(t, name, val):
    return re.sub(r'(<S54x505\b[^>]*\b%s=")[^"]*(")' % name, lambda mm: mm.group(1) + val + mm.group(2), t, count=1)
def ml(zh, en): return 'zh_CN@%s;en_US@%s;de_DE@%s;' % (zh, en, en)
def fmt(grp, prop):
    return '[%s&lt;%s,0,0,0,0,0,0,0,0,de_DE,0,0,0,0,0,0&gt;]' % (grp, prop)

# names / description / geometry (1 column, 37 rows of 6 mm, 396 mm wide)
s = s.replace('<EplanPxfRoot Name="F27_003"', '<EplanPxfRoot Name="%s"' % NAME, 1)
s = s.replace('A902="F27_003"', 'A902="%s"' % NAME, 1)
s = re.sub(r'P18011="[^"]*"', 'P18011="' + ml('接线表&#10;A3 横向&#10;1 栏&#10;37 行', 'Wiring list (JL)&#10;DIN A3 Landscape&#10;1 Column&#10;37 Rows') + '"', s, count=1)
s = s.replace('P13004="2"', 'P13004="1"', 1).replace('P13006="204"', 'P13006="396"', 1)

# remove column-2 elements and the from/to arrow decoration (O26/O44/O32)
for m in list(re.finditer(r'<O(26|44|32)\b[^>]*\bA1="(\d+/\d+)"', s)):
    pass
ids = re.findall(r'<O(?:44|32)' + ATTR + r'\bA1="([^"]+)"', s)
for i in ids: delete(i)
for i in ('30/213377', '30/213378', '30/213380', '89/213379'): pass   # kept: reused as headers / deleted below
delete('89/213379')

# title
sub_el('30/213318', lambda t: setattr_open(t, 'A511', ml('接线表', 'Wiring list')))
# outer frame
sub_el('89/213319', lambda t: setattr_open(t, 'A1652', '408/272'))

# headers: centre x (A501), width
def header(eid, zh, en, x, w):
    def f(t):
        t = setattr_open(t, 'A511', ml(zh, en)); t = setattr_open(t, 'A501', '%s/265' % x); t = setchild(t, 'A967', str(w)); return t
    sub_el(eid, f)
header('30/213320', '线号', 'Wire No.', 22, 18)
header('30/213315', '连接点Ⅰ', 'Point I', 62, 56)
header('30/213316', '连接点Ⅱ', 'Point II', 122, 56)
header('30/213377', '导线电缆型号及规格', 'Wire type and specification', 226, 140)
header('30/213378', '长度 m', 'Length m', 312, 22)
header('30/213380', '备注', 'Remark', 366, 80)

# lines
def setx(t, x0, x1=None):
    x1 = x0 if x1 is None else x1
    t = re.sub(r'A531="[^/"]*/', 'A531="%s/' % x0, t); t = re.sub(r'A532="[^/"]*/', 'A532="%s/' % x1, t); return t
# verticals (36..272)
for eid, x in (('31/213279', 32), ('31/213278', 92), ('31/213280', 152), ('31/213340', 300), ('31/213341', 324)):
    sub_el(eid, lambda t, x=x: setx(t, x))
delete('31/213342')
# horizontals: left ones extended to 408, right ones removed
for m in list(re.finditer(r'<O31\b[^>]*\bA1="(31/\d+)"[^>]*A531="([^/"]*)/([^"]*)"[^>]*A532="([^/"]*)/([^"]*)"', s)):
    eid, x0, y0, x1, y1 = m.groups()
    if y0 == y1:                      # horizontal
        if float(x0) >= 216: delete(eid)
        else: sub_el(eid, lambda t: setx(t, 12, 408))

# fields
def field(eid, prop, grp, x, fmtstr=None, y=255):
    def f(t):
        t = setattr_open(t, 'A941', str(prop)); t = setattr_open(t, 'A943', str(grp)); t = setattr_open(t, 'A501', '%s/%s' % (x, y))
        if fmtstr is not None: t = setattr_open(t, 'A950', fmtstr)
        return t
    sub_el(eid, f)
field('52/213399', 13063, 20141, 14)                                           # 线号
field('52/213400', 0, 0, 34, fmt(20031, 20008) + ':' + fmt(20031, 20077))     # 连接点Ⅰ  tag:pin
field('52/213402', 0, 0, 94, fmt(20030, 20008) + ':' + fmt(20030, 20077))     # 连接点Ⅱ
delete('52/213403')                                              # diagnostics removed
field('52/213401', 31002, 20000, 190)                                          # cross-section (empty for now)
field('52/213406', 31004, 20000, 156)                                          # colour (left aligned)
field('52/213404', 31003, 20000, 302)                                          # length
delete('52/213405')

open(DST, 'w', encoding='utf-8', newline='').write(s)
xml.dom.minidom.parseString(s.encode('utf-8'))
print('written', DST, len(s))
