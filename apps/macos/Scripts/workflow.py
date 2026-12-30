"""Document toolbar tests using disposable documents and window-only captures."""
import shutil
import subprocess
import time

from bench import ROOT, PDF
from decorations import Frame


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
    def ring(rect, label):
        time.sleep(.32)
        frame = Frame(d, name, label, save=True)
        x, y, w, h = map(round, rect)
        def blue(pixel):
            red, green, b = pixel
            return b - red > 55 and b - green > 20
        return sum(blue(frame.pixel(i, j)) for i in range(x - 5, x + w + 5)
                   for j in range(y - 5, y + h + 5) if i <= x or i >= x+w-1 or j <= y or j >= y+h-1)

    time.sleep(.2)
    for command in ("name", "aa"):
        first = send("mousePanel", command)
        if command == "name":
            name_button = send("mousePanel", "copyName")
            state = panel()
            d.check("File name click", state["nameCopy"] and state["nameTitle"] == "已复制"
                    and state["copyTitle"] == "复制完整路径" and state["columns"])
            path_button = send("mousePanel", "copyPath")
            state = panel()
            d.check("Full path click", state["fullCopy"] and state["copyTitle"] == "已复制"
                    and state["columns"] and name_button["rect"][0] == path_button["rect"][0])
        closed = send("mousePanel", command)
        count = ring(first["rect"], "dismiss-" + command)
        d.check("Mouse restores reading " + command, first["open"] and not closed["open"]
                and closed["body"] and count == 0, closed=closed, pixels=count)
        again = send("mousePanel", command)
        if command == "name":
            closed_name = name_button["rect"]
            count = ring(closed_name, "second-open")
            d.check("Mouse reopen without copy ring", again["open"] and count == 0, pixels=count)
        assert send("mousePanel", command)["body"]
    opened = send("mousePanel", "more")
    menu = send("morePanel")
    d.check("Grouped window commands", opened["open"] and menu["expanded"] and menu["fits"]
            and menu["accessible"] and menu["icons"] and menu["groups"] == [0, 1, 5]
            and menu["labels"] == ["打开文件…", "阅读偏好", "还原字号", "专注阅读", "回到开头", "设置…", "关于 Glancy"]
            and menu["shortcuts"] == ["⌘O", "", "⌘0", "", "", "⌘,", ""])
    d.check("Toolbar material and menu sizing", menu["toolbarFinish"] and menu["width"] == 230
            and menu["height"] == 261 and menu["rowHeight"] == 33)
    for mode in ("reduce", "contrast"):
        d.check("More respects " + mode, send("material", mode)["solid"] and send("morePanel")["toolbarFinish"])
    send("material", "reset")
    key("home")
    stable = send("morePanel", "stationary")
    d.check("Stationary pointer keeps keyboard choice", stable.get("entered") and stable["selected"] == "打开文件…")
    key("up")
    d.check("Wrap upward", send("morePanel")["selected"] == "关于 Glancy")
    key("down")
    key("down")
    key("return")
    d.check("More opens preferences", not send("morePanel")["open"] and send("panel")["open"])
    key("esc")
    d.check("Return to more", send("keyboard")["focus"] == "更多")

    def choose(label):
        assert send("mousePanel", "more")["open"]
        index = send("morePanel")["labels"].index(label)
        send("mousePanel", index)
        time.sleep(.2)
        assert not send("morePanel")["open"]

    choose("打开文件…")
    until = time.monotonic() + 3
    while not send("morePanel")["picker"] and time.monotonic() < until:
        time.sleep(.05)
    shown = send("morePanel")["picker"]
    send("morePanel", "cancelPicker")
    time.sleep(.3)
    send("activate")
    d.check("Choose file without changing documents", shown and not send("morePanel")["picker"]
            and not d.state(name)["handoffs"] and d.state(name)["windows"] == 1)
    choose("设置…")
    settings = send("settings")
    send("activate")
    choose("关于 Glancy")
    about = send("settings")
    d.check("Same settings window, About tab", settings["key"] and about["key"] and about["page"] == "关于"
            and settings["number"] == about["number"])
    key("esc")
    send("activate")
    value = panel("toggle")
    d.check("Two rows under filename", value["open"] and value["name"] == plan and value["directory"]
            and value["root"] and value["volume"] and value["path"] and value["tooltip"] and value["expanded"] and value["fits"]
            and value["absolute"] and value["copyTitle"] == "复制完整路径" and value["nameTitle"] == "复制文件名"
            and value["iconOnly"] and value["columns"] and value["single"] and not value["truncated"]
            and 342 <= value["width"] <= 468 and not d.state(name)["sheet"], panel=value)
    shot("location-light")
    send("theme", "深色")
    shot("location-dark")
    d.check("Toggle filename", not panel("toggle")["open"] and not panel()["expanded"])
    key("return")
    d.check("Keyboard activation", panel().get("focused") and ring(closed_name, "keyboard-open") > 30)
    key("space")
    d.check("Space copies file name", panel()["open"] and panel()["nameCopy"] and panel()["nameTitle"] == "已复制")
    key("c")
    d.check("Copy absolute file path from panel", panel()["fullCopy"] and panel()["copyTitle"] == "已复制" and panel()["iconOnly"])
    key("shift-tab")
    key("c")
    d.check("Select and copy name", panel()["nameCopy"] and panel().get("copied"), panel=panel())
    key("tab")
    key("tab")
    key("c")
    d.check("Select and copy directory", panel()["directoryCopy"] and panel().get("copied"), panel=panel())
    panel("deselect")
    key("c")
    d.check("Empty selection copies full path", panel()["fullCopy"])
    key("tab")
    d.check("Focus full path action", panel()["copyFocused"])
    key("space")
    d.check("Keyboard full path includes name", panel()["fullCopy"] and panel()["open"])
    key("shift-tab")
    d.check("Return to directory selection", panel().get("copied"))
    key("esc")
    d.check("Return to filename", send("keyboard")["focus"] == name and not panel()["open"])
    panel("toggle")
    for style in ("reduce", "contrast"):
        send("material", style)
        d.check("Location " + style, panel()["solid"] and panel()["contrast"] == (style == "contrast"))
    send("material", "reset")
    closed = panel("close")
    d.check("Accessibility cancel", closed["cancelled"] and not closed["open"])
    send("find", "最安静的地方")
    assert d.state(name, lambda s: s.get("fullyVisible"))["fullyVisible"]
    panel("toggle")
    assert send("clickLink", "最安静的地方")["activated"]
    time.sleep(.15)
    d.check("Consume outside click on real link", not panel()["open"] and not d.state(name)["sheet"]
            and d.state(name)["handoffs"] == 0)
    send("mousePanel", "aa")
    assert send("clickLink", "最安静的地方")["activated"]
    time.sleep(.15)
    d.check("Aa consumes outside link", not send("panel")["open"] and not d.state(name)["sheet"]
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
    before = send("sidebar")
    selected = send("copy", "最安静的地方")["copy"]
    focused = send("readingFocus", "menu")
    d.check("Focus mode keeps selection", selected and focused["selection"] == selected and focused["active"]
            and focused["hidden"] and focused["exit"] and not focused["sidebar"] and not focused["fullscreen"]
            and focused["remembered"] == before["remembered"])
    key("f")
    searching = send("readingFocus")
    d.check("Find reveals toolbar in focus mode", searching["searching"] and searching["active"] and not searching["hidden"])
    key("esc")
    d.check("Esc closes find before focus mode", send("readingFocus")["hidden"])
    key("esc")
    after = send("readingFocus")
    d.check("Esc restores previous layout", not after["active"] and not after["hidden"]
            and after["remembered"] == before["remembered"] and after["sidebar"] == before["open"])
    send("fullscreen", "toggle")
    time.sleep(1.2)
    d.check("Full screen location", send("fullscreen")["full"] and panel("toggle")["fits"])
    send("fullscreen", "toggle")
    time.sleep(1.2)
    panel("close")
    for i in range(4):
        opened = panel("toggle")
        closed = panel("close")
        d.check(f"Detach on close {i + 1}", opened["open"] and not closed["open"] and not closed["expanded"])
        # AppKit can hold the sender until the click's autorelease pool drains.
        start = time.monotonic()
        retained = d.state(name, lambda s: "LocationPanel" not in s["retained"], timeout=.25)["retained"]
        d.check("Release after repeated toggles", "LocationPanel" not in retained,
                retained=retained, elapsedMs=round(1000 * (time.monotonic() - start), 1))

    long = "北岸图书馆夜读计划（修订稿）— 一楼阅览区的照明、通风与无障碍设施改造方案 #1.MARKDOWN"
    sub = (folder / "读者服务部" / "夜间开放试点（秋季）" / "一楼阅览区 #1" / "空间规划与维护预算"
           / "设计评审" / "第三轮反馈" / "竣工资料 100% & 附件")
    sub.mkdir(parents=True)
    shutil.copy(folder / plan, sub / long)
    name = long
    d.launch(name, folder=sub, foreground=True)
    send("size", "440x500")
    time.sleep(.2)
    value = panel("toggle")
    d.check("Long name, symbols and folders", value["fits"] and value["name"] == name and value["path"]
            and value["directory"] and value["absolute"] and value["columns"] and value["single"]
            and value["truncated"] and value["suffix"] and value["rows"][1] > 30, panel=value)
    shot("location-long")
    d.check("Long path with literal #, spaces and %", panel("copy")["fullCopy"])
    send("size", "360x320")
    narrow = panel()
    d.check("Short window", narrow["fits"] and narrow["single"] and narrow["suffix"] and narrow["width"] <= 336)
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
            and all(v["directory"] and v["absolute"] and v["path"] for v in (first, second)))
    d.check("Namesakes copy their own paths", all(d.send("location", key, "copy")["fullCopy"] for key in (a, b)))
    d.send("close", b)
    d.send("location", a, "close")

    name = PDF
    d.launch(name, foreground=True)
    send("size", "940x600")
    time.sleep(.3)
    key("+")
    enlarged = d.state(name)
    focused = send("readingFocus", "menu")
    current = d.state(name)
    send("mousePanel", "exit")
    restored = d.state(name)
    d.check("Exit restores PDF toolbar and scale", focused["hidden"] and not send("readingFocus")["active"]
            and enlarged["zoomMode"] == current["zoomMode"] == restored["zoomMode"] == "manual"
            and enlarged["zoom"] == current["zoom"] == restored["zoom"]
            and enlarged["page"] == current["page"] == restored["page"])
    key("0")
    for command in ["name", "aa"]:
        opened = send("mousePanel", command)
        closed = send("mousePanel", command)
        d.check("PDF mouse " + command, opened["open"] and not closed["open"] and closed["body"], state=closed)
        shot("pdf-dismiss-" + command)
    send("size", "360x500")
    time.sleep(.2)
    menu = send("morePanel", "toggle")
    d.check("PDF commands with compact toolbar", menu["fits"] and menu["icons"] and menu["accessible"]
            and menu["labels"][1:4] == ["显示完整路径", "用其他应用打开…", "另选应用…"]
            and menu["labels"][5:8] == ["放大", "缩小", "适合宽度"] and "还原字号" not in menu["labels"]
            and menu["shortcuts"][5:8] == ["⌘+", "⌘−", "⌘0"] and len(set(menu["labels"])) == 12)
    send("size", "360x320")
    key("end")
    time.sleep(.3)
    end = send("morePanel")
    d.check("Short menu reaches last row", end["selected"] == "关于 Glancy" and end["visible"] and end["fits"])
    key("esc")
    send("size", "360x500")
    time.sleep(.2)
    d.check("More reveals hidden PDF name", not send("toolbar")["name"] and panel("more")["name"] == name)
    d.check("Narrow PDF full path", panel()["absolute"] and panel("copy")["fullCopy"])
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

    def hand(action="state", document=None):
        return d.send("handoff", document or name, action)

    def updated(document, expected):
        until = time.monotonic() + 3
        while time.monotonic() < until:
            state = hand(document=document)
            if state["icon"] == state["preferred"] == expected:
                return state
            time.sleep(.04)
        raise AssertionError((document, expected, state))

    def menu(action, label=None):
        state = hand(action)
        d.check("Native menu " + action, state.get("tracking") and state["menu"][0] == "用其他应用打开"
                and state["ids"] and state["icons"] and state["excludesSelf"] and not state["sheet"]
                and not state.get("timedOut") and not state["expanded"])
        if label:
            images = list(d.tmp.glob("check-*.png"))
            d.check("Captured menu " + label, len(images) == 1)
            if images:
                images[0].rename(d.output / f"{label}-{send('toolbar')['width']}-1.png")
        return state

    # The file menu remains reachable while finding, with both toolbar segments hidden.
    pdf = menu("file cancel")
    d.check("Cancel PDF during find", not pdf["preferred"] and not pdf["handoffs"]
            and d.state(name)["focused"] and d.state(name)["page"] == 42)
    key("esc")
    picked = menu("more key")
    d.check("PDF keyboard highlight", picked.get("highlighted") == picked["menu"][1], menu=picked)
    pdf_id = pdf["ids"][0]
    d.check("Narrow PDF, keyboard selection", updated(name, pdf_id)["color"] and d.state(name)["handoffs"] == 1)
    menu("other cancel")
    d.check("Cancel alternate application", hand()["handoffs"] == 1)
    send("size", "760x540")
    send("top")
    shot("pdf-selected")
    d.launch(long, folder=sub, foreground=True)
    name = plan
    send("activate")
    send("size", "760x620")
    send("top")
    source.chmod(0o444)
    original = source.read_bytes(), source.stat().st_mtime_ns
    panel("toggle")
    menu("arrow cancel")
    d.check("Menu dismisses path", not panel()["open"])
    send("top")
    for theme, action, label in [("浅色", "main shot", "applications-light"), ("深色", "arrow shot", "applications-dark")]:
        send("theme", theme)
        time.sleep(.3)
        choices = menu(action, label)
        d.check("Unassigned " + theme, not choices["preferred"] and not choices["icon"] and not choices["checked"]
                and choices["handoffs"] == 1 and not panel()["open"])
    first, second = choices["ids"][:2]
    selected = menu("main key")
    d.check("Commit only on completion", selected["handoffs"] == 2 and not selected["preferred"]
            and selected.get("highlighted") == choices["menu"][1], menu=selected)
    chosen = updated(plan, first)
    d.check("Toolbar label and real icon", chosen["color"] and chosen["button"] == chosen["label"]
            == "用 " + choices["menu"][1] + " 打开")
    d.check("Single keyboard action", not panel()["open"])
    d.check("MD, MARKDOWN and PDF", updated(long, first)["color"] and hand(document=PDF)["icon"] == pdf_id)
    direct = hand("main")
    d.check("Direct handoff once", direct["handoffs"] == 3 and "menu" not in direct
            and d.state(name)["handedTarget"] == "original")
    checked = menu("arrow cancel")
    d.check("Checkmark and Esc", checked["checked"] == [0] and checked["handoffs"] == 3 and checked["preferred"] == first)
    menu("arrow second")
    d.check("Replace across windows", updated(plan, second)["color"] and updated(long, second)["color"]
            and updated(PDF, pdf_id)["color"] and hand()["handoffs"] == 4)
    shot("application-selected")
    menu("arrow shot", "application-checked")
    menu("arrow fail")
    assert d.state(name, lambda s: s["sheet"])["sheet"]
    failure = send("dismiss")
    d.check("Failure preserves valid choice", "无法使用" in " ".join(failure["labels"])
            and hand()["preferred"] == second and hand()["handoffs"] == 5)
    held = menu("arrow hold")
    menu("arrow second")
    late = hand("release")
    d.check("Later selection wins", held["held"] and not late["held"] and updated(plan, second)["color"]
            and late["handoffs"] == 7)
    send("link", "最安静的地方")
    assert d.state(name, lambda s: s["sheet"])["sheet"]
    web = send("confirm")
    website = d.state(name, lambda s: s["handoffs"] == 8)
    d.check("Confirmed website cannot change apps", "example.invalid" in " ".join(web["labels"])
            and website["handedTarget"].startswith("https://example.invalid") and hand()["preferred"] == second
            and hand(document=PDF)["preferred"] == pdf_id)
    d.check("Read-only handoff", original == (source.read_bytes(), source.stat().st_mtime_ns))
    d.stop()
    d.launch(name, True, folder=folder, foreground=True)
    d.launch(PDF, foreground=True)
    d.check("Persist both on relaunch", updated(name, second)["color"] and updated(PDF, pdf_id)["color"])
    send("activate")
    menu("arrow hold")
    key(",")
    settings = send("settings")
    d.check("Toolbar to Settings", settings["apps"][0] == choices["menu"][2])
    send("settings", "pick md none")
    hand("release")
    key("esc")
    clear = updated(name, "")
    d.check("Clear beats pending success", not clear["color"] and clear["handoffs"] == 1
            and clear["button"] == clear["label"] == "用其他应用打开" and updated(PDF, pdf_id)["color"])
    empty = hand("main empty")
    assert d.state(name, lambda s: s["sheet"])["sheet"]
    message = " ".join(send("dismiss")["labels"])
    d.check("No available applications", "未找到能打开此文件的其他应用" in message
            and not empty["preferred"] and empty["handoffs"] == 1)
    menu("arrow hold")
    send("close")
    released = hand("release", PDF)
    d.check("Late completion after close", not released["held"] and released["preferred"] == pdf_id)
    d.launch(name, folder=folder, foreground=True)
    d.check("Closed window cannot commit", not hand()["preferred"])
