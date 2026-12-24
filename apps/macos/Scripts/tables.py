"""Native windows, disposable copies and identical workloads on both builds."""
import shutil
import time

from bench import MD, ROOT
from decorations import Frame, near

SAMPLE = "表格综合测试.md"
ARCH = "Glancy_架构设计.md"


def check_table(d, name, word):
    table = d.send("table", name, "verify~" + word)
    d.check("cell geometry " + word, table.get("intact") and table["width"] >= table["clip"] - .01
            and table["width"] == table["edges"][-1], table=table)
    return table


def check_color(d, name, table, label):
    frame = Frame(d, name, label + "-fill")
    left = round((frame.width - table["clip"]) / 2 + table["edges"][1])
    right = round((frame.width - table["clip"]) / 2 + table["edges"][2])
    top = round(table["window"][1] - 10)
    bottom = round(top + table["rows"][1] - table["rows"][0])
    expected = (224, 242, 254) if label == "light" else (30, 71, 102)
    d.check(label + " multi-line cell padding", table["counts"][1] >= 2 and
            all(near(frame.pixel(x, y), expected, 4) for x in (left + 3, right - 3)
                for y in range(top + 2, bottom - 3))
            and all(near(frame.pixel(x, y), expected, 4) for y in (top + 3, bottom - 4)
                    for x in range(left + 3, right - 3)), bounds=[left, top, right, bottom])


def scenes(d, resize, capture):
    shutil.copy(ROOT.parents[1] / "docs" / ARCH, d.data)
    for name, views in [(ARCH, [("报告中的文件或目录", "default"), ("报告中的文件或目录", "mapping")]),
                        (SAMPLE, [("航线索引", "paths"), ("航线索引", "narrow"),
                                  ("观测底片", "pictures"), ("海况色卡", "color")]),
                        ("排版测试.md", [("当班明细", "shift")])]:
        d.launch(name, cold=True, foreground=True)
        time.sleep(.2)
        d.send("size", name, "854x707")
        d.images_ready(name)
        for title, label in views:
            narrow = label == "narrow"
            resize(name, 460 if narrow else 854)
            layout = d.send("layout", name, "reset" if label == "default" else ("22 630" if narrow else "16 630"))
            if label == "default":
                d.check("default table preferences", layout["settings"]["size"] == 17 and layout["settings"]["width"] == 750)
            time.sleep(.2)
            d.send("anchor", name, title)
            time.sleep(.3)
            if label == "default":
                # At 17 pt the 630.75 pt table fits in 649 pt, but the anchor
                # leaves 26 pt above it. Check both edges after a small scroll.
                anchored = check_table(d, name, "Glancy/MarkdownReader.swift")
                d.check("both columns at original anchor", anchored["width"] == anchored["clip"] == 750
                        and anchored["pan"] == 0 and anchored["y"] == 26)
                d.send("mdScroll", name, 16)
                time.sleep(.25)
            capture(name, "浅色", label)
            d.record(label, metrics=d.send("tableMetrics", name), **d.send("embedInfo", name))
            word = {"default": "Glancy/MarkdownReader.swift", "mapping": "Glancy/MarkdownReader.swift", "paths": "atlas/coast", "narrow": "atlas/coast",
                    "pictures": "现场说明", "color": "潮水将涨", "shift": "NB-2049"}[label]
            table = check_table(d, name, word)
            if label in ("mapping", "default"):
                width = 630 if label == "mapping" else 750
                d.check(f"two columns at {width}", table["clip"] == table["width"] == width
                        and table["pin"] == table["pan"] == 0 and len(table["edges"]) == 3
                        and len(table["rows"]) == 9 and table["counts"][0] >= 3 and table["counts"][1] >= 2
                        and table["height"] <= table["visible"] + 1, table=table)
                for token in ["MarkdownReader.swift", "BlockAttachment.swift", "MarkdownStyle.swift"]:
                    d.send("focus", name)
                    d.send("find", name, "Glancy/" + token)
                    hit = d.state(name, lambda s: s.get("selection") == "Glancy/" + token and s.get("fullyVisible"))
                    d.check(token, hit.get("fullyVisible") and hit["selection"] == "Glancy/" + token
                            and hit["outerX"] == hit["offset"] == 0, hit=hit)
            if label in ("paths", "narrow"):
                d.check(label + " both columns wrap", table["width"] == table["clip"] and min(table["counts"]) > 1)
            if label == "pictures":
                d.check("two local states", len(table["images"]) == 2 and d.state(name)["picture"] == [True, False])
            if label == "color":
                check_color(d, name, table, "light")
                capture(name, "深色", "dark")
                check_color(d, name, table, "dark")
                d.send("material", name, "contrast")
                capture(name, "深色", "contrast")
                check_color(d, name, table, "contrast")
                d.send("material", name, "reset")
            if label == "shift":
                d.send("focus", name)
                d.send("find", name, "NB-2049")
                hit = d.state(name, lambda s: s.get("fullyVisible"))
                d.check("last column", hit.get("fullyVisible") and hit["offset"] > 0, hit=hit)
                capture(name, "浅色", "last")
        d.stop()


