"""배치 규칙(README 의 '배치 규칙')의 기준 구현.

app 과 handler 의 구현과 따로, 규격 문서만 보고 만든다.
실행하면 fixtures/arrange.json 을 다시 만든다: python3 -I protocol/tools/arrange.py
"""
import copy
import json
import pathlib


def overlaps(a, b):
    return a["x"] < b["x"] + b["w"] and b["x"] < a["x"] + a["w"] and a["y"] < b["y"] + b["h"] and b["y"] < a["y"] + a["h"]


def inside(k, columns, rows):
    return k["x"] >= 0 and k["y"] >= 0 and k["x"] + k["w"] <= columns and k["y"] + k["h"] <= rows


def reading(k):
    return (k["y"], k["x"])


def first_free(keys, columns, rows, w, h):
    """첫 빈자리"""
    for y in range(rows - h + 1):
        for x in range(columns - w + 1):
            r = {"x": x, "y": y, "w": w, "h": h}
            if not any(overlaps(r, k) for k in keys):
                return x, y
    return None


def put_from(pages, columns, rows, page, key):
    """쪽 page 부터 첫 빈자리에 넣는다. 끝까지 없으면 빈 쪽을 만든다."""
    p = page
    while True:
        if p == len(pages):
            pages.append([])
        spot = first_free(pages[p], columns, rows, key["w"], key["h"])
        if spot:
            pages[p].append(dict(key, x=spot[0], y=spot[1]))
            return p
        p += 1


def spill(pages, columns, rows, page, keys):
    """넘기기"""
    for k in keys:
        put_from(pages, columns, rows, page + 1, dict(k, w=min(k["w"], columns), h=min(k["h"], rows)))


def clamp(v, lo, hi):
    return max(lo, min(hi, v))


def place(pages, columns, rows, page, m, vacated=None, resize=False):
    """놓기. 넘긴 키 수를 돌려준다."""
    m = dict(m)
    if resize:
        m["w"] = clamp(m["w"], 1, columns - m["x"])
        m["h"] = clamp(m["h"], 1, rows - m["y"])
    else:
        m["w"] = clamp(m["w"], 1, columns)
        m["h"] = clamp(m["h"], 1, rows)
        m["x"] = clamp(m["x"], 0, columns - m["w"])
        m["y"] = clamp(m["y"], 0, rows - m["h"])
    others = [k for k in pages[page] if k["id"] != m["id"]]
    line = sorted([k for k in others if overlaps(k, m)], key=reading)
    fixed = [k for k in others if not overlaps(k, m)] + [m]
    over = []
    for d in line:
        best = None
        for y in range(rows - d["h"] + 1):
            for x in range(columns - d["w"] + 1):
                r = dict(d, x=x, y=y)
                if any(overlaps(r, f) for f in fixed):
                    continue
                score = (
                    (x - d["x"]) ** 2 + (y - d["y"]) ** 2,
                    0 if vacated is not None and overlaps(r, vacated) else 1,
                    y,
                    x,
                )
                if best is None or score < best[0]:
                    best = (score, r)
        if best:
            fixed.append(best[1])
        else:
            over.append(d)
    pages[page] = fixed
    spill(pages, columns, rows, page, over)
    return len(over)


def find(pages, key_id):
    for p, keys in enumerate(pages):
        for k in keys:
            if k["id"] == key_id:
                return p, k
    raise KeyError(key_id)


def refit(pages, columns, rows, keep):
    """다시 놓기. 넘긴 키 수를 돌려준다."""
    left_over = []
    result = []
    for p, keys in enumerate(pages):
        kept = [k for k in keys if keep and inside(k, columns, rows)]
        rest = [dict(k, w=min(k["w"], columns), h=min(k["h"], rows)) for k in keys if not (keep and inside(k, columns, rows))]

        def attempt(order):
            placed, left = list(kept), []
            for k in order:
                spot = first_free(placed, columns, rows, k["w"], k["h"])
                if spot:
                    placed.append(dict(k, x=spot[0], y=spot[1]))
                else:
                    left.append(k)
            return placed, left

        placed, left = attempt(sorted(rest, key=reading))
        if left:
            big = attempt(sorted(rest, key=lambda k: (-k["w"] * k["h"], k["y"], k["x"])))
            if len(big[1]) < len(left):
                placed, left = big
        result.append(placed)
        left_over += [(p, k) for k in left]
    pages[:] = result
    for p, k in left_over:
        spill(pages, columns, rows, p, [k])
    return len(left_over)


