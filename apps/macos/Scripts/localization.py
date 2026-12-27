"""Visible Bench round trip with one private preference namespace and a fixed system language."""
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

    def general(label, current, saved, pending=False):
        en = current == "en"
        choices = ["System Default" if en else "跟随系统", "简体中文", "English"]
        hint = "Quit and reopen Glancy to apply this change." if en else "退出并重新打开 Glancy 后生效。"
        expected = choices[["system", "zh-Hans", "en"].index(saved)]
        state = wait(key=True, page="General" if en else "通用")
        d.check(label, state["width"] == 560 and not state["clipped"]
                and state["systemLanguage"] == "zh-Hans" and state["currentLanguage"] == current
                and state["language"] == saved and state["languageItems"] == choices
                and state["languageTitle"] == expected and state["languageHint"] == (hint if pending else "")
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
    key(",")
    original = general("Follow system on first launch", "zh-Hans", "system")
    d.check("Initial choices", original["apps"] == ["未指定", "未指定"] and original["theme"] == "跟随系统")
    for _ in range(7):
        key("tab")
    d.check("Tab to language", ui()["languageFocused"])
    key("down")
    general("Explicit same language", "zh-Hans", "zh-Hans")
    key("down")
    general("Arrow selects English", "zh-Hans", "en", True)
    ui("language system")
    general("Undo hides hint", "zh-Hans", "system")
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
    general("Reopen settings", "zh-Hans", "en", True)
    ui("深色")
    ui("pick md first")
    apps = ui("pick pdf first")["apps"]
    ui("tab reading")
    ui("宽松")
    ui("恢复默认排版")
    ui("宽松")
    ui("tab general")
    general("Selections survive page and appearance changes", "zh-Hans", "en", True)
    ui("tab privacy")
    wait(ready=True, clear=True)
    ui("clearPositions")
    sheet = wait(sheet=True)
    d.check("Pending choice keeps new dialogs Chinese", {"清除所有阅读位置？", "取消", "清除记录"} <= set(sheet["labels"]),
            labels=sheet["labels"])
    ui("dismiss")
    wait(sheet=False)
    ui("tab general")
    d.launch(name, foreground=True)
    d.check("New window still Chinese", d.send("toolbar", name)["findLabel"] == "在文档中查找"
            and d.send("html", name, "state:0")["label"] == "详情")
    ui("menu")
    active = general("Settings reactivated", "zh-Hans", "en", True)
    d.check("Two application choices retained", active["apps"] == apps and "未指定" not in apps)
    shot("zh-general")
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
    check_pdf_and_retry(d, key, shot)
    d.send("activate")
    key(",")
    ui("language system")
    general("Return to System Default", "en", "system", True)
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
    key("esc", name)
    key("f", name)
    bar = send("toolbar")
    d.check("English find field and AX name", bar["width"] == 360 and bar["findLabel"] == bar["placeholder"]
            == "Find in Document" and bar["done"] == "Done" and not bar["blocked"], bar=bar)
    send("type", "station")
    find_count("1 / 3", "Match 1 of 3")
    shot("en-find", name)
    for direction, count in (("North", "2 matches"), ("South", "1 match"), ("West", "No matches")):
        sample = sample.replace(direction + " station", direction + " pier")
        (d.data / name).write_text(sample)
        d.wait("updated")
        find_count(count, count)
    key("esc", name)
    closed = send("close", "attachments")
    d.check("Mixed document detached", closed["detached"], state=closed)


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
    d.send("close", PDF)
    (d.data / HOT).unlink()
    d.send("openSample", MD, HOT)
    first = d.wait("error")
    target = "@" + str(first["readerID"])
    d.send("width", target, 360)
    failure = d.state(target)
    shot("en-retry", target)
    retry = d.send("notice", target)
    again = d.wait("error")
    d.check("Missing file and Retry", first["reason"] == again["reason"] ==
            "File Not Found. The file may have been moved, renamed, or deleted."
            and failure["feedback"] == ["Retry", "Choose Again…"] and retry["action"] == "Retry"
            and first["readerID"] == retry["readerID"] == again["readerID"],
            state=failure, retry=retry, result=again)
    d.send("close", target)
