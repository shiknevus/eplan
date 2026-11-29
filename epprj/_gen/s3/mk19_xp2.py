# p19 rebuild v2: fresh DCP pins (no leftover pin numbers), BPs, idempotent. Uses ops_p19.txt / interp_p19.cs (own files).
import re
src = open("mk19_xp.py", encoding="utf8").read()
ns = {}
exec(src.split("L = [")[0], ns)
RIGHT, LEFT, P = ns["RIGHT"], ns["LEFT"], ns["P"]
L = ["PAGE|=A01+B03/19", "RMTYPE|InterruptionPoint", "MV|28/17/6497/0|200|220"]
for h in range(6498, 6523):
    L.append(f"RM|28/17/{h}/0")
for side, rows in (("R", RIGHT), ("L", LEFT)):
    for h, xp, txt, bpn, y in rows:
        if side == "R":
            L.append(f"PL|SPECIAL|DCP|3|272|{y}|{P}-{xp}|{txt}")
            L.append(f"PLC|InterruptionPoint|SPECIAL|BP|0|316|{y}|=A01-{bpn}|{bpn}")
        else:
            L.append(f"PL|SPECIAL|DCP|1|148|{y}|{P}-{xp}|{txt}")
            L.append(f"PLC|InterruptionPoint|SPECIAL|BP|2|104|{y}|=A01-{bpn}|{bpn}")
L.append("BPFIX|左,90°")
L.append("DCPFMTALL|28/17/6497/0|FTBP")
L.append("RM|28/17/6497/0")
open(r"D:\work\epprj\_gen\s2\ops_p19.txt", "w", encoding="utf8").write("\n".join(L) + "\n")
print(len(L))
