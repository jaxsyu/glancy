"""Aa, the native field editors and external saves on disposable samples."""
import subprocess
import time

from bench import PDF


def panel(d, resize, capture):
    plan, notes, report = "方案.md", "排版测试.md", "报告.pdf"
    name = plan
    word = "维护成本"
    path = d.data / plan
    defaults = dict(font="system", size=17, spacing="standard", width=750)

    def send(action, arg=""):
        return d.send(action, name, arg)

    def aa(arg=""):
        return send("panel", arg)

    def keys(*commands):
        for key in commands:
            assert send("key", key)["delivered"], key
            time.sleep(.04)

    def checked_hit(count):
        hit = d.state(name, lambda s: s["count"] == count and not s.get("finding"))
        d.check("Focused current match " + count, hit["count"] == count and hit["focused"]
                and send("copyHit")["copy"] == word and hit["selection"] == word, hit=hit)
        return hit

    def save(count, editing):
        before = send("measure", "核对清单")
        pending = path.with_suffix(".pending")
        pending.write_text(path.read_text().replace("## 开放时间", f"{count} 新增维护成本。\n\n## 开放时间"))
        pending.replace(path)
        d.wait("updated")
        state = d.state(name, lambda s: s["count"] == count and not s.get("finding"))
        after = send("measure", "核对清单")
        editor = send("keyboard")
        d.check("MD-07 save " + count, state["count"] == count and state.get("fullyVisible")
                and state["selection"] == word and before["visible"] and after["visible"]
                and abs(before["y"] - after["y"]) <= 1
                and editor.get("editor") == ("width" if editing else "find")
                and editor.get("input") == ("901" if editing else word),
                before=before, after=after, editor=editor, state=state)

    try:
        d.launch(name, True, foreground=True)
        resize(name, 580)
        keys("shift-o", "f")
        send("type", word)
        checked_hit("1 / 2")
        keys("shift-return")
        second = checked_hit("2 / 2")
        initial = aa("toolbar")
        d.check("Open from find", initial.get("focused") == "正文字体" and initial["amount"] == "17 pt"
                and initial["room"] == "当前 526 pt" and initial["mode"] == "标准" and not initial["reset"],
                panel=initial)
        keys("tab", "tab", "return")
        aa("宽松")
        aa("深色")
        keys("esc")
        current = checked_hit("2 / 2")
        d.check("Reflow and theme keep the query and caret", current.get("fullyVisible") and current["attempts"] == 1
                and current["local"] == second["local"] and send("keyboard").get("caret") == len(word)
                and send("theme")["checked"] == ["深色"] and send("layout")["settings"]["size"] == 18,
                state=current)
        save("3 / 3", False)
        checked_hit("3 / 3")
        aa("menu")
        keys(*["tab"] * 6)
        send("type", "901")
        keys("return")
        invalid = aa()
        d.check("Reject and select all", invalid.get("invalid") and send("keyboard").get("length") == 3
                and send("layout")["global"]["width"] == 750, panel=invalid)
        save("4 / 4", True)
        keys("esc")
        cancelled = aa()
        d.check("Esc only cancels editing", cancelled.get("width") == "750" and not cancelled["invalid"]
                and cancelled["open"] and d.state(name)["count"] == "4 / 4", panel=cancelled)
        keys("shift-tab")
        for value in ("419", "6.3", "-630", "abc"):
            send("type", value)
            keys("return")
            d.check("Reject " + value, aa()["invalid"] and send("keyboard").get("length") == len(value)
                    and send("layout")["global"]["width"] == 750)
        send("type", " ４８０ ")
        keys("return")
        d.check("Commit precise value", aa()["width"] == "480" and send("layout")["column"] == 480)
        keys("right")
        d.check("Slider exact step", aa()["width"] == "481")
        aa("clickWidth")
        time.sleep(.1)
        editor = send("keyboard")
        d.check("First click selects the limit", editor.get("editor") == "width" and editor.get("input") == "481"
                and editor.get("length") == 3 and editor.get("caret") == 0, editor=editor)
        keys("esc", "esc")
        checked_hit("4 / 4")
        keys("f")
        aa("toolbar")
        keys("esc")
        d.check("Restore find selection", send("keyboard").get("length") == len(word) and not send("copyHit")["copy"])
        keys("esc", "+")
        local = aa("toolbar")
        d.check("Local vs default", local["scope"] == "本窗口暂用 19 pt" and local["amount"] == "18 pt")
        for width in (420, 900):
            aa(str(width))
            d.check(f"Slider {width}", send("layout")["global"]["width"] == width and aa()["width"] == str(width))
        aa("font")
        aa("紧凑")
        name = notes
        d.launch(name, foreground=True)
        d.images_ready(name)
        d.check("Second window inherits only global values",
                send("layout")["settings"] == dict(font="song", size=18, spacing="compact", width=900))
        resize(name, 920)
        aa("toolbar")
        for size, side in [(32, "plus"), (12, "minus")]:
            send("layout", size)
            d.check("Global boundary " + str(size), not aa()[side] and d.send("panel", plan)["amount"] == f"{size} pt")
        aa("浅色")
        keys("shift-tab", "return")
        d.check("Reset typography only", send("layout")["global"] == defaults
                and d.send("layout", plan)["settings"] == defaults and d.send("panel", plan)["theme"] == "浅色"
                and not aa()["reset"], panel=aa())
        keys("esc")
        d.check("Return to toolbar", send("keyboard")["focus"] == "阅读偏好")
        keys("esc", "f")
        send("type", "NB-2049")
        before = d.state(name, lambda s: s.get("fullyVisible"))
        send("overlap")
        aa("menu")
        for style in ("reduce", "contrast", "reset"):
            send("material", style)
            if style != "reset":
                d.check("Panel material " + style, aa()["solid"])
        aa("跟随系统")
        aa("宽松")
        keys("esc")
        final = resize(name, 360)
        d.check("Table hit, explicit selection and horizontal scroll", before["fullyVisible"] and final["focused"]
                and final["offset"] > 0 and final["outerX"] == 0 and final["attempts"] == 1
                and final["fullyVisible"] and send("copySelection", "block")["copy"] == "NB-2049", state=final)
        send("size", "360x320")
        narrow = aa("menu")
        x, y, w, h = narrow["frame"]
        keys("shift-tab")
        last = aa()
        d.check("Short window scrolls to last enabled control", min(x, y, 360-x-w) >= 12 and w == 310
                and y+h <= 265 and last["position"] > 0 and last["visible"], first=narrow, last=last)
        keys("tab")
        d.check("Tab scrolls to first control", aa()["visible"] and aa()["focused"] == "正文字体")
        keys("f")
        d.check("Command F dismisses panel", not aa()["open"] and send("keyboard").get("editor") == "find")
        send("close")
        name = report
        d.launch(name, folder=d.data / "资料", foreground=True)
        send("jump", 42)
        keys("f")
        send("type", word)
        initial = checked_hit("1 / 1")
        aa("toolbar")
        for button, expected in [("放大 PDF", "manual"), ("缩小 PDF", "manual"),
                                 ("适合页面", "page"), ("适合宽度", "width")]:
            shown = aa(button)
            state = d.state(name)
            d.check("PDF " + button, state["page"] == 42 and state["zoomMode"] == expected
                    and state["hitVisible"] and state["selection"] == word and state["attempts"] == 1
                    and shown["amount"] == f'{state["zoom"]*100:.0f}%'
                    and shown["mode"] == (button if expected != "manual" else ""),
                    panel=shown, state=state)
        aa("深色")
        zoom = aa("放大 PDF")
        send("size", "360x320")
        time.sleep(.2)
        box = aa()["frame"]
        d.check("Double toolbar and manual scale", box[1] + box[3] == 225 and box[1] >= 12 and zoom["amount"] == aa()["amount"]
                and d.state(name)["zoom"] > initial["zoom"], panel=aa())
        keys("esc")
        checked_hit("1 / 1")
        d.launch(PDF, foreground=True)
        d.check("New PDF keeps width default", d.state(PDF)["zoomMode"] == "width"
                and d.state(report)["zoomMode"] == "manual" and d.state(report)["page"] == 42)
        d.send("close", plan)
        time.sleep(3)
        retained = d.state(PDF)["retained"]
        d.check("Dismissed and closed panels released", "ReadingPanel" not in retained, retained=retained)
    finally:
        d.stop()
        subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme.layout"],
                       capture_output=True)
