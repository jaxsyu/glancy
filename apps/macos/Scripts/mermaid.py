"""Exercise only isolated GlancyBench windows and self-authored fences."""
import json
import math
import os
import re
import shutil
import signal
import subprocess
import time
import xml.etree.ElementTree as ET
from collections import Counter

from bench import ROOT, MD, now
from syntax import fence
from decorations import Frame, near

NAME = "Mermaid 综合测试.md"
FLOW = """flowchart TD
    A[打开 Markdown 文件] --> B{是否修改内容?}
    B -->|否| C[保持 Clean]
    B -->|是| D[标记 Dirty]
    D --> E[保存文件]
    E --> C
"""
SEQUENCE = """sequenceDiagram
    participant U as User
    participant E as Editor
    participant F as File System
    U->>E: 打开 Markdown
    E->>F: 读取文件
    F-->>E: 返回原始内容
    E-->>U: 渲染文档
    U->>E: 编辑内容
    E-->>U: 显示 Dirty
"""
BRANCH = """graph RL
    subgraph 检查
        A["第一行 🌙<br/>第二行，Hello！"] --> B{检查通过？}
    end
    B -->|是| C[完成]
    B -.->|否| A
"""
LOOP = """sequenceDiagram
    participant A as 读者
    participant B as 阅读器
    Note over A,B: 本地阅读
    loop 最多三次
        A->>B: 打开
        alt 成功
            B-->>A: 阅读
        else 失败
            B-->>A: 重试
        end
    end
"""
TABS = 'graph BT\n\tA[准备] --> B[阅读]\n\n\tB --> C[归档]\n'
CASES = [
    ("8.1 流程图", FLOW), ("8.2 时序图", SEQUENCE),
    ("8.3 子图与回路", BRANCH), ("8.4 条件与循环", LOOP), ("8.5 缩进与空行", TABS),
    ("8.6 横向长图", "flowchart LR\n" + " --> ".join(f"N{i}[环节 {i}]" for i in range(17))),
    ("8.7 纵向长图", "graph TB\n" + " --> ".join(f"M{i}[站点 {i}]" for i in range(14))),
    ("8.8 语法错误", "flowchart TD\n  A -->"),
    ("8.9 暂未支持", "journey\n    title 阅读\n    section 借阅\n    选书: 5: 读者"),
    ("8.10 禁止外部资源", 'graph LR\n A@{ img: "file:///no-image.png" } --> B'),
    ("8.11 节点超限", "graph TD\n" + " --> ".join(f"X{i}" for i in range(97))),
    ("8.12 继续阅读", "graph LR\n  Start --> End"),
]


def sample():
    text = "".join("## " + heading + "\n\n" + fence("MeRmAiD" if i == 2 else "mermaid", body)
                   for i, (heading, body) in enumerate(CASES))
    text += "## 8.13 混排与复用\n\n开始核对\n\n|编号|类型|\n|---|---|\n|01|流程图|\n\n"
    text += fence("swift", 'let title = "Hello"') + fence("mermaid", TABS) * 2 + "核对结束\n\n"
    return text + "## 8.14 连续图表\n\n" + "".join(fence("mermaid", f"graph LR\nA[步骤 {i}] --> B[完成]")
                                              for i in range(1, 15))


# One ordinary and one more involved fixture per type, plus a stand-alone line.
GALLERY = {
    "flow": 0, "sequence": 1, "state": 4, "class": 7, "er": 9, "git": 11,
    "pie": 13, "mindmap": 15, "gantt": 17, "timeline": 19, "xy": 22,
}


def scenes(d):
    text = (d.data / NAME).read_text()
    return re.findall(
        r"^## ([^\n]+)\n\n[^\n]+\n\n```mermaid\n(.*?)^```$", text, re.M | re.S)


def wait_diagram(d, name, index):
    end = time.monotonic() + 5
    while True:
        state = d.send("diagram", name, f"{index}:")
        if state.get("source") or (state.get("chart") and state["painted"] > 0):
            return state
        if time.monotonic() > end:
            raise AssertionError(state)
        time.sleep(.04)


def mixed_performance(d):
    # Avoid a probe command during the first paint. Use the canvas timestamp,
    # never the time at which the driver manages to read the reply.
    for trial in range(1, 6):
        ready = d.launch(NAME, True, foreground=True)
        time.sleep(.3)
        probe = now()
        state = wait_diagram(d, NAME, 0)
        stamps = [ready["sent"]] + [state[k] for k in ("requested", "returned", "decoded", "firstDraw", "painted")]
        d.check(f"mixed first paint {trial}", state["chart"] and ready["scrollable"] and ready["contrast"] >= 22,
                ready=ready, first=state, probeMs=(now() - probe) / 1e6,
                paintMs=(stamps[-1] - stamps[0]) / 1e6,
                stagesMs=[(b - a) / 1e6 for a, b in zip(stamps, stamps[1:])])
        if trial < 5:
            d.stop()
    d.send("size", NAME, "854x707")
    time.sleep(.35)
    burst = d.send("diagram", NAME, "0:burst")
    d.check("mixed zoom reuses drawing", burst["started"] == state["started"] and burst["scale"] == 100,
            ms=burst["times"], peak=burst["peakFootprint"])
    times = {}
    for action in ("scroll", "resize", "remount"):
        times[action] = d.send("motion", NAME, action)["ms"]
        time.sleep(.25)
    for step in (850, 1200, 1600, 2400, 3000, 3400, -4000, -3400, -6000):
        d.send("mdScroll", NAME, step)
    d.send("top", NAME)
    time.sleep(.45)
    back = wait_diagram(d, NAME, 0)
    d.check("mixed cache after fast return", back["requested"] == state["requested"] and not back["jobs"]
            and back["cache"] <= 8 * 1024 * 1024, back=back, **times)
    d.send("openSample", NAME, MD)
    d.wait("ready")
    old = d.send("close", NAME, "attachments")
    time.sleep(3)
    closed = d.send("state", MD, "attachments")
    child = subprocess.run(["pgrep", "-P", str(d.pid), "-x", "GlancyDiagram"], capture_output=True)
    d.check("mixed close and idle", old["detached"] and closed["detachedBlocks"] and not closed["retained"]
            and child.returncode == 1 and not child.stderr, peak=old["peakFootprint"],
            after=closed["footprint"], retained=closed["retained"])
    d.stop()