def performance(d, _resize, _capture):
    # Same 24 samples as motion. Use the return legs only for remounts.
    header = "| 站点 | 编号 | 记录 |\n| --- | ---: | --- |\n"
    rows = [f"| 西岸 {i:03d} | {i:04d} | 日出之前核对海湾航道的潮汐记录，再把退潮以后才会露出的浅滩标在图上。 |\n" for i in range(300)]
    tail = "\n" + "独立的尾段，便于切换视口。\n\n" * 50
    for kind, source in [
        ("plain", "西岸每日记录，出发之前核对灯塔的编号和天气。\n\n" * 300),
        ("dense", "".join(header + "".join(rows[i:i+3]) + "\n" for i in range(0, 300, 3))),
        ("long", header + "".join(rows)),
        ("fill", header + "".join(f"| {i:03d} | {i:04d} | ![色卡](sample.png) |\n" for i in range(60)))]:
        name = kind + ".md"
        (d.data / name).write_text("# 沿岸日志\n\n" + source + tail)
        ready = d.launch(name, True, foreground=True)
        d.images_ready(name)
        d.send("size", name, "854x707")
        time.sleep(.45)
        first = d.send("tableMetrics", name)
        times = {}
        if kind != "fill":
            for action in ("scroll", "resize", "remount"):
                times[action] = d.send("motion", name, action)["ms"]
                time.sleep(.2)
            times["size"] = [d.send("layout", name, 17 - i % 2)["ms"] for i in range(24)]
        d.send("openSample", name, MD)
        d.wait("ready")
        old = d.send("close", name, "attachments")
        time.sleep(3)
        closed = d.send("state", MD, "attachments")
        d.record("workload", kind=kind, first=first, ready=ready["ms"], peak=old["peakFootprint"],
                 after=closed["footprint"], retained=closed["retained"], **times)
        d.check(kind + " first paint and release", ready["scrollable"] and ready["contrast"] >= 22
                and old["detached"] and not closed["retained"]
                and (bool(first["tables"]) == (kind != "plain"))
                and (kind != "fill" or len(first["fills"]) == 1))
        d.stop()


def readable(d, _resize, _capture):
    for name in [SAMPLE, "纯文字.md", "长表首屏.md"]:
        if name == "纯文字.md":
            (d.data / name).write_text("记录风速和潮水的变化。\n\n" * 300)
        if name == "长表首屏.md":
            (d.data / name).write_text("# 海湾记录\n\n| 站点 | 编号 | 记录 |\n| --- | ---: | --- |\n" + "".join(
                f"| 西岸 {i:03d} | {i:04d} | 日出之前核对海湾航道的潮汐记录，再把退潮以后才会露出的浅滩标在图上。 |\n"
                for i in range(300)))
        d.launch(MD, True, foreground=True)
        times = []
        for i in range(10):
            ready = d.launch(name, foreground=True)
            times.append(ready["ms"])
            assert ready["scrollable"] and ready["contrast"] >= 22 and ready["topBlock"] == 0
            if name == SAMPLE:
                assert d.send("embedInfo", name)["ink"].get("table-2", 0) >= 10
            d.send("close", name)
        d.record("readable", sample=name, times=times)
        d.stop()


def tables(d, resize, capture):
    scenes(d, resize, capture)
    interaction(d, resize, capture)
    images(d, resize, capture)
    readable(d, resize, capture)
    performance(d, resize, capture)
    # This is the only scenario to enable the temporary reading history.
    continuity(d, resize, capture)


