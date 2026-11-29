"""Generate build_ops.txt (pages =A01+B03/45, /46: field interface XT01-XT08 per PDF ZB3.624.XXXDLY011)
and ops_limits.txt (drive-page limit terminals -> secondary XT04/XT05 terminals).
Each row: (pdf text, internal BP name or None, note)."""
P = '+24V2'; Z = '0V2'
XT = {
 'XT01': [('固态供电反馈','固态供电反馈'),('灯丝供电反馈','灯丝供电反馈'),('栅极供电反馈','栅极供电反馈'),('帘栅供电反馈','帘栅供电反馈'),
          ('灯丝风冷反馈','灯丝风冷反馈'),('腔体风冷反馈','腔体风冷反馈'),('气泵控制反馈','气泵控制反馈'),('相序检测NO','相序检测NO'),('24V2',P),('24V2',P)],
 'XT02': [('固态供电控制','固态供电控制'),('灯丝供电控制','灯丝供电控制'),('栅极供电控制','栅极供电控制'),('帘栅供电控制','帘栅供电控制'),
          ('灯丝风冷控制','灯丝风冷控制'),('腔体风冷控制','腔体风冷控制'),('气泵控制','气泵控制'),('0V2',Z),('0V2',Z),('0V2',Z)],
 'XT03': [('备份IN%d' % i, '备份%d' % i) for i in range(1, 9)] + [('+24V2', P)] * 5,
 'XT04': [('+24V2',P),('M1-上限位节点-NC','@-A9 X8:3'),('M1-下限位节点-NC','@-A9 X8:4'),('+24V2',P),('M2-上限位节点-NC','@-A10 X8:3'),('M2-下限位节点-NC','@-A10 X8:4'),
          ('+24V2',P),('M3-上限位节点-NC','@-A11 X8:3'),('M3-下限位节点-NC','@-A11 X8:4'),('+24V2',P),('灯丝风冷','灯丝风冷'),('+24V2',P),('腔体风冷','腔体风冷'),
          ('+24V2',P),('M4-上限位节点-NC','@-A12 X8:3'),('M4-下限位节点-NC','@-A12 X8:4')],
 'XT05': [('+24V1','24V1'),('M5-上限位节点-NC','@-A13 X8:3'),('M5-下限位节点-NC','@-A13 X8:4'),('+24V2',P),('接地棒节点','接地棒节点')],
 'XT06': [('充放气控制','充放气控制'),('+24V2',P),('0V2',Z),('允许调谐反馈','允许调谐反馈')],
 'XT07': [('风水正常','风水正常'),('灯丝开机','灯丝开机'),('0V2',Z),('灯丝到位','灯丝到位'),('灯丝故障','灯丝故障'),('+24V2',P),
          ('灯丝风水连锁',None),('机保断开状态反馈','机保断开状态反馈'),('机保闭合状态反馈','机保闭合状态反馈'),('+24V2',P)],
 'XT08': [('帘栅水节点','帘栅水节点'),('灯丝水节点','灯丝水节点'),('阳极水节点','阳极水节点'),('固态水节点','固态水节点'),('水负载节点','水负载节点'),('水节点预留','水节点预留')] + [('+24V2', P)] * 6,
}
COLS = [72, 196, 320]
PITCH = 8
# page -> columns (x, first row y, strips). Column 0 rows have y%8==0, column 1 rows y%8==4:
# EPLAN auto-connects facing connection points on the same y across the whole page (an interruption
# point has points on BOTH sides), so two columns must never share a row height.
LAYOUT = {
 '=A01+B03/45': [(100, 256, ['XT01', 'XT02']), (300, 252, ['XT03', 'XT05'])],
 '=A01+B03/46': [(100, 256, ['XT04', 'XT06']), (300, 252, ['XT07', 'XT08'])],
}
ops = []
rows_y = {}
for page, cols in LAYOUT.items():
    ops += ['PAGE|' + page, 'CLEAR']
    ops.append('TX|28|284|5|对外接口端子（按原理图 ZB3.624.XXXDLY011 XT01~XT08）' if page.endswith('45') else 'TX|28|284|5|对外接口端子（续）')
    for ci, (xt, y, strips) in enumerate(cols):
        for strip in strips:
            ops.append('TX|%d|%d|3.5|对外接口 %s' % (xt - 44, y + 10, strip))
            for i, (txt, bp) in enumerate(XT[strip]):
                assert y > 44 and y % 8 == (0 if ci == 0 else 4)
                rows_y.setdefault((page, y), []).append(ci)
                ops.append('LN|%d|%d|%d|%d|0.25' % (xt - 46, y, xt - 2, y))
                ops.append('TX|%d|%d|2.5|%s' % (xt - 44, y + 1, txt))
                ops.append('TERM|%d|%d|+B03-%s:%d' % (xt, y, strip, i + 1))
                if bp and bp.startswith('@'):
                    ops.append('TX|%d|%d|2.5|→ %s' % (xt + 6, y + 1, bp[1:]))
                elif bp:
                    ops.append('BP|%d|%d|%s' % (xt + 20, y, bp))
                y -= PITCH
            y -= 24
assert all(len(v) == 1 for v in rows_y.values()), 'two columns share a row'
open(r'D:\work\epprj\_gen\s8\build_ops.txt', 'w', encoding='utf-8').write('\n'.join(ops) + '\n')
lim = [('167/17/1345/0', '+B03-XT04:2'), ('167/17/1346/0', '+B03-XT04:3'), ('167/17/6330/0', '+B03-XT04:5'), ('167/17/6331/0', '+B03-XT04:6'),
       ('167/17/6391/0', '+B03-XT04:8'), ('167/17/6392/0', '+B03-XT04:9'), ('167/17/1373/0', '+B03-XT04:15'), ('167/17/1374/0', '+B03-XT04:16'),
       ('167/17/6452/0', '+B03-XT05:2'), ('167/17/6453/0', '+B03-XT05:3')]
lo = []
for h, n in lim:
    lo += ['NAME|%s|%s' % (h, n), 'MAIN|%s|0' % h, 'READ|%s' % h]
open(r'D:\work\epprj\_gen\s8\ops_limits.txt', 'w', encoding='utf-8').write('\n'.join(lo) + '\n')
print(len(ops), sum(len(v) for v in XT.values()), 'terminals')
