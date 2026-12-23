"""Exercise only isolated GlancyBench windows and self-authored fences."""
import json
import os
import shutil
import signal
import subprocess
import time

from bench import APP, ROOT, MD, now
from syntax import fence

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
    ("8.9 暂未支持", "stateDiagram-v2\n    [*] --> Open\n    Open --> Closed"),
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


def mermaid(d, resize, capture):
    name = NAME
    path = d.data / name
    original = sample()
    path.write_text(original)
    shutil.copy(path, d.output / name)

    def inspect(action="", index=0, file=name):
        return d.send("diagram", file, f"{index}:{action}")

    def wait(index=0, file=name):
        end = time.monotonic() + 5
        while True:
            status = inspect("", index, file)
            if status.get("source") or status.get("chart") and status["painted"] > 0:
                return status
            if time.monotonic() > end:
                raise AssertionError(status)
            time.sleep(.04)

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
    panned = inspect("pan")
    d.check("pan and isolated state", panned["pan"] == [43, -61] and panned["body"] == initial["body"]
            and panned["offset"] == initial["offset"] and d.state(name)["outerX"] == 0, state=panned)
    reset = inspect("reset")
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
    d.check("larger body independent", inspect()["body"] == 17 and inspect()["scale"] == 100)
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
        d.check("architecture " + str(i), state["intact"] and state["chart"] == (i != 1) and
                (i != 1 or state["reason"] == "unsupported"), state=state)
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
    tool = APP / "Contents/Helpers/GlancyDiagram"
    cases = [FLOW, SEQUENCE, "%%{init: {securityLevel:'loose'}}%%\n" + FLOW,
             "graph LR\nclick A \"https://example.invalid\"", "graph TD\nA[<script>x</script>]",
             "graph TD\n" + ("subgraph S\n" * 10) + "A --> B\n" + "end\n" * 10,
             "graph TD\n" + "A-->B\n" * 165, "graph TD\n" + "A" * 17000, FLOW]
    with subprocess.Popen([tool], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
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
