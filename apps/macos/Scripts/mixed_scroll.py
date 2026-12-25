"""Immediate, locally dispatched scroll events in an isolated Bench window."""
import hashlib
import math
import os
import subprocess

from bench import APP, Driver, workspace
from clean import result_dir
from image_compatibility import strip
from mermaid import wait_diagram

MIX = "harbour.md"
CHAPTER = "换班"


def fixture(d):
    strip(d.data / "pier.png", 0, 900, 500)
    notes = "\n\n".join(f"第 {i} 次测量。潮位变化很慢，记录风向、能见度和船只靠泊的时间。" * 3 for i in range(10))
    source = fr"""# 港口记录

{notes}

<details>
<summary>仪器校验</summary>
<p>校验用的短句 🔭 和备用传感器。</p>
</details>

## 潮汐

月平均值 $x_0$，下一次观测 $x_1$。

| 时段 | 水位 | 能见度 |
| --- | ---: | --- |
| 清晨 | 3.2 | 正常 |
| 傍晚 | 4.9 | 低 |

![栈桥](pier.png)

```python
def wave(x):
    return 2 * x + 1
```

## {CHAPTER}

{notes}

<img src="pier.png" width="420" alt="归港">

$$
\frac{{1}}{{2}} + \sqrt{{3}}
$$

```mermaid
flowchart LR
 A[测量] --> B[记录] --> C[校验]
```

## 日报

{notes}

![天气](https://images.glancy.dev/weather)

{notes}
"""
    doc = d.data / MIX
    doc.write_text(source)
    return doc


def percentile(values, fraction):
    return sorted(values)[math.ceil(fraction * len(values)) - 1]


def metrics(log):
    events = [f for f in log["frames"] if f[6]]
    pairs = list(zip(events, events[1:]))
    gaps = [b[0] - a[0] for a, b in pairs]
    cpu = [b[9] - a[9] for a, b in pairs]
    trail = events + [log["frames"][-1]]
    heights = [f[2] for f in trail]
    steps = [abs(a - b) for a, b in zip(heights, heights[1:])]
    # Compare the real scroller only in the document, outside rubber banding.
    back = [a[5] - b[5] for a, b in pairs if a[7] < 0 and 0 <= a[1] <= a[2] - a[3]
            and 0 <= b[1] <= b[2] - b[3]]
    return dict(start=heights[0], end=heights[-1], changes=sum(x > 0 for x in steps), jump=max(steps),
                length=100 * (max(f[4] for f in trail) - min(f[4] for f in trail)),
                back=100 * max([0] + back), gaps=[percentile(gaps, p) for p in (.95, .99, 1)],
                earlyLate=sum(b[0] - a[0] > 25 and a[0] - events[0][0] < 250 for a, b in pairs),
                late=sum(x > 25 for x in gaps), cpu=[percentile(cpu, p) for p in (.95, .99, 1)])


def preferences(d):
    subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme.sidebar"],
                   capture_output=True)


def exercise(d, doc, case, *, width=854, mode="normal", trial=1, plan="full", chapter=CHAPTER):
    preferences(d)
    os.environ.update(GLANCY_SCROLL=f"{width}x700", GLANCY_SCROLL_LIGHT="1", GLANCY_SCROLL_NETWORK=mode)
    name = doc.name
    group = dict(case=case, trial=trial, width=width, mode=mode, plan=plan)
    ready = d.launch(name, True, folder=doc.parent, foreground=True)
    d.record("open", **group, **ready)
    results = {}

    def series(step, action):
        d.send("scrollSeries", name, action)
        log = d.send("scrollLog", name)
        events = [f for f in log["frames"] if f[6]]
        assert events[0][6] == 1 and any(f[6] == 4 for f in events)
        assert log["light"] and log["layout"]["size"] == 17 and log["layout"]["spacing"] == "standard"
        if action == "flick":
            assert {11, 12, 13}.issubset({f[6] for f in events})
        result = metrics(log)
        d.record("trace", step=step, action=action, metrics=result, **group, **log)
        results[step] = log

    def toggle():
        opened = d.send("sidebar", name, "toggle")
        assert opened["open"] and opened["floating"] == (width < 680)
        assert not d.send("sidebar", name, "toggle")["open"]

    if plan == "flick":
        series("quick", "flick")
        series("reverse", "reverse")
    else:
        series("first", "down")
        if plan != "first":
            series("return", "up")
            series("second", "down")
        if plan in ("full", "switch"):
            series("up", "up")
            toggle()
            series("top", "down")
            series("home", "up")
            series("middle", "middle")
            toggle()
            series("resume", "down")
            series("back", "up")
            for _ in range(3):
                toggle()
            series("repeat", "down")
            if plan == "full":
                hit = d.send("clickChapter", name, chapter)
                assert hit["row"] >= 0 and not hit["floating"]
                assert not d.send("sidebar", name, "toggle")["open"]
                series("chapter", "down")
                series("restart", "up")
                d.send("size", name, "740x700")
                series("resize", "down")
    # Never inspect text or wait for resources before the input series.
    network = d.send("networkImages", name)
    d.record("network", **group, **network)
    assert not network["unsafe"]
    if plan not in ("flick", "first"):
        state = d.state(name)
        assert not state["memory"]
        d.record("settled", **group, **{k: state.get(k) for k in (
            "picture", "pendingImages", "imageSizes", "footprint", "peakFootprint", "memory")})
        if case == "synthetic" and mode == "normal":
            d.check("all three images loaded with one isolated request", network["requests"] == 1
                    and state["picture"] == [True] * 3 and not state["pendingImages"])
    d.stop()
    return results


