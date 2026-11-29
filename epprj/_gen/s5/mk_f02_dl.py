# Build F02_DLn (DL 元件表) from the MX generator: reuse its output text, then re-lay columns.
import re
src = open(r'D:\work\epprj\_gen\s4\mk_f02_mx.py', encoding='utf-8').read()
NAME = 'F02_DL4'
src = src.replace('F02_MX7', NAME)
src = src.replace('s4\F02_DL2.f02', 's5\F02_DL2.f02')
head, tail = src.split("open(DST, 'w'")
extra = r'''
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
'''
src2 = head + extra + "open(DST, 'w'" + tail
open(r'D:\work\epprj\_gen\s5\_run_dl.py', 'w', encoding='utf-8').write(src2)
