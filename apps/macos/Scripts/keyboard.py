"""Document-local NSEvents, native field editors and isolated pasteboard checks."""
import shutil
import subprocess
import time

from bench import PDF, ROOT
from followup_fixtures import create_text_pdfs


def keyboard(d):
    try:
        exercise(d)
    finally:
        d.stop()
        for suffix in (".theme", ".theme.layout"):
            key = ["org.glancy.reader.bench", d.tmp.name + suffix]
            if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
                subprocess.run(["defaults", "delete", *key], check=True)


def exercise(d):
    shutil.copytree(ROOT.parents[1] / "docs/design/samples", d.data, dirs_exist_ok=True,
                    ignore=shutil.ignore_patterns(".DS_Store"))
    create_text_pdfs(d.data)
    notes, plan, report = "排版测试.md", "方案.md", "报告.pdf"
    name = notes

    def key(value):
        d.send("key", name, value)
        time.sleep(.08)

    def editor():
        return d.send("keyboard", name)

    def size(file=None):
        return d.send("layout", file or name)["settings"]["size"]

    def type_text(value):
        d.send("type", name, value)

    def copy_hit():
        return d.send("copyHit", name)["copy"]

    def check_count(count):
        state = d.state(name, lambda s: s["count"] == count)
        d.check(f"{name} {count}", state["count"] == count and state["focused"], state=state)
        return state

    def snapshot(label):
        time.sleep(.25)
        d.send("snapshot", name)
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / (label + "-580-1.png"))

    d.launch(notes, True, foreground=True)
    d.send("width", name, 580)
    key("tab")
    menu = editor()
    d.check("MD outline focus and commands", menu["focus"] == "目录" and menu["menu"]["显示目录"]
            and not menu["menu"]["前往页码…"] and not menu["menu"]["下一个"], menu=menu)
    key("tab")
    d.check("Tab into search", editor().get("editor") == "find")
    type_text("night")
    check_count("1 / 2")
    d.check("copy actual case", editor()["menu"]["复制"] and copy_hit() == "Night")
    key("return")
    check_count("2 / 2")
    key("shift-return")
    check_count("1 / 2")
    key("shift-g")
    check_count("2 / 2")
    key("g")
    check_count("1 / 2")
    for _ in range(3):
        key("tab")
    key("shift-right")
    expanded = editor()
    d.check("keyboard selection covers current hit", expanded["body"] and not expanded["automatic"]
            and d.send("copySelection", name)["copy"] == "Night ", editor=expanded)
    snapshot("keyboard-selection")
    key("+")
    key("0")
    d.check("zoom keeps explicit selection", editor()["body"] and not editor()["automatic"]
            and d.send("copySelection", name)["copy"] == "Night ")
    key("f")
    d.check("field selection wins", editor()["length"] == 5 and not copy_hit())
    d.send("mark", name, "bei")
    marked = editor()
    d.check("marked composition", marked["marked"] and not marked["menu"]["下一个"]
            and d.state(name)["count"] == "1 / 2" and not copy_hit(), marked=marked)
    type_text("北窗")
    check_count("1 / 7")
    for theme, label in (("浅色", "light"), ("深色", "dark")):
        d.send("theme", name, theme)
        snapshot(label + "-find")
        d.send("overlap", name)
        snapshot(label + "-selection")
        d.send("overlap", name, "clear")
    key("tab")
    d.check("Tab to previous", editor()["focus"] == "上一个")
    key("shift-tab")
    d.check("Shift Tab to search", editor()["editor"] == "find")
    key("esc")
    start = d.state(name)
    key("down")
    line = d.state(name)["fraction"]
    key("pgdn")
    screen = d.state(name)["fraction"]
    key("pgup")
    key("up")
    d.check("MD return to reading", editor()["body"] and not start["hits"] and start["fraction"] < line
            < screen and d.state(name)["fraction"] < line, start=start)
    key("f")
    d.check("recall and select", editor()["input"] == "北窗" and editor()["length"] == 2)
    type_text("nb-2049")
    check_count("1 / 1")
    key("+")
    d.check("plus keeps last cell", size() == 17 and copy_hit() == "NB-2049"
            and d.state(name)["fullyVisible"])
    key("=")
    key("-")
    d.check("unshifted plus and minus", size() == 17 and editor()["editor"] == "find")
    d.send("panX", name, "83")
    key("+")
    d.check("manual pan", abs(d.state(name)["offset"] - 83) < 1)
    key("f")
    type_text("night-row-end")
    check_count("1 / 1")
    d.send("pinch", name, ".03 .03 .05")
    pinch_size, pinch_hit, pinch_state = size(), copy_hit(), d.state(name)
    d.check("simulated pinch in code", pinch_size == 19 and pinch_hit == "NIGHT-ROW-END"
            and pinch_state["fullyVisible"], size=pinch_size, hit=pinch_hit, state=pinch_state)
    key("-")
    d.send("pinch", name, ".11")
    d.check("gesture event batching", size() == pinch_size == 19)
    d.send("pinch", name, "2")
    key("+")
    d.check("32 pt ceiling", size() == 32 and not editor()["menu"]["放大"])
    d.send("pinch", name, "-1")
    key("-")
    d.check("12 pt floor", size() == 12 and not editor()["menu"]["缩小"])
    key("0")
    d.check("reset from pinch", size() == 16 and d.state(name)["attempts"] == 1)
    d.send("hold", name, "北窗")
    held = d.state(name, lambda s: s["held"])
    d.check("no copy while pending", held["held"] and not copy_hit())
    key("esc")
    d.send("release", name)
    d.check("late result ignored", editor()["body"] and not d.state(name)["hits"] and not copy_hit())
    d.launch(plan, foreground=True)
    name = plan
    d.send("layout", name, "20")
    key("-")
    d.check("local zoom only", size() == 19 and size(notes) == 20)
    key("0")
    d.check("reset to preference", size() == 20)
    d.send("layout", name, "reset")
    key("+")
    d.send("close", name)
    d.launch(plan, foreground=True)
    d.check("close forgets zoom", size() == size(notes) == 16)

    name = report
    d.launch(name, folder=d.data / "资料", foreground=True)
    key("l")
    controls = editor()
    d.check("PDF page editor", controls.get("editor") == "page" and controls["length"] == 1
            and controls["menu"]["显示书签"] and controls["menu"]["适合宽度"], controls=controls)
    type_text("４５")
    key("return")
    invalid = editor()
    d.check("fullwidth page rejected", invalid["input"] == "４５" and invalid["length"] == 2
            and d.state(name)["page"] == 1, invalid=invalid)
    type_text(" ４２ ")
    key("return")
    d.check("page committed", d.state(name)["page"] == 42 and editor()["body"])
    key("f")
    type_text("维护成本")
    hit = check_count("1 / 1")
    d.check("PDF search copy", hit["page"] == 42 and copy_hit() == "维护成本")
    key("shift-tab")
    type_text("7")
    key("tab")
    d.check("PDF tab cancels page", editor().get("editor") == "find" and d.state(name)["page"] == 42)
    key("shift-tab")
    key("esc")
    d.check("PDF one Esc", editor().get("editor") == "find" and d.state(name)["count"] == "1 / 1")
    key("+")
    enlarged = d.state(name)
    key("-")
    reduced = d.state(name)
    key("0")
    width = d.state(name)
    d.check("PDF zoom, reset and isolation", enlarged["zoom"] > reduced["zoom"]
            and enlarged["zoomMode"] == "manual" and width["zoomMode"] == "width"
            and all(s["focused"] and s["page"] == 42 and s.get("matchVisible") for s in (enlarged, reduced, width))
            and size(plan) == 16, enlarged=enlarged, reduced=reduced, width=width)
    key("esc")
    anchor = d.state(name)
    key("down")
    line = d.state(name)
    key("pgdn")
    d.check("PDF return to reading", editor()["body"] and not anchor["hits"]
            and anchor["pageTop"] != line["pageTop"] and d.state(name)["pageRect"] != line["pageRect"],
            anchor=anchor, line=line)
    key("+")
    saved = d.state(name)
    d.send("close", name)
    d.launch(name, folder=d.data / "资料", foreground=True)
    restored = d.state(name, lambda s: s["zoomMode"] == "manual" and s["page"] == saved["page"])
    d.check("PDF manual zoom reopens", restored["page"] == saved["page"] and restored["zoomMode"] == "manual"
            and abs(restored["zoom"] - saved["zoom"]) < .0001 and not restored["selection"]
            and not restored["hits"], saved=saved, restored=restored)
    name = "restricted.pdf"
    d.launch(name, foreground=True)
    key("f")
    restricted = editor()
    d.check("PDF restricted", not restricted["menu"]["查找…"] and not restricted["menu"]["复制"]
            and not copy_hit() and not d.state(name)["allowsCopy"], focus=restricted)

    name = PDF
    d.launch(name, foreground=True)
    key("l")
    type_text("18")
    key("return")
    key("f")
    type_text("样本数量")
    found = d.state(name, lambda s: not s["finding"] and s["hits"] == 49, timeout=12)
    d.check("prefer current PDF page", found["page"] == 18 and found["count"] == "18 / 49"
            and found["focused"] and copy_hit() == "样本数量", state=found)
    key("return")
    following = d.state(name)
    key("shift-return")
    d.check("PDF next and previous", following["page"] == 19 and d.state(name)["page"] == 18
            and editor().get("editor") == "find", following=following)