def helper_performance(d):
    # Separate process creation + JS initialization (unsupported header, no
    # layout) from each plugin's first layout and an immediate repeat.
    samples = scenes(d)
    for trial in range(1, 6):
        launch = now()
        with subprocess.Popen([d.app / "Contents/Helpers/GlancyDiagram"], cwd=d.tmp, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, text=True) as proc:
            rows = {}
            for key, source in [("init", "journey")] + [(k, samples[i][1]) for k, i in GALLERY.items()]:
                times = []
                for _ in range(1 if key == "init" else 2):
                    start = launch if key == "init" else now()
                    print(json.dumps(source), file=proc.stdin, flush=True)
                    svg = json.loads(proc.stdout.readline())
                    times.append((now() - start) / 1e6)
                rss = int(subprocess.check_output(["ps", "-p", str(proc.pid), "-o", "rss="]))
                rows[key] = dict(ms=times, rssKiB=rss, result="svg" if svg.startswith("<svg") else svg)
            proc.stdin.close()
            d.check(f"signed helper timing {trial}", proc.wait(timeout=4) == 0 and not proc.stderr.read()
                    and rows["init"]["result"] == "unsupported"
                    and all(rows[k]["result"] == "svg" for k in GALLERY), rows=rows)


def render(d, sources, zone="UTC"):
    data = "".join(json.dumps(s) + "\n" for s in sources)
    run = subprocess.run([d.app / "Contents/Helpers/GlancyDiagram"], input=data, text=True, capture_output=True, check=True, timeout=10,
                         cwd=d.tmp, env=dict(os.environ, TZ=zone))
    assert not run.stderr
    return [json.loads(line) for line in run.stdout.splitlines()]


