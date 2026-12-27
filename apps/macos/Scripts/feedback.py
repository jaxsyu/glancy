"""Read actual text and page coordinates before, during and after a stale version."""
import shutil
import time

from bench import MD, PDF, HOT, ROOT


def feedback(d):
    def series(name, point, invalid):
        path = d.data / name
        original = path.read_bytes()
        before = d.state(name)
        samples = [point()]
        path.write_bytes(invalid)
        d.wait("error")
        expanded = d.state(name)
        samples.append(point())
        d.send("foldNotice", name)
        folded = d.state(name)
        samples.append(point())
        d.send("foldNotice", name)
        again = d.state(name)
        samples.append(point())
        path.write_bytes(original)
        d.wait("updated")
        after = d.state(name, lambda s: s["count"] == before["count"])
        samples.append(point())
        d.check(name + " fold, reopen and recover",
                expanded["gap"] == again["gap"] == 0 and expanded["toolbarHeight"] == (98 if name == PDF else 58)
                and folded["collapsed"] and "旧版" in folded["feedback"][0] and not again["collapsed"]
                and all(s["warning"] and s["version"] == before["version"] for s in (expanded, folded, again))
                and all(s["focused"] and s["count"] == before["count"] for s in (expanded, folded, again, after))
                and not after["warning"] and after["version"] == before["version"] + 1, state=expanded)
        d.check(name + " fixed marker",
                all(abs(p["windowY"] - samples[0]["windowY"]) <= 1 for p in samples)
                and all(p.get("visible", True) and abs(p["localY"] - samples[0]["localY"]) <= 1 for p in samples),
                points=samples)

    def line():
        result = d.send("measure", MD, "锚点段落 3-6")
        result["localY"] = result["y"]
        return result

    def page():
        result = d.send("pdfMarker", PDF, "42 177 361")
        result["localY"] = result["xy"][1]
        return result

    path = d.data / MD
    path.write_text(path.read_text() + "\n\n![补图](gone.png)\n")
    d.launch(MD, True, foreground=True)
    assert "缺失" in d.images_ready()["imageReasons"][-1]
    shutil.copy(d.data / "sample.png", d.data / "gone.png")
    d.send("retryImage")
    repaired = d.state(condition=lambda s: s["picture"][-1])
    d.check("retry one missing image without reloading", repaired["picture"][-1]
            and repaired["version"] == repaired["attempts"] == 1, state=repaired)
    d.send("width", MD, 580)
    d.send("focus")
    d.send("find", MD, "表格末列值")
    assert d.state(condition=lambda s: s.get("fullyVisible")).get("fullyVisible")
    d.send("panX", MD, 120)
    time.sleep(.15)
    table = d.state()
    content = path.read_bytes()
    path.write_bytes(b"")
    writing = d.state(condition=lambda s: "正在写入" in s["message"])
    path.with_suffix(".pending").write_bytes(content)
    path.with_suffix(".pending").replace(path)
    d.wait("updated")
    saved = d.state(condition=lambda s: s["count"] == "1 / 1")
    d.check("brief truncate, atomic replace and manual pan", table["offset"] == 120
            and "正在写入" in writing["message"] and writing["action"] == "取消"
            and writing["version"] == table["version"] and not saved["warning"]
            and all(s.get("offset") == 120 and s["focused"] and s["count"] == "1 / 1"
                    for s in (writing, saved)), writing=writing, saved=saved)
    d.send("width", MD, 360)
    d.send("focus")
    d.send("find", MD, "锚点段落")
    found = d.state(condition=lambda s: s.get("selection") == "锚点段落")
    assert found["focused"] and found["count"] == "1 / 1"
    d.send("anchor", MD, "锚点段落")
    d.send("mdScroll", MD, -180)
    time.sleep(.2)
    series(MD, line, b"\xff")

    moved = d.data / "moved.md"
    path.rename(moved)
    d.wait("error")
    lost = d.state()
    assert "重新定位…" in lost["feedback"]
    d.send("relocate", MD, "panel")
    assert d.state(condition=lambda s: s["sheet"])["sheet"]
    d.send("dismiss")
    cancelled = d.state(condition=lambda s: not s["sheet"])
    d.check("cancel system locator", not cancelled["sheet"] and cancelled["focused"]
            and cancelled["version"] == lost["version"] and not path.exists())
    (d.data / "bad.md").write_bytes(b"\xff")
    d.send("relocate", MD, "bad.md")
    d.wait("error")
    failed = d.state()
    d.check("reject unreadable relocation", failed["warning"] and failed["version"] == lost["version"]
            and failed["count"] == "1 / 1" and failed["focused"] and "重新定位…" in failed["feedback"])
    d.send("holdLoad")
    d.send("relocate", MD, moved.name)
    assert d.state(condition=lambda s: s["held"] and s["action"] == "取消")["held"]
    d.send("notice")
    d.send("release")
    stale = d.state()
    d.check("cancel relocation rejects late result", stale["version"] == lost["version"] and stale["warning"]
            and "取消" in stale["message"] and not path.exists() and stale["readerID"] == lost["readerID"]
            and stale["windows"] == 1 and not d.send("registry", moved.name)["entries"])

    # Open the candidate after its read, then try again with the target already open.
    d.send("holdLoad")
    d.send("relocate", MD, HOT)
    prepared = d.state(condition=lambda s: s["held"])
    assert prepared["held"]
    other = d.launch(HOT)
    for stage, command, value in [("commit", "release", ""), ("start", "relocate", HOT)]:
        conflict = d.send(command, MD, value, error_first=True)
        kept, target = d.state(), d.state(HOT)
        d.check("relocation conflict at " + stage, "已在其他窗口打开" in conflict["reason"]
                and conflict["readerID"] == kept["readerID"] == lost["readerID"]
                and kept["windows"] == 2 and kept["attempts"] == prepared["attempts"]
                and kept["version"] == lost["version"] and kept["count"] == "1 / 1"
                and target["readerID"] == other["readerID"] != kept["readerID"] and target["version"] == 1,
                error=conflict, source=kept, target=target)
    assert d.send("close", HOT)["windows"] == 1
    d.send("relocate", MD, moved.name)
    d.wait("updated")
    linked = d.state(moved.name, lambda s: s["count"] == "1 / 1")
    info = d.send("navigation", moved.name)
    d.check("identity, title, find and focus move together", not linked["warning"] and linked["focused"]
            and linked["window"] == lost["window"] and linked["version"] == lost["version"] + 1
            and linked["count"] == "1 / 1" and info["filename"] == info["title"] == moved.name, state=linked)
    reused = d.launch(moved.name, event="focused")
    path.write_text("# 另一个文件\n\n" + "原路径的新文档。\n\n" * 80)
    time.sleep(.5)
    d.check("old path detached", d.state(moved.name)["attempts"] == linked["attempts"])
    fresh = d.launch(MD)
    d.check("relocation releases old registration", reused["readerID"] == lost["readerID"] == linked["readerID"]
            and fresh["readerID"] != reused["readerID"] and fresh["windows"] == 2
            and d.state()["top"] == "另一个文件" and d.state(moved.name)["readerID"] == reused["readerID"],
            reused=reused, fresh=fresh)
    assert d.send("close", MD)["windows"] == 1
    d.launch(HOT, foreground=True)
    moved.write_text(moved.read_text() + "\n更新后\n")
    d.wait("updated")
    d.check("new watch does not steal focus", d.send("navigation", HOT)["key"]
            and d.state(moved.name)["version"] == linked["version"] + 1)
    d.send("close", moved.name)
    d.check("registry released on close", d.state(HOT)["windows"] == 1)
    d.stop()

    d.launch(PDF, True, foreground=True)
    d.send("width", PDF, 360)
    d.send("focus", PDF)
    d.send("find", PDF, "维护成本")
    assert d.state(PDF, lambda s: s["count"] == "1 / 1")["page"] == 42
    d.send("pdfScroll", PDF, "0 " + str(page()["localY"] - 260))
    time.sleep(.2)
    series(PDF, page, b"%PDF-1.4")
    report = d.data / PDF
    moved = d.data / "moved.pdf"
    report.rename(moved)
    d.wait("error")
    assert d.send("location", PDF, "toggle")["name"] == PDF
    d.send("relocate", PDF, moved.name)
    d.wait("updated")
    location = d.send("location", moved.name)
    d.check("Live path after relocation", location["name"] == moved.name and location["path"] and location["fits"])
    d.send("location", moved.name, "close")
    restored = d.state(moved.name, lambda s: s["count"] == "1 / 1")
    d.check("PDF relocation", restored["page"] == 42 and restored["focused"] and not restored["warning"]
            and restored["count"] == "1 / 1" and not report.exists(), state=restored)
    d.stop()
    pdf_refresh_highlight(d)


