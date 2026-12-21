"""Exercise native block layout on disposable copies of the frozen reading scenes."""
import time


def elements(d, resize, capture):
    name = "排版测试.md"
    source = (d.data / name).read_text()

    def pair(label):
        capture(name, "浅色", label + "-light")
        capture(name, "深色", label + "-dark")

    def find(word):
        d.send("focus", name)
        d.send("find", name, word)
        return d.state(name, lambda s: s.get("currentMarkdown") == word and s.get("fullyVisible"))

    def jump(title, last=False):
        item = d.send("lastHeading" if last else "heading", name, title)
        assert item["index"] >= 0
        time.sleep(.2)
        return d.state(name)

    d.launch(name, cold=True, foreground=True)
    start = resize(name, 920)
    pair("body")
    themed = d.state(name)
    d.check("first heading stays at top", start["top"] == themed["top"] == "夜读手记"
            and start["fraction"] == themed["fraction"] == 0, start=start, themed=themed)
    first = jump("巡检记录")
    pair("list")
    second = jump("巡检记录", last=True)
    tasks = d.send("tasks", name)
    d.check("distinct headings and read-only tasks", first["top"] == second["top"] == "巡检记录"
            and first["topBlock"] < second["topBlock"] and not tasks["enabled"]
            and tasks["labels"] == ["已完成，只读"] * 3 + ["未完成，只读"] * 2, tasks=tasks)
    pair("tasks")
    jump("北窗席位")
    pair("table")
    d.check("pin thresholds", d.send("pinThresholds", name)["pinned"] == [0, 160, 0, 0])
    wide = find("NB-2049")
    narrow = resize(name, 580)
    d.check("pinned wide table stays readable", all(s.get("fullyVisible") and s["selection"] == "NB-2049"
            and 0 < s["pinned"] <= 526 / 3 and s["outerX"] == 0 for s in (wide, narrow))
            and narrow["offset"] > wide["offset"] > 0, wide=wide, narrow=narrow)
    pair("pinned")
    pinned = find("开放区域")
    pair("first-column")
    d.check("first column requires no pan", pinned.get("fullyVisible") and pinned["offset"] == narrow["offset"],
            state=pinned)
    find("NB-2049")
    d.send("scrollLeft", name)
    away = resize(name, 920)
    d.check("manual pan wins", not away["visible"] and away["offset"] == 0, state=away)
    d.send("find", name)
    jump("数据留存")
    pair("code")
    copied = d.send("codeCopy", name, "# 当班记录")
    csv = d.send("codeCopy", name, "NIGHT-ROW-END")
    d.check("copy whole fences", all(r["copied"] and r["language"] == lang and r["button"] == "已复制"
            and r["copy"] == source.split("```" + lang + "\n", 1)[1].split("```", 1)[0]
            for r, lang in ((copied, "text"), (csv, "csv"))))
    code = find("NIGHT-ROW-END")
    small = resize(name, 580)
    d.check("code tail on resize", all(s.get("fullyVisible") and s["selection"] == "NIGHT-ROW-END"
            and s["pinned"] == 0 and s["outerX"] == 0 for s in (code, small))
            and small["offset"] > code["offset"] > 0, wide=code, narrow=small)
    pair("code-tail")
    time.sleep(1.5)
    d.check("copy feedback resets", d.send("codeStatus", name, "NIGHT-ROW-END")["button"] == "复制")
    d.send("find", name)
    pictures = jump("图片附件")
    d.check("images and intentional absence", pictures["picture"] == [True, True, True, False]
            and "缺失" in pictures["imageReasons"][-1] and not pictures["sheet"], state=pictures)
    pair("images")
    jump("夜读手记")
    before = d.send("typography", name)
    hits = find("北窗")
    selection = d.send("copy", name, "九月的~九月的")["copy"]
    pair("selection")
    after = d.send("typography", name)
    d.check("highlight and selection preserve layout", hits["count"] == "1 / 7" and hits["fullyVisible"]
            and before["baselines"] == after["baselines"] and selection.startswith("九月的")
            and d.send("copySelection", name)["copy"] == selection, state=hits)
    copied = d.send("copy", name, "北窗席位~NIGHT-ROW-END")["copy"]
    d.check("continuous copy across images tables and fences", "19:30\t北窗有 19 人入座，余 5 席\t5" in copied
            and "NB-2049" in copied and "NIGHT-ROW-END" in copied
            and not any(s in copied for s in ("\ufffc", "复制", "```"))
            and d.send("copySelection", name)["plain"])
    d.send("size", name, "580x710")
    jump("夜读手记")
    find("巡检记录")
    d.send("next", name)
    time.sleep(.35)
    # Check before another state query or appearance change can repair a stale viewport.
    scrolled = d.send("tasks", name)
    current = d.state(name)
    d.check("scroll to duplicate heading refreshes decorations", current["count"] == "2 / 2"
            and current["focused"] and current["fullyVisible"] and not scrolled["enabled"]
            and scrolled["labels"] == ["已完成，只读"] * 3 + ["未完成，只读"] * 2,
            tasks=scrolled, state=current)
    d.check("heading navigation preserves cross-block selection", current["currentMarkdown"] == "巡检记录"
            and d.send("copySelection", name)["copy"] == copied, state=current)
    d.send("close", name)
    name = "方案.md"
    d.launch(name, foreground=True)
    resize(name, 920)
    wide = find("断开桌面电源")
    narrow = resize(name, 580)
    d.check("plan last column", all(s.get("fullyVisible") and s["focused"] and s["selection"] == "断开桌面电源"
            and s["attempts"] == s["version"] == 1 for s in (wide, narrow)), wide=wide, narrow=narrow)
    pair("plan")
    find("维护成本")
    d.send("next", name)
    second = d.state(name)
    path = d.data / name
    original = path.read_text()
    path.write_text("这里也提到维护成本。\n\n" + original)
    d.wait("updated")
    third = d.state(name, lambda s: s["count"] == "3 / 3")
    d.check("plan keeps same occurrence", second["count"] == "2 / 2" and third["count"] == "3 / 3"
            and third["selection"] == "维护成本" and third["block"] == second["block"] + 1
            and third["local"] == second["local"] and third["fullyVisible"], before=second, after=third)