def content(d, cases):
    # Only inspect the known, locally authored fixtures. Separately verify
    # their decoded geometry and colours in the composited windows below.
    drawings = render(d, (s for _, s in cases))
    roots = [ET.fromstring(svg) for svg in drawings]

    def nodes(i, kind):
        return [e for e in roots[i].iter() if kind in e.get("class", "").split()]

    def ids(i, kind):
        return [e.get("data-id") for e in nodes(i, kind)]

    def labels(i, kind):
        return ["".join(e.itertext()) for e in nodes(i, kind)]

    d.check("flow branches", ids(0, "edge") == "L_A_B_0 L_B_C_0 L_B_D_0 L_D_E_0 L_E_C_0".split()
            and labels(0, "edgeLabel") == ["否", "是"])
    d.check("sequence directions", len(nodes(1, "actor-line")) == len(nodes(1, "messageLine0"))
            == len(nodes(1, "messageLine1")) == 3 and len(nodes(1, "arrowhead")) == 6
            and labels(1, "messageText") == [s.split(": ")[1] for s in SEQUENCE.splitlines() if "->" in s])

    # Associate the start of the stroke and the tip of its arrow with the
    # nearest state. Checking only the number of arrows misses reversed edges.
    centers = {e.get("data-id"): tuple(map(float, e.get("transform")[10:-1].split(","))) for e in nodes(4, "node")}

    def endpoint(path):
        p = tuple(map(float, re.match(r"M([\d.]+),([\d.]+)", path.get("d")).groups()))
        return min(centers, key=lambda k: math.dist(centers[k], p))

    edges = [(endpoint(e[0]), endpoint(e[1])) for e in nodes(4, "transition")]
    expected = re.findall(r"(\S+) --> ([^:\s]+)", cases[4][1])
    d.check("architecture state directions and labels", len(edges) == 13
            and edges == [(a.replace("[*]", "root_start"), b.replace("[*]", "root_end")) for a, b in expected]
            and labels(4, "statediagram-state") == "Opening Ready Failed Refreshing Stale".split()
            and labels(4, "edgeLabel") == re.findall(r": (.+)", cases[4][1])
            and nodes(4, "state-start") and nodes(4, "end-state-inner"), edges=edges)
    d.check("compound state alias and note", labels(5, "cluster-label") == ["阅读服务"]
            and labels(5, "statediagram-note") == ["支持 A & B"] and len(nodes(5, "state-start")) == 2)
    d.check("class members and markers", labels(7, "member") == [
        "+String title", "-int pages", "#List<String> tags", "+read(int page) : bool"]
        and len(nodes(7, "divider")) == 12 and len(nodes(7, "extension")) == 2 and nodes(7, "edge-pattern-dashed")
        and nodes(7, "aggregation")[0].get("fill") == "none" and nodes(7, "composition")[0].get("fill") != "none"
        and nodes(7, "dependency") and labels(7, "edgeTerminals") == ["1*"] and labels(7, "edgeLabel") == ["收藏", "借阅"])
    d.check("ER keys and cardinality", labels(9, "attribute-keys") == ["PK", "PK", "FK", "FK"]
            and [e.get("class").split()[1] for e in nodes(9, "marker")] ==
            "onlyOne zeroOrMore onlyOne oneOrMore onlyOne onlyOne zeroOrMore zeroOrMore".split())
    commits = ids(11, "commit-bullet")
    d.check("Git parents and tags", ids(11, "branch-lane") == ["main", "test", "docs"]
            and [e.get("class").split()[1][7:] for e in nodes(11, "commit-bullet")] ==
            "normal highlight reverse normal cherry-pick merge merge".split()
            and ids(11, "arrow") == [commits[a] + ">" + commits[b]
                                     for a, b in [(0, 1), (0, 2), (2, 3), (2, 4), (1, 4), (4, 5), (3, 5), (5, 6), (1, 6)]]
            and labels(11, "tag-label") == ["v1.0", "cherry-pick:测试", "v1.1"]
            and float(nodes(11, "tag-label")[2].get("y")) < float(nodes(11, "tag-label")[1].get("y")))
    d.check("pie shares and legend", labels(13, "slice") == ["40%", "28%", "11%", "16%", "5%"]
            and ids(13, "pieCircle") == ids(13, "legend") and labels(13, "legend")[1] == "日用 & 餐饮 [2100.5]")
    d.check("mindmap hierarchy and wrapping", ids(15, "mindmap-node") ==
            "n:root n:技术 n:a n:b n:文学 n:c n:d n:科学 n:e".split()
            and [len(nodes(15, k)) for k in ("edge-depth-1", "edge-depth-3", "section-0", "section-1", "section-2")]
            == [3, 5, 3, 3, 2] and "旅行笔记北海道与九州的两种风景" in labels(15, "mindmap-node-label"))
    d.check("civil days across DST", all(render(d, [cases[16][1]], z) == [drawings[16]]
                                          for z in ("America/Los_Angeles", "Asia/Shanghai"))
            and [e.get("width") for e in nodes(16, "task")] == ["238", "357"]
            and labels(16, "tick") == [f"03-{i:02d}" for i in range(7, 13)])
    bars = nodes(17, "task")
    d.check("Gantt days and milestone", labels(17, "tick") == [f"01-{i:02d}" for i in range(5, 20)]
            and [(e.get("data-id"), int(e.get("x")), int(e.get("width"))) for e in bars[:-1]] ==
            [("a", 90, 128), ("b", 218, 170), ("c", 388, 212), ("d", 473, 212)]
            and nodes(17, "milestone")[0].get("transform").startswith("rotate(45,600,"))
    d.check("timeline periods, sections and events", ids(19, "timeline-node") ==
            "sec:1 sec:2 per:1 ev:1.1 ev:1.2 per:2 ev:2.1 per:3 ev:3.1 ev:3.2 per:4 ev:4.1".split()
            and labels(19, "section--1") == ["京都", "周一", "抵达车站", "夜游鸭川", "周二", "在清水寺附近的小路散步"]
            and labels(19, "section-0") == ["大阪", "周三", "参观大阪城", "大阪烧", "周四", "回家"])
    d.check("single series", len(nodes(20, "bar-plot-0")[0]) == 3 and not nodes(20, "line-plot-0")
            and nodes(21, "line-plot-0")[0][0].get("d").count("L") == 2 and not nodes(21, "bar-plot-0"))
    # Project known values using the labelled axis. Check both ends of
    # negative bars, not just their absolute heights.
    axis = {e.text: float(e.get("transform").split(",")[1].split(")")[0])
            for e in nodes(22, "left-axis")[0].iter() if e.text}

    def y(n):
        return axis["0"] - (axis["0"] - axis["30"]) * n / 30

    first, second, line, plan = nodes(22, "plot")[0]
    d.check("XY columns", all(float(a.get("x")) + float(a.get("width")) < float(b.get("x"))
                             for a, b in zip(first, second)) and len(first) == len(second) == 4
            and all(abs(float(e.get("y")) - min(y(0), y(n))) < .02
                    and abs(float(e.get("height")) - abs(y(n) - y(0))) < .02
                    for e, n in zip([*first, *second], [5, 14, 12, -3, 10, 20, -5, 15.5])))
    for path, values in [(line[0], [5, 12, 14, 10]), (plan[0], [0, -2.5, 15, 25])]:
        points = re.findall(r"[ML]([\d.]+),([\d.]+)", path.get("d"))
        d.check("XY " + path.get("data-id"), len(points) == 4 and all(
            abs(float(px) - (float(a.get("x")) + float(b.get("x")) + float(b.get("width"))) / 2) < .02
            and abs(float(py) - y(n)) < .02 for (px, py), a, b, n in zip(points, first, second, values)))
    d.check("XY legend", [e.get("data-id") for e in nodes(22, "markers")[0]] == [f"plot:{i}" for i in range(1, 5)]
            and labels(22, "legend") == ["门店订单均值计划"])


def last_heading(d):
    # A cold jump to the last section can initially show *two* preceding
    # placeholders. Both grow while their destination is clamped at EOF.
    d.launch(NAME, True, foreground=True)
    d.send("size", NAME, "920x790")
    time.sleep(.5)
    title = scenes(d)[22][0]
    assert d.send("heading", NAME, title)["index"] > 0
    wait_diagram(d, NAME, 22)
    time.sleep(.2)
    chart = d.send("diagram", NAME, "22:")
    heading = d.send("measure", NAME, title)
    d.check("cold jump to last XY heading", heading["visible"] and chart.get("chart") and chart["visible"],
            headingY=heading["windowY"], state=chart)
    d.stop()

    name = "文末标题.md"
    title = "归档记录"
    (d.data / name).write_text("# 工作记录\n\n" + "前文段落。\n\n" * 45 + fence("mermaid", FLOW)
                               + "## 归档记录\n\n阅读到这里。\n")
    for scroll in (False, True):
        d.launch(name, True, foreground=True)
        d.send("size", name, "920x790")
        time.sleep(.3)
        d.send("holdDiagram", name)
        assert d.send("heading", name, title)["index"] > 0
        d.state(name, lambda s: s["held"])
        if scroll:
            d.send("mdScroll", name, -150)
        before = d.send("measure", name, title)
        old = d.send("diagram", name, "0:")
        d.send("release", name)
        after = wait_diagram(d, name, 0)
        current = d.send("measure", name, title)
        if scroll:
            d.check("manual scroll cancels heading follow", abs(old["offset"] - after["offset"]) <= 1,
                    offsets=[old["offset"], after["offset"]])
        else:
            d.check("last heading after delayed chart", before["visible"] and current["visible"]
                    and abs(before["windowY"] - current["windowY"]) <= 1, y=[before["windowY"], current["windowY"]])
        d.stop()