def interaction(d, resize, capture):
    name = SAMPLE
    d.launch(name, True, foreground=True)
    d.send("size", name, "854x707")
    d.images_ready(name)
    d.send("layout", name, "16 630")  # D11.12 wrap and drag coordinates

    def go(title):
        d.send("anchor", name, title)
        time.sleep(.25)

    def find(word):
        d.send("focus", name)
        d.send("find", name, word)
        return d.state(name, lambda s: s.get("currentMarkdown") == word and s.get("fullyVisible"))

    def probe(action, word):
        return d.send("table", name, action + "~" + word)

    go("交接明细")
    mix = check_table(d, name, "W-17")
    resize(name, 580)
    heading = check_table(d, name, "观测日期")
    resize(name, 854)
    numeric = check_table(d, name, "1,024")
    d.check("mixed columns preserve compact fields", mix["counts"] == [1, 1, 1, 2, 1]
            and heading["counts"][3] >= 2 and numeric["counts"] == [1]*4 and mix["width"] == 630)
    selected = probe("drag", "2026-10-08~清晨薄雾")
    d.check("drag across columns", selected["copy"] == "2026-10-08\t06:45\t清晨薄雾", selected=selected)
    go("航线索引")
    drag = probe("drag", "north/StationLedger.swift")
    d.check("drag across visual lines", len(drag["lines"]) > 1 and drag["accessible"] and drag["copy"] == "north/StationLedger.swift", drag=drag)
    find("StationLedger.swift")
    for step, count in [("next", "2 / 2"), ("back", "1 / 2")]:
        d.send(step, name)
        state = d.state(name, lambda s: s["count"] == count)
        d.check(step, state.get("fullyVisible") and state["count"] == count and state["focused"]
                and state["selection"] == drag["copy"], state=state)
    d.send("overlap", name, "clear")
    d.send("find", name)
    word = "LighthouseCalibrationRecordWithAnUnusuallyLongIdentifierAndNoSpaces"
    go("航线索引")
    d.send("focus", name)
    d.send("type", name, word)
    found = d.state(name, lambda s: s.get("currentMarkdown") == word and s.get("fullyVisible"))
    lines = probe("verify", word)
    d.check("find intact across visual lines", len(lines["lines"]) >= 2 and found["count"] == "1 / 1"
            and found.get("fullyVisible") and d.send("copyHit", name)["copy"] == word, state=found)
    capture(name, "浅色", "wrapped-hit")
    d.send("overlap", name)
    capture(name, "浅色", "wrapped-selection")
    d.check("overlap copy", d.send("copySelection", name, "block")["copy"] == word)
    d.send("find", name)
    copied = d.send("copy", name, "出发前核对航线~索引到此结束")["copy"]
    d.check("cross-block TSV", copied.startswith("出发前核对航线") and copied.endswith("索引到此结束。")
            and copied.count("\t") == 5 and copied.count("\n") == 6 and word in copied
            and "👩🏽‍🚀 和船长 👨‍👩‍👧‍👦 在 Café" in copied and "\ufffc" not in copied, copy=copied)
    go("分行记录")
    md = check_table(d, name, "去程")
    html = check_table(d, name, "第一行")
    br = d.send("copy", name, "第一行")["copy"]
    d.check("explicit breaks and TSV", md["counts"] == html["counts"] == [2, 2]
            and br == "航标\u2028编号\t位置\n第一行\u2028第二行\t礁石旁\u2028浅滩外", copy=br)
    go("联络表")
    wide = find("BAY-322")
    narrow = resize(name, 580)
    check_table(d, name, "BAY-322")
    pin = find("东岸联络站")
    d.check("pinned column after pan", all(s.get("fullyVisible") and s["pinned"] > 0 and s["outerX"] == 0
            for s in [wide, narrow, pin]) and pin["offset"] == narrow["offset"] > wide["offset"] > 0, state=pin)
    selected = probe("drag", "东岸联络")
    d.check("drag pinned column", selected["accessible"] and selected["copy"] == "东岸联络", selected=selected)
    d.send("find", name)
    probe("link", "西岸联络站")
    d.check("click pinned link", d.state(name, lambda s: s["fraction"] > .95)["fraction"] > .95)
    d.stop()


def images(d, resize, _capture):
    name = SAMPLE
    d.launch(name, True, foreground=True)
    d.send("size", name, "854x707")
    source = d.images_ready(name)["imageSizes"][0]
    resize(name, 460)
    d.send("anchor", name, "观测底片")
    time.sleep(.25)
    item = check_table(d, name, "现场说明")
    x, y, w, h = item["images"][0]
    d.check("scale inside cell", 0 < w < source[0] and abs(h * source[0] / w - source[1]) < .01
            and abs(x - item["edges"][1] - 12) < .01 and abs(x + w - item["edges"][2] + 12) < .01
            and abs(y - item["rows"][0] - 10) < .01 and item["rows"][1] - y >= h + 10, table=item)
    d.send("table", name, "image~现场说明")
    d.check("follow resized picture", d.state(name, lambda s: s["fraction"] > .95)["fraction"] > .95)
    d.stop()

    name = "等候底片.md"
    shutil.copy(d.data / "图件 样本/座位分布.png", d.data / "slow.png")
    header = "# 观测底片\n\n| 图片 | 现场记录 |\n| --- | --- |\n"
    tail = "".join(f"| 拍摄地点 {i:02d} | 留意岸边礁石和涨潮时才会出现的水下暗流。 |\n" for i in range(40))
    (d.data / name).write_text(header + "| ![舷窗](slow.png) | 稍候 |\n" + tail)
    d.launch(MD, True, foreground=True)
    d.send("imageRead", MD, "arm")
    d.launch(name, foreground=True)
    resize(name, 580)
    hold = d.send("imageRead", MD)
    marker = "拍摄地点 04"
    first = check_table(d, name, marker)
    d.send("mdScroll", name, first["screenY"] - 18)
    time.sleep(.2)
    before = d.send("table", name, "drag~" + marker)
    d.send("imageRead", MD, "release")
    loaded = d.images_ready(name)
    after = check_table(d, name, marker)
    d.check("fill updates row, height and reading anchor", hold["held"] and loaded["picture"] == [True]
            and after["rows"][1] > before["rows"][1] and after["height"] > before["height"]
            and abs(before["screenY"] - after["screenY"]) <= 1 and before["copy"] == after["copy"] == marker,
            before=before, after=after)
    d.stop()

    name = "补图.md"
    (d.data / name).write_text(header + "| ![潮水](https://images.glancy.dev/retry) | 补图完成后继续阅读。 |\n" + tail)
    d.launch(name, True, foreground=True)
    failed = d.state(name, lambda s: "缺失" in s["imageReasons"][0])
    resize(name, 460)
    d.send("table", name, "retry~补图完成")
    retried = d.state(name, lambda s: s["picture"] == [True])
    check_table(d, name, "补图完成")
    d.check("retry in resized cell", "缺失" in failed["imageReasons"][0] and retried["picture"] == [True]
            and failed["attempts"] == retried["attempts"] == 1, state=retried)
    d.stop()


