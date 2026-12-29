"""Visible Bench round trip with one private preference namespace and a fixed system language."""
import shutil
import subprocess
import time

from bench import BENCH_ID, HOT, MD, PDF
from mermaid import wait_diagram
from settings import settings


def localization(d):
    settings(d, scenario=round_trip)


def title_bar_aligned(centers):
    return len(centers) == 3 and all(abs(y - 29) <= .5 for y in centers)


def round_trip(d):
    name = "阅读 50% 📘.md"
    path = d.data / name
    diagram = "graph LR\n  A[Read] --> B[Review]\n"
    sample = ("# Field notes for December\n\nNorth station\n\nSouth station\n\nWest station\n\n"
              "<details><summary><span></span></summary><p>🙂inside</p></details>\n\n"
              "<details open><summary>详情</summary><p>after</p></details>\n\n"
              "## Route\n\n```mermaid\n" + diagram + "```\n")
    # The first-frame probe requires a genuinely scrollable document.
    sample += "".join(f"\nWeather observation {i} recorded before noon.\n" for i in range(30))
    path.write_text(sample)
    preference = [BENCH_ID, d.tmp.name + ".theme.language"]

    def ui(action="state"):
        return d.send("settings", MD, action)

    def wait(**fields):
        end = time.monotonic() + 3
        while True:
            state = ui()
            if all(state.get(k) == v for k, v in fields.items()):
                return state
            assert time.monotonic() < end, (fields, state)
            time.sleep(.04)

    def key(value, file=MD):
        assert d.send("key", file, value)["delivered"], (file, value)
        time.sleep(.06)

    def shot(label, file=None):
        time.sleep(.25)
        if file:
            assert d.send("navigation", file)["key"]
            d.send("snapshot", file)
        else:
            state = ui("snapshot")
            centers = state["buttonCenters"]
            d.check(label + " title bar", state["key"] and title_bar_aligned(centers), centers=centers)
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / (label + "-1-1.png"))

    def general(label, current, saved):
        en = current == "en"
        choices = ["System Default" if en else "跟随系统", "简体中文", "English"]
        tabs = ["General", "Reading", "Privacy", "About"] if en else ["通用", "阅读", "隐私", "关于"]
        menus = {"File", "Edit", "View", "Window"} if en else {"文件", "编辑", "显示", "窗口"}
        commands = ({"Settings…", "Open Recent", "Find Next", "Remember Reading Position"} if en else
                    {"设置…", "打开最近使用", "下一个", "记住阅读位置"})
        expected = choices[["system", "zh-Hans", "en"].index(saved)]
        state = wait(key=True, page="General" if en else "通用")
        d.check(label, state["width"] == 560 and not state["clipped"]
                and state["systemLanguage"] == "zh-Hans" and state["currentLanguage"] == current
                and state["language"] == saved and state["languageItems"] == choices
                and state["languageTitle"] == expected and not state["languageHint"] and not state["sheet"]
                and state["tabs"] == tabs and state["selected"] == tabs[:1]
                and menus <= set(state["menus"]) and commands <= set(state["commands"])
                and state["languageLabel"] == ("Language" if en else "语言"), state=state)
        return state

    cold = d.launch(MD, True, foreground=True)
    d.record("Chinese cold Markdown", **cold)
    d.enable_history()
    key("f")
    d.send("type", MD, "锚点段落")
    hit = d.state(MD, lambda s: s.get("fullyVisible"))
    assert d.send("overlap")["explicit"]
    before = d.send("measure", MD, "锚点段落")
    recent = d.send("recent")
    key(",")
    original = general("Follow system on first launch", "zh-Hans", "system")
    d.check("Initial choices", original["apps"] == ["未指定", "未指定"] and original["theme"] == "跟随系统")
    for _ in range(7):
        key("tab")
    d.check("Tab to language", ui()["languageFocused"])
    key("down")
    general("Explicit same language", "zh-Hans", "zh-Hans")
    key("down")
    live = general("Arrow immediately selects English", "en", "en")
    d.check("Same settings and existing reader", original["number"] == live["number"] and live["languageFocused"]
            and live["apps"] == ["Not Set", "Not Set"] and d.send("toolbar")["findLabel"] == "Find in Document"
            and d.state()["readerID"] == hit["readerID"], state=live)
    menu = d.send("recent")
    d.check("Menu rebuild preserves recent items and triggers no opens",
            recent["names"] == menu["names"] == [MD] and recent["notes"] == menu["notes"] == 1
            and title_bar_aligned(d.send("toolbar")["lights"]), recent=menu)
    shot("live-en-general")
    key("up")
    general("Keyboard returns to Chinese", "zh-Hans", "zh-Hans")
    ui("language system")
    general("System clears the override", "zh-Hans", "system")
    ui("language en")
    key("esc")
    after = d.send("measure", MD, "锚点段落")
    state = d.state()
    d.check("Find, selection and reading line unchanged", hit.get("fullyVisible") and hit["topBlock"] > 0
            and before["visible"] and after["visible"] and state["focused"]
            and state["count"] == hit["count"] and state["selection"] == "锚点段落"
            and d.send("copySelection")["copy"] == "锚点段落" and abs(before["y"] - after["y"]) <= 1,
            before=before, after=after, state=state)
    key(",")
    general("Reopen settings", "en", "en")
    ui("Dark")
    ui("pick md first")
    apps = ui("pick pdf first")["apps"]
    ui("tab reading")
    ui("Loose")
    ui("Reset Layout")
    ui("Loose")
    ui("tab general")
    general("Selections survive page and appearance changes", "en", "en")
    ui("language zh-Hans")
    general("Switch before opening a dialog", "zh-Hans", "zh-Hans")
    ui("tab privacy")
    wait(ready=True, clear=True)
    ui("clearPositions")
    sheet = wait(sheet=True)
    d.check("New dialogs use current Chinese", {"清除所有阅读位置？", "取消", "清除记录"} <= set(sheet["labels"]),
            labels=sheet["labels"])
    ui("dismiss")
    wait(sheet=False)
    ui("tab general")
    d.launch(name, foreground=True)
    d.check("New window uses current Chinese", d.send("toolbar", name)["findLabel"] == "在文档中查找"
            and d.send("html", name, "state:0")["label"] == "详情")
    ui("menu")
    active = general("Settings reactivated", "zh-Hans", "zh-Hans")
    d.check("Two application choices retained", active["apps"] == apps and "未指定" not in apps)
    shot("zh-general")
    d.send("html", name, "toggle:0")
    ui("language en")
    active = general("Switch with two readers", "en", "en")
    translated = d.send("html", name, "state:0")
    authored = d.send("html", name, "state:1")
    d.check("Translate only the generated title and keep folds", translated.get("label") == "Details"
            and authored.get("label") == "详情" and translated["opened"] == [True, True] and translated["map"]
            and d.send("html", name, "select:🙂inside").get("copy") == "🙂inside",
            translated=translated, authored=authored)
    d.check("Both windows, same appearance and applications",
            all(d.send("toolbar", file)["findLabel"] == "Find in Document" for file in (MD, name))
            and active["apps"] == apps and active["theme"] == "Dark" and d.state()["memory"])
    key("esc", name)
    d.stop()
    d.check("Override persisted", subprocess.check_output(["defaults", "read", *preference], text=True).strip() == "en")

    denied = d.tmp / "no-key"
    denied.touch()
    prompts = d.tmp / "access-requests"
    prompts.write_text("0")
    empty = d.launch("", True, "empty", foreground=True)
    d.check("English empty window and menus", empty["pid"] != cold["pid"] and empty["visible"]
            and empty["language"] == empty["currentLanguage"] == "en" and empty["systemLanguage"] == "zh-Hans"
            and empty["button"] == "Open File" and empty["hint"] == "Drop a Markdown or PDF file here"
            and {"File", "Edit", "View"} <= set(empty["menus"])
            and {"Settings…", "Open Recent", "Find Next", "Remember Reading Position"} <= set(empty["commands"]),
            state=empty)
    d.record("English Markdown", **d.launch(MD, foreground=True))
    key(",")
    english = general("English override on relaunch", "en", "en")
    d.check("Other preferences on relaunch", english["apps"] == apps and english["theme"] == "Dark"
            and d.send("layout")["settings"]["spacing"] == "loose" and d.state()["memory"], state=english)
    shot("en-general")
    for tab in ("Reading", "About"):
        shown = ui("tab " + tab.lower())
        d.check(tab + " labels fit", shown["page"] == tab and not shown["clipped"], state=shown)
    ui("tab privacy")
    privacy = wait(ready=True, access=True, retry=True)
    d.check("Denied key and separate privacy controls", privacy["memory"] and privacy["remote"] and privacy["recent"]
            and {"Clear Reading Positions…", "Clear Recent Documents", "Request Access…", "Retry"} <= set(privacy["buttons"])
            and privacy["failure"] == "Can’t save or restore reading positions.\nAccess to the key in your keychain was denied."
            and not privacy["clipped"], state=privacy)
    shot("en-privacy")
    ui("access")
    sheet = wait(sheet=True)
    d.check("Request access requires confirmation", {"Cancel", "Request Access", "Request access to the reading position key?"}
            <= set(sheet["labels"]), labels=sheet["labels"])
    ui("dismiss")
    wait(sheet=False)
    denied.unlink()
    ui("retry")
    wait(ready=True, error=False, memory=True)
    d.check("Retry stayed silent", prompts.read_text() == "0")
    key("esc")
    d.record("English mixed Markdown", **d.launch(name, foreground=True))
    check_markdown(d, name, sample, diagram, key, shot)
    check_pending(d, key)
    check_pdf_and_retry(d, key, shot)
    d.send("activate")
    key(",")
    ui("language system")
    general("Return to System Default without quitting", "zh-Hans", "system")
    d.check("Existing reader follows system", d.send("toolbar")["findLabel"] == "在文档中查找")
    key("esc")
    d.stop()
    d.check("Override removed", subprocess.run(["defaults", "read", *preference], capture_output=True).returncode == 1)
    back = d.launch(MD, True, foreground=True)
    key(",")
    final = general("Chinese on next complete launch", "zh-Hans", "system")
    d.check("Complete round trip", back["pid"] != empty["pid"] and final["apps"] == apps
            and final["theme"] == "深色" and d.send("layout")["settings"]["spacing"] == "loose"
            and d.state()["memory"] and d.send("toolbar")["findLabel"] == "在文档中查找", launch=back)