def gallery(d):
    cases = scenes(d)
    arch = (ROOT.parents[1] / "docs/Glancy_架构设计.md").read_text()
    d.check("reference fences unchanged", len(cases) == 23 and [s for _, s in cases[:4]] == [FLOW, SEQUENCE, BRANCH, LOOP]
            and re.findall(r"```mermaid\n(.*?)```", arch, re.S)[1] == cases[4][1])
    content(d, cases)
    keys = {i: key for key, i in GALLERY.items()}
    d.launch(NAME, True, foreground=True)
    d.send("size", NAME, "920x790")
    time.sleep(.35)

    def inspect(index, action=""):
        return d.send("diagram", NAME, f"{index}:{action}")

    def go(i):
        d.send("anchor", NAME, cases[i][0])
        time.sleep(.2)
        return wait_diagram(d, NAME, i)

    def shot(label):
        time.sleep(.25)
        inspect("window", "shot")
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / f"{label}-1-1.png")

    for i, (heading, source) in enumerate(cases):
        name = keys.get(i, f"case{i}")
        first = go(i)
        d.check(heading, first["chart"] and first["intact"] and not first["prism"] and first["fits"]
                and first["visible"] and not first["reason"], state=first)
        if not first["chart"]:
            continue
        if name == "state":
            anchor = d.send("measure", NAME, heading)
            for mode in ("source", "chart"):
                inspect(i, mode)
                time.sleep(.2)
                current = d.send("measure", NAME, heading)
                settled = inspect(i)
                d.check("state position " + mode, settled[mode] and anchor["visible"] and current["visible"]
                        and abs(current["windowY"] - anchor["windowY"]) <= 1
                        and abs(first["modeY"] - settled["modeY"]) <= 1 and abs(first["offset"] - settled["offset"]) <= 1,
                        headingY=[anchor["windowY"], current["windowY"]], modeY=[first["modeY"], settled["modeY"]])
        if i in keys:
            for theme, label in (("浅色", "light"), ("深色", "dark")):
                d.send("theme", NAME, theme)
                time.sleep(.35)
                frame = Frame(d, NAME, "gallery-" + name + "-" + label, save=True)
                state = inspect(i)
                check_pixels(d, frame, state, name, label)
            inspect(i, "contrast")
            time.sleep(.18)
            high = Frame(d, NAME, "gallery-" + name + "-contrast", save=True)
            check_pixels(d, high, inspect(i), name, "contrast")
            inspect(i, "normal")
            d.check(name + " appearance reuses drawing", first["requested"] == inspect(i)["requested"])
        elif i in (5, 20, 21):
            Frame(d, NAME, "gallery-" + name, save=True)
        if name in ("state", "xy", "git"):
            viewer = inspect(i, "open")
            shot(name + "-viewer")
            for _ in range(4):
                zoom = inspect("window", "+")
            shot(name + "-viewer-zoom")
            d.check(name + " viewer", viewer["count"] == 1 and zoom["scale"] >= 175
                    and inspect("window", "copy")["copy"] == source and inspect(i)["scale"] == first["scale"])
            inspect("window", "close")
            d.send("activate", NAME)
        d.check(name + " original source", inspect(i, "copy")["copy"] == source)
    last = inspect(22)
    go(0)
    again = go(22)
    d.check("gallery remount retained layout", last["chart"] and again["chart"]
            and again["requested"] == last["requested"] and again["started"] == last["started"]
            and again["cache"] <= 8 * 1024 * 1024, bytes=again["cache"], started=again["started"])
    d.send("focus", NAME)
    d.send("find", NAME, "更新失败、取消或原件移走")
    match = d.state(NAME, lambda s: s["count"] == "1 / 1" and s.get("fullyVisible"))
    d.check("state find", match["focused"] and match["selection"] == "更新失败、取消或原件移走"
            and inspect(4)["source"] and inspect(4, "copy")["copy"] == cases[4][1])
    d.send("key", NAME, "esc")
    time.sleep(.2)
    d.check("state find restores chart", inspect(4)["chart"])
    d.send("activate", NAME)
    go(13)
    target = inspect(13, "open")
    path = d.data / NAME
    changed = cases[13][1].replace("2100.5", "2190.5")
    path.write_text(path.read_text().replace(cases[13][1], changed))
    d.wait("updated")
    time.sleep(.35)
    updated = inspect("window", "copy")
    d.check("pie updates in the same viewer", updated.get("copy") == changed and updated["chart"]
            and updated["viewer"] == target["viewer"])
    d.check("no diagram resource requests", not any(d.send("networkImages", NAME)[k] for k in ("queries", "requests")))
    d.stop()