def check(d, logs, width):
    first = logs["first"]
    initial = metrics(first)
    end = first["frames"][-1]
    d.check("first pass measures through collapsed content and math",
            bool(first["spans"].get("measured")) and bool(first["spans"].get("inlineMath"))
            and abs(end[1] + end[3] - end[2]) <= 1, metrics=initial)
    work = first["spans"]
    ahead = work.get("aheadRequest", [])
    drawings = work.get("sizeRequest", [])
    d.check("single drawing request during forward reading before mount",
            len(drawings) == 1 and work.get("chartBind") and drawings[0][2] > 100
            and work["input"][0][0] < drawings[0][0] < work["chartBind"][0][0])
    d.check("single nearby chart request after first input and before mount",
            len(ahead) == 1 and 100 < ahead[0][2] <= 2 * end[3] and work.get("chartBind")
            and work["input"][0][0] < ahead[0][0] < work["chartBind"][0][0],
            distance=[event[2] for event in ahead])
    d.check("rereading and switching reuse the drawing without another speculative request",
            not any(logs[step]["spans"].get(key) for step in ("second", "top", "resume", "repeat")
                    for key in ("aheadRequest", "sizeRequest")))
    panels = work.get("panelAhead", [])
    d.check("prepare a single unbound panel and reuse it at first mount",
            len(panels) == 1 and work.get("panelReuse") and not work.get("panelInit")
            and ahead[0][0] <= panels[0][0] < work["panelReuse"][0][0]
            and not any(logs[step]["spans"].get("panelAhead") for step in ("second", "top", "resume", "repeat")))
    for steps in (("first",), ("second",), ("top",), ("middle", "resume")):
        spans = [logs[step]["spans"] for step in steps]
        d.check(steps[-1] + " mounts the chart without measuring hidden source",
                any(s.get("chartBind") for s in spans) and not any(s.get("chartSourceWidth") for s in spans))
    # The generated document includes two local references, a remote image,
    # a chart and formulas. Real size changes are included in these bounds.
    d.check("first pass scroll range", initial["jump"] <= end[2] * .10 and initial["changes"] <= 6
            and initial["length"] <= 2 and initial["back"] <= 1, metrics=initial)
    height = logs["second"]["frames"][-1][2]
    for key in ("second", "top", "resume", "repeat", "chapter"):
        if key == "chapter" and width != 854:
            continue
        trace = logs[key]
        finished = trace["frames"][-1]
        drift = max(abs(f[2] - height) for f in trace["frames"])
        d.check(key + " keeps stable height through bottom", drift <= 1 and
                abs(finished[1] + finished[3] - height) <= 1 and metrics(trace)["back"] <= .1,
                drift=drift, height=height)
    middle = logs["middle"]["frames"][-1]
    resumed = logs["resume"]["frames"][0]
    d.check("round trip at mid-page", middle[3] < middle[1] < height - middle[3]
            and abs(resumed[1] - middle[1]) <= 1, before=middle, after=resumed)
    changes = logs["repeat"]["spans"].get("rewrap", [])
    d.check("three switches with corresponding column changes",
            (len(changes) == 6 and changes[0][2] < first["column"] == changes[-1][2])
            if width == 854 else not changes, widths=changes)


