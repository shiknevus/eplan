"""Write ops.json for one page. Usage: run.py <page> <ops-json-file-or-inline> [readBack]"""
import json, sys
SCR = r"C:\Users\szzhang\AppData\Local\Temp\eplan_mcp_scratch"
PRJ = SCR + r"\ZB26_try.elk"


def write(page, ops, read_back=False, stop=True, path=r"D:\work\tmp_migrate\engine\ops.json"):
    req = {"project": PRJ, "scratchRoot": SCR, "write": True, "page": page,
           "stopOnError": stop, "readBack": read_back, "ops": ops}
    with open(path, "w", encoding="utf-8") as f:
        json.dump(req, f, ensure_ascii=False)


if __name__ == "__main__":
    page = sys.argv[1]
    arg = sys.argv[2]
    ops = json.load(open(arg, encoding="utf-8")) if arg.endswith(".json") else json.loads(arg)
    write(page, ops, len(sys.argv) > 3)
    print("ops:", len(ops))
