"""Cross-launch tests on driver-owned copies only."""
import json
import select
import socket
import sqlite3
import statistics
import time

from bench import MD, PDF, HOT, fingerprint
from followup_fixtures import sizes


def rows(d):
    path = d.tmp / "history/positions.sqlite"
    with sqlite3.connect(path.as_uri() + "?mode=ro", uri=True) as db:
        return [(key, json.loads(value[32:])["position"]) for key, value in db.execute("SELECT id, record FROM positions")]


def history(d):
    path = d.data / MD
    report = d.data / PDF
    original = report.read_bytes()
    db = d.tmp / "history/positions.sqlite"
    heading = "成本估算"
    paragraph = "  \n".join(f"第{i}行 · SecretBody9 阅读位置 🙂" for i in range(110)) + "\n\n"
    tail = "".join(f"后续段落 {i}\n\n" for i in range(60))
    source = ("# 方案\n\n" + tail + "## 成本估算\n\n[查看报告](./sample.pdf)\n\n" + paragraph
              + "相邻文字\n\n# 附录\n\n" + tail)
    path.write_text(source)
    initial = fingerprint(d.data)

    def marker():
        return d.send("pdfMarker", PDF, "42 177 361")["xy"]

    def measure(word="第34行"):
        value = d.send("measure", MD, word)
        assert value.get("visible"), value
        return value["y"]

    def invoke(action, confirm=True):
        d.send("activate")
        before = d.state(condition=lambda s: s["menuReady"])
        assert before["menuReady"]
        item = d.send(action)
        if action == "clearMemory":
            assert item["title"] == "清除阅读位置…"
            # A background Launch Services open may leave the other window key.
            owner = PDF if before["windows"] == 2 and d.state(PDF)["sheet"] else MD
            assert d.state(owner, lambda s: s["sheet"])["sheet"]
            d.send("confirm" if confirm else "dismiss", owner)
        else:
            assert item["title"] == "记住阅读位置"
            if before["memory"]:
                owner = PDF if before["windows"] == 2 and d.state(PDF, lambda s: s["sheet"])["sheet"] else MD
                assert d.state(owner, lambda s: s["sheet"])["sheet"]
                labels = d.send("confirm" if confirm else "dismiss", owner)["labels"]
                assert "关闭位置记忆并清除记录？" in labels

    def menu(action, enabled=True, confirm=True):
        invoke(action, confirm)
        state = d.state(condition=lambda s: s["menuReady"] and s["memory"] == enabled and not s["sheet"])
        d.check(action + " menu", state["menuReady"] and state["memory"] == enabled and not state["sheet"])

    def verify_pair(label):
        md, pdf = d.state(), d.state(PDF)
        y, xy = measure(), marker()
        d.check(label, md["windows"] == pdf["windows"] == 2 and md["mode"] == "block"
                and abs(y - expected_y) <= 1 and pdf["page"] == 42 and pdf["zoomMode"] == "manual"
                and abs(pdf["zoom"] - zoom) < .0001 and max(abs(x-z) for x, z in zip(xy, point)) <= 1
                and not md["count"] and not pdf["count"] and not pdf["selection"] and not md["bodySelection"],
                y=[expected_y, y], xy=[point, xy], page=pdf["page"], zoom=pdf["zoom"])

    first = d.launch(MD, True)
    d.enable_history()
    d.check("first open", d.state()["memory"] and first["topBlock"] == 0 and not rows(d))
    assert d.send("heading", MD, heading)["index"] >= 0
    assert d.send("clickLink", MD, "查看报告")["activated"]
    assert d.wait("ready")["file"] == PDF
    d.send("enterPage", PDF, 42)
    d.send("find", PDF, "维护成本")
    match = d.state(PDF, lambda s: s["selection"] == "维护成本")
    d.check("T04 find and copy", match["page"] == 42 and d.send("copy", PDF, "72846")["copy"] == "72846")
    d.send("zoom", PDF)
    dx, dy = marker()
    d.send("pdfScroll", PDF, f"{dx-240} {dy-530}")
    point, zoom = marker(), d.state(PDF)["zoom"]
    d.send("close", PDF)
    d.send("anchor", MD, "第0行")
    d.send("pageDown")
    time.sleep(.12)
    expected_y = measure()
    d.send("close")
    d.launch(MD)
    d.launch(PDF)
    verify_pair("T04 both close and reopen inside debounce")
    d.check("originals unchanged", initial == fingerprint(d.data))
    d.stop()
    d.launch(PDF, True)
    d.launch(MD)
    verify_pair("T04 cold relaunch, reverse order")
    d.send("close", PDF)
    d.send("holdRestore", MD, PDF)
    assert d.wait("ready")["page"] == 1
    assert d.state(PDF, lambda s: s["held"])["held"]
    d.send("release", PDF)
    verify_pair("late restore without user input")
    d.send("activate")
    additions = "# 新增一\n\n第一段\n\n# 新增二\n\n第二段\n\n"
    path.write_text(additions + source)
    d.wait("updated")
    path.chmod(0)
    d.wait("error")
    d.check("T04 failed refresh retains position", abs(measure() - expected_y) <= 1 and d.state(PDF)["page"] == 42)
    path.chmod(0o600)
    d.wait("updated")
    d.send("pageDown")
    expected_y = measure("第65行")
    d.send("pageUp")
    expected_y = measure()
    d.send("pdfScroll", PDF, "0 25")
    point = marker()
    d.stop()
    d.launch(MD, True)
    d.launch(PDF)
    verify_pair("T04 quit with open windows before debounce")
    d.send("enterPage", PDF, 17)
    d.launch(PDF, event="focused")
    d.check("focus never restores", d.state(PDF)["page"] == 17)
    d.send("reopen", PDF)
    d.check("fast reopen after close", d.wait("ready")["page"] == 17)
    d.send("enterPage", PDF, 42)
    d.send("find", MD, "SecretBody9")
    d.state(condition=lambda s: s["hits"] > 0)
    d.send("anchor", MD, "第0行")
    time.sleep(.8)
    records = rows(d)
    d.check("stop scrolling saves both formats", len(records) == 2 and
            {next(iter(value)) for _, value in records} == {"pdf", "markdown"})
    banned = [str(d.tmp), MD, PDF, "成本估算", "相邻文字", "SecretBody9", "72846", "维护成本", "查看报告"]
    d.check("T06 no plaintext in database or journals", all(
        token.encode() not in f.read_bytes() for f in db.parent.iterdir() for token in banned))
    menu("clearMemory", confirm=False)
    d.check("cancel keeps records", len(rows(d)) == 2)
    d.send("close", MD)
    d.send("holdRestore", PDF, MD)
    assert d.wait("ready")["topBlock"] == 0
    assert d.state(MD, lambda s: s["held"])["held"]
    d.send("enterPage", PDF, 26)
    menu("clearMemory")
    d.send("release", MD)
    d.check("clear invalidates delayed restore", d.state()["topBlock"] == 0 and not rows(d))
    path.write_text(source)
    d.wait("updated")
    d.send("width", MD, 650)
    time.sleep(.6)
    d.check("clear cancels writes, passive refresh never rearms", not rows(d) and d.state(PDF)["page"] == 26)
    d.stop()
    d.launch(MD, True)
    d.launch(PDF)
    d.check("clear survives quit", d.state()["topBlock"] == 0 and d.state(PDF)["page"] == 1 and not rows(d))
    d.send("enterPage", PDF, 42)
    d.send("anchor", MD, "第0行")
    time.sleep(.6)
    viewport = measure("第0行"), marker()
    menu("toggleMemory", False)
    d.check("Disable leaves open windows in place", abs(measure("第0行") - viewport[0]) <= 1
            and d.state(PDF)["page"] == 42 and max(abs(a-b) for a, b in zip(marker(), viewport[1])) <= 1)
    d.send("enterPage", PDF, 32)
    d.send("pageDown")
    d.stop()
    d.launch(MD, True)
    d.launch(PDF)
    d.check("T06 disabled across launches", not d.state()["memory"] and d.state()["topBlock"] == 0
            and d.state(PDF)["page"] == 1 and not rows(d))
    menu("toggleMemory")
    d.send("enterPage", PDF, 42)
    time.sleep(.65)
    d.check("only new reading after enable", len(rows(d)) == 1 and "pdf" in rows(d)[0][1])
    menu("clearMemory")
    d.send("enterPage", PDF, 12)
    d.send("close", PDF)
    d.launch(PDF)
    d.check("active reading after clear", d.state(PDF)["page"] == 12)
    invoke("clearMemory")
    d.stop()
    d.check("quit immediately after confirming clear", not rows(d))

    d.launch(MD, True)
    d.launch(PDF)
    d.send("anchor", MD, "第0行")
    d.send("enterPage", PDF, 42)
    d.stop()
    path.write_text(additions + source)
    report.write_bytes(sizes([(600, 900, 0)] * 4 + [(720, 420, 270)]))
    d.launch(MD, True)
    d.launch(PDF)
    d.check("edit before reopen", d.state()["top"].startswith("第0行") and d.state()["mode"] == "block")
    pdf = d.state(PDF)
    d.check("shorter PDF", pdf["page"] == 5 and "最后一页" in pdf["controls"]["hint"], page=pdf["page"])
    d.send("close")
    path.write_text(source.replace(paragraph, "内容已改\n\n"))
    d.launch(MD)
    md = d.state()
    d.check("chapter fallback", md["mode"] == "section" and md["top"] == heading and "章节" in md["hint"])
    d.send("close")
    path.write_text("# 全新\n\n" + tail * 5)
    d.launch(MD)
    md = d.state()
    d.check("fraction fallback", md["mode"] == "fraction" and md["fraction"] > .05 and "比例" in md["hint"])
    d.stop()
    path.write_text(source)
    report.write_bytes(original)
    d.launch(HOT, True)
    for name, action, value in [(MD, "pageDown", ""), (MD, "find", "后续段落 58"), (PDF, "enterPage", 16)]:
        d.send("holdRestore", HOT, name)
        d.wait("ready")
        assert d.state(name, lambda s: s["held"])["held"]
        d.send(action, name, value)
        if action == "find":
            assert d.state(name, lambda s: s.get("selection") == value).get("selection") == value
        time.sleep(.1)
        before = d.state(name)
        d.send("release", name)
        after = d.state(name)
        d.check("late restore yields to " + action,
                (before.get("page") == after.get("page") == 16 if name == PDF else
                 before["topBlock"] == after["topBlock"] and before["topBlock"] > 0 and after["mode"] == "initial"))
        d.send("close", name)
    d.stop()
    (d.tmp / "no-key").touch()
    d.launch(MD, True)
    d.check("unavailable key does not block reading", d.state()["mode"] == "initial")
    with sqlite3.connect(db) as lock:
        lock.execute("BEGIN IMMEDIATE")
        invoke("clearMemory")
        failure = d.state(condition=lambda s: s["menuReady"] and s["sheet"])
        labels = d.send("dismiss").get("labels", [])
        d.check("clear failure alerts", failure["sheet"] and "未能清除阅读位置" in labels, labels=labels)
    menu("clearMemory")
    d.stop()
    (d.tmp / "no-key").unlink()
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        listener.listen()
        endpoint = "http://127.0.0.1:%d/" % listener.getsockname()[1]
        path.write_text(f"![Remote]({endpoint}image)\n\n<script>fetch('{endpoint}script')</script>\n\n"
                        f"<video src='{endpoint}video'></video>\n\n[网页]({endpoint}page)\n\n" + source)
        d.launch(MD, True)
        state = d.images_ready()
        d.send("pageDown")
        time.sleep(.5)
        d.check("T06 passive content and offline scroll", not select.select([listener], [], [], 0)[0]
                and state["picture"] == [False] and not state["handoffs"] and d.state()["topBlock"] > 0
                and not d.send("networkImages")["requests"] and not d.send("networkImages")["queries"])
        d.stop()


