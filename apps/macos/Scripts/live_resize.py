"""Opt-in WindowServer drag. Geometry alone cannot detect cached glyphs at the old origin."""
from functools import partial
import os
import re
import subprocess
import time

from bench import ROOT, now
from resize_checks import (coverage as reading_coverage, first_wrap, release_tail, reversal, scroll_range,
                           table_continuity, thumb_back)
import validation

SAMPLE = """## Horizon 09

晴天观测  日照记录

`RecentDocuments`

[NSDocumentController.shared](#horizon)

| 场地 | 记录 | 状态 |
| --- | --- | --- |
| 岩石 | 北侧 | 正常 |

> 风速七级

- [x] 已检查仪器

---

```text
First line
```
"""


def edges(pixels, width, capped):
    # Nominal-resolution sRGB. Short runs fit even at 360 pt. Measure the ink
    # separately from the darker fill, rule, and underline in the same image.
    def edge(top, bottom, threshold, channel=0, *, trailing=False):
        pattern = re.compile(b"[" + bytes([threshold]) + b"-\xff]")
        left, right = 4, width - 20  # skip corner masks and the scroll indicator
        xs = []
        for y in range(top, bottom):
            start = (y * width + left) * 4 + channel
            row = pixels[start:start + (right - left) * 4:4]
            hit = pattern.search(row[::-1] if trailing else row)
            if hit:
                xs.append(right - 1 - hit.start() if trailing else left + hit.start())
        return max(xs, default=None) if trailing else min(xs, default=None)

    result = dict(title=edge(86, 118, 135), paragraph=edge(135, 160, 135),
                  code=edge(182, 201, 135), fill=edge(182, 201, 40),
                  link=edge(223, 239, 155, 2), underline=edge(240, 244, 55, 2),
                  table=edge(266, 286, 40), tableEnd=edge(266, 286, 40, trailing=True),
                  quote=edge(376, 398, 75), task=edge(426, 441, 75),
                  rule=edge(465, 470, 40), block=edge(508, 552, 40))
    if capped:
        # A correct leading edge can still hide a clipped trailing edge.
        # Check all 43 glyphs, including the last one near the column limit.
        ink = bytearray(width)
        for y in range(592, 620):
            row = pixels[y * width * 4:(y + 1) * width * 4:4]
            for run in re.finditer(b"[\x87-\xff]+", row[4:-20]):
                ink[run.start() + 4:run.end() + 4] = b"1" * len(run[0])
        glyphs = list(re.finditer(b"1+", ink))
        result["lineEnd"] = glyphs[-1].end() - 1 if len(glyphs) == 43 else None
    return result


def cases():
    return [validation.Case("horizontal", 18, "左右边缘、居中、换行及独立计时", horizontal),
            *[validation.Case(name, seconds, reason, partial(reading_resize, case=name), optional)
              for name, seconds, reason, optional in [
                  ("marked-end", 7, "贴底两抓和标记画面", False),
                  ("plain-end", 7, "纯文贴底覆盖和末行", False),
                  ("direct-reread", 9, "混排异宽回顶复读", False),
                  ("partial-hold", 5, "按住往返、中段折返", False),
                  ("partial-split", 5, "两抓恢复、中段折返", False),
                  ("partial-late", 6, "两抓间补一次非实时换行，收尾后折返", True),
                  ("release-tail", 4, "目录直达末节后拖窄，核对首滚前的剩余距离", True),
                  ("wrap-boundary", 5, "同窗仅移动边距和跨换行临界点", True),
              ]]]


def prepare(d):
    if os.getenv("GLANCY_BENCH_DRAG") != "1":
        raise validation.Blocked("此组会移动系统指针，请在空闲桌面显式设置 GLANCY_BENCH_DRAG=1")
    sender = d.tmp / "BenchResize"
    subprocess.run(["swiftc", "-module-cache-path", ROOT / ".build/modules",
                    ROOT / "Scripts/BenchResize.swift", "-o", sender], check=True)


