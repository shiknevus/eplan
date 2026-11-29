L = ["PAGE|=A01+B03/20", "RMTXTEQ|入", "RMTXTEQ|出"]
for y0 in (271, 217, 163, 109):
    for k in range(8):
        y = y0 - 6 * k
        L.append(f"TX|233.3|{y-1.4}|2.5|{'入' if k % 2 == 0 else '出'}")
open("D:/work/epprj/_gen/s2/ops.txt", "w", encoding="utf8").write("\n".join(L) + "\n")
print(len(L))
