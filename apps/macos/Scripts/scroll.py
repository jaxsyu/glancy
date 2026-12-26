"""Local foreground GlancyBench events. No global pointer, screen or document access."""
import argparse
from functools import partial
import hashlib
import os
import re
import subprocess
import time

from bench import ROOT, MD
import validation
from mermaid import FLOW, NAME, wait_diagram
from mixed_scroll import metrics
from resize_checks import thumb_residual
from syntax import fence
from tables import SAMPLE as TABLES

DOCS = ROOT.parents[1] / "docs"
ARCH = "architecture.md"
LAST = "8. 第一项改造与验收"
XY = "17.3 XY 混合图 · 月度分析"


def samples(d):
    d.copy_sample(DOCS / "Glancy_架构设计.md", ARCH)
    d.copy_sample(DOCS / "design/samples" / NAME, NAME)
    source = (d.data / ARCH).read_text()
    d.record("input", binary=d.executable_sha256,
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


def at_end(state):
    return abs(state["height"] - state["origin"] - state["clip"]) <= 1


def geometry_boundaries(d, sample=None):
    # Keep the offscreen listing below a short first estimate. A paragraph
    # over the per-batch byte cap must not stop work on the following text.
    notes = [f"观测点 {i} 的气温和风向已核对。" for i in range(520)]
    code = fence("swift", "\n".join(f"let sample{i} = {i}" for i in range(24)))
    for name, blocks in [
        ("listing.md", notes[:20] + [code] + notes[20:23]),
        ("long-run.md", notes[:12] + ["wind " * 823] + notes[12:46]),
        # The first viewport can already know the full height of a long
        # paragraph. Wide glyphs make the coarse half-em estimate shorter.
        ("wide-run.md", ["# 近岸风力", "WWWWWW " * 900 + "收束。", "## 附记", "最后一条观测已核实。"]),
        ("paragraphs.md", notes)
    ]:
        if sample is not None and name != sample:
            continue
        (d.data / name).write_text("\n\n".join(blocks))
        launch(d, name, "854x700")
        d.send("scrollSeries", name, "down")
        time.sleep(.22)
        log = d.send("scrollLog", name)
        d.record("boundary", sample=name, **log)
        travel = metrics(log)
        end = log["frames"][-1]
        d.check("First descent has a stable scroll range", travel["back"] <= 1
                and abs(end[1] + end[3] - end[2]) <= 1, sample=name, metrics=travel)
        spans = log["spans"]
        if name in ("long-run.md", "wide-run.md"):
            d.check("Only oversized paragraph skipped", len(spans.get("skipBlock", [])) == 1
                    and not spans.get("measured") and spans.get("partial", [[0, 0, 0]])[-1][2] == log["blocks"],
                    blocks=log["blocks"])
        if name == "wide-run.md":
            last = d.send("measure", name, blocks[-1])
            d.check("Last line visible at the scroll limit", last.get("visible") and 0 <= last["y"] < end[3],
                    point=last)
        d.stop()


def periodic_blocks(d):
    # With two blocks per stratum, alternating offsets double-counts
    # the listings in the first half. Change the period halfway through.
    name, last = "periodic.md", "Final tide."
    code, text = fence("", "Tide").strip(), "Water level."
    blocks = [code, text, text, text] * 128 + [code, text, text] * 170 + [text, last]
    (d.data / name).write_text("\n\n".join(blocks))
    launch(d, name, "854x700")
    d.send("scrollSeries", name, "down")
    time.sleep(.22)
    log = d.send("scrollLog", name)
    d.record("boundary", sample=name, **log)
    end = log["frames"][-1]
    frames = [f for f in log["frames"] if f[6]] + [end]
    assert log["blocks"] == len(blocks) and log["spans"].get("seed")
    assert frames[0][6] == 1 and frames[-2][6] == 4
    assert all(0 < f[4] < 1 and 0 <= f[5] <= 1 for f in frames)
    # A completed layout near the top can mask even a severe sampling bias.
    seed = log["spans"]["seed"][0][2]
    d.check("Initial estimate within one viewport including margins",
            abs(seed - end[2]) <= end[3], seed=seed, height=end[2])
    residual = 100 * max(abs(thumb_residual(a, b)) for a, b in zip(frames, frames[1:]))
    travel = metrics(log)
    d.check("No abrupt range correction on first descent", residual <= 1 and travel["back"] <= 1,
            maxThumbResidualPP=residual, metrics=travel)
    line = d.send("measure", name, last)
    d.check("Last line visible at the scroll limit", abs(end[1] + end[3] - end[2]) <= 1
            and line.get("visible") and 0 <= line["y"] < end[3], point=line)
    d.stop()


def drag_during_measurement(d):
    # Drag beyond TextKit's initial extent, while table heights are estimates.
    name, last = "tides.md", "本次观测归档完毕。"
    table = ("| 东侧 | 西侧 | 南侧 | 北侧 | 涨潮 | 落潮 |\n"
             "| --- | --- | --- | --- | --- | --- |\n"
             "| 平缓 | 平缓 | 稳定 | 稳定 | 轻微 | 轻微 |\n"
             "| 观测 | 对比 | 观测 | 对比 | 完毕 | 完毕 |")
    entries = [f"第 {i} 次测量。\n\n{table}" for i in range(52)]
    (d.data / name).write_text("\n\n".join(["观测手册起页。", *entries, last]) + "\n")
    launch(d, name, "854x700")
    assert d.send("scrollInput", name, "dragFar")["distance"] > 0
    time.sleep(.22)
    log = d.send("scrollLog", name)
    tables = d.send("tableMetrics", name)["tables"]
    d.record("dragTables", tables=tables, **log)
    _, origin, _, clip = log["frames"][-1][:4]
    d.check("Far drag reveals tables", origin > 2 * clip
            and any(t["y"] < clip and t["y"] + t["height"] > 0 for t in tables))
    d.send("scrollSeries", name, "down")
    time.sleep(.22)
    log = d.send("scrollLog", name)
    d.record("afterDrag", **log)
    end = log["frames"][-1]
    line = d.send("measure", name, last)
    d.check("Last line reachable after drag", abs(end[1] + end[3] - end[2]) <= 1
            and line.get("visible") and 0 <= line["y"] < end[3], point=line)
    d.stop()


def rewrapped_charts(d):
    # More distinct drawings than the cache holds. Returning to a measured
    # width must survive new draws and a trip through another column.
    name, title = "observations.md", "风力复核"
    sections = [f"## 观测点 {i}\n\n" + fence("mermaid", f"graph LR\n A[Station {i}] --> B[Review {i}]")
                for i in range(38)]
    sections.insert(16, f"## {title}\n\n" + "本次风向与原记录一致。\n\n" * 36)
    (d.data / name).write_text("\n\n".join(sections))
    launch(d, name, "854x700")

    def travel(action):
        d.send("scrollSeries", name, action)
        time.sleep(.22)
        log = d.send("scrollLog", name)
        d.record("chartTravel", action=action, **log)
        end = log["frames"][-1]
        assert end[1] < 1 if action == "up" else abs(end[1] + end[3] - end[2]) <= 1
        return log

    travel("down")
    travel("up")
    full = travel("down")["frames"][-1][2]
    assert d.send("clickChapter", name, title)["row"] >= 0
    assert not d.send("sidebar", name, "toggle")["open"]
    for size in ("640x700", "854x700"):
        d.send("size", name, size)
        time.sleep(.24)
        state = d.send("chapterTarget", name, title)
        d.check("Rewrapped heading stays aligned", state["visible"] and state["model"] == title
                and state["block"] == state["top"] and abs(state["y"] - 26) <= 1, state=state)
    d.record("chartResize", **d.send("scrollLog", name))
    resumed = travel("down")
    travel("up")
    reread = travel("down")
    spans = reread["spans"]
    d.check("Remounted drawings do not reflow at the same height", bool(spans.get("diagram"))
            and all(h == 0 for _, _, h in spans["diagram"]) and not spans.get("reflow"))
    drift = max(abs(f[2] - full) for log in (resumed, reread) for f in log["frames"] if f[6])
    d.check("Restored column keeps measured height through rereading", drift <= 1, full=full, drift=drift)
    d.stop()


def first_tables(d):
    # The initial TextKit estimate can fit in two screens even with several
    # more tables to come. Do not wait for pictures or ask for layout first.
    samples = DOCS / "design/samples"
    d.copy_sample(samples / TABLES, TABLES)
    picture = "图件 样本/座位分布.png"
    (d.data / picture).parent.mkdir(exist_ok=True)
    d.copy_sample(samples / picture, picture)
    launch(d, TABLES, "854x700")
    for step, action in enumerate(("down", "up", "down")):
        d.send("scrollSeries", TABLES, action)
        log = d.send("scrollLog", TABLES)
        d.record("coast", step=step, **log)
        events = [f for f in log["frames"] if f[6]]
        end = log["frames"][-1]
        assert events[0][6] == 1 and any(f[6] == 4 for f in events)
        assert end[1] < 1 if action == "up" else abs(end[1] + end[3] - end[2]) <= 1
        if not step:
            measured = log["spans"].get("measured", [])
            d.check("Prepare offscreen tables on first read",
                    bool(measured) and measured[-1][0] < events[-1][0] and end[2] > 2 * end[3]
                    and abs(measured[-1][2] - end[2]) <= 1, measured=measured, height=end[2])
            travel = metrics(log)
            d.check("No table thumb reversal during first descent", travel["back"] <= 1, metrics=travel)
        else:
            d.check("Stable table heights on return", max(abs(f[2] - end[2]) for f in events) <= 1)
    d.stop()


def first_diagrams(d):
    # A 125 pt input can mask a backwards thumb correction. Keep that
    # workload and separately cross the entire sample in smaller steps.
    os.environ["GLANCY_SCROLL_READING"] = "1"
    try:
        launch(d, NAME, "854x700")
    finally:
        os.environ.pop("GLANCY_SCROLL_READING")
    d.send("scrollSeries", NAME, "down")
    log = d.send("scrollLog", NAME)
    d.record("diagrams", **log)
    events = [f for f in log["frames"] if f[6]]
    end = log["frames"][-1]
    assert events[0][6] == 1 and events[-1][6] == 4 and log["spans"]["input"][1][2] == -32
    d.check("First descent reaches all diagrams",
            len(log["spans"]["mount"]) == 23 and abs(end[1] + end[3] - end[2]) <= 1)
    travel = metrics(log)
    tail = [abs(f[2] - end[2]) for f in events if f[1] >= 2 * end[2] / 3]
    d.check("Stable scroll range through the last third of the charts",
            travel["back"] <= 1 and bool(tail) and max(tail) <= 1, metrics=travel)
    d.stop()


def late_chart_height(d):
    # Finish an ordinary layout before the first diagram is requested.
    # Leave no budget to walk the document again after it grows.
    name, last = "forecast.md", "预报记录已归档。"
    notes = [f"第 {i} 天的水位与风力记录已核实。" for i in range(112)]
    chart = fence("mermaid", FLOW)
    (d.data / name).write_text("\n\n".join([*notes[:24], chart, *notes[24:], last]))
    launch(d, name, "854x700")
    until = time.monotonic() + 3
    while not d.send("exhaustAfterMeasurement", name)["finished"]:
        assert time.monotonic() < until, "Initial pass did not complete"
        time.sleep(.03)
    d.send("scrollSeries", name, "down")
    time.sleep(.2)
    log = d.send("scrollLog", name)
    d.record("lateChart", **log)
    spans = log["spans"]
    initial = spans["measured"][0][2]
    changes = spans.get("diagram", []) + spans.get("diagramAhead", [])
    end = log["frames"][-1]
    tail = [f for f in log["frames"] if f[6] and f[1] >= 2 * end[2] / 3]
    line = d.send("measure", name, last)
    d.check("Diagram growth reaches the scroll range before the last third",
            len(changes) == 1 and changes[0][2] > 0 and bool(tail)
            and abs(end[2] - initial - changes[0][2]) <= 1
            and max(abs(f[2] - end[2]) for f in tail) <= 1,
            changes=changes, first=initial, heights=sorted({f[2] for f in tail}), end=end[2])
    d.check("Budget stop preserves final line without more preparation",
            len(spans["measured"]) == 1 and bool(changes) and not any(t > changes[0][0] for t, _, _ in spans["prepare"])
            and abs(end[1] + end[3] - end[2]) <= 1 and line.get("visible") and 0 <= line["y"] < end[3],
            point=line)
    d.stop()


def navigation(d, name, width=920, idle=0, *, height=790):
    launch(d, name, width)
    if height != 790:
        d.send("size", name, f"{width}x{height}")
    if idle:
        time.sleep(idle)
    narrow = width < 680
    title = LAST if name == ARCH else XY

    def click(value):
        data = d.send("clickChapter", name, value)
        d.record("click", chapter=value, width=width, **data)
        assert data["floating"] == narrow and data["row"] >= 0

    def check(value, *, sidebar_open=True):
        state = d.send("chapterTarget", name, value)
        if narrow and not state["open"]:
            assert d.send("sidebar", name, "toggle")["floating"]
            state = d.send("chapterTarget", name, value)
        correct = state["open"] == sidebar_open and state["visible"] and state.get("model") == value
        if sidebar_open:
            correct = correct and state["rowLit"] and state.get("current") == state.get("marked") == value
        if name == ARCH and value == LAST:
            correct = correct and state["top"] == state["block"] and abs(state["y"] - 26) <= 1
        if name == NAME:
            chart = d.send("diagram", name, "22:")
            plot = chart.get("plot")
            d.check("last XY chart fits at document end", chart.get("chart") and chart["visible"]
                    and plot and plot[1] >= height - state["clip"] and plot[1] + plot[3] <= height
                    and state["y"] > 26 and at_end(state),
                    state=state, chart=chart)
        d.check("visible chapter and highlighted row" if sidebar_open else "heading after hiding sidebar",
                correct, chapter=value, state=state)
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
    d.record("jump", idle=idle, width=width, windowHeight=height, initial=initial, **log)
    if name == NAME:
        # The placeholder grows with the selected chart. Both the placeholder
        # and the final plot must reach EOF. Reclicking must not improve the fit.
        d.check("last heading initially at document end", initial["visible"] and at_end(initial), state=initial)
        click(title)
        repeated = check(title)
        d.check("repeated click keeps the settled XY heading", abs(repeated["y"] - settled["y"]) <= 1,
                before=settled, after=repeated)
    else:
        d.check("no off-screen diagram requested",
                not any(log["spans"].get(key) for key in ("request", "sizeRequest", "aheadRequest")))
    if not narrow:
        # Once the initial column has been measured, returning to it and
        # leaving it again can take a different path from a cold jump.
        for cycle in range(3 if idle and name == ARCH else 1):
            for shown in (False, True):
                assert d.send("sidebar", name, "toggle")["open"] == shown
                time.sleep(.15)
                state = check(title, sidebar_open=shown)
                if idle and name == ARCH:
                    d.record("chapterRewrap", cycle=cycle, shown=shown, state=state,
                             **d.send("scrollLog", name))
    if name == ARCH:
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
        if not narrow:
            assert not d.send("sidebar", name, "toggle")["open"]
            assert d.send("sidebar", name, "toggle")["open"]
            time.sleep(.15)
            reopened = d.send("chapterTarget", name, title)
            d.check("reopening sidebar does not restore a cancelled jump", reopened["model"] != title
                    and reopened["model"] == reopened["current"] and not reopened["rowLit"], state=reopened)

            # A cold jump can leave no fully measured column. Isolate the
            # fold from the opening estimate and exercise immediate input.
            first = d.send("clickBoundary", name, "first")
            landing = check("Glancy 架构设计")
            before = d.send("scrollLog", name)
            d.record("beforeFold", first=first, landing=landing, **before)
            d.check("first heading at document start",
                    first["row"] == first["block"] == first["selectedBlock"] == landing["block"] == 0
                    and first["occurrence"] == 1 and abs(landing["origin"]) <= 1)
            assert not d.send("sidebar", name, "toggle")["open"]
            d.send("scrollSeries", name, "flick")
            after = d.send("scrollLog", name)
            d.record("afterFold", **after)
            spans = after["spans"]
            travel = metrics(after)
            d.check("fold at document start restores the scroll range",
                    after["column"] > before["column"] and not spans.get("skipHeading")
                    and (spans.get("seed") or spans.get("reuse"))
                    and after["frames"][-1][1] > after["frames"][0][3] and travel["back"] <= 1,
                    metrics=travel)
    d.stop()


def delayed(d, *, target, scroll_away):
    # Unlike a direct clip mutation, the key goes through DocumentWindow
    # while the title is still on screen and a chart is pending.
    name, title = "delayed.md", "归档记录"
    content = "## 归档记录\n\n阅读到这里。\n"
    diagram = fence("mermaid", FLOW)
    (d.data / name).write_text("# 工作记录\n\n" + "前文段落。\n\n" * 45
                               + (content + diagram if target else diagram + content))
    launch(d, name)
    if target:
        d.send("size", name, "920x500")
    d.send("holdDiagram", name)
    assert d.send("clickChapter", name, title)["row"] > 0
    assert d.state(name, lambda state: state["held"])["held"]
    chosen = d.send("chapterTarget", name, title)
    d.check("bottom clamp selects visible row", chosen["rowLit"] and chosen["visible"]
            and chosen["model"] == title and chosen["y"] > 26 and at_end(chosen), state=chosen)
    if scroll_away:
        assert d.send("key", name, "up")["delivered"]
        moved = d.send("chapterTarget", name, title)
    d.send("release", name)
    assert wait_diagram(d, name, 0)["chart"]
    after = d.send("chapterTarget", name, title)
    if scroll_away:
        d.check("key cancels follow before delayed fill", moved["origin"] < chosen["origin"] and moved["visible"]
                and abs(moved["origin"] - after["origin"]) <= 1 and after["current"] != title
                and not after["rowLit"], moved=moved, after=after)
    else:
        # Growth before the title must not shift it. Growth below it can
        # turn a short final section into one that fills the whole viewport.
        expected = 26 if target else chosen["y"]
        d.check("align after target grows" if target else "stable title after preceding chart grows",
                after["visible"] and after["rowLit"] and after["model"] == title
                and abs(after["y"] - expected) <= 1, before=chosen, after=after)
    d.stop()


def cases():
    case = validation.Case
    result = [case("boundary-" + sample, seconds, purpose, partial(geometry_boundaries, sample=sample + ".md"))
              for sample, seconds, purpose in [
                  ("listing", 2, "离屏代码块"), ("long-run", 2, "超预算长段"),
                  ("wide-run", 2, "宽字形段与末行"), ("paragraphs", 4, "多段首读")]]
    result.extend([
        case("drag-tables", 2, "预排期间表格远拖", drag_during_measurement),
        case("rewrap-charts", 11, "重挂图表和恢复列宽", rewrapped_charts),
        case("first-tables", 2, "表格首读和往返", first_tables),
        case("first-diagrams", 7, "图表小步首读", first_diagrams),
        case("late-chart", 2, "预算耗尽后图表增高", late_chart_height),
        case("nav-wide", 4, "宽窗目录与回顶收栏首滚", partial(navigation, name=ARCH)),
        case("nav-narrow", 2, "窄窗目录", partial(navigation, name=ARCH, width=580)),
        case("nav-idle", 8, "静置后重复收放与回顶首滚", partial(navigation, name=ARCH, idle=3)),
        case("nav-diagrams", 2, "图表目录", partial(navigation, name=NAME)),
        case("nav-short", 4, "低窗目录与回顶收栏首滚", partial(navigation, name=ARCH, width=856, height=706)),
        case("nav-short-diagrams", 2, "低窗图表目录", partial(navigation, name=NAME, width=856, height=706)),
    ])
    for target in (False, True):
        for away in (False, True):
            name = "delayed-" + ("target" if target else "before") + ("-cancel" if away else "")
            result.append(case(name, 1, "回填前滚走取消定位" if away else "回填后保持定位",
                               partial(delayed, target=target, scroll_away=away)))
    for label, seconds, purpose, actions, options in [
        ("reread", 13, "首读、回顶和复读", ["down", "up", "down"], {}),
        ("reread-sidebar", 14, "展开目录往返", ["down", "up", "down"], dict(dock=True)),
        ("idle", 8, "静置后首读", ["down"], dict(idle=3)),
        ("reverse", 3, "快滑惯性与换向", ["flick", "reverse"], {}),
        ("drag", 1, "滑块远拖", ["drag"], {}),
    ]:
        result.append(case(label, seconds, purpose, partial(scroll, name=ARCH, actions=actions, **options)))
    for label, filename, seconds in [
        ("plain", "plain.md", 4), ("no-tables", "no-tables.md", 4), ("no-charts", "no-charts.md", 5),
        ("tables", "tables.md", 3), ("diagrams", NAME, 3), ("standard", MD, 7), ("longer", "longer.md", 17),
    ]:
        result.append(case("control-" + label, seconds, "首读对照 " + filename,
                           partial(scroll, name=filename, actions=["down"]), optional=True))
    result.append(case("control-periodic", 10, "周期混排首读范围与末行", periodic_blocks, optional=True))
    return result


def finish(d):
    subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme.sidebar"],
                   capture_output=True)


def main(argv=None):
    parser = argparse.ArgumentParser(allow_abbrev=False)
    parser.add_argument("--controls", action="store_true")
    validation.options(parser)
    plan = validation.select(parser, parser.parse_args(argv), "scroll", cases(), ["reread"],
                             ["boundary-wide-run", "drag-tables", "first-tables", "first-diagrams", "nav-narrow",
                              "delayed-before-cancel", "reread", "reread-sidebar", "reverse"])
    validation.execute(plan, samples, finish)


if __name__ == "__main__":
    main()