def check_pixels(d, frame, state, key, label):
    # Count colours only inside the current drawing in the composited window.
    left, top, w, h = state["plot"]
    x0, y0 = max(0, round(left)), max(0, round(top))
    x1, y1 = min(frame.width, round(left + w)), min(frame.height, round(top + h))
    data = b"".join(frame.data[4*(y*frame.width+x0):4*(y*frame.width+x1)] for y in range(y0, y1))
    counts = Counter(zip(data[0::4], data[1::4], data[2::4]))
    ink = {"light": "17181A", "dark": "F3F4F6", "contrast": "FFFFFF"}[label]
    palette = {"light": "356BA6 227650 AD561D 7752A0 10747B AE434B",
               "dark": "8EBFF6 73D4A5 F3AE73 C5A3F3 62CFDA FA9296",
               "contrast": "ACCFFF 90EDBE FFC18A D9BBFF 84E7EF FFADB2"}[label].split()
    expected = {"pie": range(5), "xy": range(4), "git": range(3), "gantt": (0, 1, 3, 5),
                "mindmap": range(3), "timeline": range(2)}.get(key, ())
    pixels = {c: sum(n for rgb, n in counts.items() if near(rgb, bytes.fromhex(c), 12))
              for c in [ink] + [palette[i] for i in expected]}
    d.check(f"{key} {label} window", state["chart"] and state["visible"] and pixels[ink] >= 10
            and min(pixels.values()) >= 5, plot=state["plot"], pixels=pixels, common=counts.most_common(8))
    # Sample the actual sectors, bars and lines as well as their separate
    # legend marks. Coordinates are in the pinned fixtures' SVG viewBoxes.
    if key == "pie":
        amounts = [3000, 2100.5, 870, 1200, 400]
        angles = [math.tau * (sum(amounts[:i]) + n / 2) / sum(amounts) for i, n in enumerate(amounts)]
        points = [(225 + 95 * math.sin(a), 225 - 95 * math.cos(a)) for a in angles]
        markers = [(450, 179 + 22*i) for i in range(5)]
        width, height = 751, 450
    elif key == "xy":
        points = [(90, 330), (135, 325), (192, 270), (192, 370)]
        markers = [(652, 221.7 + 21*i) for i in range(4)]
        width, height = 712, 500
        left += 6 * w / width
    else:
        return
    pairs = [[frame.count(bytes.fromhex(palette[i]), round(left + x*w/width) - 3,
                          round(top + y*h/height) - 3, 7, 7, 20) for x, y in pair]
             for i, pair in enumerate(zip(points, markers))]
    d.check(f"{key} {label} plotted series match legend", all(min(pair) > 0 for pair in pairs), hits=pairs)


def boundaries(d):
    limits = [
        "stateDiagram-v2\n" + "".join(f"S{i} --> S{i+1}\n" for i in range(96)),
        "stateDiagram\n" + "state A {\n"*9 + "A --> B\n" + "}\n"*9,
        "classDiagram\n" + "".join(f"class C{i}\n" for i in range(97)),
        "erDiagram\n" + "".join(f"A ||--o{{ B{i} : part\n" for i in range(96)),
        "gitGraph\n" + "    commit\n"*97,
        "pie\n" + "".join(f'    "组{i}" : 1\n' for i in range(97)),
        "mindmap\n" + "".join(" "*i + f"主题{i}\n" for i in range(11)),
        "gantt\n" + "    阶段: 2026-01-01, 1d\n"*97,
        "gantt\n    dateFormat YYYY-MM-DD\n    跨度 : 1700-01-01, 2200-01-01",
        "gantt\n    开始 :a, 2026-01-01, 1d\n    结束:after " + "a "*161 + ", 1d",
        "timeline\n    2026" + " : 事件"*97,
        "xychart\n    bar [" + ",".join(["1"]*97) + "]",
        "xychart-beta\n    x-axis [" + ",".join(f"A{i}" for i in range(97)) + "]\n    bar [1,2]",
    ]
    unsafe = [
        'classDiagram\nclass A\nlink A "https://example.invalid/"',
        "classDiagram\nclass A\nclick A call test()", "gantt\nclick x call foo()",
        "gantt\n    todayMarker stroke:red", "mindmap\n  root\n    x::icon(mdi:star)",
        'pie\n    "file:/local" : 1', 'timeline\n    今晚 : <span onload="x">文本</span>',
        "stateDiagram-v2\nclassDef style fill:#ddd", "---\nconfig:\n  theme: dark\n---\n" + FLOW,
    ]
    for reason, sources in [("limit", limits), ("unsafe", unsafe),
                            ("syntax", ["gantt\n    测试 :bad, none, 2d", "xychart\n bar [1,"]),
                            ("unsupported", ["journey", "C4Context", "kanban"])]:
        results = render(d, sources + [SEQUENCE])
        d.check("new diagrams " + reason, results[:-1] == [reason] * len(sources) and results[-1].startswith("<svg"),
                codes=[v[:16] for v in results])


