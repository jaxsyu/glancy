"""Document toolbar tests using disposable documents and window-only captures."""
import shutil
import subprocess
import time

from bench import ROOT, PDF


def workflow(d):
    try:
        exercise(d)
    finally:
        d.stop()
        for suffix in ("", ".markdownApp", ".pdfApp"):
            key = ["org.glancy.reader.bench", d.tmp.name + ".theme" + suffix]
            if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
                subprocess.run(["defaults", "delete", *key], check=True)


def exercise(d):
    plan = "方案.md"
    folder = d.data / "Documents/北岸图书馆"
    folder.mkdir(parents=True)
    shutil.copy(ROOT.parents[1] / "docs/design/samples" / plan, folder)
    name = plan
    source = folder / plan
    source.write_text(source.read_text().replace("最安静的地方", "[最安静的地方](https://example.invalid/)"))

    def send(action, arg=""):
        return d.send(action, name, arg)

    def key(value):
        assert send("key", value)["delivered"]
        time.sleep(.06)

    def panel(action=""):
        return send("location", action)

    def shot(label):
        time.sleep(.3)
        send("snapshot", "retina")
        snapshot, = d.tmp.glob("check-*.png")
        snapshot.rename(d.output / f"{label}-{send('toolbar')['width']}-1.png")

    d.launch(name, True, folder=folder, foreground=True)
    send("theme", "浅色")
    send("size", "760x540")
    value = panel("toggle")
    d.check("Two rows under filename", value["open"] and value["name"] == plan and value["directory"]
            and value["root"] and value["volume"] and value["path"] and value["tooltip"] and value["expanded"] and value["fits"]
            and value["width"] == 320 and not d.state(name)["sheet"], panel=value)
    shot("location-light")
    send("theme", "深色")
    shot("location-dark")
    d.check("Toggle filename", not panel("toggle")["open"] and not panel()["expanded"])
    key("return")
    d.check("Keyboard activation", panel().get("focused"))
    key("tab")
    d.check("Select and copy name", panel().get("copied"), panel=panel())
    key("tab")
    d.check("Select and copy directory", panel().get("copied"), panel=panel())
    key("esc")
    d.check("Return to filename", send("keyboard")["focus"] == name and not panel()["open"])
    panel("toggle")
    for style in ("reduce", "contrast"):
        send("material", style)
        d.check("Location " + style, panel()["solid"] and panel()["contrast"] == (style == "contrast"))
    send("material", "reset")
    d.check("Close button", not panel("close")["open"])
    send("find", "最安静的地方")
    assert d.state(name, lambda s: s.get("fullyVisible"))["fullyVisible"]
    panel("toggle")
    assert send("clickLink", "最安静的地方")["activated"]
    time.sleep(.15)
    d.check("Consume outside click on real link", not panel()["open"] and not d.state(name)["sheet"]
            and d.state(name)["handoffs"] == 0)
    key("f")
    send("type", "维护成本")
    before = d.state(name, lambda s: s["count"] == "1 / 2")
    key("f")
    panel("toggle")
    key("esc")
    after = d.state(name)
    d.check("Find caret, hit and scroll", after["focused"] and send("keyboard")["length"] == 4
            and before["count"] == after["count"] and before["selection"] == after["selection"]
            and before["fraction"] == after["fraction"])
    key("esc")
    send("width", 580)
    key("shift-o")
    panel("toggle")
    d.check("Transient outline dismisses", panel()["open"] and not send("sidebar")["open"])
    send("panel", "toolbar")
    d.check("Aa replaces location", not panel()["open"] and send("panel")["open"])
    panel("toggle")
    d.check("Location replaces Aa", not send("panel")["open"] and panel()["open"])
    panel("close")
    send("fullscreen", "toggle")
    time.sleep(1.2)
    d.check("Full screen location", send("fullscreen")["full"] and panel("toggle")["fits"])
    send("fullscreen", "toggle")
    time.sleep(1.2)
    panel("close")
    for _ in range(4):
        panel("toggle")
        panel("close")
    d.check("Release after repeated toggles", "LocationPanel" not in d.state(name)["retained"])

    long = "北岸图书馆 空间改造 & 维护计划 #1（" + "逐层核对与预算说明" * 5 + "）.MARKDOWN"
    sub = folder / "一楼 览阅区 #1" / ("阅览室与档案室（修订）" * 6) / "资料 100% & 附件"
    sub.mkdir(parents=True)
    shutil.copy(folder / plan, sub / long)
    name = long
    d.launch(name, folder=sub, foreground=True)
    send("size", "440x500")
    time.sleep(.2)
    value = panel("toggle")
    d.check("Long name, symbols and folders", value["fits"] and value["name"] == name and value["path"]
            and value["directory"] and min(value["rows"]) > 30, panel=value)
    shot("location-long")
    send("size", "360x320")
    d.check("Short window", panel()["fits"])
    send("close")
    retained = d.state(plan, lambda s: "LocationPanel" not in s["retained"])["retained"]
    d.check("Panel released with window", "LocationPanel" not in retained, retained=retained)

    other = folder.parent / "分馆"
    other.mkdir()
    shutil.copy(source, other / plan)
    d.launch(plan, folder=other, foreground=True)
    a, b = "北岸图书馆/" + plan, "分馆/" + plan
    first = d.send("location", a, "toggle")
    second = d.send("location", b, "toggle")
    d.check("Equal names distinct paths", d.state(a)["window"] != d.state(b)["window"]
            and all(v["directory"] and v["path"] for v in (first, second)))
    d.send("close", b)
    d.send("location", a, "close")

    name = PDF
    d.launch(name, foreground=True)
    send("size", "360x500")
    time.sleep(.2)
    d.check("More reveals hidden PDF name", not send("toolbar")["name"] and panel("more")["name"] == name)
    key("esc")
    key("f")
    send("type", "维护成本")
    assert d.state(name, lambda s: s["count"] == "1 / 1")["page"] == 42
    d.check("Two-row PDF location", send("toolbar")["height"] == 98 and panel("toggle")["fits"])
    for width in (590, 860, 360):
        send("width", width)
        time.sleep(.12)
        d.check("Cross breakpoint " + str(width), panel()["fits"])
    key("esc")
    restored = d.state(name)
    d.check("PDF find restored", restored["focused"] and restored["count"] == "1 / 1" and restored["page"] == 42)