def check_drag(process):
    if process.returncode in (2, 3, 4):
        raise validation.Blocked(f"系统拖窗未完成，请检查已有事件权限、窗口位置和前台状态 ({process.returncode})")
    if process.returncode:
        raise subprocess.CalledProcessError(process.returncode, process.args)


def run_drag(command):
    process = subprocess.run(command, stdout=subprocess.PIPE)
    check_drag(process)
    return process.stdout


def horizontal(d):
    sender = d.tmp / "BenchResize"
    name = "Horizon.md"
    (d.data / name).write_text("前言。\n\n" * 90 + SAMPLE + "\n" + "田" * 43 + "\n\nEnd.\n\n" * 40)
    d.launch(name, True, foreground=True)
    d.send("theme", name, "深色")
    d.send("size", name, "920x710")
    time.sleep(.3)
    d.send("anchor", name, "Horizon")
    time.sleep(.4)

    def capture(label, save=False):
        info = d.send("resizeFrame", name, "save" if save else "")
        w, h = info["pixels"]
        data = (d.tmp / "window.rgba").read_bytes()
        assert len(data) == 4 * w * h
        if save:
            image, = d.tmp.glob("check-*.png")
            image.rename(d.output / f"{label}-{w}-1.png")
        return info, edges(data, w, w - (info["window"] - info["clip"]) >= 804)

    head, initial = capture("initial", True)
    assert all(x is not None for x in initial.values()) and head["column"] == 750
    assert abs(head["origin"] - (head["clip"] - 750) / 2) <= 1
    assert abs(initial["table"] - head["origin"]) <= 1 and len(head["blocks"]) == 2
    assert abs(initial["tableEnd"] + 1 - head["origin"] - 750) <= 1
    assert 740 <= initial["lineEnd"] - head["origin"] < 750
    top = min(block[1] for block in head["blocks"])
    gutter = head["window"] - head["clip"]
    reference = {key: x - head["origin"] for key, x in initial.items()}
    d.record("initial", frame=head, edges=initial)

    for side, narrow in [("right", 854), ("left", 360), ("right", 360)]:
        label = f"{side}-{narrow}"
        setup = d.send("resizeEdge", name, side)
        wide = min(1300, int(setup["limit"]))
        assert wide >= 1100
        samples, errors, missing = [], [], []
        saved = False

        def check(info, positions):
            # WindowServer can still be presenting the preceding size. Use the
            # width of the actual composite, never the next requested width.
            w = info["pixels"][0]
            area = w - gutter
            column = min(750, area - (42 if w < 460 else 54))
            left = (area - column) / 2
            delta = {k: x - reference[k] - left for k, x in positions.items() if x is not None}
            if "tableEnd" in delta:
                delta["tableEnd"] += 750 - column
            absent = sorted(positions.keys() - delta.keys())
            d.record(label, frame=info, edges=positions, delta=delta, missing=absent)
            missing.extend(absent)
            errors.append(max(map(abs, delta.values()), default=0))

        command = [sender, str(d.pid), str(setup["window"]), side, str(wide), str(narrow)]
        with subprocess.Popen(command) as drag:
            while drag.poll() is None:
                save = not saved and bool(samples) and samples[-1] >= wide - 50
                info, positions = capture(label, save)
                saved = saved or save
                if info["live"] and info["textLive"]:
                    samples.append(info["pixels"][0])
                    check(info, positions)
            check_drag(drag)
        time.sleep(.15)
        final, positions = capture(label)
        check(final, positions)
        aligned = len(final["blocks"]) == 2 and abs(min(b[1] for b in final["blocks"]) - top) <= 1
        d.check(label, len(set(samples)) >= 8 and min(samples) <= narrow + 1 and max(samples) >= wide - 1
                and final["pixels"][0] == (1000 if side == "left" else 920)
                and not final["live"] and aligned and not missing and max(errors) <= 1,
                frames=len(samples), distinct=len(set(samples)), missing=sorted(set(missing)),
                maximum=max(errors[:-1], default=None), shifted=sum(e > 1 for e in errors[:-1]),
                released=errors[-1], anchor=aligned)

    # Repeat the last sweep with no capture or inspection during the drag.
    # Each sample is [start ms, elapsed ms, width, reflow, live] in setFrameSize.
    d.send("resizeTiming", name, "start")
    run_drag(command)
    timed = d.send("resizeTiming", name, "stop")
    d.record("timing", data=timed)
    durations = [[], []]
    for _, elapsed, _, reflow, live in timed["samples"]:
        if live:
            durations[reflow].append(elapsed)
    d.check("timed centering and wrapping", all(len(values) >= 8 for values in durations),
            calls=list(map(len, durations)))
    d.stop()


