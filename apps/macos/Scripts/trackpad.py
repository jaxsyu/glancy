"""One foreground GlancyBench, one uninterrupted human trial. No event synthesis."""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import select
import shutil
import signal
import sys
import time

from bench import ROOT, Driver, workspace
from clean import locked
from image_compatibility import strip
from mixed_scroll import preferences

P04 = Path("out/tests/d11-16/round7/P04-长文验收副本.md")
P04_SHA256 = "ab1c56bebdeb9a357434bff218a0138629af5b0885f614cbcc00d38801171cc1"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def stage(driver, sample, package=None):
    if sample == "p04":
        source = ROOT / P04
        if source.is_symlink() or not source.is_file() or digest(source) != P04_SHA256:
            raise ValueError("P04 未找到或与验收副本不符")
        target = Path(shutil.copyfile(source, driver.data / source.name))
        if digest(target) != P04_SHA256:
            raise ValueError("P04 副本校验失败")
        return target
    strip(driver.data / "sample.png", 4, 640, 240)
    if sample == "compat":
        if not package or not package.is_dir() or package.is_symlink():
            raise ValueError("Expected a package directory")
        source = package.resolve()
        if any(p.is_symlink() or not (p.is_file() or p.is_dir()) for p in source.rglob("*")):
            raise ValueError("Unexpected package entry")
        target = driver.data / "package"
        shutil.copytree(source, target, symlinks=True)
        for f in source.rglob("*"):
            copy = target / f.relative_to(source)
            if copy.is_symlink() or (f.is_file() and digest(f) != digest(copy)):
                raise ValueError("Package copy failed verification")
        return target / "docs/Markdown_Compatibility_Test.md"
    if sample == "architecture":
        path = ROOT.parents[1] / "docs/Glancy_架构设计.md"
        return Path(shutil.copyfile(path, driver.data / path.name))
    if sample not in ("check", "calibrate"):
        raise ValueError("Unknown sample")
    # Short original fixture for transport checks, with attachments in the first viewport.
    strip(driver.data / "dock.png", 0, 480, 64)
    path = driver.data / "check.md"
    path.write_text("# 港口\n\n水位 $x_0$\n\n![岸](dock.png)\n\n<img src='dock.png' width='186' alt='岸'>\n\n|潮|时|\n|---|---|\n|高|早|\n\n"
                    "```swift\nlet x = 2\n```\n\n![风](https://images.glancy.dev/weather)\n\n"
                    "```mermaid\nflowchart LR\n A --> B\n```\n\n" + "测量记录。\n\n" * 80)
    return path


def configure():
    os.environ.update(GLANCY_BENCH_TRACKPAD="1", GLANCY_SCROLL="854x700",
                      GLANCY_SCROLL_LIGHT="1", GLANCY_SCROLL_NETWORK="normal")
    os.environ.pop("GLANCY_TRACE", None)


def begin(driver, doc):
    reply = driver.launch(doc.name, cold=driver.pid is None, event="liveReady",
                          folder=doc.parent, foreground=True)
    if reply.get("memory") is not False or not reply.get("front"):
        raise RuntimeError("Unexpected history or foreground state, discard trial")
    return reply["originNS"]


def end(driver):
    reply = driver.send("stopLive", "")
    trace = reply["trace"]
    if (reply.get("historyOff") is not True or not trace or trace["overflow"] or trace["paint"] < 0 or not trace["viewport"]
            or not trace["light"] or trace["network"]["unsafe"]
            or trace["layout"] != dict(size=17, width=750, font="system", spacing="standard")
            or any((driver.tmp / f).exists() for f in ("key-requests", "access-requests"))
            or any(driver.tmp.glob("*.png"))):
        raise RuntimeError("Incomplete or non-isolated trial")
    return trace


def stats(values):
    v = sorted(values)
    return [round(v[math.ceil(p * len(v)) - 1], 3) for p in (.95, .99, 1)] if v else []


