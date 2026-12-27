"""One isolated preference across real edge drags, document types and processes."""
import json
import subprocess
import time

from bench import BENCH_ID, HOT, MD, PDF, now
from live_resize import prepare, run_drag
from validation import Blocked


def window_size(d):
    prepare(d)
    started = now()
    try:
        exercise(d)
    finally:
        try:
            d.stop()
        finally:
            d.record("foreground", seconds=(now() - started) / 1e9)
            key = [BENCH_ID, d.tmp.name + ".theme.windowSize"]
            subprocess.run(["defaults", "delete", *key], capture_output=True)
            if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
                raise RuntimeError("Window size preference survived cleanup")


def exercise(d):
    def size(name, action=""):
        return d.send("windowSize", name, action)

    def wait(name, condition):
        deadline = time.monotonic() + 5
        while True:
            result = size(name)
            if condition(result):
                return result
            if time.monotonic() >= deadline:
                raise TimeoutError(str(result))
            time.sleep(.03)

    def drag(name, axis, target, quit_now=False):
        state = d.state(name)
        start = size(name)
        if not start["key"]:
            raise Blocked("GlancyBench lost focus")
        source = start["frame"][axis]
        released = int(run_drag([d.tmp / "BenchResize", str(d.pid), str(state["window"]),
                                 ("narrow", "bottom")[axis], str(source), str(target)]))
        expected = start["frame"].copy()
        expected[axis] = target
        if quit_now:
            pid = d.pid
            sent = now()
            d.stop(shortcut=name)
            receipt, = d.tmp.glob(f"{pid}-*.json")
            quit_size = json.loads(receipt.read_text())
            receipt.unlink()
            assert quit_size["event"] == "quitSize" and quit_size["pid"] == pid and quit_size["file"] == name
            d.check("drag and quit", quit_size["frame"] == expected, start=start, expected=expected,
                    atQuit=quit_size, releaseToStopMs=(sent - released) / 1e6,
                    releaseToKeyMs=(quit_size["time"] - released) / 1e6)
            return expected
        end = wait(name, lambda s: not s["live"] and s["frame"] != start["frame"])
        d.check("drag " + name, end["frame"] == expected and end["writes"] == start["writes"] + 1
                and end.get("saved") == dict(zip(("width", "height"), end["frame"])), start=start, end=end)
        return end["frame"]

    d.launch(MD, True, foreground=True)
    wait(MD, lambda s: s["key"])
    initial = size(MD, "record")
    d.check("default", initial["frame"] == [860, 710] and "saved" not in initial and not d.state()["memory"],
            initial=initial)
    marker = "锚点段落 3-6"
    d.send("focus")
    d.send("find", MD, marker)
    d.state(condition=lambda s: s.get("selection") == marker)
    d.send("anchor", MD, marker)
    before = d.state()
    original_line = d.send("measure", MD, marker)
    d.send("snapshot")
    wide = drag(MD, 0, 760)
    after = d.state()
    final_line = d.send("measure", MD, marker)
    d.send("snapshot")
    d.check("anchor line visible and stable", original_line["visible"] and final_line["visible"]
            and abs(original_line["windowY"] - final_line["windowY"]) <= 1,
            original=original_line, final=final_line)
    d.check("keep Markdown anchor and match", before["top"].startswith(marker) and before["top"] == after["top"]
            and before["index"] == after["index"] and after["visible"] and after["selection"] == marker,
            before=before, after=after)

    d.launch(PDF, foreground=True)
    opened = size(PDF)
    d.check("new PDF", opened["frame"] == wide and not d.state(PDF)["memory"], opened=opened)
    d.send("zoom", PDF)
    d.send("jump", PDF, 42)
    page = d.state(PDF, lambda s: s["page"] == 42)
    short = drag(PDF, 1, 620)
    resized = d.state(PDF)
    d.check("keep PDF page and zoom", page["page"] == resized["page"] == 42
            and page["zoomMode"] == resized["zoomMode"] and page["zoom"] == resized["zoom"],
            before=page, after=resized)
    d.send("close", PDF)
    d.launch(MD, event="focused", foreground=True)
    same = d.state()
    d.check("reuse Markdown", same["readerID"] == after["readerID"] and size(MD)["frame"] == wide
            and same["top"] == after["top"] and same["selection"] == marker, state=same)

    d.send("size", MD, "680x540")
    size(MD, "zoom")
    zoomed = wait(MD, lambda s: not s["live"] and s["frame"] != [680, 540])
    size(MD, "zoom")
    returned = wait(MD, lambda s: not s["live"] and s["frame"] == [680, 540])
    d.check("programmatic resize and system zoom", zoomed["writes"] == returned["writes"] == 2,
            zoomed=zoomed, returned=returned)
    for full in (True, False):
        d.send("fullscreen", MD, "toggle")
        result = wait(MD, lambda s: s["full"] == full and s["key"] and (s["frame"] != [680, 540]) == full)
        d.check("fullscreen " + str(full), result["writes"] == 2, result=result)
    d.launch(HOT, foreground=True)
    new = size(HOT)
    d.check("last drag wins after closing PDF first", new["frame"] == short and new["writes"] == 2, opened=new)
    target = drag(HOT, 0, 690, quit_now=True)
    d.launch(MD, True, foreground=True)
    restored = size(MD)
    d.check("immediate quit and relaunch", restored["frame"] == target and not d.state()["memory"]
            and not (d.tmp / "key-requests").exists(), restored=restored)
    d.send("snapshot")
