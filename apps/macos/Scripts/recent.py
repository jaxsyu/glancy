"""Real Bench windows and NSMenu, in-memory recents, disposable preferences and history."""
import shutil
import subprocess
import time

from bench import MD, PDF, HOT
from history import rows


def recent(d):
    try:
        exercise(d)
    finally:
        d.stop()
        for suffix in ("", ".recentDocuments", ".markdownApp", ".language"):
            key = ["org.glancy.reader.bench", d.tmp.name + ".theme" + suffix]
            if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
                subprocess.run(["defaults", "delete", *key], check=True)


def exercise(d):
    def menu(action=""):
        return d.send("recent", MD, action)

    def ui(action=""):
        return d.send("settings", MD, action)

    def privacy():
        ui("menu")
        ui("隐私")
        time.sleep(.3)
        return ui()

    def shot(label):
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / f"{label}-1-1.png")

    def hold():
        d.send("holdOpen", MD, HOT)
        assert d.state(HOT, lambda x: x["held"])["held"]

    def release(source=MD):
        d.send("release", source)
        assert d.wait("ready")["file"] == HOT
        d.send("close", HOT)

    original = (d.data / MD).read_bytes()
    (d.data / MD).write_bytes(b"[Report](sample.pdf)\n\n" + original)
    d.launch(MD, True, foreground=True)
    d.enable_history(MD)
    first = menu()
    d.check("Cold URL event, default on", first["enabled"] and first["notes"] == 1 and first["names"] == [MD]
            and first["windows"] == 1 and not first["empty"])
    names = [MD]
    for i in range(1, 11):
        name = f"计划 {i}.{'pdf' if i % 2 else 'MARKDOWN'}" if i <= 8 else "同 名.md"
        folder = d.data
        if i >= 9:
            folder = d.data / ("甲" if i == 9 else "乙") / "资料"
            folder.mkdir(parents=True)
        shutil.copy(d.data / (PDF if i <= 8 and i % 2 else MD), folder / name)
        d.launch(name, folder=folder, foreground=True)
        names.insert(0, name)
        d.send("close", name)
    d.send("activate")
    shown = menu("shot")
    d.check("11 mixed opens, latest 10 in native popup", shown["names"] == names[:10] and shown["notes"] == 11
            and shown["clear"] and shown["paths"], names=shown["names"], titles=shown["titles"])
    shot("recent")
    d.check("Remove submenu repeats only the same ten distinct titles",
            shown["removal"] == shown["titles"] and shown["removalTitle"] == "从 Glancy 列表移除")
    menu("removalShot")
    shot("remove")
    d.check("Shortest distinct parent suffix", shown["titles"][:2] == ["同 名.md — 乙/资料", "同 名.md — 甲/资料"])
    menu(1)
    assert d.wait("ready")["file"] == names[1]
    d.check("Menu opens original namesake", d.state("甲/资料/同 名.md")["windows"] == 2
            and menu()["titles"][0] == "同 名.md — 甲/资料")
    d.send("close", names[1])
    d.send("find", MD, "Alpha")
    before = d.state(condition=lambda s: s.get("selection") == "Alpha")
    d.launch(MD, event="focused")
    again = menu()
    menu(0)
    assert d.wait("focused")["file"] == MD
    after = d.state()
    d.check("URL and menu refocus once, no reload", again["names"] == [MD] + names[:9] and again["notes"] == 13
            and before.get("selection") == "Alpha" and after["windows"] == 1 and menu()["notes"] == 14
            and all(after[k] == before[k] for k in ("window", "version", "count", "selection", "fraction")))
    d.check("Lower maximum", menu("limit 3")["names"] == [MD] + names[:2])
    menu("limit 0")
    d.launch(MD, event="focused")
    d.check("Zero maximum blocks new notes and display", menu()["names"] == [] and menu()["notes"] == 14)
    menu("limit 20")
    assert menu("clear")["clear"]
    d.check("Clear keeps enabled", not menu()["names"] and menu()["enabled"] and not menu()["clear"])
    (d.data / "skip.txt").write_text("unsupported")
    batch = d.send("holdDrop", MD, f"data/{HOT}~data/skip.txt~data/{PDF}")
    assert batch["accepted"] and d.wait("ready")["file"] == PDF
    assert d.state(HOT, lambda s: s["held"])["held"]
    assert "skip.txt" in " ".join(d.send("dismiss", PDF)["labels"])
    release()
    d.check("Reverse completion, drop order and unsupported filtering",
            menu()["names"] == [PDF, HOT] and menu()["notes"] == 16)
    d.send("jump", PDF, 42)
    d.send("zoom", PDF)
    report = d.state(PDF)
    d.send("activate")
    assert d.send("link", MD, "Report")["activated"]
    assert d.wait("focused")["file"] == PDF
    refocused = d.state(PDF)
    d.check("Cross-document link keeps PDF page and zoom", refocused["page"] == 42
            and report["window"] == refocused["window"] and refocused["zoom"] == report["zoom"]
            and menu()["notes"] == 17 and menu()["names"] == [PDF, HOT])
    d.send("close", PDF)
    d.send("activate")
    (d.data / MD).write_bytes(original)
    d.wait("updated")
    d.images_ready()
    d.send("handoff", MD, "main select")
    time.sleep(.2)
    d.check("Switching, save, image and handoff do not note", d.state()["handoffs"] == 1 and menu()["notes"] == 17)

    blank = d.data / "空 白.md"
    blank.touch()
    d.launch(blank.name, event="emptyDocument")
    d.check("Valid empty Markdown", menu()["names"][0] == blank.name and menu()["notes"] == 18)
    d.send("close", blank.name)
    before = menu()
    blank.unlink()
    menu(0)
    deadline = time.monotonic() + 3
    while time.monotonic() < deadline:
        removed = menu()
        if blank.name not in removed["names"]:
            break
        time.sleep(.03)
    d.check("Missing recent removes exactly one without a window",
            removed["names"] == before["names"][1:] and removed["notes"] == 18
            and removed["windows"] == before["windows"] and not d.state()["sheet"])
    # A normal picker request must still surface its original error.
    d.send("panelResult", MD, blank.name)
    missing = d.wait("error")
    d.check("Missing picker file uses existing error", "找不到文件" in missing["reason"] and menu()["notes"] == 18)
    d.send("close", blank.name)
    (d.data / "bad.md").write_bytes(b"\xff")
    d.launch("bad.md", event="error")
    d.send("close", "bad.md")
    for action in ("notice", "close"):
        hold()
        if action == "notice":
            assert d.state(HOT, lambda s: s["action"] == "取消")["action"] == "取消"
        d.send(action, HOT)
        d.send("release")
        d.check("Failed load and delayed completion after " + action, menu()["notes"] == 18 and menu()["windows"] == 1)

    hold()
    menu("clear")
    release()
    d.check("Clear rejects late first read", menu()["notes"] == 18 and not menu()["names"])
    hold()
    d.launch(HOT, event="focused")
    d.launch(MD, event="focused")
    release()
    d.check("Repeat during load coalesces without overtaking", menu()["names"] == [MD, HOT] and menu()["notes"] == 20)

    d.send("holdRestore", MD, PDF)
    assert d.wait("ready")["page"] == 1 and d.state(PDF, lambda s: s["held"])["held"]
    d.send("release", PDF)
    d.check("Late PDF restoration notes only the open", d.state(PDF)["page"] == 42
            and menu()["notes"] == 21 and menu()["names"] == [PDF, MD, HOT])
    d.send("close", PDF)
    d.send("activate")
    d.send("pageDown")
    time.sleep(.75)
    saved = rows(d)
    state = privacy()
    d.check("Independent settings", state["memory"] and state["recent"] and state["remote"] and bool(saved))
    d.send("theme", MD, "深色")
    time.sleep(.35)
    ui("snapshot")
    shot("privacy-dark")
    problem = menu("fail clear")["failure"]
    state = ui()
    d.check("Local clear error is explicit in both surfaces", "磁盘" in problem
            and state["recentStatus"] == problem and state["recentRetry"] and not state["sheet"] and not state["clipped"])
    ui("snapshot")
    shot("clear-failure-dark")
    ui("重试")
    d.check("Privacy retry clears error only", not ui()["recentRetry"] and not menu()["failure"]
            and menu()["names"] == [PDF, MD, HOT] and rows(d) == saved)
    d.send("theme", MD, "浅色")
    time.sleep(.35)
    ui("snapshot")
    shot("privacy-light")
    menu("fail remove")
    ui("tab general")
    ui("language en")
    state = ui("tab privacy")
    failed = menu()
    d.check("Language change preserves the pending error", failed["removalTitle"] == "Remove from Glancy List"
            and "disk" in failed["failure"] and state["recentStatus"] == failed["failure"]
            and state["recentRetry"] and not state["clipped"], clipped=state["clipped"])
    time.sleep(.3)
    ui("snapshot")
    shot("remove-failure-light")
    menu("retry")
    d.check("Menu retry updates privacy", not ui()["recentRetry"] and not menu()["failure"])
    ui("tab general")
    ui("language system")
    ui("tab privacy")
    ui("清除最近文档")
    d.check("Clear recents keeps positions", not menu()["names"] and ui()["recent"] and rows(d) == saved)
    hold()
    assert not ui("recent")["recent"] and ui("recent")["recent"]
    release()
    d.check("Off then on rejects stale completion", menu()["notes"] == 21 and not menu()["names"])
    d.launch(MD, event="focused")
    assert menu()["names"] == [MD]
    privacy()
    ui("清除阅读位置…")
    time.sleep(.4)
    assert ui()["sheet"]
    ui("confirm")
    time.sleep(.6)
    d.check("Clear positions keeps recents", not rows(d) and ui()["memory"] and menu()["names"] == [MD])
    assert not ui("recent")["recent"]
    d.check("Off retains previous entries", menu()["names"] == [MD] and ui()["memory"])
    ui("清除最近文档")
    d.check("Clear while off", not menu()["names"] and not menu()["enabled"])
    d.stop()
    d.launch(MD, True, foreground=True)
    d.check("Off survives relaunch", not menu()["enabled"] and not menu()["notes"] and privacy()["memory"])
    assert ui("recent")["recent"]
    d.stop()
    d.launch(MD, True, foreground=True)
    d.check("Re-enabled after relaunch", menu()["names"] == [MD] and menu()["notes"] == 1)
    d.send("close")
    assert menu()["windows"] == 0
    menu(0)
    reopened = d.wait("ready")
    d.check("Menu with no windows opens exactly one", reopened["windows"] == 1 and not menu()["empty"]
            and menu()["notes"] == 2 and reopened["file"] == MD)
    (d.data / MD).rename(d.data / "moved.md")
    d.wait("error")
    d.send("relocate", MD, "bad.md")
    d.wait("error")
    d.check("Rejected relocation", menu()["notes"] == 2)
    d.send("relocate", MD, "moved.md")
    assert d.wait("updated")["file"] == "moved.md"
    d.check("Successful relocation", menu()["notes"] == 3 and menu()["names"][0] == "moved.md")
    cancelled = d.send("panelResult", "moved.md", "cancel")
    d.check("Cancel picker result", cancelled["windows"] == 1 and menu()["notes"] == 3)
    d.send("panelResult", "moved.md", HOT)
    assert d.wait("ready")["file"] == HOT
    d.check("Picker result enters the same list", menu()["names"] == [HOT, "moved.md", MD] and menu()["notes"] == 4)
    d.send("close", HOT)
    # The old path is now missing. A selection must leave the relocated reader alone.
    menu(2)
    deadline = time.monotonic() + 3
    while time.monotonic() < deadline:
        value = menu()
        if MD not in value["names"]:
            break
        time.sleep(.03)
    d.check("Removing old location keeps the relocated window and order",
            value["names"] == [HOT, "moved.md"] and value["notes"] == 4 and value["windows"] == 1
            and not d.state("moved.md")["sheet"])
    (d.data / HOT).chmod(0)
    menu(0)
    denied = d.wait("error")
    d.check("Permission denied from recent menu", "没有读取权限" in denied["reason"] and menu()["notes"] == 4)
    (d.data / HOT).chmod(0o600)
    d.send("notice", HOT)
    assert d.wait("ready")["file"] == HOT
    d.check("Explicit retry succeeds once", menu()["notes"] == 5 and menu()["names"][0] == HOT)
    (d.data / "moved.md").rename(d.data / "bad.md")
    d.wait("error")
    d.send("holdLoad", "moved.md")
    d.send("relocate", "moved.md", "bad.md")
    assert d.state("moved.md", lambda s: s["held"])["held"]
    menu("clear")
    d.send("release", HOT)
    assert d.wait("updated")["file"] == "bad.md"
    d.check("Old relocation after clear", not menu()["names"] and menu()["notes"] == 5)

    for parent in ("甲", "乙"):
        d.launch("同 名.md", folder=d.data / parent / "资料", foreground=True)
        d.send("close", "同 名.md")
    d.launch(HOT, event="focused")
    prior = menu()
    (d.data / "乙").rename(d.data / "乙-已移动")
    menu("remove 1")
    after = menu()
    d.check("Remove the namesake with a missing directory", prior["titles"][1] == "同 名.md — 乙/资料"
            and after["titles"] == [HOT, "同 名.md"] and prior["notes"] == after["notes"]
            and prior["windows"] == after["windows"] and (d.data / "甲/资料/同 名.md").is_file()
            and (d.data / "乙-已移动/资料/同 名.md").is_file())
    d.send("close", HOT)
    d.send("holdOpen", "bad.md", HOT)
    assert d.state(HOT, lambda x: x["held"])["held"]
    menu("remove 0")
    release("bad.md")
    d.check("Delayed display cannot undo removal", menu()["names"] == ["同 名.md"] and menu()["notes"] == after["notes"])
    d.launch(HOT, foreground=True)
    d.check("Explicit reopen records the file again", menu()["names"] == [HOT, "同 名.md"]
            and menu()["notes"] == after["notes"] + 1)
