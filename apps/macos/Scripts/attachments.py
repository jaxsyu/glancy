"""Observe cached scrolling without a find, layout, state query or redraw before capture."""
import subprocess
import time

from bench import MD


def attachments(d, _resize, _capture):
    name = "排版测试.md"
    tables = ("table-4", "table-10")

    def scroll(delta, steps=1, interval=.2):
        for _ in range(steps):
            d.send("mdScroll", name, delta)
            time.sleep(interval)

    def frame(label, expected=(), *, save=False, empty=False):
        result = d.send("embedInfo", name, "save" if save else "")
        if save:
            image, = d.tmp.glob("check-*.png")
            image.rename(d.output / f"{label}-854-1.png")
        # Ink in the body of each expected block, not just a border or copy button.
        views = result["views"]
        top = result["y"]
        # The reader also keeps a 100 pt margin on both sides of the clip.
        d.check(label, len(result["mounted"]) == len(set(views)) == len(views)
                and (not empty or not views)
                and all(y < top + result["height"] + 100 and y + h > top - 100
                        for y, h in zip(views, result["heights"]))
                and all(result["contents"])
                and all(result["ink"].get(kind, 0) >= 10 for kind in expected), frame=result)
        return result

    # Check the new 17/750 column before replaying the original 16/630
    # cached-scroll distances. Capture before querying any layout geometry.
    d.launch(name, True, foreground=True)
    d.send("size", name, "854x707")
    time.sleep(.6)
    frame("default-open", empty=True)
    # A single large initial jump is capped by TextKit's current estimate.
    # Approach incrementally, then use the first mounted table as the origin.
    scroll(25, 60, .026)
    entry = frame("default-entry", ("table-4",))
    origin = round(min(entry["views"])) - 48
    scroll(origin - entry["y"])
    frame("default-tables", tables, save=True)
    scroll(460)
    frame("default-code", ("text",), save=True)
    scroll(450)
    frame("default-csv", ("csv",))
    scroll(330)
    time.sleep(.6)
    frame("default-chart", ("mermaid",), save=True)
    scroll(-4000)
    frame("default-offscreen", empty=True)
    scroll(origin)
    frame("default-remount", tables)
    d.stop()
    subprocess.run(["defaults", "write", "org.glancy.reader.bench", d.tmp.name + ".theme.layout",
                    "-dict", "size", "-int", "16", "width", "-int", "630"], check=True)
    d.launch(name, True, foreground=True)
    d.enable_history(name)
    d.send("theme", name, "深色")
    d.send("size", name, "854x707")
    time.sleep(.6)
    frame("open", empty=True)
    time.sleep(2)
    frame("idle", empty=True)
    # Populate AppKit's backing store by traversing the entire sample.
    for step in range(1, 9):
        scroll(25, 20, .026)
        frame(f"down-{step}", {3: tables, 4: ("text",), 5: ("csv",)}.get(step, ()))
    for step in range(5):
        scroll(-400, interval=.15)
        frame(f"back-{step}")
    for step in range(3):
        scroll(-500, 5, .021)
        scroll(200, 10, .021)
        time.sleep(.2)
        returned = frame(f"return-{step}", ("text",))
        d.check(f"same mounts-{step}", len(returned["views"]) == 3)
    time.sleep(1)
    frame("settled", ("text",))
    scroll(-390)
    frame("tables", tables, save=True)
    # Three wrapped body rows add 65.65 pt before the code block.
    scroll(371)
    frame("text", ("text",), save=True)
    scroll(559)
    # The flowchart is taller than the former source block. Capture the
    # complete diagram after scrolling, then repeat the original source frame.
    scroll(220)
    frame("handover", ("mermaid",), save=True)
    chart = d.send("diagram", name)
    d.check("handover rendered", chart["chart"] and chart["intact"] and not chart["prism"])
    scroll(-220)
    source = d.send("diagram", name, "source")
    time.sleep(.2)
    frame("sources", ("csv", "mermaid"), save=True)
    expected = (d.data / name).read_text().split("```mermaid\n")[1].split("```")[0]
    d.check("handover source intact", source["source"] and source["intact"]
            and d.send("diagram", name, "copy")["copy"] == expected)
    d.send("diagram", name, "chart")
    scroll(-3000)
    frame("offscreen", empty=True)
    scroll(1610)
    before = frame("before-close", tables)

    # Keep a second window open so the test key survives closing the sample.
    d.send("openSample", name, MD)
    d.wait("ready")
    d.send("close", name, "attachments")
    # Check views separately from text attachments. On macOS 15 even the
    # baseline retains detached placeholders until the next document opens.
    time.sleep(3)
    closed = d.send("state", MD, "attachments")
    d.check("release views and session", not closed["retained"] and closed["detachedBlocks"],
            retained=closed["retained"], oldBlocks=closed["oldBlocks"])
    d.launch(name, foreground=True)
    d.send("size", name, "854x707")
    time.sleep(.6)
    after = frame("reopen", tables)
    # TextKit can revise the document height above the anchor on reopen.
    positions = [sorted(y - f["y"] for y in f["views"])[:2] for f in (before, after)]
    restored = d.send("state", name, "attachments")
    d.check("release previous attachments", not restored["retained"] and restored["oldBlocks"] == 0,
            retained=restored["retained"], oldBlocks=restored["oldBlocks"])
    d.check("restore both tables", restored["mode"] == "block"
            and all(len(p) == 2 for p in positions)
            and all(abs(a - b) <= 1 for a, b in zip(*positions)), positions=positions)

    d.send("theme", name, "浅色")
    time.sleep(.35)
    frame("light", tables)
    d.send("fullscreen", name, "toggle")
    time.sleep(1.2)
    full = d.send("fullscreen", name)["full"]
    d.check("enter full screen", full)
    if full:
        frame("full", tables)
        d.send("fullscreen", name, "toggle")
        time.sleep(1.2)
        d.check("exit full screen", not d.send("fullscreen", name)["full"])
        frame("window", tables)