def apply(case):
    """경우 하나를 실행해 결과(expect)를 만든다."""
    pages = copy.deepcopy(case["pages"])
    columns, rows = case["columns"], case["rows"]
    (name, a), = case["op"].items()
    over = 0
    if name == "move":
        p0, k = find(pages, a["id"])
        if p0 != a["page"]:
            pages[p0] = [x for x in pages[p0] if x["id"] != a["id"]]
        vacated = dict(k) if p0 == a["page"] else None
        over = place(pages, columns, rows, a["page"], dict(k, x=a["x"], y=a["y"]), vacated)
    elif name == "resize":
        p, k = find(pages, a["id"])
        over = place(pages, columns, rows, p, dict(k, w=a["w"], h=a["h"]), resize=True)
    elif name == "add":
        over = place(pages, columns, rows, a["page"], a["key"])
    elif name == "add_first":
        put_from(pages, columns, rows, a["page"], dict(a["key"], x=0, y=0))
    elif name == "send":
        p0, k = find(pages, a["id"])
        pages[p0] = [x for x in pages[p0] if x["id"] != a["id"]]
        put_from(pages, columns, rows, a["page"], k)
    elif name == "refit":
        columns, rows = a["columns"], a["rows"]
        over = refit(pages, columns, rows, a["keep"])
    else:
        raise ValueError(name)
    return {"columns": columns, "rows": rows, "pages": canonical(pages), "overflow": over}


def canonical(pages):
    return [[{f: k[f] for f in ("id", "x", "y", "w", "h")} for k in sorted(keys, key=reading)] for keys in pages]


def k(key_id, x, y, w=1, h=1):
    return {"id": key_id, "x": x, "y": y, "w": w, "h": h}


# 처음 상태: 3×5, 1×1 키 아홉 개와 2×2 음악 위젯, 빈칸 두 개 (2,3) (2,4)
START = [
    k("vdown", 0, 0), k("vol", 1, 0), k("vup", 2, 0),
    k("mic", 0, 1), k("cpu", 1, 1), k("mem", 2, 1),
    k("safari", 0, 2), k("finder", 1, 2), k("settings", 2, 2),
    k("music", 0, 3, 2, 2),
]
FULL = START + [k("notes", 2, 3), k("term", 2, 4)]


