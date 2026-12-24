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