def mermaid(d, resize, capture):
    shutil.copy(d.data / NAME, d.output / NAME)
    mixed_performance(d)
    helper_performance(d)
    boundaries(d)
    d.launch(MD, True)
    state = d.send("diagram", MD, "0:")
    child = subprocess.run(["pgrep", "-P", str(d.pid), "-x", "GlancyDiagram"], capture_output=True)
    d.check("plain Markdown has no diagram helper", state["started"] == 0 and child.returncode == 1 and not child.stderr)
    d.stop()
    last_heading(d)
    gallery(d)
    name = "Mermaid 边界测试.md"
    path = d.data / name
    original = sample()
    path.write_text(original)
    shutil.copy(path, d.output / name)

    def inspect(action="", index=0, file=name):
        return d.send("diagram", file, f"{index}:{action}")

    def wait(index=0, file=name):
        return wait_diagram(d, file, index)

    def shot(label, window=False, retina=False):
        time.sleep(.28)
        if window:
            inspect("shot", "window")
        else:
            d.send("snapshot", name, "retina" if retina else "")
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / f"{label}-1-1.png")

    def go(i):
        d.send("anchor", name, CASES[i][0])
        time.sleep(.15)
        return wait(i)

    for trial in range(1, 6):
        ready = d.launch(name, True, foreground=True)
        d.record("readable", trial=trial, **ready)
        first = wait()
        assert first["chart"] and first["painted"] > 0
        d.record("first paint", trial=trial, first=first, fromSendMs=(first["painted"] - ready["sent"]) / 1e6,
                 helperMs=(first["returned"] - first["requested"]) / 1e6)
        if trial < 5:
            d.stop()
    d.check("first chart", first["chart"] and first["fits"] and first["scale"] == 100 and first["intact"]
            and not first["prism"], first=first, fromSendMs=(first["painted"] - ready["sent"]) / 1e6)
    d.send("mdScroll", name, 260)
    second = wait(1)
    d.check("second chart", second["chart"] and second["intact"] and second["fits"]
            and second["scale"] == 100, fromSendMs=(second["painted"] - ready["sent"]) / 1e6,
            helperMs=(second["returned"] - second["requested"]) / 1e6)
    d.send("top", name)
    d.send("size", name, "920x740")
    d.send("theme", name, "浅色")
    shot("flow-light")
    d.send("theme", name, "深色")
    shot("flow-dark")
    d.send("theme", name, "浅色")
    copied = inspect("copy")
    d.check("chart copy", copied["copy"] == FLOW and copied["feedback"] == "已复制", feedback=copied.get("feedback"))
    src = inspect("source")
    shot("source")
    d.check("source", src["source"] and src["zoomHidden"] and src["intact"] and inspect("copy")["copy"] == FLOW, state=src)
    inspect("chart")
    time.sleep(.2)
    d.check("safe static SVG subset", inspect("safety")["safe"])
    d.check("canvas receives gesture", first["canvasHit"])
    initial = inspect()
    for step in range(3):
        out = inspect("-")
    d.check("minimum", out["scale"] == 25 and out["enabled"] == [False, True] and out["label"] == "25%")
    shot("zoom-25")
    inspect("reset")
    for step in range(7):
        zoom = inspect("+")
        if step == 3:
            shot("zoom-200")
    shot("zoom-400", retina=True)
    d.check("maximum", zoom["scale"] == 400 and zoom["enabled"] == [True, False] and zoom["label"] == "400%")
    # The 780 pt plot overflows the new 750 - 2 × 13 pt canvas by 28 pt
    # on each side. Also replay the full 43 pt pan in the original 630 pt column.
    edge = inspect("pan")
    d.check("pan stops at wider column edge", edge["size"][0] == 750 and edge["plot"][2] == 780
            and edge["pan"] == [28, -61] and edge["body"] == initial["body"]
            and edge["offset"] == initial["offset"] and d.state(name)["outerX"] == 0, state=edge)
    inspect("reset")
    resize(name, 684)
    for _ in range(7):
        inspect("+")
    panned = inspect("pan")
    d.check("pan and isolated state", panned["size"][0] == 630 and panned["pan"] == [43, -61]
            and panned["body"] == initial["body"] and panned["offset"] == initial["offset"]
            and d.state(name)["outerX"] == 0, state=panned)
    reset = inspect("reset")
    resize(name, 920)
    d.check("reset and recenter", reset["pan"] == [0, 0] and reset["label"] == "100%")
    burst = inspect("burst")
    d.check("zoom never rerenders", burst["started"] == initial["started"] and burst["scale"] == 100,
            ms=burst["times"], peakFootprint=burst["peakFootprint"])
    d.check("bounded redraws", burst["peakFootprint"] - panned["peakFootprint"] < 64 * 1024 * 1024)
    inspect("contrast")
    shot("contrast")
    inspect("normal")
    resize(name, 360)
    d.check("narrow toolbar", inspect()["fits"])
    shot("narrow")
    d.send("layout", name, "+")
    d.check("larger body independent", initial["body"] == 17 and inspect()["body"] == 18 and inspect()["scale"] == 100)
    d.send("layout", name, "global")
    resize(name, 920)
    inspect("pinch")
    inspect("pan")
    before = inspect()
    d.send("focus", name)
    d.send("find", name, "标记 Dirty")
    hit = d.state(name, lambda s: s.get("fullyVisible") and s["count"] == "1 / 1")
    d.check("one UTF-16 match opens source", hit["focused"] and hit.get("fullyVisible")
            and hit["selection"] == "标记 Dirty" and inspect()["source"], state=hit)
    d.check("select over current", d.send("overlap", name)["explicit"])
    shot("find-selection")
    d.send("overlap", name, "clear")
    path.write_text(original + "\n文末补充\n")
    d.wait("updated")
    saved = d.state(name, lambda s: s.get("fullyVisible") and s["count"] == "1 / 1")
    d.check("refresh keeps active diagram source", saved["focused"] and saved.get("fullyVisible")
            and inspect()["source"], state=saved)
    d.send("key", name, "esc")
    time.sleep(.18)
    after = inspect()
    d.check("find restores zoom and pan", after["chart"] and before["scale"] == after["scale"] == 150
            and before["pan"] == after["pan"], before=before, after=after)
    d.send("focus", name)
    d.send("find", name, "标记 Dirty")
    d.state(name, lambda s: s.get("fullyVisible"))
    inspect("chart")
    d.send("mdScroll", name, 1600)
    time.sleep(.15)
    away = d.state(name)
    d.send("find", name)
    d.check("respect manual scroll", d.state(name)["topBlock"] == away["topBlock"])
    d.send("key", name, "esc")
    d.send("top", name)
    time.sleep(.25)
    back = wait()
    d.check("remount", back["chart"] and back["scale"] == 150 and back["pan"] == before["pan"])
    inspect("reset")
    opened = inspect("open")
    shot("viewer", True)
    again = inspect("open")
    d.check("viewer reuse", opened["count"] == again["count"] == 1 and opened["viewer"] == again["viewer"]
            and opened["title"] == "8.1 流程图 — Mermaid 图表" and again["windows"] == 1, opened=opened)
    d.check("viewer copy", inspect("copy", "window")["copy"] == FLOW)
    for _ in range(4):
        detached = inspect("+", "window")
    d.check("independent viewer zoom", detached["scale"] == 200 and inspect()["scale"] == 100
            and inspect("pan", "window")["pan"][1] == -61)
    shot("viewer-200", True)
    inspect("reset", "window")
    inspect("fullscreen", "window")
    time.sleep(1.4)
    d.check("full screen", inspect("", "window")["full"])
    shot("viewer-full", True)
    d.send("key", name, "esc")
    time.sleep(1.4)
    d.check("escape full screen", inspect("", "window").get("full") is False)
    d.send("theme", name, "深色")
    shot("viewer-dark", True)
    d.send("theme", name, "浅色")
    for key in ["+", "-", "0", "w"]:
        d.send("key", name, key)
        time.sleep(.12)
        state = inspect("", "window")
        d.check("window key " + key, state["count"] == 0 if key == "w" else state.get("scale") == (125 if key == "+" else 100), state=state)
    go(1)
    shot("sequence-light")
    # Leave the bottom of 8.1 at the clip edge, as in a continuous scroll.
    # A clipped attachment must not become a navigation target on a toggle.
    d.send("mdScroll", name, -24)
    shot("toggle-chart")
    heading = CASES[1][0]
    before = d.send("measure", name, heading)
    chart = inspect("", 1)
    for mode in ("source", "chart"):
        changed = inspect(mode, 1)
        shot("toggle-source" if mode == "source" else "toggle-back")
        after = d.send("measure", name, heading)
        settled = inspect("", 1)
        d.check("8.2 stays in place " + mode, before["visible"] and after["visible"]
                and chart["chart"] and settled[mode] and settled["intact"]
                and abs(after["windowY"] - before["windowY"]) <= 1
                and all(abs(s["offset"] - chart["offset"]) <= 1 for s in (changed, settled))
                and abs(settled["modeY"] - chart["modeY"]) <= 1,
                headingY=[before["windowY"], after["windowY"]], modeY=[chart["modeY"], settled["modeY"]],
                offsets=[chart["offset"], changed["offset"], settled["offset"]], ms=changed["elapsed"])
    go(1)
    d.send("theme", name, "深色")
    shot("sequence-dark")
    for i in range(2, len(CASES)):
        state = go(i)
        reason = {7: "syntax", 8: "unsupported", 9: "unsafe", 10: "limit"}.get(i, "")
        d.check(CASES[i][0], state["reason"] == reason and state["chart"] == (not reason)
                and state["intact"] and not state["prism"] and state["fits"], state=state)
        if i in (2, 3, 7):
            shot("case-" + str(i))
        if reason:
            d.check("fallback copy " + str(i), inspect("copy", i)["copy"] == CASES[i][1] + "\n")
        if i == 4:
            d.check("tabs, spacing, blank lines", inspect("copy", i)["copy"] == TABS)
        if i == 5:
            d.check("wide fit", 25 <= state["scale"] < 100 and state["label"] == f"{state['scale']}%")
            d.check("wide reset", inspect("reset", i)["scale"] == 100 and inspect("pan", i)["pan"][0] == 43)
        if i == 6:
            d.check("tall pan", inspect("pan", i)["pan"][1] == -61)

    mixed = d.send("copy", name, "开始核对~核对结束")["copy"]
    d.check("continuous copy", "01\t流程图" in mixed and "let title" in mixed and mixed.count(TABS) == 2
            and not any(word in mixed for word in ("\ufffc", "~~~", "复制", "mermaid", "源码")))
    d.send("overlap", name, "clear")
    d.send("anchor", name, "8.13 混排")
    time.sleep(.45)
    first_copy = wait(12)
    second_copy = wait(13)
    d.check("duplicates reuse drawing and isolate scale", first_copy["chart"] and second_copy["chart"]
            and inspect("+", 12)["scale"] == 125 and inspect("", 13)["scale"] == 100)
    swift = d.send("syntax", name)
    d.check("Prism still active", any(item["label"] == "swift" and item["runs"] for item in swift["blocks"]))
    d.send("anchor", name, "8.14 连续")
    time.sleep(.4)
    d.record("multi", scroll=d.send("motion", name, "scroll")["ms"], resize=d.send("motion", name, "resize")["ms"])
    for step in [800, 1200, -1500, 1800, -3400]:
        d.send("mdScroll", name, step)
    time.sleep(.4)
    d.check("bounded queue + cache", inspect()["jobs"] == 0 and inspect()["cache"] <= 8 * 1024 * 1024)
    d.check("no external requests", d.send("networkImages", name)["queries"] == 0
            and d.send("networkImages", name)["requests"] == 0)
    d.send("top", name)
    time.sleep(.25)
    wait()
    prior = d.send("recent", name)["notes"]
    first_id = inspect("open")["viewer"]
    d.send("activate", name)
    go(1)
    other = inspect("open", 1)
    d.check("two windows, one document", other["count"] == 2 and other["viewer"] != first_id and other["windows"] == 1
            and d.send("recent", name)["notes"] == prior)
    close = inspect("close", "window")
    d.check("close one viewer", close["count"] == 1 and close["viewer"] == first_id, ms=close["elapsed"])
    d.send("activate", name)
    d.send("top", name)
    path.write_text("前文插入\n\n" + original.replace("保存文件", "保存改稿"))
    d.wait("updated")
    time.sleep(.35)
    refreshed = inspect("copy", "window")
    d.check("update by section", refreshed.get("copy") == FLOW.replace("保存文件", "保存改稿")
            and refreshed["viewer"] == first_id and refreshed["chart"])
    path.write_text(original.replace(FLOW, SEQUENCE))
    d.wait("updated")
    time.sleep(.35)
    expired = inspect("", "window")
    d.check("different diagram invalidates", not expired["chart"] and "失效" in expired["error"], state=expired)
    inspect("close", "window")
    d.send("top", name)
    time.sleep(.3)
    wait()
    inspect("open")
    d.send("openSample", name, MD)
    d.wait("ready")
    old = d.send("close", name, "attachments")
    time.sleep(3)
    closed = d.send("state", MD, "attachments")
    d.check("source close releases viewers", old["detached"] and not closed["retained"] and closed["detachedBlocks"],
            retained=closed["retained"])
    idle = subprocess.run(["pgrep", "-P", str(d.pid), "-x", "GlancyDiagram"], capture_output=True)
    d.check("helper idle exit", idle.returncode == 1 and not idle.stdout and not idle.stderr)
    architecture = "架构副本.md"
    shutil.copy(ROOT.parents[1] / "docs/Glancy_架构设计.md", d.data / architecture)
    d.launch(architecture, foreground=True)
    for i, prefix in enumerate(["flowchart TD\n  A[\"系统", "stateDiagram-v2", "flowchart TD\n  A[\"授权"]):
        d.send("anchor", architecture, prefix)
        time.sleep(.25)
        state = wait(i, architecture)
        d.check("architecture " + str(i), state["intact"] and state["chart"] and not state["reason"], state=state)
    delayed = "延迟图表.md"
    late = d.data / delayed
    body = "# 延迟回填测试\n\n" + ("用于确认文首与图片前后位置。\n\n" * 35)
    late.write_text("# 延迟回填测试\n\n" + fence("mermaid", FLOW) + "阅读锚点\n\n" + body)
    d.send("holdDiagram", architecture)
    d.launch(delayed, foreground=True)
    assert d.state(delayed, lambda s: s["held"])["held"]
    d.send("anchor", delayed, "阅读锚点")
    before = d.send("measure", delayed, "阅读锚点")
    d.send("release", delayed)
    time.sleep(.3)
    after = d.send("measure", delayed, "阅读锚点")
    d.check("anchor after async fill", before["visible"] and after["visible"]
            and abs(before["y"] - after["y"]) <= 1, y=[before["y"], after["y"]])
    d.send("top", delayed)
    d.send("holdDiagram", delayed)
    late.write_text("# 下一稿\n\n" + fence("mermaid", SEQUENCE) + body)
    d.wait("updated")
    d.send("top", delayed)
    assert d.state(delayed, lambda s: s["held"])["held"]
    late.write_text("# 最后一稿\n\n" + fence("mermaid", "graph TD\nA -->") + body)
    d.wait("updated")
    d.send("top", delayed)
    assert wait(0, delayed)["reason"] == "syntax"
    d.send("release", delayed)
    time.sleep(.2)
    d.check("discard old graph after save", wait(0, delayed)["reason"] == "syntax"
            and inspect("copy", 0, delayed)["copy"] == "graph TD\nA -->\n")
    # Interrupt only the direct helper of this isolated Bench instance.
    child = int(subprocess.check_output(["pgrep", "-P", str(d.pid), "-x", "GlancyDiagram"]))
    os.kill(child, signal.SIGTERM)
    recovery = "辅助程序重启.md"
    (d.data / recovery).write_text(fence("mermaid", FLOW) + fence("mermaid", SEQUENCE) + body)
    d.launch(recovery, foreground=True)
    failed = wait(0, recovery)
    d.check("helper loss keeps source", failed["reason"] == "failed" and failed["intact"]
            and inspect("copy", 0, recovery)["copy"] == FLOW, state=failed)
    d.check("next chart after interruption", wait(1, recovery)["chart"])
    inspect("chart", 0, recovery)
    d.check("retry after interruption", wait(0, recovery)["chart"])
    mixed_file = "排版测试.md"
    d.launch(mixed_file, foreground=True)
    combined = d.send("copy", mixed_file, "分区统计~照片栏暂时")["copy"]
    d.check("headings, pictures, tables, code and Mermaid", all(value in combined for value in (
        "北窗席位", "北窗有 19 人入座", "NIGHT-ROW-END", "flowchart TD", "C --> D[次日归档]", "北窗两排座位示意图"))
        and not any(value in combined for value in ("\ufffc", "```", "mermaid", "已复制")))
    d.stop()
    helper_limits(d)


