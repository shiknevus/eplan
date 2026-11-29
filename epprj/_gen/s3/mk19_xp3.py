# p19 step 3: add XP01 (power) + XP02/XP03/XP3/XP4 (对外接口) with BPs; clear definition text on ALL pins (names live on BPs only).
L = ["PAGE|=A01+B03/19"]
P = "=A01+B03-AP3"
for h in range(7895, 7921):
    L.append(f"FT|28/17/{h}/0|")
PW = ("15V1", "+15V1")
# (conn, side, caption, caption_y, first_pin_y, lb_y0, lb_y1, [(bp name, visible)])
def ext(p, sig):
    return [(f"{p}口0V", f"{p}口0V"), (sig, sig), (f"{p}口15V", f"{p}口+15V"), (f"{p}口负15V", f"{p}口-15V")]
CONN = [
 ("XP01", "L", "XP01 MCV3.81-1.5/5P 供电", 268, 262, 234, 273,
   [("15V1", "+15V1"), ("0V-PLC", "0V-PLC"), ("负15V1", "-15V1"), ("5V1", "+5V1"), ("24V-PLC", "24V-PLC")]),
 ("XP02", "L", "XP02 4*3.81弯座 对外接口", 224, 218, 196, 230, ext("正栅流", "正栅流(级IN)")),
 ("XP03", "L", "XP03 4*3.81弯座 对外接口", 186, 180, 158, 192, ext("负栅流", "负栅流(IN)")),
 ("XP3",  "R", "XP3 4*3.81弯座 对外接口", 267, 261, 239, 273, ext("帘栅流", "帘栅流(IN)")),
 ("XP4",  "R", "XP4 4*3.81弯座 对外接口", 229, 223, 201, 235, ext("阳流", "阳流(IN)")),
]
for conn, side, cap, cy, y0, ly0, ly1, bps in CONN:
    for k, (bn, bv) in enumerate(bps):
        y = y0 - 6 * k
        if side == "L":
            L.append(f"PL|SPECIAL|DCP|1|148|{y}|{P}-{conn}:{k+1}")
            L.append(f"PLC|InterruptionPoint|SPECIAL|BP|2|104|{y}|=A01-{bn}|{bv}")
        else:
            L.append(f"PL|SPECIAL|DCP|3|272|{y}|{P}-{conn}:{k+1}")
            L.append(f"PLC|InterruptionPoint|SPECIAL|BP|0|316|{y}|=A01-{bn}|{bv}")
    if side == "L":
        L.append(f"LB|145|{ly0}|195|{ly1}")
        L.append(f"TX|148|{cy}|2.5|{cap}")
    else:
        L.append(f"LB|225|{ly0}|275|{ly1}")
        L.append(f"TX|228|{cy}|2.5|{cap}")
L.append("BPFIX|左,90°")
L.append("DCPFMTALL|28/17/7895/0")
open(r"D:\work\epprj\_gen\s2\ops_p19.txt", "w", encoding="utf8").write("\n".join(L) + "\n")
print(len(L))
