"""Drive native document windows with local events and check the persisted viewport."""
import shutil
import sqlite3
import subprocess
import time

from bench import HOT, MD, PDF, fingerprint
from history import rows


def history_input(d):
    try:
        exercise(d)
    finally:
        d.stop()
        subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme.sidebar"],
                       capture_output=True)


def exercise(d):
    source = "".join(f"# 第 {section} 章\n\n" + "".join(
        f"段落 {section}-{line:02d} · 阅读位置测试\n\n" for line in range(36)) for section in range(6))
    (d.data / MD).write_text(source)
    (d.output / "阅读位置测试.md").write_text(source)
    shutil.copy(d.data / "sample.png", d.data / "slow.png")
    (d.data / HOT).write_text("![色卡](slow.png)\n\n" + source)
    original = fingerprint(d.data)
    requests = d.tmp / "key-requests"
    requests.write_text("0")
    prompts = d.tmp / "access-requests"
    prompts.write_text("0")

    def key(name, *keys):
        for value in keys:
            assert d.send("key", name, value)["delivered"], (name, value)

    def scroll(name, kind):
        sequence = {"trackpad": ("trackpad", "move", "lift"), "momentum": ("momentum", "coast", "stop")}
        for event in sequence.get(kind, (kind,)):
            assert "distance" in d.send("scrollInput", name, event), (name, event)
            if kind in sequence:
                time.sleep(.03)

    def page(number):
        key(PDF, "l")
        d.send("type", PDF, number)
        key(PDF, "return")
        assert d.state(PDF)["page"] == number

    def paragraph():
        state = d.state()
        word = state["top"]
        point = d.send("measure", MD, word)
        assert "y" in point and state["topBlock"] > 0, (word, point)
        return state["topBlock"], word, point["y"]

    def report():
        pdf = d.state(PDF)
        xy = d.send("pdfMarker", PDF, "42 177 361")["xy"]
        return pdf["page"], pdf["zoomMode"], pdf["zoom"], xy

    def verify_md(label, expected):
        actual = paragraph()
        d.check(label, actual[:2] == expected[:2] and abs(actual[2] - expected[2]) <= 1
                and d.state()["mode"] == "block", expected=expected, actual=actual)

    def verify_pdf(label, expected):
        actual = report()
        d.check(label, actual[:2] == expected[:2] == (42, "manual")
                and abs(actual[2] - expected[2]) < .0001
                and max(abs(a - b) for a, b in zip(actual[3], expected[3])) <= 1, expected=expected, actual=actual)

    def fast_reopen(name):
        d.send("reopen", name)
        assert d.wait("ready")["file"] == name

    def ui(action=""):
        return d.send("settings", MD, action)

    def privacy():
        d.send("activate")
        key(MD, ",")
        ui("隐私")
        return wait(ready=True)

    def wait(**fields):
        end = time.monotonic() + 3
        while True:
            info = ui()
            if all(info.get(k) == v for k, v in fields.items()):
                return info
            assert time.monotonic() < end, (fields, info)
            time.sleep(.03)

    def snapshot(name):
        time.sleep(.3)
        ui("snapshot")
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / f"privacy-{name}-1-1.png")

    d.launch(MD, True, foreground=True)
    initial = privacy()
    d.check("Independent defaults", initial["remote"] and initial["recent"]
            and not initial["memory"] and not initial["error"])
    snapshot("off")
    key(MD, "esc", "pgdn")
    d.launch(PDF, foreground=True)
    page(42)
    d.stop()
    d.check("No key access or position before opt-in", requests.read_text() == prompts.read_text() == "0"
            and not initial["access"] and not rows(d))
    d.launch(PDF, True, foreground=True)
    d.launch(MD, foreground=True)
    d.check("Off opens at beginning", d.state(PDF)["page"] == 1 and d.state()["topBlock"] == 0)
    key(MD, "pgdn")
    prior = paragraph()
    privacy()
    ui("memory")
    enabled = wait(ready=True, memory=True, error=False)
    snapshot("on")
    key(MD, "esc")
    d.check("Opt-in preserves viewport and other choices", enabled["recent"] and enabled["remote"]
            and paragraph() == prior and not rows(d) and requests.read_text() == "1")
    d.send("activate", PDF)
    page(42)
    key(PDF, "w")
    d.send("activate")
    scroll(MD, "wheel")
    wheel = paragraph()
    fast_reopen(MD)
    verify_md("Wheel and immediate reopen", wheel)
    d.check("Both windows resume saving after opt-in", wheel[0] > prior[0] and len(rows(d)) == 2)
    scroll(MD, "trackpad")
    time.sleep(.2)
    finger = paragraph()
    scroll(MD, "momentum")
    time.sleep(.25)
    coast = paragraph()
    d.check("Trackpad and momentum both move the viewport", wheel[0] < finger[0] < coast[0],
            blocks=[wheel[0], finger[0], coast[0]])
    fast_reopen(MD)
    verify_md("Momentum settles at the last paragraph", coast)
    scroll(MD, "drag")
    drag = paragraph()
    d.check("Scroller knob moves body", drag[0] > coast[0], block=drag[0])
    fast_reopen(MD)
    verify_md("Drag and reopen", drag)
    key(MD, "pgdn")
    down = paragraph()
    d.check("Page Down moves body", down[0] > drag[0])
    fast_reopen(MD)
    verify_md("Page Down and reopen", down)
    key(MD, "shift-o")
    assert d.send("sidebar")["focused"]
    key(MD, *(["up"] * 6), "down", "down", "down", "return")
    chapter = paragraph()
    key(MD, "shift-o")
    d.check("Outline Return moves to middle chapter", chapter[1] == "第 3 章", chapter=chapter)
    fast_reopen(MD)
    verify_md("Outline jump and reopen", chapter)
    key(MD, "f")
    d.send("type", MD, "段落 4-17")
    hit = d.state(condition=lambda s: s.get("selection") == "段落 4-17")
    assert hit["selection"] == "段落 4-17" and hit["visible"]
    key(MD, "esc")
    found = paragraph()
    fast_reopen(MD)
    verify_md("Find and reopen", found)
    d.launch(PDF, foreground=True)
    d.check("Existing PDF saved after opt-in", d.state(PDF)["page"] == 42)
    page(16)
    fast_reopen(PDF)
    assert d.state(PDF)["page"] == 16
    page(42)
    fast_reopen(PDF)
    d.check("Page field Return and immediate reopen", d.state(PDF)["page"] == 42)
    key(PDF, "=")
    scroll(PDF, "wheel")
    point = report()
    fast_reopen(PDF)
    verify_pdf("PDF manual zoom and wheel", point)
    scroll(PDF, "trackpad")
    time.sleep(.25)
    moved = report()
    d.check("PDF trackpad moves within page", abs(point[3][1] - moved[3][1]) > 20)
    key(PDF, "w")
    d.launch(PDF, foreground=True)
    verify_pdf("PDF Command W and reopen", moved)
    scroll(PDF, "wheel")
    final_pdf = report()
    d.send("activate")
    for _ in range(8):
        scroll(MD, "wheel")
    final_md = paragraph()
    d.stop(shortcut=MD)
    d.check("Command Q drains both documents", len(rows(d)) == 2)
    d.launch(PDF, True, foreground=True)
    d.launch(MD, foreground=True)
    verify_md("Rapid wheels then Command Q", final_md)
    verify_pdf("PDF after Command Q", final_pdf)
    d.stop()
    saved = rows(d)
    denied = d.tmp / "no-key"
    denied.touch()
    for trial in range(2):
        attempts = int(requests.read_text())
        d.launch(MD, True, foreground=True)
        key(MD, "pgdn")
        d.launch(PDF, foreground=True)
        page(42)
        fast_reopen(PDF)
        fast_reopen(MD)
        status = privacy()
        d.check("Denied key, readable windows and one attempt " + str(trial),
                status["memory"] and status["retry"] and status["canToggle"] and status["recent"]
                and status["remote"] and not status["sheet"] and "暂时无法保存或恢复阅读位置" in status["failure"]
                and status["access"] and "未获准读取" in status["failure"] and prompts.read_text() == "0"
                and d.state()["topBlock"] == 0 and d.state(PDF)["page"] == 1 and rows(d) == saved
                and int(requests.read_text()) == attempts + 1)
        if trial == 0:
            d.stop()
    snapshot("unavailable")
    ui("重试")
    wait(ready=True, error=True)
    assert int(requests.read_text()) == attempts + 2
    denied.unlink()
    ui("重试")
    wait(ready=True, error=False, memory=True)
    d.check("Silent retry keeps both open viewports and old records",
            int(requests.read_text()) == attempts + 3 and d.state()["topBlock"] == 0
            and d.state(PDF)["page"] == 1 and rows(d) == saved)
    key(MD, "esc", "pgdn")
    after_retry = paragraph()
    d.send("activate", PDF)
    page(42)
    key(PDF, "=")
    scroll(PDF, "wheel")
    after_page = report()
    d.stop(shortcut=PDF)
    d.launch(PDF, True, foreground=True)
    d.launch(MD, foreground=True)
    verify_md("Retry replaces cached nil Markdown access", after_retry)
    verify_pdf("Retry replaces cached nil PDF access", after_page)

    d.stop()
    saved = rows(d)
    denied.touch()
    d.launch(PDF, True, foreground=True)
    d.launch(MD, foreground=True)
    panel = privacy()
    d.check("Silent retry never requests system consent", panel["access"] and prompts.read_text() == "0")
    attempts = requests.read_text()

    def request(action):
        ui("请求访问…")
        sheet = wait(sheet=True)
        assert "请求读取阅读位置密钥？" in sheet["labels"] and "请求访问" in sheet["labels"]
        ui(action)
        return wait(sheet=False, ready=True)

    cancelled = request("dismiss")
    d.check("Cancel before system access leaves the key alone", cancelled["access"] and prompts.read_text() == "0"
            and requests.read_text() == attempts and rows(d) == saved)
    refused = request("confirm")
    d.check("System denial stops without another request", refused["access"] and refused["error"]
            and prompts.read_text() == "1" and requests.read_text() == attempts and rows(d) == saved)
    (d.tmp / "allow-existing").touch()
    granted = request("confirm")
    d.check("Confirmed access reads the existing key once without moving either window",
            granted["memory"] and not granted["access"] and not granted["error"] and not granted["retry"]
            and prompts.read_text() == "2" and requests.read_text() == attempts and rows(d) == saved
            and d.state()["topBlock"] == 0 and d.state(PDF)["page"] == 1)
    key(MD, "esc")
    fast_reopen(PDF)
    fast_reopen(MD)
    verify_md("Granted access recovers old paragraph", after_retry)
    verify_pdf("Granted access recovers old page and zoom", after_page)
    key(MD, "pgdn")
    authorized = paragraph()
    d.send("activate", PDF)
    scroll(PDF, "wheel")
    authorized_pdf = report()
    d.stop(shortcut=PDF)
    assert requests.read_text() == attempts and prompts.read_text() == "2"
    assert authorized != after_retry and authorized_pdf != after_page
    denied.unlink()
    (d.tmp / "allow-existing").unlink()
    blocked = d.tmp / "key-locked"
    blocked.touch()
    d.launch(MD, True, foreground=True)
    locked_key = privacy()
    d.check("Keychain lock only allows silent retry", locked_key["error"] and "钥匙串已锁定" in locked_key["failure"]
            and locked_key["retry"] and not locked_key["access"])
    snapshot("locked")
    blocked.unlink()
    ui("重试")
    wait(ready=True, error=False, memory=True)
    key(MD, "esc")
    d.stop()
    d.launch(PDF, True, foreground=True)
    d.launch(MD, foreground=True)
    verify_md("Post-grant paragraph persists across restart", authorized)
    verify_pdf("Post-grant page persists across restart", authorized_pdf)

    before = rows(d)
    with sqlite3.connect(d.tmp / "history/positions.sqlite") as lock:
        lock.execute("BEGIN IMMEDIATE")
        key(MD, "pgdn")
        locked = paragraph()
        privacy()
        status = wait(ready=True, error=True)
        ui("重试")
        waiting = wait(ready=True, error=True)
        d.check("Write lock visible, retry still denied", waiting["memory"] and status["retry"]
                and "无法读写本机记录" in waiting["failure"] and not waiting["access"]
                and rows(d) == before and not waiting["sheet"])
        snapshot("storage")
    ui("重试")
    wait(ready=True, error=False)
    key(MD, "esc")
    d.check("Storage retry preserves position", locked == paragraph() and rows(d) == before)
    key(MD, "pgdn")
    moved = paragraph()
    fast_reopen(MD)
    verify_md("Storage retry resumes saving", moved)
    d.stop()
    saved = rows(d)
    attempts = requests.read_text()
    with sqlite3.connect(d.tmp / "history/positions.sqlite") as lock:
        lock.execute("BEGIN EXCLUSIVE")
        d.launch(MD, True, foreground=True)
        key(MD, "pgdn")
        reading = paragraph()
        status = privacy()
        d.check("Unknown setting is not an opt-out", status["error"] and status["retry"] and not status["canToggle"]
                and status["history"] == "暂时无法读取阅读位置设置" and requests.read_text() == attempts)
    ui("重试")
    wait(ready=True, error=False, memory=True)
    d.check("Read retry recovers preference without a jump", rows(d) == saved and paragraph() == reading)
    key(MD, "esc")
    fast_reopen(MD)
    verify_md("Retry can read old database", moved)

    d.launch(PDF, foreground=True)
    d.send("close", MD)
    d.send("holdRestore", PDF, MD)
    assert d.wait("ready")["topBlock"] == 0 and d.state(MD, lambda s: s["held"])["held"]
    scroll(MD, "wheel")
    manual = paragraph()
    d.send("release")
    d.check("Late restore yields to wheel input", manual != moved and paragraph() == manual
            and d.state()["mode"] == "initial")

    d.send("imageRead", MD, "arm")
    d.send("openSample", MD, HOT)
    assert d.wait("ready")["file"] == HOT and d.send("imageRead")["held"]
    key(HOT, "pgdn")
    pending = d.state(HOT)["topBlock"]
    privacy()
    wait(clear=True)
    ui("清除阅读位置…")
    wait(sheet=True)
    ui("confirm")
    wait(sheet=False, ready=True, clear=False, memory=True)
    d.check("Clear preserves viewport during a pending image read",
            pending > 0 and d.state(HOT)["topBlock"] == pending and not rows(d))
    assert d.send("imageRead")["held"]
    d.send("imageRead", MD, "release")
    assert d.images_ready(HOT)["picture"] == [True]
    d.send("width", HOT, 580)
    time.sleep(.65)
    d.stop()
    d.check("Late image fill, reflow and quit cannot resurrect cleared positions", not rows(d))
    d.check("No implicit request after consent, clearing or restart", prompts.read_text() == "2")
    d.check("File names, bytes, timestamps and hashes preserved", original == fingerprint(d.data))
