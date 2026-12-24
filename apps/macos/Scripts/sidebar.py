"""Window-level navigation checks on disposable copies of the design samples."""
import shutil
import subprocess
import time

from bench import ROOT, MD
from decorations import Frame, near


def sidebar(d):
    shutil.copytree(ROOT.parents[1] / "docs/design/samples", d.data, dirs_exist_ok=True,
                    ignore=shutil.ignore_patterns(".DS_Store"))
    notes, plan, report = "排版测试.md", "方案.md", "报告.pdf"
    name = notes

    def panel(command=""):
        return d.send("sidebar", name, command)

    def keys(*commands):
        for command in commands:
            assert d.send("key", name, command)["delivered"], command
            time.sleep(.08)
        return panel()

    def width(value):
        d.send("width", name, value)
        time.sleep(.16)
        return panel()

    def save(data, event="updated"):
        path = d.data / name
        pending = path.with_suffix(".pending")
        pending.write_bytes(data)
        pending.replace(path)
        d.wait(event)
        time.sleep(.15)
        return panel()

    try:
        d.launch(name, True, foreground=True)
        d.check("Closed on first use", not width(920)["open"] and not panel()["remembered"])
        opened = keys("shift-o")
        d.check("Menu shortcut opens tree", opened.get("focused") and opened["rows"] == 15
                and opened["width"] == 222 and opened["top"] == 58, opened=opened)
        def hover(label, expected=True):
            time.sleep(.25)
            info = d.send("hoverRow", name)
            frame = Frame(d, name, label, save=True)
            # Sample a blank strip on every visible row, excluding the blue current row.
            grey = [i for i, x, y in info["samples"] if near(frame.pixel(x, y), (226, 228, 231), 3)]
            d.check(label, len(info["samples"]) >= 4 and info["divider"]
                    and grey == ([info["under"]] if expected else []), grey=grey, info=info)
            return info["under"]

        d.send("theme", name, "浅色")
        keys("esc")
        d.send("size", name, "920x414")
        time.sleep(.3)
        for index in (3, 4, 5, 1, 3, 4, 5):
            d.send("hoverRow", name, index)
        first_hover = hover("rapid")
        d.send("hoverRow", name, "scroll")
        d.check("stationary mouse after list scroll", hover("scrolled") != first_hover)
        d.send("hoverRow", name, "top")
        d.check("reused rows on return", hover("return") == first_hover)
        d.send("lastHeading", name, "巡检记录")
        d.send("lastHeading", name, d.send("outline", name)["titles"][-1])
        moved = hover("automatic")
        d.check("stationary mouse after follow", moved != first_hover)
        panel(180)
        hover("resized")
        d.launch(MD, foreground=True)
        hover("inactive", False)
        d.send("activate", name)
        hover("active")
        d.send("close", MD)
        d.send("hoverRow", name, "exit")
        hover("left", False)
        panel(222)
        d.send("size", name, "920x710")
        d.send("heading", name, d.send("outline", name)["titles"][0])
        panel("reveal")
        cursor = keys("right", "down", "down")
        d.check("Arrow keys only move focus", cursor.get("selected") == 3 and d.state(name)["fraction"] == 0,
                cursor=cursor)
        first = keys("return")
        d.send("lastHeading", name, "巡检记录")
        time.sleep(.15)
        last = panel()
        d.check("Distinct duplicate targets", first.get("current") == last.get("current") == "巡检记录"
                and last["block"] > first["block"] and not last["focused"], first=first, last=last)
        before = d.state(name)
        panel("reveal")
        collapsed = keys("left", "left")
        shown = panel("reveal")
        d.check("Nearest visible ancestor and reveal without moving body",
                collapsed.get("marked") == "入口圆桌" and collapsed["rows"] == 14 and shown["selected"] == 7
                and shown["rows"] == 15 and before["fraction"] == d.state(name)["fraction"],
                folded=collapsed, shown=shown)
        handle = keys("tab", "tab")
        sizes = [keys(command).get("width") for command in ("left", "shift-right", "home", "end", "return")]
        d.check("Divider keyboard and reset", handle.get("divider") and sizes == [221, 231, 180, 320, 222],
                handle=handle, sizes=sizes)
        d.check("Escape leaves dock open", keys("esc")["open"] and d.send("keyboard", name)["body"])
        origin = d.state(name)["topBlock"]
        for size in (180, 245, 320, 222):
            panel(size)
        keys("shift-o", "shift-o", "esc")
        d.check("Reading block survives dock layout", origin == d.state(name)["topBlock"])
        path = []
        for value in (580, 360, 920, 360, 580, 920):
            width(value)
            path.append(d.state(name)["topBlock"])
        d.check("Duplicate heading survives width changes", all(block == origin for block in path),
                origin=origin, positions=path)
        keys("pgdn")
        d.check("Body scrolling updates chapter", panel().get("block") != last["block"])
        d.send("find", name, "巡检记录")
        hit = d.state(name, lambda s: s["hits"] >= 2)
        for size in range(180, 321, 7):
            panel(size)
        panel(222)
        limit = width(680)
        folded = width(580)
        popup = keys("shift-o")
        escaped = keys("esc")
        d.check("Temporary overlay preserves dock preference", limit.get("width") == 194 and not folded["open"]
                and popup.get("floating") and popup["width"] == 259 and not escaped["open"]
                and escaped["remembered"], limit=limit, popup=popup)
        width(360)
        keys("shift-o", "down", "return")
        d.check("Enter dismisses overlay", not panel()["open"] and panel()["remembered"])
        restored = width(920)
        after = d.state(name)
        d.check("Row fits after floating to dock", restored["rowWidth"] == restored["clipWidth"]
                and restored["clipWidth"] <= 208, restored=restored)
        d.check("Search selection survives resizing and navigation", restored.get("width") == 222
                and hit["selection"] == "巡检记录" and all(hit[k] == after[k] for k in ("hits", "selection", "index")),
                before=hit, after=after)

        name = report
        d.launch(name, folder=d.data / "资料", foreground=True)
        books = width(920)
        d.send("heading", name, "设备报价")
        time.sleep(.2)
        d.check("Remembered dock and nested PDF destination", books.get("rows") == 14
                and panel().get("current") == "设备报价" and d.state(name)["page"] == 42, books=books)
        d.send("zoom", name)
        d.send("pdfScroll", name, "0 130")
        time.sleep(.15)
        manual = d.state(name)
        for size in (180, 220, 275, 320, 222):
            panel(size)
        keys("shift-o", "shift-o")
        width(360)
        keys("f")
        floating = keys("shift-o")
        d.check("Overlay below double toolbar", floating.get("floating") and floating["top"] > 58
                and floating["top"] == d.send("toolbar", name)["height"], floating=floating)
        keys("esc", "esc")
        width(920)
        final = d.state(name)
        d.check("PDF manual zoom and page position", manual["zoomMode"] == "manual"
                and all(manual[k] == final[k] for k in ("page", "zoomMode", "zoom"))
                and abs(manual["pageTop"] - final["pageTop"]) < 2, before=manual, after=final)
        keys("shift-o")
        d.check("Other document remains open", not panel()["open"] and d.send("sidebar", notes)["open"])

        name = plan
        d.launch(name, foreground=True)
        d.check("Explicit close seeds new window", not width(920)["open"])
        keys("shift-o")
        original = (d.data / name).read_bytes()
        failed = save(b"\xff\xff\x00\xfe", "error")
        d.check("Failed refresh keeps old tree", failed.get("rows") == 9 and d.state(name)["warning"], failed=failed)
        tail = "排版测试正文。用于核对滚动、标题层级与刷新前后的阅读位置。\n\n" * 64
        long = "跨层级的长标题" * 10
        changed = save(("# 顶层\n\n#### " + long + "\n\n###### 末级\n\n" + tail).encode())
        d.check("Refresh replaces hierarchy", changed.get("rows") == 3
                and d.send("outline", name)["titles"] == ["顶层", long, "末级"], changed=changed)
        panel("reveal")
        d.check("Skipped levels share nearest parent", keys("right", "right")["selected"] == 2
                and keys("left")["selected"] == 1 and keys("left")["rows"] == 2)
        empty = save(tail.encode())
        d.check("No headings disables navigation", not empty["open"] and not panel("toggle")["open"])
        restored = save(original)
        d.check("Headings return after refresh", restored.get("rows") == 9, restored=restored)
        closed = d.send("close", name)
        retained = d.state(notes, lambda s: not s["retained"])["retained"]
        d.check("Closed sidebar released", closed["detached"] and not set(retained).intersection(
            {"ReaderSidebar", "NSOutlineView", "NavigationTree"}), retained=retained)
    finally:
        d.stop()
        subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme"], capture_output=True)
        subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme.sidebar"],
                       capture_output=True)
