"""Project form F05_ZB_A3 = copy of EPLAN F05_004 (device connection diagram table, made for embedded reports)
fitted to the A3 frame ZB_GB_A3_004_H: 3 columns side by side (one device starts a new column), 33 rows per column
(rows end above the title block at y~35), x coordinates scaled 0.96 so 3 x 136 mm fit inside the 410 mm border."""
import re, io, sys
SRC = r'D:\Users\Public\EPLAN\Data\Forms\Company name\F05_004.f05'
NAME = sys.argv[1] if len(sys.argv) > 1 else 'F05_ZB_A3'
OUT = sys.argv[2] if len(sys.argv) > 2 else r'D:\work\epprj\_gen\s8\forms\%s.f05' % NAME
F = 0.96
s = io.open(SRC, encoding='utf-8').read()
def sx(m):
    x = float(m.group(2)); x = 6 + (x - 6) * F
    return '%s="%s/%s"' % (m.group(1), ('%.2f' % x).rstrip('0').rstrip('.'), m.group(3))
s, n = re.subn(r'\b(A1651|A1652|A501|A531|A532)="(-?[\d.]+)/(-?[\d.]+)"', sx, s)
s = s.replace('Name="F05_004"', 'Name="%s"' % NAME, 1).replace('A902="F05_004"', 'A902="%s"' % NAME, 1)
p11 = re.search(r'<P11 [^>]*/>', s).group(0); q = p11
def setp(q, k, v):
    return re.sub(r' %s="[^"]*"' % k, ' %s="%s"' % (k, v), q) if (' %s="' % k) in q else q.replace('<P11 ', '<P11 %s="%s" ' % (k, v), 1)
for k, v in (('P13004', '3'), ('P13005', '33'), ('P13006', '136'), ('P13083', '1'), ('P13110', '1'), ('P13103', '1')):
    q = setp(q, k, v)
q = re.sub(r'zh_CN@[^;]*;', 'zh_CN@设备连接图&#10;A3 横向 ZB_GB_A3_004_H&#10;3 列&#10;33 行;', q)
s = s.replace(p11, q)
io.open(OUT, 'w', encoding='utf-8').write(s)
print('coords scaled', n, '->', OUT)
print(re.search(r'<P11 [^>]*/>', s).group(0)[:400])
