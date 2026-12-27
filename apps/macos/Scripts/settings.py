"""Application settings. Only the driver's namespaced history and defaults are changed."""
import shutil
import sqlite3
import subprocess
import time

from bench import MD, PDF, ROOT
from history import rows


def check_notices(d, labels, copied):
    summary = " ".join(labels)
    d.check("Glancy MIT and copyright", "Glancy 采用 MIT 许可证" in summary
            and "MIT License\n\nCopyright (c) 2026 Yu (jaxsyu)\n" in summary)
    d.check("Local dependency notices", "Swift Markdown" in copied and "The Swift Markdown Project" in copied)
    resources = d.app / "Contents/Resources"
    for name in ("Glancy-LICENSE.txt", "NOTICE.txt", "LICENSE.txt", "COPYING",
                 "Prism-LICENSE.txt", "Mermaid-LICENSE.txt", "SwiftMath-LICENSE.txt"):
        body = (resources / name).read_text(encoding="utf-8")
        d.check("Copy full " + name, name + "\n\n" + body in copied)


def settings(d, scenario=None):
    try:
        (scenario or exercise)(d)
    finally:
        d.stop()
        for suffix in ("", ".language", ".layout", ".sidebar", ".sidebar.remember", ".pdfFitPage", ".markdownApp", ".pdfApp"):
            key = ["org.glancy.reader.bench", d.tmp.name + ".theme" + suffix]
            if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
                subprocess.run(["defaults", "delete", *key], check=True)