def helper_limits(d):
    cases = [FLOW, SEQUENCE, "%%{init: {securityLevel:'loose'}}%%\n" + FLOW,
             "graph LR\nclick A \"https://example.invalid\"", "graph TD\nA[<script>x</script>]",
             "graph TD\n" + ("subgraph S\n" * 10) + "A --> B\n" + "end\n" * 10,
             "graph TD\n" + "A-->B\n" * 165, "graph TD\n" + "A" * 17000, FLOW]
    with subprocess.Popen([d.app / "Contents/Helpers/GlancyDiagram"], cwd=d.tmp, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                          text=True) as proc:
        values, times, memory = [], [], []
        for source in cases:
            start = now()
            print(json.dumps(source), file=proc.stdin, flush=True)
            values.append(json.loads(proc.stdout.readline()))
            times.append((now() - start) / 1e6)
            memory.append(int(subprocess.check_output(["ps", "-p", str(proc.pid), "-o", "rss="])))
        proc.stdin.close()
        d.check("signed helper limits", proc.wait(timeout=4) == 0 and not proc.stderr.read()
                and all(values[i].startswith("<svg") for i in [0, 1, -1])
                and values[2:8] == ["unsafe"] * 3 + ["limit"] * 3, ms=times, rssKiB=memory,
                codes=[v[:16] for v in values[2:8]])
    # Compile the exact same deadline/IPC code against an intentionally busy
    # fixture in the disposable directory. No test switch in either app.
    literal = d.tmp / "Busy.swift"
    literal.write_text('let mermaidSource = "globalThis.renderDiagram = () => { while (true) {} }"')
    busy = d.tmp / "Busy"
    subprocess.run(["swiftc", "-O", "-module-cache-path", ROOT / ".build/modules",
                    ROOT / "Sources/Diagram/main.swift", literal, "-o", busy], check=True)
    start = now()
    test = subprocess.run([busy], input=b'"test"\n', capture_output=True, timeout=4)
    d.check("wall clock interrupts JS", test.returncode == -signal.SIGALRM and not test.stdout,
            ms=(now() - start) / 1e6)
