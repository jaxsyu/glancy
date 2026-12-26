"""Opt-in WindowServer drag. Geometry alone cannot detect cached glyphs at the old origin."""
import os
import re
import subprocess
import time

from bench import ROOT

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


def live_resize(d):
    if os.getenv("GLANCY_BENCH_DRAG") != "1":
        raise SystemExit("此组会移动系统指针，请在空闲桌面显式设置 GLANCY_BENCH_DRAG=1")
    sender = d.tmp / "BenchResize"
    subprocess.run(["swiftc", "-module-cache-path", ROOT / ".build/modules",
                    ROOT / "Scripts/BenchResize.swift", "-o", sender], check=True)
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
            if drag.returncode:
                raise RuntimeError(f"系统拖窗未完成，请检查现有事件权限及 Bench 前台状态 ({drag.returncode})")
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
    subprocess.run(command, check=True)
    timed = d.send("resizeTiming", name, "stop")
    d.record("timing", data=timed)
    durations = [[], []]
    for _, elapsed, _, reflow, live in timed["samples"]:
        if live:
            durations[reflow].append(elapsed)
    d.check("timed centering and wrapping", all(len(values) >= 8 for values in durations),
            calls=list(map(len, durations)))
    d.stop()
    reading_resize(d, sender)


def check_reading_frames(d, log):
    # An aligned scroll offset is insufficient if TextKit is still painting
    # the preceding paragraphs. These samples keep the same reading line.
    stages = log["stages"]
    offsets = {p[2] for p in stages.get("anchorOrigin", [])}
    ranges = stages.get("liveRange", [])
    paints = stages.get("livePaint", [])
    misses = sum(not start <= offset < end for _, _, start, end in ranges for offset in offsets)
    d.check("Painted viewport contains the reading character",
            len(offsets) == 1 and len(ranges) == len(paints) >= 8 and misses == 0,
            frames=len(paints), ranges=len(ranges), misses=misses)


def reading_resize(d, sender):
    """Actual edge tracking and immediate local momentum without a chapter jump."""
    os.environ.update(GLANCY_SCROLL="854x700", GLANCY_SCROLL_LIGHT="1", GLANCY_SCROLL_NETWORK="normal",
                      GLANCY_SCROLL_DETAIL="1")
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
        return [sender, str(d.pid), str(setup["window"])]

    def check_between_drags(log):
        begins, ends = (log["spans"][k] for k in ("dragBegin", "dragEnd"))
        d.check("Reading position holds between grips",
                len(begins) == len(ends) == 2 and abs(begins[1][2] - ends[0][2]) <= 1,
                begins=begins, ends=ends)

    # One blue local link in otherwise plain wrapping text. Capture the
    # actual composite first. A correct final layout cannot hide a blank frame.
    name = "Stations.md"
    notes = [f"站点 {i:03d}  " + "天文台值班员在清晨完成了气温和湿度记录。" * (2 + i % 4)
             + "沿岸海浪平缓，海面无结冰。" for i in range(230)]
    plain = notes.copy()
    notes[-5] = "[潮汐记录](#tide)" + notes[-5]
    sender_args = open_at(name, notes, "approachEnd")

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
            assert drag.returncode == 0
        return samples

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
    d.stop()

    # A link can change the line breaks and the invalidation region.
    # Exercise unadorned text separately, including the last screen.
    name = "Coast.md"
    sender_args = open_at(name, plain, "approachEnd")
    dark = bytes(int(value < 150) for value in range(256))

    def coverage(width, height, data):
        # Sample three bands, excluding title bar, corners and scroller.
        rows = (height - 100) // 3
        ink = []
        for band in range(3):
            first = 80 + band * rows
            pixels = b"".join(data[(y * width + 60) * 4:((y + 1) * width - 60) * 4:16]
                              for y in range(first, first + rows, 4))
            ink.append(pixels.translate(dark).count(1) / len(pixels))
        return min(ink)

    for leg in ("narrow", "restore"):
        samples = sample_drag(leg, coverage)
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

    name = "Estuary.md"
    table = "| 东侧 | 西侧 | 南侧 | 北侧 |\n|---|---|---|---|\n| 正常 | 正常 | 平稳 | 安全 |\n| 复查 | 复查 | 完毕 | 完毕 |"
    blocks = [part for i in range(115) for part in (f"潮汐监测 {i}。", table)]
    sender_args = open_at(name, blocks, "lower")
    # A slightly different wrap width must work even without a measured cache entry.
    release = int(subprocess.check_output([*sender_args, "roundtrip", "790", "580"]))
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
    d.check("Unmeasured column recovers after overtaking", bool(spans.get("overtaken"))
            and any(up[0][0] <= t <= down[0][0] for t, _, _ in spans.get("seed", [])))
    back = max((a[5] - b[5]) * 100 for a, b in zip(down, down[1:]))
    end = log["frames"][-1]
    point = d.send("measure", name, last)
    d.check("No range collapse or thumb jump on reread",
            all(f[2] > f[3] for f in down) and all(b[1] >= a[1] - 1 for a, b in zip(down, down[1:]))
            and back < 1 and abs(end[1] + end[3] - end[2]) <= 1 and point.get("visible")
            and 0 <= point["y"] < end[3], back=back, end=end[1:4], marker=point.get("y"))
    d.stop()
    for legs in (("roundtrip",), ("narrow", "restore")):
        partial_reread(d, sender, plain, last, legs)


