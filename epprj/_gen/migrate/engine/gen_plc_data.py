"""Label definitions for the PLC pages (shared by fix_dups.py)."""
BELOW_SRC = "56/30/31865/0"
ABOVE_SRC = "56/30/31998/0"
SETTEXT_HANDLES = {"56/30/%d/0" % h for h in range(31998, 32018)}


def units(s):
    return sum(0.55 if ord(c) < 128 else 1.0 for c in s)


def below(px, text, page, dy=0.0):
    L = 4.0 * units(text)
    return {"op": "cloneText", "page": page, "src": BELOW_SRC, "text": text,
            "x": round(px - 4 - (0.5 * L - 9), 1), "y": round(80 - 0.866 * L + dy, 1)}


def above(px, text, page):
    return {"op": "cloneText", "page": page, "src": ABOVE_SRC, "text": text, "x": px, "y": 263}


def labels():
    out = []
    for i in range(8):
        out.append(("=A01+B02/20", "below", 40 + 10 * i, "备份%dP" % (i + 1)))
    out.append(("=A01+B02/23", "above", 204, "发射机就绪"))
    out.append(("=A01+B02/23", "above", 300, "电压降p"))
    for i, t in enumerate(["灯丝电压", "灯丝电流", "栅压", "栅流", "负栅流", "阳压", "阳流", "帘栅压"]):
        out.append(("=A01+B02/25", "below", 40 + 10 * i, t))
    out.append(("=A01+B02/26", "below", 40, "帘栅流"))
    out.append(("=A01+B02/28", "above", 129, "驱阳压设置SMA"))
    out.append(("=A01+B02/28", "above", 149, "备份设置SMA"))
    return out
