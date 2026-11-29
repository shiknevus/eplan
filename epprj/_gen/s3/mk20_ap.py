# p20 DI board: XS0n -> AP0n, pin marks (+/- left, 入/出 right). Re-runnable only once (renames).
L = ["PAGE|=A01+B03/20", "XSAP|XS|AP"]
for n in range(1, 9):
    L.append(f"TXREPL|XS0{n} |AP0{n} ")
H = 2.5
blocks_left = {1: 271, 2: 217, 3: 163, 4: 109}
for b, y0 in blocks_left.items():
    for k in range(8):
        y = y0 - 6 * k
        L.append(f"TX|163|{y-1.2}|{H}|{'+' if k % 2 == 0 else '-'}")
        L.append(f"TX|236.5|{y-1.2}|{H}|{'入' if k % 2 == 0 else '出'}")
open("D:/work/epprj/_gen/s2/ops.txt", "w", encoding="utf8").write("\n".join(L) + "\n")
print(len(L))