def check_markdown(d, name, sample, diagram, key, shot):
    def send(command, value=""):
        return d.send(command, name, value)

    def find_count(expected, spoken):
        state = d.state(name, lambda s: s["count"] == expected)
        bar = send("toolbar")
        d.check(expected, state["count"] == expected and state.get("spoken") == spoken
                and state["focused"] and not bar["blocked"] and bar["countWidth"] >= bar["countNeeded"],
                state=state, bar=bar)

    send("width", 860)
    title = send("navigation")
    d.check("Unchanged Unicode filename", title["filename"] == title["title"] == name, title=title)
    opening = send("keyboard")["menu"]
    outline = send("sidebar", "toggle")
    closing = send("keyboard")["menu"]
    d.check("Outline actions", opening.get("Show Outline") and closing.get("Hide Outline")
            and outline["open"] and outline["rows"] == 2, outline=outline, menu=closing)
    send("sidebar", "toggle")
    generated = send("html", "state:0")
    authored = send("html", "state:1")
    folded = send("html", "toggle:0")
    content = send("html", "select:🙂inside")
    send("html", "toggle:0")
    d.check("Only generated summary translated", generated.get("label") == "Details"
            and authored.get("label") == "详情" and generated["opened"] == [False, True]
            and folded["opened"] == [True, True] and content.get("copy") == "🙂inside" and content["map"],
            generated=generated, authored=authored, folded=folded, copied=content)
    send("width", 360)
    rendered = wait_diagram(d, name, 0)
    source = send("diagram", "0:source")
    copied = send("diagram", "0:copy")
    d.check("Diagram controls and original source", rendered["modes"] == ["Diagram", "Source"]
            and rendered["fits"] and rendered["chart"] and source["fits"] and source["source"]
            and source["intact"] and copied.get("copy") == diagram, chart=rendered, source=source, copied=copied)
    send("diagram", "0:chart")
    panel = send("panel", "menu")
    d.check("Narrow reading preferences", panel["mode"] == "Loose" and not panel["clipped"], panel=panel)
    key(",", name)
    send("settings", "language zh-Hans")
    chinese = send("panel")
    current = send("html", "state:0")
    d.check("Open Aa, folded content and diagram change together", chinese["mode"] == "宽松"
            and current.get("label") == "详情" and current["opened"] == [False, True] and current["map"]
            and send("diagram", "0:state")["modes"] == ["图表", "源码"], state=current, panel=chinese)
    send("settings", "language en")
    key("esc", name)
    d.check("Open Aa and diagram stay intact", send("panel")["mode"] == "Loose"
            and send("diagram", "0:state")["modes"] == ["Diagram", "Source"])
    key("esc", name)
    key("f", name)
    bar = send("toolbar")
    d.check("English find field and AX name", bar["width"] == 360 and bar["findLabel"] == bar["placeholder"]
            == "Find in Document" and bar["done"] == "Done" and not bar["blocked"], bar=bar)
    send("type", "station")
    find_count("1 / 3", "Match 1 of 3")
    shot("en-find", name)
    key(",", name)
    send("settings", "language zh-Hans")
    live = d.state(name)
    d.check("Numeric find count also updates its spoken label",
            live["count"] == "1 / 3" and live["spoken"] == "第 1 处，共 3 处"
            and send("toolbar")["findLabel"] == "在文档中查找", state=live)
    send("settings", "language en")
    key("esc", name)
    find_count("1 / 3", "Match 1 of 3")
    for direction, count in (("North", "2 matches"), ("South", "1 match"), ("West", "No matches")):
        sample = sample.replace(direction + " station", direction + " pier")
        (d.data / name).write_text(sample)
        d.wait("updated")
        find_count(count, count)
    key("esc", name)
    closed = send("close", "attachments")
    d.check("Mixed document detached", closed["detached"], state=closed)