def cases():
    c = []

    def add(name, op, pages, columns=3, rows=5):
        c.append({"name": name, "columns": columns, "rows": rows, "pages": canonical(pages), "op": op})

    add("옆 키 위로 옮기면 맞바꾼 것처럼 된다", {"move": {"id": "safari", "page": 0, "x": 1, "y": 2}}, [START])
    add("1×1 을 큰 키 위에 놓으면 큰 키가 옆으로 비킨다", {"move": {"id": "cpu", "page": 0, "x": 0, "y": 3}}, [START])
    add("큰 키를 옮기면 겹친 키들이 떠난 자리로 간다", {"move": {"id": "music", "page": 0, "x": 0, "y": 1}}, [START])
    add("크기를 키우면 겹친 키가 가장 가까운 빈칸으로 간다", {"resize": {"id": "vol", "w": 2, "h": 1}}, [START])
    add("크기는 오른쪽·아래 끝까지만 커진다", {"resize": {"id": "mic", "w": 5, "h": 1}}, [START])
    add("칸 밖으로 놓으면 칸 안으로 들인다", {"move": {"id": "finder", "page": 0, "x": 5, "y": -2}}, [START])
    add("자리가 없는 키는 새 쪽으로 넘긴다", {"move": {"id": "cpu", "page": 0, "x": 0, "y": 3}}, [FULL])
    add("넘친 키는 다음 쪽의 첫 빈자리로 간다", {"move": {"id": "cpu", "page": 0, "x": 0, "y": 3}}, [FULL, [k("figma", 0, 0)]])
    add("거리가 같으면 옮긴 키가 떠난 자리로 간다", {"move": {"id": "a", "page": 0, "x": 1, "y": 1}}, [[k("a", 0, 1), k("b", 1, 1)]], 3, 3)
    add("거리가 같고 떠난 자리도 아니면 읽는 순서로 앞선 곳", {"add": {"page": 0, "key": k("n", 1, 1)}}, [[k("b", 1, 1)]], 3, 3)
    add("새 키를 놓으면 겹친 키만 비킨다", {"add": {"page": 0, "key": k("new", 0, 0)}}, [START])
    # mic 가 떠난 (0,1) 을 잘못 쓰면 figma 가 (0,1) 로 간다. 맞으면 읽는 순서로 (1,0).
    add("다른 쪽으로 옮기면 떠난 자리 기준은 쓰지 않는다", {"move": {"id": "mic", "page": 1, "x": 1, "y": 1}}, [START, [k("figma", 1, 1)]])
    add("넘친 키가 여럿이면 줄 순서대로 넘긴다", {"resize": {"id": "mic", "w": 3, "h": 1}}, [FULL])
    add("빈칸에 바로 넣기: 이 쪽에 자리가 없으면 다음 쪽", {"add_first": {"page": 0, "key": {"id": "wide", "w": 2, "h": 2}}}, [START, [k("figma", 0, 0)]])
    add("빈칸에 바로 넣기: 끝까지 없으면 새 쪽", {"add_first": {"page": 0, "key": {"id": "one", "w": 1, "h": 1}}}, [FULL])
    add("다른 쪽으로 보내기", {"send": {"id": "safari", "page": 1}}, [START, [k("figma", 0, 0)]])
    add("가로로 돌리면 큰 키부터 다시 놓아 넘치지 않게 한다", {"refit": {"columns": 5, "rows": 3, "keep": False}}, [START])
    rotated = apply(c[-1])["pages"]
    add("세로로 되돌려도 원래 배치로 돌아오지는 않는다", {"refit": {"columns": 3, "rows": 5, "keep": False}}, rotated, 5, 3)
    add("칸을 줄이면 들어가는 키는 그대로, 나머지는 다음 쪽 빈자리로", {"refit": {"columns": 2, "rows": 5, "keep": True}}, [START, [k("figma", 0, 0), k("notion", 1, 0)]])
    add("칸을 늘리면 아무것도 움직이지 않는다", {"refit": {"columns": 4, "rows": 6, "keep": True}}, [START])
    add("칸보다 큰 키는 칸에 맞게 줄인다", {"refit": {"columns": 2, "rows": 5, "keep": True}}, [[k("bar", 0, 0, 3, 1), k("a", 0, 1), k("b", 1, 1)]])
    for case in c:
        case["expect"] = apply(case)
    return c


def check(c):
    """결과가 규칙의 불변식을 지키는지: 키를 잃지 않고, 칸 안에 있고, 겹치지 않는다."""
    for case in c:
        e = case["expect"]
        before = {x["id"] for p in case["pages"] for x in p}
        op = case["op"]
        if "add" in op or "add_first" in op:
            before.add((op.get("add") or op.get("add_first"))["key"]["id"])
        after = [x["id"] for p in e["pages"] for x in p]
        assert sorted(after) == sorted(before), case["name"]
        for p in e["pages"]:
            for i, a in enumerate(p):
                assert inside(a, e["columns"], e["rows"]), (case["name"], a)
                assert not any(overlaps(a, b) for b in p[i + 1:]), (case["name"], a)


if __name__ == "__main__":
    all_cases = cases()
    check(all_cases)
    out = pathlib.Path(__file__).resolve().parent.parent / "fixtures" / "arrange.json"
    out.write_text(json.dumps({"cases": all_cases}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for case in all_cases:
        print(f"{case['expect']['overflow']}  {case['name']}")
    print(f"{len(all_cases)}개 → {out}")