def distant_heights(d, trial=1):
    doc = d.data / "observation.md"
    notes = "\n\n".join(f"观测台 {i}。夜间的云量与风速按小时记录，日出时复核。" * 4 for i in range(42))
    doc.write_text("# 天文台\n\n" + notes + r"""

## 镜头与日照

```mermaid
flowchart TD
 A[开机] --> B[取景] --> C[记录] --> D[归档]
```

$$
\frac{1}{2} + \sqrt{3}
$$

```mermaid
sequenceDiagram
 镜头->>记录仪: 图像
 记录仪-->>镜头: 时间
```

$$
\sum_{i=1}^{n} i^2
$$

""" + "记录保存到次年。\n\n" * 22)
    logs = exercise(d, doc, "distant", plan="twice", trial=trial)
    first, second = logs["first"], logs["second"]
    settled = second["frames"][-1][2]
    for step, log in (("first", first), ("second", second)):
        tail = [f for f in log["frames"] if f[1] >= settled / 2]
        drift = max((abs(f[2] - settled) for f in tail), default=None)
        d.check(step + " keeps the measured scroll range through distant graphs and equations",
                drift is not None and drift <= 1 and abs(tail[-1][1] + tail[-1][3] - settled) <= 1,
                drift=drift, height=settled)
    providers = [int(event[2]) for event in first["spans"]["provider"]]
    d.check("both diagrams and both display formulas mount", providers.count(3) == providers.count(4) == 2)
    work = first["spans"]
    sized = work.get("diagramAhead", []) + work.get("mathAhead", [])
    d.check("resolve sizes before any provider and reuse on the second pass",
            len(work.get("diagramAhead", [])) == len(work.get("mathAhead", [])) == 2
            and max(row[0] for row in sized) < work["provider"][0][0]
            and not any(second["spans"].get(k) for k in ("sizeRequest", "diagramAhead", "mathAhead")))


def chart_source(d):
    name = "route.md"
    source = "flowchart LR\n" + " --> ".join(f"Stop{i}" for i in range(18)) + "\n"
    (d.data / name).write_text("# 航线\n\n```mermaid\n" + source + "```\n\n" + "每日航线。\n\n" * 40)
    preferences(d)
    d.launch(name, True, foreground=True)
    chart = wait_diagram(d, name, 0)
    before = d.send("scrollLog", name)
    shown = d.send("diagram", name, "source")
    after = d.send("scrollLog", name)
    d.check("wide source fits on first reveal and copies intact",
            chart["chart"] and chart["intact"] and not before["spans"].get("chartSourceWidth")
            and shown["source"] and shown["intact"] and shown["sourceWidth"] > after["column"]
            and len(after["spans"].get("chartSourceWidth", [])) == 1
            and d.send("diagram", name, "copy")["copy"] == source)
    d.stop()


def inside_picture(d):
    # A cropped firstRect would report zero instead of the part already read.
    os.environ.update(GLANCY_SCROLL="854x700", GLANCY_SCROLL_LIGHT="1", GLANCY_SCROLL_NETWORK="normal")
    name = "photo.md"
    (d.data / name).write_text("# 路线图\n\n![全景](pier.png)\n\n" + "沿着海岸走。\n\n" * 80)
    preferences(d)
    d.launch(name, True, foreground=True)
    d.send("scrollSeries", name, "down")
    d.send("scrollSeries", name, "up")
    d.send("mdScroll", name, 210)
    before = d.send("scrollLog", name)["frames"][-1]
    assert d.send("sidebar", name, "toggle")["open"]
    assert not d.send("sidebar", name, "toggle")["open"]
    d.send("scrollSeries", name, "down")
    log = d.send("scrollLog", name)
    d.record("picture", **log)
    after = log["frames"][0]
    d.check("return to same point inside a tall picture", 209 <= before[1] <= 211
            and abs(after[1] - before[1]) <= 1 and abs(after[2] - before[2]) <= 1, before=before, after=after)
    d.stop()


def late_picture(d):
    # Release a single image above or below the viewport, after rewrapping
    # a measured document. The test controls the read, not the scroll clock.
    strip(d.data / "slow.png", 3, 640, 240)
    name, helper = "bay.md", "harbour-office.md"
    (d.data / helper).write_text("# 码头\n\n" + "码头记录。\n\n" * 26)
    (d.data / name).write_text("# 海湾\n\n" + "靠岸前。\n\n" * 15 + "![航标](slow.png)\n\n"
                               + "".join(f"记录 {n}。\n\n" for n in range(84)))
    for below in (False, True):
        preferences(d)
        d.launch(helper, True, foreground=True)
        d.send("imageRead", helper, "arm")
        d.launch(name, foreground=True)
        d.send("scrollSeries", name, "down")
        d.send("scrollSeries", name, "up")
        assert d.send("sidebar", name, "toggle")["open"]
        assert not d.send("sidebar", name, "toggle")["open"]
        d.send("scrollSeries", name, "middle")
        if not below:
            d.send("scrollSeries", name, "up")
        assert d.send("imageRead", name)["held"]
        block = d.state(name)["topBlock"]
        before = d.send("scrollLog", name)["frames"][-1]
        d.send("imageRead", name, "release")
        loaded = d.state(name, lambda x: x.get("picture") == [True])
        log = d.send("scrollLog", name)
        after = log["frames"][-1]
        d.record("arrival", below=below, before=before, **log)
        # A 240 pt image replaces a 212 pt reservation in this column.
        d.check("late image keeps paragraph and adjusts only its own height",
                (block > 16 if below else block == 0) and loaded["topBlock"] == block
                and abs(after[1] - before[1] - (28 if below else 0)) <= 1
                and abs(after[2] - before[2] - 28) <= 1, below=below, before=before, after=after)
        d.stop()