def visible_at(trace, time_ms):
    visible = {}
    for row in trace["blocks"]:
        if row[0] > time_ms:
            break
        if row[3] == 1:
            visible[row[1]] = row
        else:
            visible.pop(row[1], None)
    return list(visible.values())


def approach(trace, key):
    """Separate the original traversal from a possible look back before M."""
    runs = []
    for wheel in trace.get("quartz", []):
        if len(wheel) < 7 or not wheel[4]:
            continue
        at, delta = wheel[1], wheel[6]
        if not key - 3500 <= at <= key or not delta:
            continue
        if not runs or delta * runs[-1][2] < 0 or at - runs[-1][1] > 200:
            runs.append([at, at, 0])
        runs[-1][1] = at
        runs[-1][2] += delta
    for start, end, delta in runs:
        # Filter finger jitter only in this summary. Use the observed
        # viewport for direction; wheel sign alone can be misleading.
        if abs(delta) < 20:
            continue
        views = [v for v in trace["viewport"] if start - 10 <= v[0] <= min(key, end + 25)]
        if len(views) < 2:
            continue
        y = [views[0][1], views[-1][1]]
        yield dict(interval=[start, end], y=y, delta=delta,
                   visible=[b[1:3] for b in visible_at(trace, start)],
                   entered=[b[:3] for b in trace["blocks"] if start < b[0] <= views[-1][0] and b[3] == 1],
                   heights=[[b[0], b[2] - a[2]] for a, b in zip(views, views[1:])
                            if min(len(a), len(b)) > 2 and a[2] != b[2]])


def summarize(trace):
    """Intervals within each phase. No inference of display frames from input timing."""
    rows = trace["inputs"]
    events = [e for e in rows if e[9] and e[6]]
    result = {"marks": [], "toggles": trace["spans"].get("toggle", [])}
    for name, momentum in (("direct", False), ("momentum", True)):
        chosen = [e for e in events if bool(e[5]) == momentum]
        # NSEvent.Phase: began 1, stationary 2, changed 4, ended 8, cancelled 16.
        pairs = [(a, b) for a, b in zip(rows, rows[1:])
                 if a[9] and b[9] and a[6] and b[6]
                 and bool(a[5]) == bool(b[5]) == momentum and (a[5] or a[4]) in (1, 2, 4)
                 and (b[5] or b[4]) in (2, 4, 8)]
        result[name] = dict(count=len(chosen), native=stats(b[0]-a[0] for a, b in pairs),
                            delivery=stats(b[1]-a[1] for a, b in pairs),
                            age=stats(e[1]-e[0] for e in chosen), handling=stats(e[2]-e[1] for e in chosen),
                            cpu=stats(e[3] for e in chosen))
    # Quartz and NSEvent phase values are different. The listen-only callback
    # cannot measure dispatch duration, or establish display timing.
    wheels = trace.get("quartz", [])
    for name, momentum in (("quartzDirect", False), ("quartzMomentum", True)):
        chosen = [w for w in wheels if w[4] and bool(w[3]) == momentum]
        intervals = [b[0]-a[0] for a, b in zip(wheels, wheels[1:])
                     if a[4] and b[4] and bool(a[3]) == bool(b[3]) == momentum
                     and (a[3] or a[2]) in (1, 2) and (b[3] or b[2]) == 2]
        result[name] = dict(count=len(chosen), native=stats(intervals))
    for t, arrival in trace["markers"]:
        # Include the lead-up to the physical key press, even if delivery itself stalled.
        low, high = t-1500, t+300
        overlaps = [(duration, name, at, value, main) for name, rows in trace["spans"].items()
                    for at, duration, value, main in rows if at >= low and at-duration <= high and duration > 0]
        recent = [e for e in events if low <= e[1] <= high]
        scrolls = [w for w in wheels if w[4] and low <= w[0] <= high]
        last = next((v for v in reversed(trace["viewport"]) if v[0] <= t), None)
        result["marks"].append(dict(key=t, received=arrival, interval=[low, high],
                                    approach=list(approach(trace, t)),
                                    hot=sorted(overlaps, reverse=True)[:8], inputs=len(recent),
                                    quartz=len(scrolls), callbackAge=stats(w[1]-w[0] for w in scrolls),
                                    handling=stats(e[2]-e[1] for e in recent),
                                    viewport=last, visible=visible_at(trace, t),
                                    blocks=[b for b in trace["blocks"] if low <= b[0] <= high]))
    return result


