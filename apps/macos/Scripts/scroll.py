"""Local foreground GlancyBench events. No global pointer, screen or document access."""
import argparse
import hashlib
import os
import re
import shutil
import subprocess
import time

from bench import APP, ROOT, Driver, MD, workspace
from clean import result_dir
from mermaid import FLOW, NAME, wait_diagram
from syntax import fence

DOCS = ROOT.parents[1] / "docs"
ARCH = "architecture.md"
LAST = "8. 第一项改造与验收"
XY = "17.3 XY 混合图 · 月度分析"


def samples(d):
    shutil.copyfile(DOCS / "Glancy_架构设计.md", d.data / ARCH)
    shutil.copyfile(DOCS / "design/samples" / NAME, d.data / NAME)
    source = (d.data / ARCH).read_text()
    d.record("input", binary=hashlib.sha256((APP / "Contents/MacOS/Glancy").read_bytes()).hexdigest(),
             architecture=hashlib.sha256(source.encode()).hexdigest(), lines=len(source.splitlines()),
             bytes=len(source.encode()))
    no_charts = re.sub(r"```mermaid[\s\S]*?```", "", source)
    for name, text in {
        "plain": "\n".join(re.sub(r"[|*`#>_\[\]]", " ", line).strip() for line in no_charts.splitlines()),
        "no-charts": no_charts,
        "no-tables": re.sub(r"^\|.*\n", "", source, flags=re.M),
        "tables": "\n\n".join(re.findall(r"(?:^\|.*\n)+", source, flags=re.M) * 2),
        "longer": (source + "\n") * 4
    }.items():
        (d.data / (name + ".md")).write_text(text)


def launch(d, name, width=920):
    subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme.sidebar"],
                   capture_output=True)
    os.environ["GLANCY_SCROLL"] = str(width)
    ready = d.launch(name, True, foreground=True)
    d.record("open", **ready)


def scroll(d, name, actions, *, dock=False, idle=0):
    launch(d, name)
    if dock:
        assert d.send("sidebar", name, "toggle")["open"]
    if idle:
        time.sleep(idle)
    measured = None
    for action in actions:
        if action == "drag":
            assert d.send("scrollInput", name, "dragFar")["distance"] > 0
        else:
            d.send("scrollSeries", name, action)
        time.sleep(.2)  # trailing layout, never before the first input
        log = d.send("scrollLog", name)
        d.record("trace", action=action, idle=idle, dock=dock, **log)
        frames = log["frames"]
        events = [f for f in frames if f[6]]
        if action != "drag":
            assert events[0][6] == 1 and any(f[6] == 4 for f in events)
        if action == "flick":
            assert {11, 12, 13}.issubset({f[6] for f in events})
        if action == "reverse":
            assert max(f[1] for f in events) > max(events[0][1], events[-1][1])
        if name == ARCH and action in ("down", "up"):
            end = frames[-1]
            reached = end[1] < 1 if action == "up" else end[1] + end[3] >= end[2] - 1
            d.check(f"{action} reaches edge", reached, origin=end[1], height=end[2])
            d.check("body, table and canvas", {f[8] for f in events} == {0, 1, 2})
            if measured is None:
                measured = end[2]
            else:
                drift = max(abs(f[2] - measured) for f in frames)
                d.check("stable height on return", drift <= 1, height=measured, drift=drift)
    d.stop()