def check_pending(d, key):
    # Release a prepared refresh and an image read on opposite sides of a switch.
    def send(command, value=""):
        return d.send(command, HOT, value)

    shutil.copy(d.data / "sample.png", d.data / "slow.png")
    path = d.data / HOT
    opened = d.launch(HOT, foreground=True)
    send("size", "760x600")
    send("imageRead", "arm")
    send("holdLoad")
    sample = ("# Notes\n\n<details><summary><span></span></summary><p>Inside</p></details>\n\n"
              "Origin $x^2$ near a marker.\n\n![Sample](slow.png)\n\n"
              + "A paragraph below the picture.\n\n" * 38)
    path.write_text(sample)
    assert d.state(HOT, lambda s: s["held"])["held"]
    key(",", HOT)
    send("settings", "language zh-Hans")
    send("release")
    updated = d.wait("updated")
    state = d.state(HOT, lambda s: s["pendingImages"] == 1)
    deadline = time.monotonic() + 4
    while not send("imageRead")["held"] or not send("math")["inline"]:
        assert time.monotonic() < deadline, state
        time.sleep(.05)
    initial = send("html", "state:0")
    first = send("math")
    d.check("Late refresh uses current language", updated["version"] == 2 and initial.get("label") == "详情"
            and initial["map"] and first["map"] and first["inline"] == 1, html=initial, math=first)
    send("settings", "language en")
    second = send("math")
    send("imageRead", "release")
    filled = d.images_ready(HOT)
    final = send("html", "state:0")
    d.check("Image and formula follow the translated UTF-16 range",
            opened["readerID"] == filled["readerID"] and filled["attempts"] == filled["version"] == 2
            and filled["picture"] == [True] and send("imageRead")["reads"] == 1
            and second["map"] and second["offsets"] == [first["offsets"][0] + 5]
            and final["map"] and final.get("label") == "Details" and final["opened"] == [False]
            and send("settings")["key"] and path.read_text() == sample, html=final, math=second, state=filled)
    key("esc", HOT)
    send("find", "Details")
    selected = d.state(HOT, lambda s: s["count"] == "1 / 1")
    key(",", HOT)
    send("settings", "language system")
    cleared = d.state(HOT, lambda s: s["count"] == "无匹配")
    d.check("A generated label is searchable only in the active language",
            selected["selection"] == "Details" and cleared["hits"] == 0 and cleared["bodySelection"] == 0
            and cleared["version"] == 2 and cleared["picture"] == [True], state=cleared)
    send("settings", "language en")
    d.state(HOT, lambda s: s["hits"] == 1)
    key("esc", HOT)
    send("close")