def command(seconds):
    # Blocking console input, never a loop polling the application.
    if select.select([sys.stdin], [], [], seconds)[0]:
        return sys.stdin.readline().strip()
    return "cancel"


def run(d, sample, doc):
    configure()
    if sample == "p04":
        os.environ["GLANCY_BENCH_READING"] = "1"
        print("不调窗。正文滑到底 → 展开目录点第一项 → 收栏立即下读。"
              "感觉停顿时按 M，结束后回终端输入 save。", flush=True)
    if sample != "check":
        print("STAGED. start to open, cancel to discard.", flush=True)
        if command(900) != "start":
            return
    begin(d, doc)
    if sample == "check":
        time.sleep(1.5)  # allow asynchronous callbacks in the transport check only
    else:
        print("RECORDING. save to stop, cancel to discard.", flush=True)
        if command(240) != "save":
            return
    trace = end(d)
    if sample == "check":
        spans = trace["spans"]
        if (trace["inputs"] or trace["quartz"] or trace["markers"] or not spans.get("pictureDraw")
                or not spans.get("nativePicture") or not spans.get("pictureRequested") or not spans.get("convert")
                or any(row[3] for row in spans["convert"])):
            raise RuntimeError("Transport check interrupted or no visible image")
    elif sample != "calibrate" and not (any(e[6] and e[9] for e in trace["inputs"])
                                       or any(e[4] for e in trace["quartz"])):
        raise RuntimeError("No precise body input, discard trial")
    return trace


def interrupt(*_):
    raise KeyboardInterrupt


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sample", choices=("compat", "architecture", "p04", "check", "calibrate"))
    parser.add_argument("--package", type=Path)
    parser.add_argument("--trial", type=int, default=1)
    args = parser.parse_args()
    if not 1 <= args.trial <= 999:
        parser.error("Invalid trial number")
    signal.signal(signal.SIGTERM, interrupt)
    signal.signal(signal.SIGHUP, interrupt)
    with locked() as root, workspace(root) as tmp:
        # Keep launch replies (including errors and the absolute clock origin) private.
        d = Driver(tmp, tmp)
        out = root / "trackpad"
        if out.is_symlink():
            raise RuntimeError("Invalid output path")
        out.mkdir(mode=0o700, exist_ok=True)
        path = out / f"{args.sample}-{args.trial}.json"
        if path.is_symlink() or path.exists():
            raise FileExistsError("Use a fresh trial number")
        doc = stage(d, args.sample, args.package)
        binary, source = digest(d.app / "Contents/MacOS/Glancy"), digest(doc)
        try:
            trace = run(d, args.sample, doc)
        finally:
            try:
                d.stop()
            finally:
                preferences(d)
        if trace is None:
            print("DISCARDED")
            return
        if digest(doc) != source:
            raise RuntimeError("Document changed, discard trial")
        summary = summarize(trace)
        payload = dict(sample=args.sample, source=source, binary=binary, trace=trace, summary=summary)
        with path.open("x") as f:
            json.dump(payload, f, allow_nan=False, separators=(",", ":"))
        print("SAVED", path.name, "window", len(trace["inputs"]), "marks", len(trace["markers"]),
              "listening", trace["observing"], "direct", summary["quartzDirect"]["count"],
              "momentum", summary["quartzMomentum"]["count"])


if __name__ == "__main__":
    main()