def pdf_refresh_highlight(d):
    name, word = "报告.pdf", "维护成本"
    path = d.data / name
    sample = ROOT.parents[1] / "docs/design/samples/资料" / name
    shutil.copy(sample, path)
    d.launch(name, True, foreground=True)
    d.send("theme", name, "深色")
    d.send("size", name, "360x575")
    d.send("focus", name)
    d.send("type", name, word)

    def settled():
        return d.state(name, lambda s: s["count"] == "1 / 1" and not s["finding"])

    # Align the hit once. From here on no scrolling, clicking or new search.
    d.send("pdfScroll", name, f"0 {settled()['hitClearance'] - 133}")
    time.sleep(.3)
    start = settled()

    def verify(phase, version, warning=False):
        state = settled()
        controls = state["controls"]
        d.check("report " + phase, state["version"] == version and state["warning"] == warning
                and (not warning or state["toolbarHeight"] == 98 and state["gap"] == 0)
                and controls["visible"] and controls["input"] == "42" and controls["total"] == "/ 44"
                and controls["previous"] and controls["next"] and state["page"] == 42
                and state["zoom"] == start["zoom"] and state["zoomMode"] == "width"
                and round(state["area"][0], 9) == 360 and abs(state["hitClearance"] - start["hitClearance"]) <= 1
                and state["focused"] and state["count"] == "1 / 1" and not state["finding"]
                and state["currentPDF"] == state["selection"] == word and state["hitVisible"]
                and not state["explicitPDF"] and state["allowsCopy"], state=state)
        # Sample the composed window before sending any key. A mounted highlights
        # view, a visible hit rectangle and a valid copy can all mask a blank layer.
        frames = []
        for delay in (.15, .45):
            time.sleep(delay)
            frames.append(d.send("pdfHitPaint", name))
        d.check("report ink " + phase, all(f.get("wash", 0) >= 25 and f["rule"] >= .6 * f["width"]
                                          for f in frames), frames=frames)
        copied = d.send("key", name, "c").get("copy")
        d.check("report copy " + phase, copied == word and d.state(name)["focused"], copied=copied)

    verify("initial", 1)
    for version, phase in [(2, "save"), (3, "recovery")]:
        if phase == "recovery":
            path.write_bytes(b"not pdf")
            d.wait("error")
            verify("failed", 2, warning=True)
        shutil.copy(sample, path.with_suffix(".pending"))
        path.with_suffix(".pending").replace(path)
        d.wait("updated")
        verify(phase, version)
