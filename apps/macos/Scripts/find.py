"""D10.3 search, selection and copy on disposable design samples."""
import shutil
import time

from bench import ROOT
from followup_fixtures import search_pages


def find(d):
    shutil.copytree(ROOT.parents[1] / "docs/design/samples", d.data, dirs_exist_ok=True,
                    ignore=shutil.ignore_patterns(".DS_Store"))
    plan, report = "方案.md", "夜读预算.pdf"
    (d.data / report).write_bytes(search_pages())
    path = d.data / plan
    original = path.read_text()
    word = "维护成本"
    name = plan

    def key(command):
        assert d.send("key", name, command)["delivered"]
        time.sleep(.06)

    def command(action, value=""):
        return d.send(action, name, value)

    def check(label, count, copy):
        state = d.state(name, lambda s: s["count"] == count and not s.get("finding"))
        result = command("copyHit")["copy"]
        d.check(label, state["count"] == count and state["focused"] and result == copy
                and state["canStep"] == bool(state["hits"]), state=state, copied=result)
        return state

    def save(value):
        temp = path.with_suffix(".pending")
        temp.write_text(value)
        temp.replace(path)
        d.wait("updated")

    d.launch(name, True, foreground=True)
    # At 17 pt the first quote line is above a 710 pt window when AppKit
    # centers the second hit. Keep both lines measurable at the same width.
    command("size", "580x790")
    key("shift-o")
    assert command("sidebar").get("floating")
    key("f")
    empty = check("Open empty find", "", "")
    d.check("Find dismisses temporary outline", not command("sidebar")["open"] and not empty["hits"])
    command("type", word)
    check("First occurrence", "1 / 2", word)
    key("shift-return")
    second = check("Wrap to second", "2 / 2", word)
    d.check("Current result accessible and visible", second.get("spoken") == "第 2 处，共 2 处"
            and second.get("fullyVisible") and second.get("selection") == word, state=second)
    quote = "开馆前的设备调试"
    before = command("measure", quote)
    last_line = command("measure", "服务费。")
    checklist = command("measure", "核对清单")
    revised = original.replace("## 开放时间", "本周补充维护成本说明。\n\n## 开放时间")
    save(revised)
    third = check("T03 retain original occurrence", "3 / 3", word)
    after = command("measure", quote)
    d.check("T03 stable reading line", before["visible"] and after["visible"] and abs(before["y"] - after["y"]) <= 1,
            before=before, after=after)
    last_after = command("measure", "服务费。")
    d.check("T03 stable wrapped quote", last_line["visible"] and last_after["visible"]
            and last_line["y"] > before["y"] and abs(last_line["y"] - last_after["y"]) <= 1,
            before=last_line, after=last_after)
    # Also compare the heading immediately above the active result.
    moved = command("measure", "核对清单")
    d.check("T03 checklist stays in place", checklist["visible"] and moved["visible"]
            and abs(checklist["y"] - moved["y"]) <= 1, before=checklist, after=moved)
    d.check("Same checklist entry after insertion", third["local"] == second["local"]
            and third["top"] == second["top"] and third.get("fullyVisible") and third["selection"] == word,
            before=second, after=third)
    fewer = revised.replace("核对维护成本并填写", "核对服务费用并填写")
    save(fewer)
    count = check("T03 only total, no stale copy", "共 2 处", "")
    d.check("Deletion does not navigate", count["index"] == -1 and not count["bodySelection"]
            and count["top"] == third["top"], before=third, after=count)
    save(fewer.replace(word, "服务费用"))
    check("T03 no matches", "无匹配", "")
    key("tab")
    key("return")
    clear = check("Clear retains focus", "", "")
    d.check("Empty editor after clear", command("keyboard").get("input") == "" and not clear["hits"])
    command("type", "断开桌面电源")
    check("Last table column", "1 / 1", "断开桌面电源")
    command("width", 360)
    save(fewer.replace(word, "服务费用") + "\n\n补充记录。\n")
    cell = check("Table after narrow refresh", "1 / 1", "断开桌面电源")
    d.check("Local scrolling only", cell.get("fullyVisible") and cell["outerX"] == 0 and cell["offset"] > 0,
            state=cell)
    table = path.read_text()
    assert table.count("独立台灯 | 24 |") == 1
    save(table.replace("独立台灯 | 24 |", "独立台灯 | 26 |"))
    retained = check("Adjacent cell edit keeps the current result", "1 / 1", "断开桌面电源")
    d.check("Unchanged table result remains visible", retained.get("fullyVisible") and retained["outerX"] == 0
            and retained["offset"] > 0, state=retained)
    key("shift-o")
    key("esc")
    d.check("One Esc dismisses outline", not command("sidebar")["open"] and d.state(name)["focused"])
    key("esc")
    d.check("Second Esc exits find", command("keyboard")["body"] and not d.state(name)["hits"])
    key("f")
    editor = command("keyboard")
    d.check("Restored query selected", editor["input"] == "断开桌面电源" and editor["length"] == 6
            and not command("copyHit")["copy"], editor=editor)
    command("type", "evening")
    check("Inline code", "1 / 1", "evening")
    command("overlap")
    command("hold", "服务费用")
    waiting = d.state(name, lambda s: s["held"])
    d.check("Pending query invalidates copy", waiting["count"] == "查找中…" and waiting["held"]
            and not command("copyHit")["copy"], state=waiting)
    key("esc")
    command("release")
    d.check("Cancel leaves explicit text only", not d.state(name)["hits"]
            and command("copySelection")["copy"] == "evening")
    key("f")
    command("type", "服务费用")
    check("New query leaves explicit selection", "1 / 3", "服务费用")
    key("return")
    d.check("Copy according to focus", command("copySelection")["copy"] == "evening"
            and command("copyHit")["copy"] == "服务费用")
    d.record("Markdown marked scroll", ms=command("motion", "scroll")["ms"])

    name = report
    d.launch(name, foreground=True)
    command("jump", 2)
    key("f")
    command("type", "budget")
    hit = check("PDF starts on dark page", "4 / 9", "Budget")
    d.check("PDF visible below fade", hit.get("hitVisible") and hit["hitClearance"] >= 17
            and hit["markedPages"] and not hit["explicitPDF"] and hit["page"] == 2, state=hit)
    assert command("copy", "Budget review")["copy"] == "Budget review"
    key("return")
    next_hit = check("PDF next keeps original case", "5 / 9", "budget")
    d.check("Explicit PDF selection independent", next_hit["explicitPDF"]
            and command("copySelection")["copy"] == "Budget review" and next_hit["currentPDF"] == "budget",
            state=next_hit)
    for width in (580, 360, 920):
        command("width", width)
        time.sleep(.15)
        state = d.state(name)
        d.check(f"Keep PDF hit and selection at {width}", state.get("hitVisible") and state["hitClearance"] >= 17
                and state["selection"] == "Budget review" and state["focused"] and state["count"] == "5 / 9",
                state=state)
    d.record("PDF marked scroll", ms=command("motion", "scroll")["ms"])
    key("return")
    check("PDF uppercase", "6 / 9", "BUDGET")
    key("return")
    colored = check("PDF coloured page", "7 / 9", "Budget")
    d.check("Navigate despite selection", colored["page"] == 3 and colored["hitVisible"], state=colored)
    key("esc")
    end = d.state(name)
    d.check("Exit removes layer only", not end["hits"] and not end["markedPages"] and end["page"] == 3
            and end["bodyFocused"] and command("copySelection")["copy"] == "Budget review", state=end)
    d.check("Other window unchanged", d.state(plan)["count"] == "2 / 3" and d.send("copySelection", plan)["copy"] == "evening")

    # Reopen at a different width. The leading margin can resolve to the
    # first line of a quote even when only its second line remains on screen.
    name = plan
    command("close")
    path.write_text(original)
    d.launch(name, foreground=True)
    command("width", 580)
    key("home")
    key("f")
    command("type", word)
    check("Reopen and find first", "1 / 2", word)
    key("return")
    check("Return moves to second", "2 / 2", word)
    command("mdScroll", command("measure", "核对清单")["y"] - 220)
    before = command("measure", "核对清单")
    hidden = command("measure", quote)
    save(revised)
    current = check("Reopen and retain occurrence", "3 / 3", word)
    after = command("measure", "核对清单")
    d.check("Hidden first line does not shift checklist", not hidden["visible"] and current.get("fullyVisible")
            and before["visible"] and after["visible"] and abs(before["y"] - after["y"]) <= 1,
            before=before, after=after, hidden=hidden)
    d.check("Command C through the find editor", command("key", "c").get("copy") == word)
    key("esc")
    start = d.state(name)
    body = command("keyboard")["body"]
    key("down")
    d.check("Return to reading by keyboard", body and not start["hits"]
            and d.state(name)["fraction"] > start["fraction"], state=start)
    key("w")
    d.check("Command W closes only this document", d.state(report)["windows"] == 1)