def navigation(d, name, width=920, idle=0):
    launch(d, name, width)
    if idle:
        time.sleep(idle)
    narrow = width < 680
    title = LAST if name == ARCH else XY

    def click(value):
        data = d.send("clickChapter", name, value)
        d.record("click", chapter=value, width=width, **data)
        assert data["floating"] == narrow and data["row"] >= 0

    def check(value):
        state = d.send("chapterTarget", name, value)
        if narrow and not state["open"]:
            assert d.send("sidebar", name, "toggle")["floating"]
            state = d.send("chapterTarget", name, value)
        correct = state.get("visible") and all(state.get(k) == value for k in ("current", "model", "marked"))
        if name == ARCH and value == LAST:
            correct = correct and abs(state["y"] - 26) <= 1
        d.check("visible chapter and highlighted row", correct and state["rowLit"], chapter=value, state=state)
        return state

    click(title)
    initial = d.send("chapterTarget", name, title)
    d.check("selected heading at first observation", initial["visible"] and initial.get("model") == title
            and (name != ARCH or abs(initial["y"] - 26) <= 1), state=initial)
    if name == NAME:
        assert wait_diagram(d, name, 22)["visible"]
    time.sleep(.35)
    settled = check(title)
    log = d.send("scrollLog", name)
    d.record("jump", idle=idle, width=width, initial=initial, **log)
    if name == NAME:
        d.check("last chart retained its heading", initial["visible"] and abs(initial["y"] - settled["y"]) <= 1,
                before=initial, after=settled)
    else:
        d.check("no off-screen diagram requested", "request" not in log["spans"])
        click("Glancy 架构设计")
        time.sleep(.1)
        check("Glancy 架构设计")
        for chapter in (LAST, "3.1 打开、刷新、关闭", LAST):
            click(chapter)
        time.sleep(.35)
        check(LAST)
        if narrow:
            d.send("sidebar", name, "toggle")
        assert d.send("key", name, "pgup")["delivered"]
        time.sleep(.12)
        if narrow:
            d.send("sidebar", name, "toggle")
        away = d.send("chapterTarget", name, title)
        d.check("scroll releases chapter", away["model"] != title and away["model"] == away["current"]
                and not away["rowLit"], state=away)
    d.stop()


def delayed(d):
    # Unlike a direct clip mutation, the key goes through DocumentWindow
    # while the target is still on screen and the previous chart is pending.
    name, title = "delayed.md", "归档记录"
    (d.data / name).write_text("# 工作记录\n\n" + "前文段落。\n\n" * 45 + fence("mermaid", FLOW)
                               + "## 归档记录\n\n阅读到这里。\n")
    launch(d, name)
    d.send("holdDiagram", name)
    assert d.send("clickChapter", name, title)["row"] > 0
    assert d.state(name, lambda state: state["held"])["held"]
    chosen = d.send("chapterTarget", name, title)
    d.check("bottom clamp selects visible row", chosen["rowLit"] and chosen["visible"]
            and chosen["model"] == title and chosen["y"] > 26, state=chosen)
    assert d.send("key", name, "up")["delivered"]
    moved = d.send("chapterTarget", name, title)
    d.send("release", name)
    assert wait_diagram(d, name, 0)["chart"]
    after = d.send("chapterTarget", name, title)
    d.check("key cancels follow before delayed fill", moved["origin"] < chosen["origin"] and moved["visible"]
            and abs(moved["origin"] - after["origin"]) <= 1 and after["current"] != title
            and not after["rowLit"], moved=moved, after=after)
    d.stop()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--controls", action="store_true")
    args = parser.parse_args()
    with result_dir("scroll") as output, workspace(output) as tmp:
        d = Driver(tmp, output)
        try:
            samples(d)
            for width, delay in [(920, 0), (580, 0), (920, 3)]:
                navigation(d, ARCH, width, delay)
            navigation(d, NAME)
            delayed(d)
            for dock in (False, True):
                scroll(d, ARCH, ["down", "up", "down"], dock=dock)
            scroll(d, ARCH, ["down"], idle=3)
            scroll(d, ARCH, ["flick", "reverse"])
            scroll(d, ARCH, ["drag"])
            if args.controls:
                for name in ("plain.md", "no-tables.md", "no-charts.md", "tables.md", NAME, MD, "longer.md"):
                    scroll(d, name, ["down"])
            if d.failures:
                raise SystemExit(1)
        finally:
            d.stop()
            subprocess.run(["defaults", "delete", "org.glancy.reader.bench", tmp.name + ".theme.sidebar"],
                           capture_output=True)


if __name__ == "__main__":
    main()