def continuity(d, resize, _capture):
    name = "潮沟.md"
    path = d.data / name
    source = "# 潮沟\n\n| 编号 | 说明 |\n| --- | --- |\n" + "".join(
        f"| 岸线 {i:03d} | 先在舱口核对各排的位置，再将清点结果填入返程记录。返航时留意北边的灯塔。 |\n"
        for i in range(80)) + "\n" + "等待下一班船。\n\n" * 100 + "## 返程\n\n" + "查看交接日志。\n\n" * 30
    path.write_text(source)
    d.launch(name, True, foreground=True)
    d.enable_history(name)
    d.send("theme", name, "浅色")
    d.send("size", name, "854x707")
    time.sleep(.2)
    marker = "岸线 025"

    def inspect(action="row"):
        return d.send("table", name, action + "~" + marker)

    def paint(label, word):
        # Capture first. A geometry query must not repair a missing frame.
        frame = Frame(d, name, label, save=label == "tail")
        item = d.send("table", name, "row~" + word)
        x, y, w, h = map(round, item["window"])
        strokes = sum(max(frame.pixel(i, j)) < 120 for i in range(x, x + w) for j in range(y, y + h))
        d.check(label + " visible ink", strokes > 30, strokes=strokes)
        return item

    def verify(label, selected=True):
        time.sleep(.25)
        item = paint(label, marker)
        d.check(label, "screenY" in item and abs(item["screenY"] - before["screenY"]) <= 1
                and (not selected or item["copy"] == marker), table=item)
        return item

    d.send("mdScroll", name, inspect()["screenY"] - 18)
    time.sleep(.25)
    before = inspect("drag")
    d.check("line near top", abs(before["screenY"] - 18) <= 1 and before["copy"] == marker, table=before)
    resize(name, 460)
    small = verify("narrow anchor")
    d.send("layout", name, "22")
    large = verify("larger type anchor")
    d.check("height follows reflow", before["height"] < small["height"] < large["height"])
    resize(name, 854)
    verify("wide anchor")
    d.send("layout", name, "reset")
    verify("reset type anchor")
    for full in (True, False):
        d.send("fullscreen", name, "toggle")
        time.sleep(1.2)
        assert d.send("fullscreen", name)["full"] == full
        verify("full screen anchor" if full else "window anchor")
    pending = path.with_suffix(".pending")
    pending.write_text("追加一段前言。\n\n" + source)
    pending.replace(path)
    d.wait("updated")
    verify("external save")
    end = "岸线 076"
    d.send("mdScroll", name, d.send("table", name, "row~" + end)["screenY"] - 120)
    time.sleep(.25)
    tail = paint("tail", end)
    d.check("last rows", abs(tail["screenY"] - 120) <= 1)
    for _ in range(3):
        d.send("anchor", name, "返程")
        time.sleep(.15)
        d.check("offscreen", "rows" not in inspect())
        d.send("anchor", name, "潮沟")
        time.sleep(.15)
        d.send("mdScroll", name, inspect()["screenY"] - before["screenY"])
        verify("remounted")
    d.send("openSample", name, MD)
    d.wait("ready")
    d.send("close", name, "attachments")
    time.sleep(.5)
    d.launch(name, foreground=True)
    d.send("size", name, "854x707")
    verify("reopen on same row", selected=False)
    d.stop()