def partial_reread(d, sender, paragraphs, last, legs):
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
        subprocess.run([sender, str(d.pid), str(setup["window"]), leg, "854", "580"],
                       check=True, stdout=subprocess.PIPE)
    # Read back a couple of screens. Never jump to the top or pre-read the end.
    for _ in range(10):
        d.send("mdScroll", name, "-125")
        time.sleep(.012)
    d.send("scrollSeries", name, "readDown")
    log = d.send("scrollLog", name)
    d.record("partialReread", approach=approach, log=log, legs=legs)
    assert len(log["spans"]["dragBegin"]) == len(log["spans"]["dragEnd"]) == len(legs)
    assert log["column"] == approach["column"]
    released = log["spans"]["dragEnd"][-1]
    down = [f for f in log["frames"] if f[6]]
    assert down
    # WindowServer may deliver the mouse-up callback after the first
    # command. Account for every already applied delta on both sides of it.
    steps = log["stages"]["mdDelta"]
    assert len(steps) == 10 and all(f[2] == -125 for f in steps)
    early = sum(f[2] for f in steps if f[0] < released[0])
    d.check("Reversal starts away from both endpoints", down[0][1] > before[3]
            and all(abs(f[3] - (before[1] - 125 * i)) <= 1 for i, f in enumerate(steps))
            and abs(before[1] - down[0][1] - 1250) <= 1, steps=steps, start=down[0][1])
    d.check("Same column restores the measured position and range",
            abs(released[2] - (before[1] + early)) <= 1 and abs(down[0][2] - before[2]) <= 1,
            before=before[1:3], released=released[2], input=early, height=down[0][2])
    state = d.state(name)
    d.check("Reflow preserves the selection and releases the temporary layout",
            state["afterTK2"] and state["columns"] == 1 and d.send("copySelection", name)["copy"] == selected)
    check_reading_frames(d, log)
    back = max((a[5] - b[5]) * 100 for a, b in zip(down, down[1:]))
    end = log["frames"][-1]
    point = d.send("measure", name, last)
    d.check("Mid-page reversal preserves the range and reaches the last line",
            back < 1 and all(abs(f[2] - before[2]) <= 1 for f in down)
            and all(b[1] >= a[1] - 1 for a, b in zip(down, down[1:]))
            and abs(end[1] + end[3] - end[2]) <= 1 and point.get("visible")
            and 0 <= point["y"] < end[3], back=back, end=end[1:4], marker=point.get("y"))
    d.stop()