def check_reading_frames(d, log):
    passed, details = reading_coverage(log)
    d.check("Painted viewport contains the reading character", passed, **details)
    check_scroll_range(d, log)


def check_scroll_range(d, log):
    passed, details = scroll_range(log)
    d.check("System scroller follows the live document range", passed, **details)


def reading_resize(d, case):
    """Actual edge tracking with a reading position set by the selected case."""
    os.environ.update(GLANCY_SCROLL="854x700", GLANCY_SCROLL_LIGHT="1", GLANCY_SCROLL_NETWORK="normal",
                      GLANCY_SCROLL_DETAIL="1")
    sender = d.tmp / "BenchResize"
    last = "本站观测已归档。"

    def open_at(name, blocks, action):
        (d.data / name).write_text("\n\n".join([*blocks, last]) + "\n")
        d.launch(name, True, foreground=True)
        setup = d.send("resizeEdge", name, "right")
        d.send("scrollSeries", name, action)
        first = d.send("scrollLog", name)
        assert first["column"] == 750 and not d.state(name)["memory"]
        d.record("approach", action=action, log=first)
        if action == "approachEnd":
            end = first["frames"][-1]
            phases = {f[6] for f in first["frames"]}
            d.check("Finger and momentum reach the last screen before dragging",
                    {1, 2, 4, 11, 12, 13} <= phases and end[1] > end[3]
                    and abs(end[1] + end[3] - end[2]) <= 1, end=end[1:4])
        return [sender, str(d.pid), str(setup["window"])], first

    def check_between_drags(log):
        begins, ends = (log["spans"][k] for k in ("dragBegin", "dragEnd"))
        d.check("Reading position holds between grips",
                len(begins) == len(ends) == 2 and abs(begins[1][2] - ends[0][2]) <= 1,
                begins=begins, ends=ends)

    notes = [f"站点 {i:03d}  " + "天文台值班员在清晨完成了气温和湿度记录。" * (2 + i % 4)
             + "沿岸海浪平缓，海面无结冰。" for i in range(230)]
    plain = notes.copy()
    notes[-5] = "[潮汐记录](#tide)" + notes[-5]

    if case in ("partial-hold", "partial-split", "partial-late"):
        legs = ("roundtrip",) if case == "partial-hold" else ("narrow", "restore")
        return partial_reread(d, sender, plain, last, legs, late=case == "partial-late")

    if case == "wrap-boundary":
        name = "Boundary.md"
        sender_args, approach = open_at(name, plain, "lower")
        return wrap_boundary(d, name, plain, sender_args, approach)

    def composite():
        frame = d.send("resizeFrame", name)
        width, height = frame["pixels"]
        data = (d.tmp / "window.rgba").read_bytes()
        assert len(data) == 4 * width * height
        return frame["live"] and frame["textLive"], width, height, data

    def sample_drag(leg, measure):
        samples = []
        with subprocess.Popen([*sender_args, leg, "854", "580"], stdout=subprocess.PIPE) as drag:
            while drag.poll() is None:
                live, width, height, data = composite()
                if live:
                    samples.append([width, measure(width, height, data)])
            check_drag(drag)
        return samples

    if case == "marked-end":
        # One blue local link in otherwise plain wrapping text. Capture the
        # actual composite first. A correct final layout cannot hide a blank frame.
        name = "Stations.md"
        sender_args, _ = open_at(name, notes, "approachEnd")

        def marker(width, height, data):
            ys = []
            for y in range(60, height):
                start = (y * width + 20) * 4
                red = data[start:start + 112 * 4:12]
                blue = data[start + 2:start + 112 * 4:12]
                if sum(b > r + 45 for r, b in zip(red, blue)) >= 2:
                    ys.append(y)
            return ys[0] if ys else None

        initial = marker(*composite()[1:])
        assert initial is not None
        for leg in ("narrow", "restore"):
            samples = sample_drag(leg, marker)
            final = marker(*composite()[1:])
            d.record("ink", leg=leg, samples=samples, initial=initial, final=final)
            points = [initial, *(y for _, y in samples), final]
            # One additional wrapped line per paragraph before the marker is normal.
            d.check("Visible reading line during " + leg, len(set(w for w, _ in samples)) >= 8
                    and None not in points and max(points) - min(points) <= 60
                    and (leg != "restore" or abs(final - initial) <= 1),
                    frames=len(samples), missing=points.count(None), initial=initial, final=final)
            # Compare the last composite with the released one at the same
            # width. A last step across a line break can otherwise add one row.
            width = 580 if leg == "narrow" else 854
            d.check("No snap on release after " + leg, bool(samples) and final is not None
                    and samples[-1][1] is not None
                    and abs(final - samples[-1][1]) <= (1 if samples[-1][0] == width else 30),
                    last=samples[-1:] or None, final=final)
        log = d.send("scrollLog", name)
        d.record("markedLastScreen", log=log)
        check_between_drags(log)
        check_scroll_range(d, log)
        d.stop()
        return

    if case == "plain-end":
        # A link can change the line breaks and the invalidation region.
        # Exercise unadorned text separately, including the last screen.
        name = "Coast.md"
        sender_args, _ = open_at(name, plain, "approachEnd")
        for leg in ("narrow", "restore"):
            samples = sample_drag(leg, body_coverage)
            d.check("Plain body painted during " + leg, len(set(w for w, _ in samples)) >= 8
                    and all(ink >= 0.01 for _, ink in samples), samples=samples)
        log = d.send("scrollLog", name)
        d.record("plainLastScreen", log=log)
        check_between_drags(log)
        check_reading_frames(d, log)
        end = log["frames"][-1]
        point = d.send("measure", name, last)
        d.check("Restored last screen ends at the last line", abs(end[1] + end[3] - end[2]) <= 1
                and point.get("visible") and 0 <= point["y"] < end[3], end=end[1:4], marker=point.get("y"))
        d.stop()
        return

    table = "| 东侧 | 西侧 | 南侧 | 北侧 |\n|---|---|---|---|\n| 正常 | 正常 | 平稳 | 安全 |\n| 复查 | 复查 | 完毕 | 完毕 |"
    if case == "release-tail":
        # A long, unvisited prefix and a short tail. Do not scroll through
        # the prefix or wait for background measurement before the drag.
        name, title = "Headland.md", "末站记录"
        entries = [part for note in plain for part in (note, table, note)]
        blocks = ["# 沿岸观测", *entries, "# " + title, *plain[:8], table, last]
        (d.data / name).write_text("\n\n".join(blocks) + "\n")
        d.launch(name, True, foreground=True)
        setup = d.send("resizeEdge", name, "right")
        click = d.send("clickChapter", name, title)
        start = d.send("chapterTarget", name, title)
        assert not click["floating"] and start["open"] and start["visible"] and start["model"] == title
        run_drag([sender, str(d.pid), str(setup["window"]), "narrow", "854", "640"])
        until = time.monotonic() + 1
        while True:
            frame = d.send("resizeFrame", name)
            if not frame["live"] and not frame["textLive"]:
                break
            assert time.monotonic() < until
        log = d.send("scrollLog", name)
        end = d.send("chapterTarget", name, title)
        d.record("release-tail", log=log, start=start, end=end, frame=frame)
        check_reading_frames(d, log)
        d.check("Same heading after folding with an unfinished prefix",
                bool(log["spans"].get("prefixBudget")) and not end["open"] and end.get("visible")
                and end["block"] == start["block"] and abs(end["y"] - start["y"]) <= 1
                and log["stages"]["livePaint"][-1][2] == frame["clip"], start=start, end=end)
        passed, details = release_tail(log)
        d.check("Last screen stays within reach before first input", passed, **details)
        d.stop()
        return

    assert case == "direct-reread"
    name = "Estuary.md"
    blocks = [part for i in range(115) for part in (f"潮汐监测 {i}。", table)]
    sender_args, approach = open_at(name, blocks, "lower")
    # A slightly different wrap width must work even without a measured cache entry.
    release = int(run_drag([*sender_args, "roundtrip", "790", "580"]))
    d.send("scrollSeries", name, "readUp")
    d.send("scrollSeries", name, "readDown")
    log = d.send("scrollLog", name)
    inputs = [f for f in log["frames"] if f[6]]
    split, = [i for i, f in enumerate(inputs) if i and f[6] == 1]
    up, down = inputs[:split], inputs[split:]
    spans = log["spans"]
    d.record("directReread", log=log, releaseToUpMs=(log["originNS"] - release) / 1e6 + up[0][0])
    check_reading_frames(d, log)
    assert len(spans["dragBegin"]) == len(spans["dragEnd"]) == 1 and log["column"] == 736
    assert all({1, 2, 4, 11, 12, 13} <= {f[6] for f in group} for group in (up, down))
    released = spans["dragEnd"][-1][2]
    d.check("Up takes control and reaches top", abs(up[0][1] - released) <= 1
            and up[0][1] > up[0][3] and abs(down[0][1]) <= 1
            and all(b[1] <= a[1] + 1 for a, b in zip(up, up[1:])))
    passed, details = table_continuity(approach, log)
    d.check("Visible tables stay in sequence on the first ascent", passed, **details)
    # These equal-height tables keep their line breaks throughout the drag.
    # Consistent knob/extent ratios alone can hide a collapse of both.
    reference = approach["frames"][-1]
    bars = [(r[6], r[7]) for r in log["stages"]["liveGeometry"]]
    bars.append((up[0][5], up[0][4]))
    position = max(abs(value - reference[5]) for value, _ in bars)
    length = max(abs(knob - reference[4]) for _, knob in bars)
    d.check("Equal-height tables keep the thumb through release",
            len(bars) > 1 and position < .01 and length * reference[3] <= 1,
            maxPositionPP=position * 100, maxLengthPt=length * reference[3])
    d.check("Unmeasured column recovers after overtaking", bool(spans.get("overtaken"))
            and any(up[0][0] <= t <= down[0][0] for t, _, _ in spans.get("seed", [])))
    back = thumb_back(down)
    end = log["frames"][-1]
    point = d.send("measure", name, last)
    d.check("No range collapse or thumb jump on reread",
            all(f[2] > f[3] for f in down) and all(b[1] >= a[1] - 1 for a, b in zip(down, down[1:]))
            and back < 1 and abs(end[1] + end[3] - end[2]) <= 1 and point.get("visible")
            and 0 <= point["y"] < end[3], back=back, end=end[1:4], marker=point.get("y"))
    d.stop()


