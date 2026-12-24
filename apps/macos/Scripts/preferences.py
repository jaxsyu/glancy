"""Local, isolated Markdown settings and reflow checks."""
import subprocess
import time

from bench import MD
from history import rows


def preferences(d, resize, capture):
    notes, plan = "排版测试.md", "方案.md"
    key = ["org.glancy.reader.bench", d.tmp.name + ".theme.layout"]
    defaults = dict(size=17, font="system", spacing="standard", width=750)

    def change(commands="", name=notes):
        result = d.send("layout", name, commands)
        if commands:
            d.record("reflow", commands=commands, metrics=result)
            time.sleep(.18)
        return result

    def find(word, name=notes):
        d.send("focus", name)
        d.send("find", name, word)
        state = d.state(name, lambda s: s.get("selection") == word and s.get("fullyVisible"))
        if not state.get("fullyVisible") or state["selection"] != word:
            d.record("missing hit", state=state, query=word)
            d.send("snapshot", name)
            image, = d.tmp.glob("check-*.png")
            image.rename(d.output / "miss-580-1.png")
            raise AssertionError(state)
        return state

    def snapshot(label):
        time.sleep(.3)
        d.send("snapshot", notes)
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / (label + "-580-1.png"))

    def visible(word, name=notes):
        s = d.state(name)
        d.check("visible " + word, s["selection"] == word and s.get("fullyVisible") and s["focused"]
                and s["outerX"] == 0 and s["version"] == s["attempts"] == 1, state=s)
        return s

    try:
        d.launch(notes, True, foreground=True)
        d.enable_history(notes)
        resize(notes, 580)
        d.images_ready(notes)
        initial = change()
        d.check("missing defaults", initial["settings"] == defaults and initial["column"] == 526)
        find("北窗")
        points = []
        for theme in ("浅色", "深色", "浅色"):
            d.send("theme", notes, theme)
            time.sleep(.35)
            points.append((d.state(notes)["window"], change()["origin"], d.send("measure", notes, "夜读手记")["y"],
                           d.send("typography", notes)["baselines"]))
        d.check("same window appearance", points[0] == points[1] == points[2] and points[0][1] == 0, points=points)
        for label, word in (("body", "北窗"), ("table", "NB-2049"), ("code", "NIGHT-ROW-END")):
            find(word)
            before = change()
            snapshot(label + "-hit")
            selected = d.send("overlap", notes)
            snapshot(label + "-selected")
            cleared = d.send("overlap", notes, "clear")
            snapshot(label + "-restored")
            d.check("explicit overlap " + word, selected["explicit"] and selected["length"] == len(word)
                    and cleared["length"] == 0 and change()["origin"] == before["origin"]
                    and d.state(notes)["index"] == 0)
        d.send("find", notes)
        d.send("anchor", notes, "夜读手记")
        change("song 12 compact 420")
        find("北窗")
        snapshot("wrapped")
        d.send("find", notes)
        d.send("lastHeading", notes, "巡检记录")
        time.sleep(.2)
        d.check("small tasks", len(d.send("tasks", notes)["labels"]) == 5)
        capture(notes, "深色", "tasks-small")
        change("georgia 32 loose 900")
        d.send("lastHeading", notes, "巡检记录")
        time.sleep(.2)
        large = d.send("tasks", notes)
        d.check("large tasks", large["labels"] and large["labels"][0] == "已完成，只读" and not large["enabled"])
        snapshot("tasks-large")
        d.send("heading", notes, "分区统计")
        snapshot("image-large")
        change("420")
        d.send("heading", notes, "分区统计")
        snapshot("image-small-column")
        d.check("same image instances", initial["images"] == change()["images"]
                and d.state(notes)["picture"] == [True, True, True, False])
        d.send("anchor", notes, "夜读手记")
        change("reset")
        resize(notes, 980)
        d.launch(plan, foreground=True)
        for args, width, height in (("song 12 compact 420", 420, 18), ("georgia 32 loose 900", 900, 60.8),
                                    ("system 16 standard 630", 630, 27.2), ("reset", 750, 28.9)):
            value = change(args)
            other = change(name=plan)
            sample = d.send("typography", notes)
            lines = sample["baselines"][0]
            d.check("metrics " + args, value["settings"] == other["settings"] and sample["column"] == width
                    and sample["size"] == value["settings"]["size"] and len(lines) > 1
                    and all(abs(y - x - height) < .5 for x, y in zip(lines, lines[1:]))
                    and value["images"] == initial["images"], sample=sample, settings=value)
        d.send("theme", plan, "浅色")
        change("18 + +", plan)
        d.check("temporary size", change(name=plan)["settings"]["size"] == 20 and change()["settings"]["size"] == 18)
        d.check("return to global", change("global", plan)["settings"]["size"] == 18)
        change("+", plan)
        change("16")
        d.check("global replaces override", change(name=plan)["settings"]["size"] == 16)
        find("断开桌面电源", plan)
        resize(plan, 580)
        change("24 420")
        visible("断开桌面电源", plan)
        change("+", plan)
        d.send("close", plan)
        d.launch(plan, foreground=True)
        d.check("close drops override", change(name=plan)["settings"]["size"] == 24)
        d.send("close", plan)
        change("reset")
        resize(notes, 580)
        find("NB-2049")
        change("420")
        narrow = visible("NB-2049")
        change("630 32")
        wide = visible("NB-2049")
        d.check("pin changes", narrow["pinned"] == 0 and wide["pinned"] > 0)
        d.send("panX", notes, "83")
        change("16")
        away = d.state(notes)
        d.check("keep manual pan", not away["visible"] and abs(away["offset"] - 83) < 1, state=away)
        d.send("anchor", notes, "夜读手记")
        change("32 loose")
        d.check("stay away", d.state(notes)["top"] == "夜读手记" and not d.state(notes)["visible"])
        change("reset")
        d.send("find", notes)
        d.send("lastHeading", notes, "巡检记录")
        time.sleep(.3)
        marker = "20:30，第二轮"
        before = d.send("measure", notes, marker)
        copied = d.send("copy", notes, "20:30，第二轮~20:30，第二轮")["copy"]
        change("16 21 32 12 17 421 530 900 750")
        after = d.send("measure", notes, marker)
        d.check("continuous adjustment", before["visible"] and after["visible"]
                and abs(before["y"] - after["y"]) <= 1 and copied.startswith(marker)
                and d.send("copySelection", notes)["copy"] == copied and len(d.send("tasks", notes)["labels"]) == 5,
                before=before, after=after)
        d.send("theme", notes, "深色")
        find("NB-2049")
        d.send("overlap", notes)
        snapshot("dark-selected")
        d.send("overlap", notes, "clear")
        snapshot("dark-restored")
        change("song 12 compact 420")
        change("+")
        d.stop()
        d.launch(notes, True, foreground=True)
        restored = change()
        d.check("restart without temporary size", restored["settings"] == dict(size=12, font="song", spacing="compact",
                width=420) and d.send("theme", notes)["dark"], state=restored)
        d.send("clearMemory", notes)
        assert d.state(notes, lambda s: s["sheet"])["sheet"]
        d.send("confirm", notes)
        assert d.state(notes, lambda s: not s["sheet"] and s["menuReady"])["menuReady"]
        d.check("clear preserves settings", change()["settings"] == restored["settings"])
        change("reset")
        d.check("reset only layout", change()["settings"] == defaults and d.send("theme", notes)["dark"])
        d.stop()
        d.check("passive reflow after clear", not rows(d))
        for width in (630, 740):
            subprocess.run(["defaults", "write", *key, "-dict", "size", "-int", "16", "width", "-int", str(width)],
                           check=True)
            d.launch(notes, True, foreground=True)
            d.check(f"retain explicit 16 / {width}", change()["settings"] == dict(defaults, size=16, width=width))
            d.stop()
        subprocess.run(["defaults", "write", *key, "-dict", "font", "bad", "size", "-int", "33",
                        "spacing", "bad", "width", "-int", "410"], check=True)
        code = "".join(f"line{i:03d} : " + "wx" * 80 + f"Token{i:03d}\n" for i in range(100))
        (d.data / MD).write_text("# Reading\n\n~~~\n" + code + "~~~\n\nEnd")
        d.launch(MD, True, foreground=True)
        d.check("invalid preferences", change(name=MD)["settings"] == defaults)
        resize(MD, 580)
        for word in ("Token050", "Token096"):
            find(word, MD)
            for option in ("32", "12", "reset"):
                change(option, MD)
                visible(word, MD)
        d.stop()
        d.launch("long.md", True)
        for option in ("32", "12", "reset"):
            change(option, "long.md")
        d.check("long reuses document", d.state("long.md")["attempts"] == 1)
    finally:
        d.stop()
        if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
            subprocess.run(["defaults", "delete", *key], check=True)