def check_pdf_and_retry(d, key, shot):
    d.record("English PDF", **d.launch(PDF, foreground=True))
    d.send("width", PDF, 360)
    d.send("jump", PDF, 42)
    panel = d.send("panel", PDF, "menu")
    page = d.send("panel", PDF, "Fit Page")
    pdf = d.state(PDF)
    d.check("English PDF zoom", panel["mode"] == "Fit Width" and page["mode"] == "Fit Page"
            and not page["clipped"] and pdf["zoomMode"] == "page" and pdf["page"] == 42,
            panel=page, state=pdf)
    key("esc", PDF)
    key("f", PDF)
    bar = d.send("toolbar", PDF)
    pdf = d.state(PDF)
    d.check("Narrow PDF controls", bar["width"] == 360 and bar["height"] == 98 and not bar["blocked"]
            and pdf["controls"]["visible"] and pdf["page"] == 42 and pdf["zoomMode"] == "page"
            and bar["pageLabel"] == "Current Page" and pdf["controls"]["input"] == "42"
            and pdf["controls"]["total"] == "/ 50", bar=bar, controls=pdf["controls"])
    shot("en-pdf", PDF)
    key(",", PDF)
    d.send("settings", PDF, "language system")
    translated = d.state(PDF)
    d.check("PDF stays on its page at the same zoom", translated["readerID"] == pdf["readerID"]
            and translated["page"] == 42 and translated["zoomMode"] == "page"
            and d.send("toolbar", PDF)["pageLabel"] == "当前页"
            and d.send("toolbar")["findLabel"] == "在文档中查找", state=translated)
    d.send("settings", PDF, "language en")
    key("esc", PDF)
    d.send("close", PDF)
    (d.data / HOT).unlink()
    d.send("openSample", MD, HOT)
    first = d.wait("error")
    target = "@" + str(first["readerID"])
    d.send("width", target, 360)
    failure = d.state(target)
    shot("en-retry", target)
    key(",", target)
    d.send("settings", target, "language zh-Hans")
    localized = d.state(target)
    d.check("Existing error without retry", localized["readerID"] == failure["readerID"]
            and localized["feedback"] == ["重试", "重新选择…"], state=localized)
    d.send("settings", target, "language en")
    key("esc", target)
    retry = d.send("notice", target)
    again = d.wait("error")
    d.check("Missing file and Retry", first["reason"] == again["reason"] ==
            "File Not Found. The file may have been moved, renamed, or deleted."
            and failure["feedback"] == ["Retry", "Choose Again…"] and retry["action"] == "Retry"
            and first["readerID"] == retry["readerID"] == again["readerID"],
            state=failure, retry=retry, result=again)
    d.send("close", target)