def partial_reread(d, sender, paragraphs, last, legs, *, late=False):
    """Reverse in the middle. A trip to either endpoint would repair the range."""
    name = "Sounding.md"
    (d.data / name).write_text("\n\n".join([*paragraphs, last]) + "\n")
    d.launch(name, True, foreground=True)
    setup = d.send("resizeEdge", name, "right")
    d.send("scrollSeries", name, "lower")
    selected = paragraphs[len(paragraphs) // 2]
    assert d.send("copy", name, selected)["copy"] == selected
    approach = d.send("scrollLog", name)
    before = approach["frames"][-1]
    assert approach["column"] == 750 and before[3] * 3 < before[1] < before[2] - before[3]
    for leg in legs:
        run_drag([sender, str(d.pid), str(setup["window"]), leg, "854", "580"])
        if late:
            # Reproduce a width arriving outside the live callback without
            # depending on the order of mouse-up and the last real frame.
            until = time.monotonic() + 1
            while True:
                frame = d.send("resizeFrame", name)
                if not frame["live"] and not frame["textLive"]:
                    break
                assert time.monotonic() < until
            if leg == "narrow":
                d.send("width", name, str(int(frame["window"]) - 8))
                final = d.send("resizeFrame", name)
                d.check("Late width rewraps the temporary column only",
                        not final["live"] and not final["textLive"] and final["column"] < frame["column"]
                        and d.state(name)["columns"] == 2, before=frame, after=final)
    # Read back a couple of screens. Never jump to the top or pre-read the end.
    for _ in range(10):
        d.send("mdScroll", name, "-125")
        time.sleep(.012)
    d.send("scrollSeries", name, "readDown")
    log = d.send("scrollLog", name)
    d.record("partialReread", approach=approach, log=log, legs=legs, late=late)
    assert len(log["spans"]["dragBegin"]) == len(log["spans"]["dragEnd"]) == len(legs)
    assert log["column"] == approach["column"]
    released = log["spans"]["dragEnd"][-1]
    down = [f for f in log["frames"] if f[6]]
    assert down
    steps = log["stages"]["mdDelta"]
    if late:
        spans = log["spans"]
        anchors = log["stages"]["dragAnchor"]
        d.check("Original column and line recovered before input",
                len(anchors) == 2 and anchors[0][2] == anchors[1][2]
                and abs(anchors[0][3] - anchors[1][3]) <= 1
                and any(r[2] == approach["column"] and spans["dragBegin"][1][0] <= r[0] <= released[0]
                        for r in spans.get("recovered", []))
                and steps[0][0] >= spans["resizeFinish"][-1][0], anchors=anchors)
    starts, restores, early = reversal(before, released, steps, down)
    d.check("Reversal starts away from both endpoints", starts, steps=steps, start=down[0][1])
    d.check("Same column restores the measured position and range", restores,
            before=before[1:3], released=released[2], input=early, height=down[0][2])
    state = d.state(name)
    d.check("Reflow preserves the selection and releases the temporary layout",
            state["afterTK2"] and state["columns"] == 1 and d.send("copySelection", name)["copy"] == selected)
    check_reading_frames(d, log)
    back = thumb_back(down)
    end = log["frames"][-1]
    point = d.send("measure", name, last)
    d.check("Mid-page reversal preserves the range and reaches the last line",
            back < 1 and all(abs(f[2] - before[2]) <= 1 for f in down)
            and all(b[1] >= a[1] - 1 for a, b in zip(down, down[1:]))
            and abs(end[1] + end[3] - end[2]) <= 1 and point.get("visible")
            and 0 <= point["y"] < end[3], back=back, end=end[1:4], marker=point.get("y"))
    d.stop()


DARK = bytes(int(value < 150) for value in range(256))


def reading_ink(gray, pixels, column, rows, *, scale, ambiguous=False):
    """Check a light composite with known visible heading, prose and table.

    Column is (left, top, width, viewport height) in window points from
    the upper left. Supply only expected nonblank rows relative to that
    viewport. A capture spanning competing layouts retains its counts but
    cannot establish visibility for one layout.
    """
    width, height = pixels
    x, y, w, h = column
    if not (scale > 0 and w > 0 and h > 0 and 0 <= x < x + w <= width / scale
            and 0 <= y < y + h <= height / scale and len(gray) == width * height):
        return None, {}
    left, right = round(x * scale), round((x + w) * scale)
    counts = {}
    missing_line = False
    for kind, start, end in rows:
        top = round((y + max(0, start)) * scale)
        bottom = round((y + min(h, end)) * scale)
        if bottom <= top or right <= left:
            continue
        ink = sum(gray[i * width + left:i * width + right].translate(DARK).count(1)
                  for i in range(top, bottom))
        counts[kind] = counts.get(kind, 0) + ink
        # A clipped line can show just its leading. A complete nonblank
        # line must have ink of its own, even if its neighbours do too.
        if kind in ("heading", "paragraph") and start >= 0 and end <= h and not ink:
            missing_line = True
    if ambiguous or not {"heading", "paragraph", "table"} <= counts.keys():
        return None, counts
    return not missing_line and all(counts[k] for k in ("heading", "paragraph", "table")), counts


def body_coverage(width, height, data):
    # Sample three bands, excluding title bar, corners and scroller.
    rows = (height - 100) // 3
    ink = []
    for band in range(3):
        first = 80 + band * rows
        pixels = b"".join(data[(y * width + 60) * 4:((y + 1) * width - 60) * 4:16]
                          for y in range(first, first + rows, 4))
        ink.append(pixels.translate(DARK).count(1) / len(pixels))
    return min(ink)


def station_template(data, frame, top, size, length):
    # One standard line of the generated label in the pre-drag composite.
    width, height = frame["pixels"]
    x = round((frame["clip"] - frame["column"]) / 2)
    y = round(top)
    w, h = min(round(frame["column"]), round(size * length)), round(1.7 * size)
    if x < 0 or y < 0 or x + w > width or y + h > height or len(data) != 4 * width * height:
        return None
    start = (y * width + x) * 4 + 1
    rows = [data[i:i + 4 * w:4].translate(DARK) for i in range(start, start + h * width * 4, width * 4)]
    # The window only narrows and returns. Allow an extra em past the widest inset.
    return x + w + round(size), rows


def station_matches(data, width, marker):
    # Search the entire height of the label band using the actual capture
    # width. Verify the whole label and stop once a second match is found.
    if marker is None:
        return []
    right, rows = marker
    stride = min(right, width)
    k = max(range(len(rows)), key=lambda j: sum(rows[j]))
    if not any(rows[k]):
        return []
    pixels = b"".join(data[i:i + 4 * stride:4] for i in range(1, len(data), 4 * width)).translate(DARK)
    hits = []
    pos = pixels.find(rows[k], k * stride)
    while pos >= 0 and len(hits) < 2:
        start = pos - k * stride
        y, x = divmod(start, stride)
        offsets = range(start, start + len(rows) * stride, stride)
        if x + len(rows[k]) <= stride and all(pixels[i:i + len(row)] == row for i, row in zip(offsets, rows)):
            hits.append(y)
        pos = pixels.find(rows[k], pos + 1)
    return hits


def wrap_boundary(d, name, paragraphs, args, approach):
    """Same anchor and window. Compare inset movement with a small real reflow."""
    before = approach["frames"][-1]
    assert 3 * before[3] < before[1] < before[2] - before[3]
    # Find an actually visible line in this uniformly generated sample, without jumping to it.
    middle = round(len(paragraphs) * (before[1] + before[3] / 2) / before[2])
    for paragraph in paragraphs[middle - 3:middle + 4]:
        target = paragraph.split("  ")[0]
        initial = d.send("measure", name, target)
        if initial.get("visible") and 0 <= initial["y"] < before[3]:
            break
    else:
        raise AssertionError("No visible reading line before resizing")

    head = d.send("resizeFrame", name)
    image = (d.tmp / "window.rgba").read_bytes()
    marker = station_template(image, head, initial["windowY"], approach["layout"]["size"], len(target))
    reference = station_matches(image, head["pixels"][0], marker)
    d.check("Unique station label before resizing", reference == [round(initial["windowY"])], rows=reference)
    wide = round(head["window"])
    # Same default wide-window insets as the horizontal test, including any non-overlay gutter.
    boundary = round(head["column"] + 54 + head["window"] - head["clip"])
    assert wide > boundary + 6
    for cross in (False, True):
        narrow = boundary + (-6 if cross else 6)
        samples = []
        with subprocess.Popen([*args, "boundary", str(wide), str(narrow)], stdout=subprocess.PIPE) as drag:
            while drag.poll() is None:
                start = now()
                frame = d.send("resizeFrame", name)
                if not frame["live"] or not frame["textLive"]:
                    continue
                w, h = frame["pixels"]
                data = (d.tmp / "window.rgba").read_bytes()
                assert len(data) == 4 * w * h
                bar = [y for y in range(62, h - 8) if data[4 * ((y + 1) * w - 6) + 1] < 216]
                ends = [bar[0], bar[-1]] if bar and bar[0] > 61 and bar[-1] < h - 10 and bar[-1]-bar[0] > 4 else None
                samples.append(dict(width=w, column=frame["column"], bar=ends, ink=body_coverage(w, h, data),
                                    requestNS=start, replyNS=frame["time"], stationY=station_matches(data, w, marker)))
            check_drag(drag)
        if cross:
            # Immediately take over and reverse, without reading to either edge.
            for step in ("-125", "125"):
                d.send("mdScroll", name, step)
                time.sleep(.012)
        until = time.monotonic() + 1
        while d.send("resizeFrame", name)["live"]:
            assert time.monotonic() < until, "Missing release"
        log = d.send("scrollLog", name)
        after = d.send("measure", name, target)
        spans, end = log["spans"], log["frames"][-1]
        pairs = first_wrap(log)
        d.record("wrap-boundary" if cross else "margin-control", log=log, samples=samples,
                 initial=initial, final=after, boundary=boundary, pairs=pairs)
        missing = [i for i, s in enumerate(samples) if not s["stationY"]]
        ambiguous = [i for i, s in enumerate(samples) if len(s["stationY"]) > 1]
        d.check("Unique station label during " + ("reflow" if cross else "margin change"),
                bool(samples) and not missing and not ambiguous and all(
                    abs(s["stationY"][0] - initial["windowY"]) <= 1 for s in samples),
                frames=len(samples), missing=missing, ambiguous=ambiguous)
        d.check("Cross the column limit" if cross else "Only move margins",
                len(spans.get("dragBegin", [])) == len(spans.get("dragEnd", [])) == 1
                and bool(spans.get("retained")) == cross and bool(spans.get("recovered")) == cross
                and log["column"] == head["column"] and len({s["width"] for s in samples}) >= 8
                and (min(s["column"] for s in samples) < head["column"]) == cross
                and all(s["ink"] >= .01 for s in samples), boundary=boundary, pairs=pairs)
        d.check("Same line and range after release", after.get("visible")
                and abs(initial["windowY"] - after["windowY"]) <= 1 and abs(before[1] - end[1]) <= 1
                and abs(before[2] - end[2]) <= 1, before=before[1:3], after=end[1:3])
        if not cross:
            check_scroll_range(d, log)
        else:
            check_reading_frames(d, log)
            # Only the small boundary sweep of this stationary reading line.
            # A synchronized scroller alone can still jump on a bad estimate.
            values = [row[6] for row in log["stages"].get("liveGeometry", [])]
            spread = 100 * (max(values) - min(values)) if values else None
            d.check("Small reflow keeps the thumb within one percentage point",
                    bool(pairs) and spread is not None and spread < 1, spread=spread)
            steps = log["stages"]["mdDelta"]
            d.check("Short reversal takes over at the restored position", [s[2] for s in steps] == [-125, 125]
                    and abs(steps[0][3] - before[1]) <= 1 and abs(steps[1][3] - before[1] + 125) <= 1,
                    steps=steps)
            print("切列读数", pairs or "无可靠配对", "可辨滑块采样", sum(bool(s["bar"]) for s in samples))
    d.stop()


if __name__ == "__main__":
    import sys
    from followup import main
    main(["live-resize", *(sys.argv[1:] or ["--help"])])