def history_startup(d):
    expected = d.tmp / "target"
    assert (d.data / MD).stat().st_size == (d.data / HOT).stat().st_size == 102400
    # Keep the same fixtures, executable, sender, viewport check and key across all three states.
    d.launch(MD, True)
    assert not d.state()["memory"]
    d.stop()
    assert not rows(d)

    def run(title, name, target, restored):
        hot = name == HOT
        if hot:
            d.launch(MD, True)
        expected.write_text(f"{name}|{target}")
        times = []
        peaks = []
        for trial in range(1, 31):
            frame = d.launch(name, cold=not hot)
            assert frame["windows"] == 1 + int(hot) and frame["target"] == target
            assert frame["scrollable"] and frame["contrast"] >= 22
            assert frame["page" if name == PDF else "topBlock"] == target
            transitions = [frame[k] for k in ("sent", "received", "start", "prepared", "applied", "observed")]
            assert transitions == sorted(transitions)
            d.record(title, trial=trial, enabled=enabled, restored=restored, **frame)
            peaks.append(frame["peakFootprint"])
            times.append(frame["ms"])
            if hot:
                assert d.send("close", name)["windows"] == 1
            else:
                d.stop()
        expected.unlink()
        d.stop()
        print(title, mode, "median", statistics.median(times),
              "p95", sorted(times)[28], "peak MiB", round(max(peaks)/2**20, 2), flush=True)

    for mode in ("disabled", "empty", "restored"):
        restored = mode == "restored"
        enabled = mode != "disabled"
        if mode == "empty":
            d.launch(MD, True)
            d.enable_history()
            d.stop()
            assert not rows(d)
        if restored:
            assert not rows(d)
            d.launch(MD, True)
            d.launch(HOT)
            d.launch(PDF)
            for name in (MD, HOT):
                d.send("anchor", name, "锚点段落 3-6")
                state = d.state(name)
                assert state["top"].startswith("锚点段落 3-6")
                block = state["topBlock"]
            d.send("enterPage", PDF, 42)
            assert d.state(PDF)["page"] == 42
            d.stop()
            assert len(rows(d)) == 3
        with sqlite3.connect(d.tmp / "history/positions.sqlite") as db:
            assert db.execute("SELECT enabled FROM settings").fetchall() == [(int(enabled),)]
        run("cold-md", MD, block if restored else 0, restored)
        run("hot-md", HOT, block if restored else 0, restored)
        run("cold-pdf", PDF, 42 if restored else 1, restored)
