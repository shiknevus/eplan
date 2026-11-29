L = ["PAGE|=A01+B03/20", "VNMARK"]
for t in ("+", "-", "入", "出"):
    L.append(f"RMTXTEQ|{t}")
open("D:/work/epprj/_gen/s2/ops.txt", "w", encoding="utf8").write("\n".join(L) + "\n")