def exercise(d):
    shutil.copytree(ROOT.parents[1] / "docs/design/samples", d.data, dirs_exist_ok=True,
                    ignore=shutil.ignore_patterns(".DS_Store"))
    name = "排版测试.md"
    report = "报告.pdf"

    def send(action, arg=""):
        return d.send(action, name, arg)

    def ui(action="state"):
        return send("settings", action)

    def keys(*args):
        for arg in args:
            assert send("key", arg)["delivered"], (arg, ui())
            time.sleep(.05)

    def wait(**fields):
        end = time.monotonic() + 3
        while True:
            state = ui()
            if all(state.get(k) == v for k, v in fields.items()):
                return state
            assert time.monotonic() < end, (state, fields)
            time.sleep(.04)

    def sheet():
        return wait(sheet=True)["labels"]

    d.launch(name, True, foreground=True)
    d.enable_history(name)
    send("width", 580)
    keys("f")
    send("type", "NB-2049")
    hit = d.state(name, lambda s: s.get("fullyVisible"))
    send("overlap")
    send("panel", "menu")
    keys(",")
    start = wait(page="通用", key=True)
    d.check("General on command comma", start["sidebar"] and start["theme"] == "跟随系统"
            and start["apps"] == ["未指定", "未指定"] and min(start["choices"]) >= 2
            and start["excludesSelf"] and start["width"] == 560, state=start)
    d.check("Menu reuses the same window", ui("menu")["number"] == start["number"])
    d.check("Repeat active tab and theme", ui("通用")["selected"] == ["通用"]
            and ui("跟随系统")["appearance"] == ["跟随系统"])
    ui("sidebar")
    ui("深色")
    d.check("General and Aa", not ui()["sidebar"] and send("panel")["theme"] == "深色")
    ui("pick md first")
    ui("pick pdf first")
    apps = ui()["apps"]
    d.check("Independent application choices", "未指定" not in apps
            and ui("pick md none")["apps"] == ["未指定", apps[1]], apps=apps)
    ui("pick md first")
    keys("tab", "shift-tab")
    d.check("Reverse Tab returns to general", ui()["tab"] == "通用")
    keys("right")
    wait(page="阅读")
    ui("clickWidth")
    time.sleep(.1)
    send("type", "901")
    keys("return")
    invalid = ui()
    d.check("Reject and select invalid width", invalid["controls"]["invalid"] and invalid["length"] == 3
            and send("layout")["global"]["width"] == 750, state=invalid)
    keys("esc", "tab")
    d.check("Esc reverts and stays in settings", ui()["input"] == "750")
    send("type", " ７３１ ")
    keys("return", "left")
    d.check("Exact input then keyboard step", ui()["controls"]["width"] == send("panel")["width"] == "730")
    ui("font")
    ui("默认字号增大 1 磅")
    ui("宽松")
    ui("适合页面")
    layout = dict(size=18, font="song", spacing="loose", width=730)
    d.check("Settings update Aa", send("layout")["settings"] == layout and send("panel")["amount"] == "18 pt"
            and send("panel")["mode"] == "宽松" and ui()["pdfPage"])
    send("panel", "紧凑")
    d.check("Aa updates settings", ui()["controls"]["mode"] == "紧凑")
    ui("宽松")
    keys("esc")
    d.check("Esc returns to Aa", not ui()["open"] and send("panel")["open"] and send("panel")["focused"] == "正文字体")
    keys("esc")
    restored = d.state(name)
    d.check("Find, selection and table offset", hit["fullyVisible"] and restored["focused"] and restored["fullyVisible"]
            and restored["offset"] > 0 and restored["attempts"] == 1 and send("copySelection", "block")["copy"] == "NB-2049",
            state=restored)
    d.launch(PDF, foreground=True)
    d.check("Unrecorded PDF uses fit page", d.state(PDF)["zoomMode"] == "page")
    d.send("jump", PDF, 42)
    d.send("panel", PDF, "toolbar")
    d.send("panel", PDF, "放大 PDF")
    zoom = d.state(PDF)["zoom"]
    send("activate")
    ui("menu")
    ui("阅读")
    ui("适合宽度")
    d.check("PDF default leaves current document alone", d.state(PDF)["zoomMode"] == "manual"
            and d.state(PDF)["page"] == 42 and abs(d.state(PDF)["zoom"] - zoom) < .0001)
    ui("适合页面")
    keys("w")
    d.stop()
    d.launch(PDF, True, foreground=True)
    saved = d.state(PDF)
    d.check("Manual history wins on relaunch", saved["page"] == 42 and saved["zoomMode"] == "manual"
            and abs(saved["zoom"] - zoom) < .0001, state=saved)
    d.launch(report, folder=d.data / "资料", foreground=True)
    d.check("Default persists for another PDF", d.state(report)["zoomMode"] == "page")
    d.launch(MD, foreground=True)
    d.launch(name, foreground=True)
    keys(",")
    general = ui()
    d.check("Persisted choices and two readers", general["apps"] == apps and not general["sidebar"]
            and general["theme"] == "深色" and send("layout")["settings"] == d.send("layout")["settings"] == layout,
            state=general)
    ui("阅读")
    ui("恢复默认排版")
    d.check("Reset only four Markdown values", send("layout")["settings"] == d.send("layout")["settings"]
            == dict(font="system", size=17, spacing="standard", width=750) and ui()["pdfPage"] and ui()["theme"] == "深色")
    ui("通用")
    ui("missing")
    d.check("Missing preferred app remains removable", ui()["apps"][0] == "指定的应用不可用")
    keys("esc")
    menu = send("handoff", "main cancel")
    d.check("Missing app offers another choice", "指定的应用不可用，请另选应用" in menu["menu"]
            and menu["ids"] and not menu["icon"] and not menu.get("timedOut") and not menu["sheet"]
            and menu["preferred"] == "org.glancy.bench.absent" and d.state(name)["handoffs"] == 0)
    ui("menu")
    selected = ui("pick md first")["apps"][0]
    end = time.monotonic() + 3
    while True:
        toolbar = send("handoff", "state")
        if toolbar["icon"] or time.monotonic() >= end:
            break
        time.sleep(.04)
    d.check("Settings change updates the inactive reader without opening a file",
            toolbar["icon"] == toolbar["preferred"] and toolbar["color"] and not toolbar["handoffs"]
            and toolbar["button"] == toolbar["label"] == "用 " + selected + " 打开" and ui()["key"])
    keys("esc")
    send("handoff", "main")
    d.check("Toolbar dispatches original once", d.state(name)["handoffs"] == 1 and d.state(name)["handedTarget"] == "original")
    keys(",")
    ui("关于")
    ui("检查更新")
    d.check("Updates unavailable offline", "暂不可用" in ui()["update"] and d.state(name)["handoffs"] == 1)
    ui("开源声明")
    check_notices(d, sheet(), ui("copyNotices").get("copy", ""))
    ui("dismiss")
    wait(sheet=False)
    for title, suffix in [("GitHub 项目", ""), ("反馈问题", "/issues")]:
        ui(title)
        target = "https://github.com/jaxsyu/glancy" + suffix
        d.check("Show destination " + title, target in sheet())
        if suffix:
            ui("confirm")
        else:
            keys("esc")
        wait(sheet=False)
        time.sleep(.12)
        current = d.state(name)
        d.check("Browser handoff " + title, current["handoffs"] == (2 if suffix else 1)
                and current["handedTarget"] == (target if suffix else "original"), state=current)
    ui("隐私")
    wait(clear=True, memory=True)
    before = rows(d)
    ui("memory")
    assert "关闭并清除" in sheet()
    ui("dismiss")
    wait(sheet=False, ready=True)
    d.check("Cancel disable", ui()["memory"] and rows(d) == before and bool(before))
    ui("清除阅读位置…")
    assert "清除所有阅读位置？" in sheet()
    ui("dismiss")
    wait(sheet=False)
    d.check("Cancel clear", rows(d) == before)
    with sqlite3.connect(d.tmp / "history/positions.sqlite") as lock:
        lock.execute("BEGIN IMMEDIATE")
        ui("清除阅读位置…")
        sheet()
        ui("confirm")
        failure = wait(error=True, ready=True)
        d.check("Clear failed and paused", failure["history"] == "清除未完成" and not failure["clear"] and rows(d) == before)
    d.send("jump", PDF, 35)
    time.sleep(.6)
    d.check("Failure pauses saves", rows(d) == before and d.state(PDF)["page"] == 35)
    ui("重试")
    wait(error=False, ready=True, clear=False)
    d.check("Retry keeps memory and page", ui()["memory"] and not rows(d) and d.state(PDF)["page"] == 35)
    ui("阅读")
    ui("紧凑")
    keys("esc")
    d.stop()
    d.check("Passive reflow and termination cannot resurrect data", not rows(d))
    d.launch(name, True, foreground=True)
    send("pageDown")
    time.sleep(.6)
    keys(",")
    ui("隐私")
    wait(clear=True)
    ui("memory")
    assert "关闭并清除" in sheet()
    with sqlite3.connect(d.tmp / "history/positions.sqlite") as lock:
        lock.execute("BEGIN IMMEDIATE")
        ui("confirm")
        wait(error=True, ready=True)
        d.check("Failed disable does not report success", ui()["memory"] and bool(rows(d)))
    ui("重试")
    wait(memory=False, ready=True)
    d.check("Confirmed disable removes existing record", not rows(d))
    keys("esc")
    d.stop()
    d.launch(name, True, foreground=True)
    keys(",")
    ui("隐私")
    wait(ready=True)
    d.check("Disabled across relaunch", not ui()["memory"] and d.state(name)["topBlock"] == 0)
    ui("memory")
    wait(ready=True, memory=True)
    ui("memory")
    wait(ready=True, memory=False, sheet=False)
    d.check("Empty disable needs no confirmation", not rows(d))
    keys("esc")
    time.sleep(.6)
    retained = d.state(name)["retained"]
    d.check("Closed settings released", "SettingsController" not in retained, retained=retained)

    # Open a fresh document with an outstanding image read. Changing layout, then
    # filling the image while Settings is key must not take over the find editor.
    shutil.copy(d.data / "sample.png", d.data / "slow.png")
    (d.data / MD).write_text("# 图文\n\n![等待图片](slow.png)\n\n" +
                             "".join(f"第{i}段 图文回填测试。\n\n" for i in range(85)))
    send("imageRead", "arm")
    send("openSample", MD)
    d.wait("ready")
    name = MD
    d.state(MD, lambda s: s["pendingImages"] == 1)
    keys("f")
    send("type", "第45段")
    hit = d.state(MD, lambda s: s.get("fullyVisible"))
    keys(",")
    ui("阅读")
    ui("宽松")
    line = send("measure", "第45段")
    assert send("imageRead")["held"]
    send("imageRead", "release")
    filled = d.images_ready()
    end = send("measure", "第45段")
    d.check("Late image keeps settings key and the match in place",
            ui()["key"] and hit["fullyVisible"] and filled["fullyVisible"] and filled["picture"] == [True]
            and line["visible"] and end["visible"] and abs(line["y"] - end["y"]) <= 1
            and send("imageRead")["reads"] == filled["attempts"] == 1, before=line, after=end, state=filled)
    keys("esc")
    d.check("Return directly to find after late image", d.state()["focused"] and send("keyboard")["caret"] == 4
            and send("copyHit")["copy"] == "第45段")