def image_below_picture(d):
    # Releasing the lower picture must not scroll a partially clipped upper
    # picture into full view and immediately undo that scroll.
    name, helper = "panorama.md", "harbour-office.md"
    (d.data / name).write_text("# 风景\n\n![岸边](pier.png)\n\n![船](slow.png)\n\n" + "航行记录。\n\n" * 60)
    preferences(d)
    d.launch(helper, True, foreground=True)
    d.send("imageRead", helper, "arm")
    d.launch(name, foreground=True)
    assert d.state(name, lambda r: r["picture"][0])["picture"] == [True, False]
    assert d.send("imageRead", name)["held"]
    d.send("mdScroll", name, 290)
    before = d.send("scrollLog", name)["frames"][-1]
    d.send("imageRead", name, "release")
    loaded = d.state(name, lambda r: all(r["picture"]))
    log = d.send("scrollLog", name)
    after = log["frames"][-1]
    corrections = [row[2] for row in log["spans"].get("restore", [])]
    d.record("below-picture", before=before, **log)
    d.check("lower image never displaces an already aligned clipped picture",
            loaded["picture"] == [True, True] and loaded["topBlock"] == 1
            and abs(before[1] - 290) <= 1 and abs(after[1] - before[1]) <= 1
            and all(abs(delta) <= 1 for delta in corrections),
            before=before[1], after=after[1], corrections=corrections)
    d.stop()


def scroll_after_deletion(d):
    # A save removes both the current paragraph and its chapter. Once the
    # reader scrolls away, releasing the image must not restore that fraction.
    name = "watch.md"
    path = d.data / name
    start = "出航记录。\n\n" * 40
    end = "# 返航\n\n" + "入港记录。\n\n" * 40
    path.write_text(start + "# 夜班\n\n换班地点在灯塔。\n\n" + end)
    preferences(d)
    d.launch(name, True, foreground=True)
    d.send("anchor", name, "换班地点")
    d.send("imageRead", name, "arm")
    replacement = path.with_suffix(".pending")
    replacement.write_text(start + "![海面](slow.png)\n\n" + end)
    replacement.replace(path)
    d.wait("updated")
    restored = d.state(name)
    assert "比例" in restored["hint"] and restored["fraction"] > .2
    d.send("scrollSeries", name, "up")
    assert d.send("imageRead", name)["held"]
    top = d.send("scrollLog", name)["frames"][-1]
    d.send("imageRead", name, "release")
    loaded = d.images_ready(name)
    after = d.send("scrollLog", name)["frames"][-1]
    d.check("scroll cancels proportional fallback during image load", loaded["picture"] == [True]
            and abs(top[1]) <= 1 and abs(after[1]) <= 1, before=top, after=after)
    d.stop()


def main():
    with result_dir("mixed-scroll") as output, workspace(output) as tmp:
        d = Driver(tmp, output)
        try:
            strip(d.data / "sample.png", 4, 640, 240)
            doc = fixture(d)
            d.record("build", binary=hashlib.sha256((APP / "Contents/MacOS/Glancy").read_bytes()).hexdigest())
            for width in (854, 1160, 580):
                logs = exercise(d, doc, "synthetic", width=width, plan="full" if width == 854 else "switch")
                check(d, logs, width)
            logs = exercise(d, doc, "synthetic", plan="flick")
            flick = metrics(logs["quick"])
            d.check("first flick through momentum", flick["back"] <= 1 and flick["length"] <= 2, metrics=flick)
            distant_heights(d)
            chart_source(d)
            inside_picture(d)
            late_picture(d)
            image_below_picture(d)
            scroll_after_deletion(d)
            if d.failures:
                raise SystemExit(1)
        finally:
            d.stop()
            preferences(d)


if __name__ == "__main__":
    main()
