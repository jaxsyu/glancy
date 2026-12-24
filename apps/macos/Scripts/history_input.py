"""Drive native document windows with local events and check the persisted viewport."""
import subprocess
import time

from bench import MD, PDF, fingerprint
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
    original = fingerprint(d.data)
    requests = d.tmp / "key-requests"
    requests.write_text("0")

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

    d.launch(MD, True, foreground=True)
    assert d.state()["memory"]
    scroll(MD, "wheel")
    wheel = paragraph()
    fast_reopen(MD)
    verify_md("Wheel and immediate reopen", wheel)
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
    d.check("File names, bytes, timestamps and hashes preserved", original == fingerprint(d.data))
