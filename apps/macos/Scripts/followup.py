"""Reuse bench.Driver for Launch Services, clocks, probes and cleanup."""
import argparse
import base64
from clean import result_dir
from attachments import attachments
import live_resize
from window_size import window_size
import validation
from decorations import decorations
from tables import tables
from syntax import syntax
from mermaid import mermaid
from math_checks import math_checks
from html_checks import html_checks
from elements import elements
from preferences import preferences
from panel import panel
from workflow import workflow
from recent import recent
from settings import settings
from localization import localization
from keyboard import keyboard
from pointer import pointer
from find import find
from feedback import feedback
from sidebar import sidebar
from slow_images import slow_images
from image_compatibility import local_resolution, remote_images
import hashlib
import os
from pathlib import Path
import shutil
import statistics
import subprocess
import time
import unicodedata
from urllib.parse import unquote, urlparse

from bench import ROOT, Driver, MD, PDF, HOT, fingerprint, info, now, workspace
from history import history, history_startup, rows
from history_input import history_input
from followup_fixtures import create, create_text_pdfs, sizes


def typography(d, *, scenario=None):
    samples = ROOT.parents[1] / "docs/design/samples"
    shutil.copytree(samples, d.data, dirs_exist_ok=True, ignore=shutil.ignore_patterns(".DS_Store"))
    key = ["org.glancy.reader.bench", d.tmp.name + ".theme"]
    notes, plan = "排版测试.md", "方案.md"

    def resize(name, width):
        d.send("width", name, width)
        time.sleep(.2)
        state = d.state(name)
        if state["viewport"] != width:  # Account for non-overlay scrollbars.
            d.send("width", name, width + width - state["viewport"])
            time.sleep(.2)
            state = d.state(name)
        assert state["viewport"] == width
        return state

    def measure(name, area, column):
        result = d.send("typography", name)
        first, second = result["baselines"]
        d.check(f"{name} {area} pt", result["area"] == area and result["size"] == 17
                and result["padding"] == 0 and abs(result["column"] - column) < .5
                and abs(result["left"] - (area - column) / 2) < .5
                and len(first) >= 2 and second and abs(second[0] - first[-1] - 42.5) < .5
                and all(abs(y - x - 28.9) < .5 for lines in (first, second) for x, y in zip(lines, lines[1:])),
                metrics=result)

    def capture(name, theme, label):
        d.send("theme", name, theme)
        time.sleep(.35)
        assert d.send("theme", name)["dark"] == (theme == "深色")
        d.send("snapshot", name)
        snapshot, = d.tmp.glob("check-*.png")
        snapshot.rename(d.output / f"{label}-{d.state(name)['viewport']}-1.png")

    try:
        if scenario:
            return scenario(d, resize, capture)
        for name in (notes, plan):
            d.launch(name, cold=name == notes, foreground=True)
            if name == notes:
                d.enable_history(name)
            resize(name, 920)
            capture(name, "浅色", name + "-light")
            measure(name, 920, 750)
            resize(name, 580)
            capture(name, "深色", name + "-dark")
            measure(name, 580, 526)
            resize(name, 360)
            measure(name, 360, 318)
            resize(name, 580)

        d.send("focus", plan)
        d.send("find", plan, "维护成本")
        assert d.state(plan, lambda s: s["count"] == "1 / 2")["focused"]
        d.send("next", plan)
        hit = resize(plan, 920)
        d.check("body hit survives reflow", hit["focused"] and hit["count"] == "2 / 2"
                and hit["selection"] == "维护成本" and hit["fullyVisible"], state=hit)
        d.send("anchor", plan, "周三傍晚")
        before = d.send("measure", plan, "周三傍晚")
        copied = d.send("copy", plan, "周三傍晚~我们想把")["copy"]
        after = resize(plan, 580)
        point = d.send("measure", plan, "周三傍晚")
        d.check("keep anchor and selection away from hit", before["visible"] and point["visible"]
                and abs(before["y"] - point["y"]) <= 1 and after["focused"] and after["count"] == "2 / 2"
                and after["attempts"] == after["version"] == 1 and "晚上九点" in copied
                and d.send("copySelection", plan)["copy"] == copied, state=after, y=[before["y"], point["y"]])
        d.send("close", plan)
        resize(notes, 860)
        d.send("focus", notes)
        d.send("find", notes, "NB-2049")
        wide = d.state(notes, lambda s: s.get("fullyVisible"))
        narrow = resize(notes, 580)
        d.check("T02 last column", wide.get("fullyVisible") and narrow.get("fullyVisible")
                and narrow["selection"] == "NB-2049" and narrow["outerX"] == 0
                and narrow["focused"] and narrow["attempts"] == narrow["version"] == 1, state=narrow)
        d.send("clearMemory", notes)
        assert d.state(notes, lambda s: s["sheet"])["sheet"]
        d.send("confirm", notes)
        assert d.state(notes, lambda s: not s["sheet"] and s["menuReady"])["menuReady"]
        resize(notes, 920)
        resize(notes, 580)
        d.stop()
        d.check("passive reflow after clear", not rows(d))

        # A single attachment can span several screens. Its range alone cannot identify a row.
        body = "# Reading\n\n" + ("长段落 PQRST 111 abc 中文。" * 30 + "\n\n") * 6
        code = "".join(f"line{i:03d} : " + "wx" * 80 + f"Token{i:03d}\n" for i in range(100))
        (d.data / MD).write_text(body + "~~~\n" + code + "~~~\n\n" + body)
        d.launch(MD, True, foreground=True)
        d.send("focus")
        for word in ("Token004", "Token050", "Token096"):
            d.send("find", MD, word)
            wide = d.state(condition=lambda s: s.get("selection") == word and s.get("fullyVisible"))
            narrow = resize(MD, 580)
            back = resize(MD, 920)
            d.check("tall code " + word, all(s.get("fullyVisible") and s.get("selection") == word
                    and s["focused"] and s["outerX"] == 0 for s in (wide, narrow, back)),
                    wide=wide, narrow=narrow, back=back)

        # The block stays mounted when only the matched row scrolls out.
        d.send("mdScroll", MD, -900)
        away = d.state(condition=lambda s: s.get("visible") is False)
        narrow = resize(MD, 580)
        d.check("do not follow an offscreen code row", all(
            s.get("mounted") and s.get("visible") is False and s.get("currentMarkdown") == "Token096"
            and s["outerX"] == 0 for s in (away, narrow)), away=away, narrow=narrow)

        # Explicit navigation may reveal the tail, but resizing must leave
        # the reader's separate selection and horizontal position alone.
        resize(MD, 920)
        d.send("find", MD, "line096")
        d.state(condition=lambda s: s.get("currentMarkdown") == "line096" and s.get("fullyVisible"))
        assert d.send("overlap", MD)["explicit"]
        d.send("find", MD, "Token096")
        wide = d.state(condition=lambda s: s.get("currentMarkdown") == "Token096" and s.get("fullyVisible"))
        narrow = resize(MD, 580)
        d.check("explicit code selection wins on resize", wide.get("fullyVisible") and wide["offset"] > 0
                and narrow.get("currentMarkdown") == "Token096" and narrow["count"] == "1 / 1"
                and narrow["outerX"] == 0 and abs(narrow["offset"] - wide["offset"]) < 1
                and d.send("copySelection", MD, "block")["copy"] == "line096", wide=wide, narrow=narrow)
    finally:
        d.stop()
        if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
            subprocess.run(["defaults", "delete", *key], check=True)


def theme(d):
    key = ["org.glancy.reader.bench", d.tmp.name + ".theme"]
    path = d.data / MD
    path.write_text(path.read_text().replace("段落 Alpha", "段落 [链接](#阅读实验) Alpha")
                    .replace("1. 记录时间\n2. 校验数据\n\n", ""))
    original = fingerprint(d.data)

    def matches(name, title):
        state = d.send("theme", name)
        d.record("appearance", expected=title, state=state)
        return (state["checked"] == [title] and state["system"] == (title == "跟随系统")
                and state["dark"] == (system_dark if title == "跟随系统" else title == "深色"))

    def switch(title, name=MD):
        d.send("theme", name, title)
        # AppKit propagates the change on the next turn of the event loop.
        time.sleep(.35)
        d.check("theme " + title, matches(name, title))

    try:
        d.launch("", True, event="empty", foreground=True)
        system_dark = d.send("theme", "")["dark"]
        d.check("initial system appearance", matches("", "跟随系统"))
        switch("浅色", "")
        d.launch(MD)
        d.enable_history()
        d.launch(PDF)
        d.check("new windows", matches(MD, "浅色") and matches(PDF, "浅色"))
        d.send("zoom", PDF)
        d.send("find", PDF, "维护成本")
        pdf = d.state(PDF, lambda s: not s["finding"] and s["page"] == 42)
        assert pdf["selection"] == "维护成本" and pdf["zoomMode"] == "manual"
        d.send("activate")
        d.send("focus")
        d.send("find", MD, "表格末列值")
        md = d.state(condition=lambda s: s.get("visible") and s["focused"])
        assert md["selection"] == "表格末列值" and md["offset"] > 0
        for title in ("深色", "跟随系统", "浅色"):
            switch(title)
            current, report = d.state(), d.state(PDF)
            common = ("window", "version", "attempts", "count", "hits", "selection", "focused")
            painted = d.send("cards", MD, 1)["rows"]
            d.check("table hit and image " + title, all(current[k] == md[k] for k in
                    common + ("index", "topBlock", "offset", "visible")) and painted == 1,
                    state=current, rows=painted)
            d.check("PDF continuity " + title, matches(PDF, title) and all(report[k] == pdf[k] for k in
                    common + ("page", "pageRect", "zoomMode", "zoom", "matchVisible")), state=report)

        word = "锚点段落 3-6"
        d.send("find", MD, word)
        assert d.state(condition=lambda s: s.get("selection") == word)["selection"] == word
        selected = d.send("copy", MD, word)["copy"]
        assert selected.startswith(word) and selected != word
        before = d.send("measure", MD, word)
        assert before["visible"] and d.send("copy", PDF, "72846")["copy"] == "72846"
        switch("深色")
        after = d.send("measure", MD, word)
        current = d.state()
        d.check("scrolled text and user selections", current["selection"] == selected and current["focused"]
                and current["count"] == "1 / 1" and after["visible"] and abs(before["y"] - after["y"]) <= 1
                and d.state(PDF)["selection"] == "72846", state=current)
        d.stop()
        d.launch(MD, True, foreground=True)
        d.check("restart restores theme and position", matches(MD, "深色") and len(rows(d)) == 2
                and d.send("measure", MD, word)["visible"])
        d.send("clearMemory")
        assert d.state(condition=lambda s: s["sheet"])["sheet"]
        d.send("confirm")
        assert d.state(condition=lambda s: s["menuReady"] and not s["sheet"])["menuReady"]
        d.check("clear keeps theme", not rows(d) and matches(MD, "深色"))
        switch("跟随系统")
        switch("浅色")
        d.stop()
        d.launch(MD, True)
        d.check("passive changes never rearm history", matches(MD, "浅色") and not rows(d)
                and d.state()["topBlock"] == 0 and fingerprint(d.data) == original)
        d.stop()
        d.check("Bench defaults domain", info(["defaults", "read", *key]) == "light")
        subprocess.run(["defaults", "write", *key, "-string", "unknown"], check=True)
        d.launch(MD, True)
        d.check("unknown theme follows system", matches(MD, "跟随系统"))
    finally:
        d.stop()
        if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
            subprocess.run(["defaults", "delete", *key], check=True)


def hot(d):
    assert (d.data / HOT).stat().st_size == 102400
    for group in range(1, 4):
        base = d.launch(MD, True)
        d.record("base", group=group, **base)
        durations = []
        for trial in range(1, 31):
            try:
                entry = d.launch(HOT)
                close = d.send("close", HOT)
                markers = [entry[k] for k in ("sent", "received", "start", "prepared", "applied", "observed")]
                assert markers == sorted(markers)
                assert entry["pid"] == base["pid"] and entry["windows"] == 2 and close["windows"] == 1
                spans = [(b-a)/1e6 for a, b in zip(markers, markers[1:])]
                d.record("hot-md", group=group, trial=trial, afterClose=close["windows"],
                         delivery=spans[0], scheduling=spans[1], preparation=spans[2],
                         display=spans[3]+spans[4], **entry)
                durations.append((markers[-1]-markers[0])/1e6)
            except Exception as exc:
                d.record("interrupted", group=group, trial=trial, error=str(exc))
                raise
        d.stop()
        print(group, statistics.median(durations), sorted(durations)[28], max(durations),
              sum(t > 150 for t in durations), flush=True)


def section(owner, tag="initial"):
    return (f"# {owner}\n\n## Repeated heading\n\n{owner} previous\n\n"
            f"Twin paragraph identical in each section.\n\n{owner} following {tag}\n\n"
            + "".join(f"{owner} body {i:02} · Reading position and marker.\n\n" for i in range(34)))


def saves(d):
    d.trace = True
    file = d.data / MD
    original = file.read_text()
    anchor = "锚点段落 3-6"
    d.launch(MD, True)
    d.send("anchor", MD, anchor)
    d.send("focus")
    time.sleep(.15)
    initial = d.state()
    d.check("anchor", initial["top"].startswith(anchor), state=initial)

    def write(text, atomic=True):
        if atomic:
            pending = file.with_suffix(".pending")
            pending.write_text(text)
            pending.replace(file)
        else:
            file.write_text(text)
        return now()

    def check_frame(case, stamp, top, expected_version, name=MD, marker=None):
        update = d.wait("updated")
        time.sleep(.23)
        state = d.state(name)
        upper_bound = (update["observed"] - stamp) / 1e6
        # The image is evidence for visual inspection, not a timestamp for first paint.
        ok = (update["version"] == expected_version == state["version"] and
              (d.tmp / update["image"]).is_file() and state["top"].startswith(top) and
              (marker is None or update.get("visibleMarker") == "VISIBLE " + marker) and
              not state["warning"] and state["focused"] and 0 < upper_bound < 1000)
        d.check(case, ok, saved=stamp, captureUpperMs=upper_bound, update=update, state=state)
        return state

    def version(label):
        return (f"# Added {label}\n\n" + original.replace("观测记录 3-7", f"VISIBLE {label} · 观测记录 3-7"))

    for i, label in enumerate("ABC", 2):
        current = check_frame(label, write(version(label), label != "C"), anchor, i, marker=label)
    d.send("pageDown")
    down = d.state(condition=lambda s: s["top"] != current["top"] and s["fraction"] > current["fraction"])
    d.send("pageUp")
    back = d.state(condition=lambda s: s["top"].startswith(anchor))
    d.check("C scroll", down["fraction"] > current["fraction"] and down["top"] != current["top"] and
            back["top"].startswith(anchor) and back["fraction"] < down["fraction"] and
            down["focused"] and back["focused"], down=down, back=back)
    first = write(version("early"))
    time.sleep(.04)
    second = write(version("final"))
    d.record("burst", intervalMs=(second-first)/1e6)
    check_frame("coalesced", second, anchor, 5, marker="final")

    d.stop()
    # An inserted same-named sibling takes the old numeric index.
    file = d.data / HOT
    write(section("WEST"))
    d.launch(HOT, True)
    d.send("anchor", HOT, "Twin paragraph")
    d.send("focus", HOT)
    time.sleep(.15)
    before = d.state(HOT)
    d.send("snapshot", HOT)
    stamp = write(section("EAST") + section("WEST", "after"))
    repeated = check_frame("identical text", stamp, "Twin paragraph", 2, HOT)
    d.check("correct owner", before["top"].startswith("Twin paragraph") and repeated["fraction"] > .45,
            before=before, after=repeated)
    d.stop()

    # MD-08. The count and peak inset include intermediate layouts, even if a
    # search repaint changes the highlight colour without moving the text.
    file = d.data / MD
    write(original)
    start_without_history(d, MD)
    d.send("focus")
    d.send("find", MD, "Alpha")
    assert d.state(condition=lambda s: s.get("selection") == "Alpha")["focused"]
    point = d.send("measure", MD, "English text")
    assert point["visible"]
    for i, (mode, interval, final) in enumerate([("atomic", .04, "DONE"), ("in-place", .08, "Beta")], 2):
        d.send("holdLoad")
        for token in ("Test", "Read", final):
            stamp = write(original.replace("Beta", token), mode == "atomic")
            if token != final:
                time.sleep(interval)
        assert d.state(condition=lambda s: s["held"])["held"]
        # Cross the old 320 ms deadline with a prepared, still-current result.
        time.sleep(.06)
        held = d.state()
        d.send("release")
        update = d.wait("updated")
        saved = d.state(condition=lambda s: s["count"] == "1 / 1")
        end = d.send("measure", MD, "English text")
        d.check("MD-08 quiet " + mode, held["version"] == i - 1 and saved["version"] == saved["attempts"] == i
                and 0 < (update["observed"] - stamp) / 1e6 < 1000
                and d.send("measure", MD, "复制起点 " + final).get("visible")
                and all(s["focused"] and s["count"] == "1 / 1" and s.get("selection") == "Alpha"
                        and not s["warning"] and s["bannerCount"] == s["maxBannerInset"] == 0
                        for s in (held, saved)) and end["visible"] and abs(end["windowY"] - point["windowY"]) <= 1,
                held=held, saved=saved, before=point, after=end)

    for i in range(7):
        write(original + f"\n{i}\n")
        time.sleep(.07)
    writing = d.state()
    d.wait("updated")
    recovered = d.state(condition=lambda s: s["count"] == "1 / 1")
    d.check("MD-08 sustained writes", "正在写入" in writing["message"] and writing["action"] == "取消"
            and writing["version"] == 3 and writing["maxBannerInset"] > 0
            and recovered["version"] == 4 and not recovered["warning"]
            and all(s["focused"] and s.get("selection") == "Alpha" for s in (writing, recovered)),
            writing=writing, recovered=recovered)
    d.stop()


def start_without_history(d, name):
    # Independent refresh/zoom cases use the same paths and expect the
    # default position and scale. A new process alone no longer resets them.
    assert d.pid is None and d.tmp.name.startswith("glancy-bench-")
    (d.tmp / "history/positions.sqlite").unlink(missing_ok=True)
    d.launch(name, True)


def anchors(d):
    path = d.data / MD
    sample = path.read_text().split("## 第1节")[0]
    tail = "".join(f"短段 {i}\n\n" for i in range(36))

    def save(text, atomic=True):
        if atomic:
            pending = path.with_suffix(".pending")
            pending.write_text(text)
            pending.replace(path)
        else:
            path.write_text(text)
        d.wait("updated")
        time.sleep(.2)
        return d.state(condition=lambda s: s["count"] != "查找中…")

    def measure(marker):
        point = d.send("measure", MD, marker)
        assert point.get("visible"), point
        return point["y"]

    for mode in ("in-place", "atomic"):
        content = sample + tail
        path.write_text(content)
        start_without_history(d, MD)
        d.send("width", MD, 580)
        d.send("focus")
        d.send("find", MD, "表格末列值")
        assert d.state(condition=lambda s: s.get("fullyVisible")).get("fullyVisible")
        d.send("panX", MD, 120)
        time.sleep(.2)
        states = [d.state()]
        positions = [measure("Field notes")]
        for i in range(4):
            content += f"附注 {i}\n\n"
            states.append(save(content, mode == "atomic"))
            positions.append(measure("Field notes"))
        d.check("MD-03 " + mode, all(abs(y - positions[0]) <= 1 for y in positions)
                and all(s["version"] == v and s["viewport"] == 580 and s["focused"]
                        and s["count"] == "1 / 1" and s.get("selection") == "表格末列值"
                        and abs(s["offset"] - 120) < 1 and not s["visible"]
                        for v, s in enumerate(states, 1)), y=positions, states=states)
        d.stop()

    # One paragraph with explicit line breaks, much taller than the viewport.
    body = "  \n".join(f"第{i}行 · 阅读位置 🙂" for i in range(110)) + "\n\n"
    chapter = "# 第三节\n\n" + body
    prefix = tail + "![色卡](../more/outside.png)\n\n"
    suffix = "# 附录\n\n" + tail
    (d.tmp / "more").mkdir()
    (d.tmp / "deny-image").touch()
    shutil.copy(d.data / "sample.png", d.tmp / "more/outside.png")
    path.write_text(prefix + chapter + suffix)
    d.launch(MD, True)
    d.send("anchor", MD, "第0行")
    time.sleep(.2)
    d.send("holdLoad")
    path.write_text("新增段落\n\n" + prefix + chapter + suffix)
    assert d.state(condition=lambda s: s["held"])["held"]
    d.send("pageDown")
    time.sleep(.2)
    marker = "第34行"
    before = measure(marker)
    d.send("release")
    d.wait("updated")
    time.sleep(.2)
    after = measure(marker)
    d.check("scroll in long paragraph before commit", abs(after - before) <= 1, y=[before, after])
    initial = d.images_ready()
    d.send("chooseFixture")
    granted = d.state(condition=lambda s: s["picture"] == [True])
    time.sleep(.2)
    loaded = measure(marker)
    d.check("image above viewport", initial["picture"] == [False] and granted["picture"] == [True]
            and abs(loaded - after) <= 1, y=[after, loaded])
    positions = [loaded]
    for i in range(3):
        save("前文\n\n" * (i + 1) + prefix + chapter + suffix)
        positions.append(measure(marker))
    d.check("long paragraph drift", all(abs(y - before) <= 1 for y in positions), y=positions)
    section = save(prefix + "# 第三节\n\n替换内容\n\n" + suffix)
    d.check("deleted paragraph", section["top"] == "第三节" and "章节" in section["hint"], state=section)
    ratio = save(prefix + suffix)
    d.check("deleted chapter", abs(ratio["fraction"] - section["fraction"]) < .025
            and "比例" in ratio["hint"], state=ratio)
    d.send("holdLoad")
    path.write_text("插入\n\n" + prefix + suffix)
    assert d.state(condition=lambda s: s["held"])["held"]
    assert d.send("heading", MD, "附录")["index"] >= 0
    d.send("copy", MD, "附录")
    y = measure("附录")
    d.send("release")
    d.wait("updated")
    time.sleep(.2)
    final = d.state()
    d.check("new jump and selection", abs(measure("附录") - y) <= 1 and final["bodySelection"] == 2
            and not final["hint"], state=final)
    d.send("anchor", MD, "插入")
    d.send("hold", MD, "插入")
    assert d.state(condition=lambda s: s["held"])["held"]
    d.send("heading", MD, "附录")
    d.send("copy", MD, "附录")
    y = measure("附录")
    save("更新\n\n插入\n\n" + prefix + suffix)
    d.send("release")
    time.sleep(.15)
    late = d.state()
    d.check("pending search across save respects new selection", late["count"] == "1 / 1"
            and late["selection"] == "附录" and late["top"] == "附录"
            and abs(measure("附录") - y) <= 1, state=late)


def continuity(d):
    path = d.data / MD
    source = path.read_text()
    word = "维护成本"
    title = "# 阅读测试\n\n"
    single = title + "成本估算 · 维护成本\n\n" + source
    path.write_text(single)
    d.launch(MD, True)
    d.send("focus")

    def save(text):
        pending = path.with_suffix(".pending")
        pending.write_text(text)
        pending.replace(path)
        d.wait("updated")
        return d.state(condition=lambda s: s["count"] != "查找中…")

    def find(key, name=MD):
        d.send("find", name, key)
        return d.state(name, lambda s: s.get("selection") == key and s.get("fullyVisible"))

    first = find(word)
    after = save("无关内容\n\n" + single)
    d.check("unique after save", first["count"] == after["count"] == "1 / 1"
            and after.get("selection") == word and after.get("fullyVisible")
            and after["focused"] and first["top"] == after["top"], before=first, after=after)
    d.send("anchor", MD, "锚点段落")
    away = save("另一段\n\n" + single)
    d.check("refresh away from hit", away["top"].startswith("锚点段落")
            and away["count"] == "1 / 1" and not away.get("visible"), state=away)
    d.send("copy", MD, "段落 Alpha")
    selected = d.state()
    preserved = save(single)
    d.check("user selection after save", selected["bodySelection"] > len(word)
            and selected["bodySelection"] == preserved["bodySelection"]
            and preserved["count"] == "1 / 1", state=preserved)

    # Navigation cannot take over an explicit selection. Deselect as a reader
    # would before testing the automatic selection and its cleanup below.
    d.send("next")
    d.check("explicit selection survives navigation", d.send("copySelection")["copy"].startswith("段落 Alpha")
            and d.state()["bodySelection"] == preserved["bodySelection"])
    assert d.send("overlap", MD, "clear")["length"] == d.state()["bodySelection"] == 0
    d.send("find")
    pair = title + "甲项维护成本，乙项维护成本\n\n" + source
    save(pair)
    find(word)
    d.send("next")
    second = d.state()
    revised = "丙项维护成本\n\n" + pair
    third = save(revised)
    d.check("same occurrence", second["count"] == "2 / 2" and third["count"] == "3 / 3"
            and third.get("local") == second["local"] and third.get("selection") == word
            and third["focused"] and third["top"] == second["top"], before=second, after=third)
    fewer = save(revised.replace("，乙项维护成本", ""))
    d.check("deleted current", fewer["index"] == -1 and fewer["count"] == "共 2 处"
            and fewer["top"] == third["top"], state=fewer)
    d.send("next")
    resumed = d.state()
    d.check("continue at viewport", resumed["index"] == 1, state=resumed)
    none = save(title + source)
    d.check("deleted all", none["count"] == "无匹配" and none["index"] == -1, state=none)

    for key in ["表格末列值", "代码末尾词"]:
        d.send("width", MD, 860)
        wide = find(key)
        d.send("width", MD, 580)
        narrow = d.state(condition=lambda s: s["viewport"] == 580 and s.get("fullyVisible")
                         and s["offset"] > wide["offset"], timeout=.6)
        d.check("resize " + key, wide.get("fullyVisible") and narrow.get("fullyVisible")
                and narrow["viewport"] == narrow["width"] == 580 and narrow["outerX"] == 0
                and narrow["offset"] > wide["offset"] and narrow["count"] == "1 / 1",
                wide=wide, narrow=narrow)
        d.check("other block " + key, len(wide["otherOffsets"]) == len(narrow["otherOffsets"]) == 1
                and abs(wide["otherOffsets"][0] - narrow["otherOffsets"][0]) < 1, wide=wide, narrow=narrow)
        d.send("anchor", MD, "锚点段落")
        d.state(condition=lambda s: not s["mounted"])
        time.sleep(.15)
        away = d.state()
        d.check("stay away " + key, not away["mounted"] and away["top"].startswith("锚点段落"), state=away)
        d.send("anchor", MD, "阅读测试")
        back = d.state(condition=lambda s: s["mounted"] and s["fullyVisible"])
        d.check("remount " + key, back["mounted"] and back["selection"] == key and back["fullyVisible"]
                and back["offset"] > 0 and back["outerX"] == 0, state=back)
        d.send("scrollLeft")
        d.send("width", MD, 560)
        time.sleep(.15)
        manual = d.state()
        d.check("manual scroll " + key, abs(manual["offset"]) < 1 and not manual["visible"], state=manual)
        # The earlier remount test covers following a hit. Once the user
        # pans away horizontally, remounting must not re-enable following.
        d.send("anchor", MD, "锚点段落")
        detached = d.state(condition=lambda s: not s.get("mounted", True))
        d.send("anchor", MD, "阅读测试")
        d.state(condition=lambda s: s.get("mounted", False))
        time.sleep(.15)
        returned = d.state()
        d.check("manual pan survives remount " + key,
                detached.get("mounted") is False and returned.get("mounted") is True
                and returned["count"] == "1 / 1" and returned["outerX"] == 0
                and abs(returned["offset"] - manual["offset"]) < 1,
                manual=manual, returned=returned)
        # Explicit navigation must still reveal the same hit.
        d.send("next")
        revealed = d.state(condition=lambda s: s.get("fullyVisible", False))
        d.check("resume after manual pan " + key, revealed.get("fullyVisible")
                and revealed.get("selection") == key and revealed["offset"] > 0,
                state=revealed)
        d.send("find")
        d.send("width", MD, 580)
        direct = find(key)
        d.check("narrow first " + key, direct.get("fullyVisible") and direct["outerX"] == 0, state=direct)
        # A save rebuilds the attachment. A nonzero offset detects both a
        # forced reveal of the old hit and an unintended reset to the left.
        d.send("panX", MD, 120)
        panned = d.state(condition=lambda s: s.get("mounted") and s.get("visible") is False
                         and abs(s.get("offset", -1) - 120) < 1)
        d.check("pan before save " + key,
                panned.get("mounted") and panned.get("selection") == key
                and panned.get("visible") is False and abs(panned["offset"] - 120) < 1,
                state=panned)
        save(path.read_text() + "\n\n与查找无关的附注。\n")
        d.state(condition=lambda s: s.get("mounted") and s.get("count") == "1 / 1")
        time.sleep(.15)
        updated = d.state()
        d.check("pan survives external save " + key,
                updated["version"] > panned["version"] and updated.get("mounted")
                and updated["count"] == "1 / 1" and updated["outerX"] == 0
                and updated.get("selection") == key and updated.get("visible") is False
                and abs(updated["offset"] - panned.get("offset", -1)) < 1,
                before=panned, after=updated)
        d.send("next")
        resumed = d.state(condition=lambda s: s.get("fullyVisible"))
        d.check("resume after external save " + key,
                resumed.get("fullyVisible") and resumed.get("selection") == key
                and resumed["count"] == "1 / 1" and resumed["offset"] > 120,
                state=resumed)
    d.launch(HOT)
    other = find("English", HOT)
    d.send("rapid", MD, "表格末列值")
    final = d.state(condition=lambda s: s.get("selection") == "表格末列值")
    d.check("rapid and independent", final["count"] == "1 / 1" and final.get("selection") == "表格末列值"
            and other.get("selection") == d.state(HOT).get("selection") == "English", state=final, other=other)

    def hold():
        d.send("hold", MD, "English")
        assert d.state(condition=lambda s: s["held"])["held"]

    hold()
    d.send("anchor", MD, "锚点段落")
    d.send("release")
    moved = d.state()
    d.check("interrupted jump", moved["top"].startswith("锚点段落") and moved["count"] == "1 / 1"
            and not moved["visible"], state=moved)
    hold()
    find("代码末尾词")
    d.send("release")
    late = d.state()
    d.check("late query", late["count"] == "1 / 1" and late.get("selection") == "代码末尾词"
            and late["fullyVisible"], state=late)
    hold()
    d.send("find")
    d.send("release")
    cleared = d.state()
    d.check("cleared query", not cleared["count"] and not cleared["hits"]
            and not cleared["bodySelection"], state=cleared)
    hold()
    save(title + source.replace("English", "中文"))
    d.send("release")
    revised = d.state()
    d.check("late revision", revised["count"] == "无匹配" and not revised["hits"], state=revised)
    hold()
    d.send("reopen")
    d.wait("ready")
    find("Alpha")
    d.send("release")
    reopened = d.state()
    d.check("close during search and load", reopened["windows"] == 2 and reopened["version"] == 1
            and reopened.get("selection") == "Alpha" and reopened["count"] == "1 / 1"
            and d.state(HOT).get("selection") == "English", state=reopened)

    # Reflow from the top puts the previous table just outside TextKit's
    # reported range, but still inside the attachment mounting margin.
    d.send("size", MD, "860x710")
    table = find("表格末列值")
    find("代码末尾词")
    d.send("top")
    top = d.state()
    d.send("width", MD, 580)
    narrow = d.state(condition=lambda s: s["viewport"] == 580 and s.get("fullyVisible"))
    d.check("keep adjacent table across reflow from top",
            top["topBlock"] == 0 and table["offset"] > 0 and narrow.get("selection") == "代码末尾词"
            and narrow.get("fullyVisible") and all(len(s["otherOffsets"]) == 1
            and abs(s["otherOffsets"][0] - table["offset"]) < 1 for s in (top, narrow)),
            table=table, top=top, narrow=narrow)


def unicode_images(d):
    # U+0301 can join the preceding slash into one Swift Character.
    folder = d.data / "图"
    folder.mkdir()
    outside = d.tmp / "\u0301other"
    outside.mkdir()
    for image in [folder / "\u0301pic.png", folder / "Cafe\u0301.png", outside / "card.png"]:
        shutil.copy(d.data / "sample.png", image)
    (d.data / "linked.png").symlink_to("../\u0301other/card.png")
    source = ("![组合](图/%CC%81pic.png)\n\n![重音](图/Cafe\u0301.png)\n\n"
              "![父级](../%CC%81other/card.png)\n\n![链接](linked.png)\n\n")
    (d.data / MD).write_text(source + "Unicode 路径测试，正文仍然可读。\n\n" * 60)
    d.launch(MD, True)
    state = d.images_ready()
    d.check("combining marks preserve local filenames", state["picture"][:2] == [True, True], state=state)
    d.check("combining marks cannot hide a parent component",
            state["picture"][2:] == [True, True] and not any(state["imageReasons"][2:])
            and not state["sheet"], state=state)
    d.stop()


def html_images(d):
    source = """# Field notes · HTML 图片

<img src="sample.png" alt="独立色卡">

内联🙂<img alt='子目录' src='图%20片/色卡.png' />正文

| 颜色 | 内容 |
| --- | --- |
| <img src="inside.png" alt="表内"> | ~~旧值~~末列 |
| <img src="alias.png" alt="越界"> | 外部 |

- [x] ~~完成~~
  - [ ] 待办

<img src="gone.png" alt="缺图">

<img src="https://example.invalid/r.png" alt="远程">

<img src="sample.png" onerror="run()">

<script>保留源码</script>

""" + "正文仍可读。\n\n" * 60
    path = d.data / MD
    path.write_bytes(source.replace("\n", "\r\n").encode("utf-8-sig"))
    d.launch(MD, True)
    first = d.images_ready()
    d.check("HTML image policy", first["picture"] == [True] * 3 + [False] * 3 and not first["sheet"]
            and all(word in x for word, x in zip(["未授权", "缺失", "远程"], first["imageReasons"][3:])),
            state=first)
    time.sleep(.15)
    d.check("painted HTML cards", d.send("cards", MD, 3)["rows"] == 3)
    copied = d.send("copy", MD, "Field notes~待办")["copy"]
    d.check("HTML copy and read-only tasks", copied == "Field notes · HTML 图片\n独立色卡\n内联🙂子目录正文\n"
            "颜色\t内容\n表内\t旧值末列\n越界\t外部\n☑  完成\n    ☐  待办", copied=copied)
    d.send("chooseFixture")
    granted = d.state(condition=lambda s: s["picture"][3])
    d.check("HTML image grant", granted["picture"] == [True] * 4 + [False] * 2, state=granted)
    d.send("find", MD, "保留源码")
    d.state(condition=lambda s: s.get("selection") == "保留源码")
    path.write_text("前言\n\n" + source)
    d.wait("updated")
    after = d.state(condition=lambda s: s.get("selection") == "保留源码" and not s["pendingImages"])
    d.check("HTML search and grant after LF refresh", after["picture"] == granted["picture"]
            and after["hits"] == 1 and after["visible"], state=after)
    d.stop()


def local_images(d):
    card = d.data / "sample.png"
    gif = d.data / "still.gif"
    info(["/usr/bin/sips", "-s", "format", "gif", str(card), "--out", str(gif)])
    (d.data / "elsewhere.png").symlink_to(d.tmp / "more/outside.png")
    os.mkfifo(d.data / "pipe.png")
    with (d.data / "huge.png").open("wb") as large:
        large.truncate(21 * 1024 * 1024)
    refs = [str(card), gif.as_uri(), "./../more/outside.png", "elsewhere.png", "escape/outside.png",
            "../data/../more/outside.png", "pipe.png", "/dev/null", "huge.png"]
    source = "# 本地图片路径与文件类型\n\n" + "".join(f"![测试](<{ref}>)\n\n" for ref in refs)
    (d.data / MD).write_text(source + "正文。\n\n" * 60)
    d.launch(MD, True)
    state = d.images_ready()
    d.check("Absolute, GIF, file URL, parent, links, pipe, device and size limit",
            state["picture"] == [True] * 6 + [False] * 3 and not state["sheet"]
            and all("普通文件" in reason for reason in state["imageReasons"][6:8])
            and "限制" in state["imageReasons"][-1], state=state)
    d.stop()


def images(d):
    card = d.data / "sample.png"
    folder = d.data / "图 片"
    folder.mkdir()
    shutil.copy(card, folder / "色卡.png")
    (d.tmp / "more").mkdir()
    shutil.copy(card, d.tmp / "more/outside.png")
    shutil.copy(card, d.tmp / "more/wrong.png")
    (d.data / "alias.png").symlink_to("../more/outside.png")
    (d.data / "inside.png").symlink_to("图 片/色卡.png")
    (d.data / "escape").symlink_to("../more")
    (d.data / "cycle.png").symlink_to("cycle.png")
    (d.data / "broken.png").write_bytes(b"broken")
    shutil.copy(card, d.data / "denied.png")
    (d.data / "denied.png").chmod(0)
    (d.data / "folder.png").mkdir()
    # One red pixel in lossless WebP.
    (d.data / "tiny.webp").write_bytes(base64.b64decode("UklGRhwAAABXRUJQVlA4TA8AAAAvAAAAAAcQ/Y/+ByKi/wEA"))
    info(["/usr/bin/sips", "-s", "format", "jpeg", str(card), "--out", str(d.data / "card.jpg")])
    path = d.data / MD
    (d.tmp / "deny-image").touch()
    info(["/usr/bin/sips", "-s", "format", "tiff", str(card), "--out", str(d.data / "file.tiff")])
    (d.data / "file.tiff").rename(d.data / "file.svg")
    # Keep the JPEG above the 84 pt failure cards so all 4 / 7 swatches fit in one frame.
    source = """# Field notes · 图片与正文

![小图](tiny.webp) ![照片](card.jpg)

同目录 ![图一](sample.png)

子目录 ![图二](图%20片/色卡.png)

| 观测 | 说明 |
| --- | --- |
| ![图三](inside.png) | 色卡 |
| ![外部](alias.png) | 目录外 |

正文 ![父级](../more/outside.png)

重复 ![越界](escape/outside.png)

![缺图](gone.png) ![坏图](broken.png) ![远程](https://example.invalid/r.png)

![格式](file.svg) ![循环](cycle.png) ![路径](file://server/sample.png)

![拒读](denied.png) ![目录](folder.png)

""" + "读者仍能查看正文。\n\n" * 60
    path.write_text(source)
    d.launch(MD, True)
    first = d.images_ready()
    expected = [True] * 5 + [False] * 11
    reasons = first["imageReasons"]
    d.check("automatic and denied images", first["picture"] == expected and not first["sheet"]
            and all("未授权" in x for x in reasons[5:8]) and "未授权" in reasons[14] and "普通文件" in reasons[15]
            and all(word in x for word, x in zip(["缺失", "解码", "远程", "格式", "循环", "路径"], reasons[8:14])),
            state=first)
    time.sleep(.15)
    rows = d.send("cards", MD, 4)["rows"]
    d.check("painted inline and table cards", rows == 4, rows=rows)
    copied = d.send("copy", MD, "同目录~重复 ")["copy"]
    d.check("copy alt across table", copied == "同目录 图一\n子目录 图二\n观测\t说明\n图三\t色卡\n外部\t目录外\n正文 父级\n重复 越界",
            copied=copied)
    d.send("chooseFixture", MD, "cancel")
    assert d.send("chooseFixture", MD, "wrong")["mismatch"]
    d.check("cancel and mismatch", d.images_ready()["picture"] == first["picture"])
    d.send("holdLoad")
    d.send("chooseFixture")
    assert d.state(condition=lambda s: s["held"])["held"]
    path.write_text(source + "更新\n")
    d.wait("updated")
    d.send("release")
    d.check("stale grant discarded", d.images_ready()["picture"] == first["picture"])
    d.send("chooseFixture")
    granted = d.state(condition=lambda s: s["picture"][5])
    expected[5:8] = [True] * 3
    d.check("grant repeated references", granted["picture"] == expected, state=granted)
    time.sleep(.15)
    rows = d.send("cards", MD, 7)["rows"]
    d.check("painted after grant", rows == 7, rows=rows)
    path.write_text(source)
    d.wait("updated")
    d.check("grant survives refresh", d.images_ready()["picture"] == expected)
    (d.data / HOT).write_text(source)
    d.send("openSample", MD, HOT)
    assert d.wait("ready")["file"] == HOT
    d.check("independent grants", d.images_ready(HOT)["picture"] == first["picture"])
    (d.tmp / "more/wrong.png").replace(d.tmp / "more/outside.png")
    path.write_text(source + "替换\n")
    d.wait("updated")
    d.check("replacement revokes grant", d.images_ready()["picture"] == first["picture"])
    d.send("chooseFixture")
    assert d.state(condition=lambda s: s["picture"] == expected)["picture"] == expected
    assert d.send("trackImages")["tracked"] > len(expected)
    d.send("close")
    d.send("openSample", HOT, MD)
    d.wait("ready")
    d.check("reopen requires selection", d.images_ready()["picture"] == first["picture"])
    time.sleep(3)
    released = d.images_ready()
    d.check("released images and selection", not released["retained"], state=released)
    d.stop()
    unicode_images(d)
    html_images(d)
    (d.tmp / "deny-image").unlink()
    local_images(d)
    local_resolution(d)


def files(d):
    path = d.data / MD
    original = path.read_bytes()
    path.write_bytes(b"")
    empty = d.launch(MD, True, event=("emptyDocument", "error"))
    d.check("initial empty Markdown", empty["event"] == "emptyDocument"
            and "此文件暂无内容" in empty["reason"], result=empty)
    path.write_bytes(original)
    d.wait("updated")
    path.write_bytes(b"\xff")
    error = d.wait("error")
    d.check("invalid UTF-8 keeps previous version", "UTF-8" in error["reason"]
            and "上次读取" in error["reason"] and d.state()["top"].startswith("阅读实验"), result=error)
    path.write_bytes(original)
    d.wait("updated")
    path.rename(d.data / "moved.md")
    missing = d.wait("error")
    d.check("moved original", "原文件已不可用" in missing["reason"]
            and not path.exists() and d.state()["top"].startswith("阅读实验"), result=missing)

    # Let the bounded rebind attempts expire, then recover by activating
    # the document. A read-only recheck of unchanged metadata must do no work.
    time.sleep(7.25)
    old = d.state()
    (d.data / "moved.md").rename(path)
    time.sleep(.55)
    d.check("missing path stops polling", d.state()["attempts"] == old["attempts"]
            and old["action"] == "重试" and old["version"] == 3, state=old)
    d.send("recheck")
    d.wait("updated")
    restored = d.state()
    d.send("recheck")
    time.sleep(.4)
    d.check("reactivate only if changed", restored["version"] == 4 and not restored["warning"]
            and restored["attempts"] == d.state()["attempts"], state=restored)

    # Atomic replacement with the same length and modification time.
    pending = path.with_suffix(".pending")
    pending.write_bytes(original.replace(b"English", b"Updated"))
    stamp = path.stat().st_mtime_ns
    os.utime(pending, ns=(stamp, stamp))
    pending.replace(path)
    d.wait("updated")
    d.send("find", MD, "Updated")
    match = d.state(condition=lambda s: s.get("selection") == "Updated")
    d.check("replacement identity", match["version"] == 5 and match.get("selection") == "Updated", state=match)
    path.write_bytes(b"intermediate\n\n" + original)
    time.sleep(.16)
    path.write_bytes(original)
    saved = fingerprint(d.data)
    d.wait("updated")
    time.sleep(.3)
    final = d.state()
    d.check("subsequent burst commits only final write", final["version"] == 6
            and final["count"] == "无匹配" and fingerprint(d.data) == saved, state=final)

    path.chmod(0)
    denied = d.wait("error")
    failed = d.state()
    d.check("permission lost", "没有读取权限" in denied["reason"] and "上次读取" in denied["reason"]
            and failed["version"] == 6 and failed["action"] == "重试", state=failed)
    path.chmod(0o644)
    d.wait("updated")
    d.send("find", MD, "English")
    assert d.state(condition=lambda s: s.get("selection") == "English").get("selection") == "English"
    path.write_bytes(b"")
    d.wait("error")
    blank = d.state()
    d.check("empty update needs confirmation", blank["version"] == 7 and blank["action"] == "查看空版本"
            and blank.get("selection") == "English", state=blank)
    d.send("notice")
    d.wait("emptyDocument")
    viewed = d.state()
    d.check("view confirmed empty version", viewed["version"] == 8 and not viewed["hits"]
            and not viewed.get("top") and not viewed["action"], state=viewed)
    path.write_bytes(original)
    d.wait("updated")

    d.send("holdLoad")
    path.write_bytes(original.replace(b"English", b"Changed"))
    loading = d.state(condition=lambda s: s["held"] and s["action"] == "取消")
    assert loading["held"] and loading["action"] == "取消"
    d.send("notice")
    d.send("release")
    cancelled = d.state()
    d.check("cancel refresh rejects delayed result", "正在更新文档" in loading["message"]
            and cancelled["version"] == 9 and cancelled["hits"] == 1
            and cancelled["action"] == "重试" and "取消" in cancelled["message"], loading=loading, state=cancelled)
    d.send("notice")
    d.wait("updated")
    retried = d.state(condition=lambda s: s["count"] == "无匹配")
    d.check("manual retry", retried["version"] == 10 and not retried["warning"]
            and retried["count"] == "无匹配", state=retried)

    d.send("holdOpen", MD, HOT)
    opening = d.state(HOT, lambda s: s["held"] and s["action"] == "取消")
    assert opening["held"] and opening["action"] == "取消"
    d.launch(MD, event="focused")
    closed = d.send("notice", HOT)
    d.send("release")
    d.check("cancel slow first read", closed["windows"] == 1 and d.state()["version"] == 10, state=closed)
    other = d.data / HOT
    content = other.read_bytes()
    other.unlink()
    d.send("openSample", MD, HOT)
    first = d.wait("error")
    recovered = "@" + str(first["readerID"])
    registered = d.send("registry", HOT)
    d.check("missing on first open", "找不到文件" in first["reason"] and "上次读取" not in first["reason"]
            and d.state(recovered)["action"] == "重试" and not other.exists()
            and first["windows"] == 2 and registered["readerID"] == first["readerID"]
            and len(registered["entries"]) == 1, result=first, registry=registered)
    other.write_bytes(content)
    ready = d.wait("ready")
    closed = d.send("close", recovered)
    removed = d.send("registry", HOT)
    d.check("recovered reader unregistered on close", ready["readerID"] == closed["readerID"] == first["readerID"]
            and ready["version"] == 1 and closed["detached"] and closed["windows"] == 1
            and not removed["entries"] and d.state()["version"] == 10, ready=ready, close=closed, registry=removed)

    marker = "NAV-02 current copy"
    other.write_bytes(f"# {marker}\n\n".encode() + content)
    try:
        other.chmod(0)
        d.send("openSample", MD, HOT)
        denied = d.wait("error")
        target = "@" + str(denied["readerID"])
        registered = d.send("registry", HOT)
        state = d.state(target)
        d.check("permission denied on first open", "没有读取权限" in denied["reason"]
                and denied["version"] == 0 and state["action"] == "重试" and target != recovered
                and denied["windows"] == 2 and registered["readerID"] == denied["readerID"]
                and len(registered["entries"]) == 1 and registered["entries"][0]["visible"]
                and registered["entries"][0]["attached"], result=denied, state=state, registry=registered)
        # Restoring permissions can itself trigger a read. Prove the button
        # requests one independently while the file is still unreadable.
        retry = d.send("notice", target)
        again = d.wait("error")
        d.check("retry targets denied reader", retry["action"] == "重试" and "没有读取权限" in again["reason"]
                and retry["readerID"] == again["readerID"] == denied["readerID"], retry=retry, result=again)
    finally:
        other.chmod(0o644)
    retry = d.send("notice", target)
    ready = d.wait("ready")
    state = d.state(target)
    d.check("retry reads current copy", retry["action"] == "重试" and not state["warning"]
            and retry["readerID"] == ready["readerID"] == denied["readerID"] and state["top"] == marker,
            retry=retry, ready=ready, state=state)
    other.unlink()
    missing = d.wait("error")
    closed = d.send("close", target)
    time.sleep(3)
    remaining = d.state()
    d.check("close during missing-file retries", closed["detached"] and remaining["windows"] == 1
            and remaining["version"] == 10 and not remaining["retained"] and closed["windows"] == 1
            and missing["readerID"] == closed["readerID"] == denied["readerID"],
            close=closed, missing=missing, state=remaining)

    # Keep the system reopen outside the original three-second lifetime check.
    d.send("openSample", MD, HOT)
    error = d.wait("error")
    target = "@" + str(error["readerID"])
    other.write_bytes(content)
    ready = d.wait("ready")
    d.send("find", target, "English")
    before = d.state(target, lambda s: s.get("selection") == "English")
    opened = d.launch(HOT, event=("focused", "ready"))
    after = d.state(target)
    registered = d.send("registry", HOT)
    d.check("reopen recovered path reuses reader", opened["event"] == "focused" and opened["windows"] == 2
            and error["readerID"] == ready["readerID"] == opened["readerID"] and len(registered["entries"]) == 1
            and before.get("selection") == "English" and all(before[k] == after[k]
            for k in ("window", "version", "top", "count", "selection")), opened=opened, registry=registered,
            before=before, after=after)
    assert d.send("close", target)["windows"] == 1


def in_front(window):
    # A background app can report a first ordered window even on another Space.
    return (window["front"] and window["active"] and window["onActiveSpace"]
            and window["key"] and window["main"])


def round_trips(d):
    arch, spec = "Glancy_架构设计.md", "v1.0.md"
    docs = ROOT.parents[1] / "docs"
    (d.data / "prd").mkdir()
    for file in [arch, "prd/" + spec]:
        shutil.copyfile(docs / file, d.data / file)
    d.launch(arch, True, foreground=True)
    d.send("size", arch, "920x760")
    time.sleep(.3)
    assert d.send("clickLink", arch, "初版 PRD")["activated"]
    assert d.wait("ready")["file"] == spec
    time.sleep(.3)
    initial = {name: d.state(name) for name in [arch, spec]}
    for _ in range(3):
        for source, label, target in [(spec, "架构设计", arch), (arch, "初版 PRD", spec)]:
            assert d.send("clickLink", source, label)["activated"]
            now = d.state(target, lambda s: in_front(d.send("navigation", target)))
            d.check("round trip " + label, in_front(d.send("navigation", target)) and now["windows"] == 2
                    and not d.state(source)["sheet"] and all(now.get(k) == initial[target].get(k)
                    for k in ("window", "topBlock", "selection", "count", "fraction")), state=now)
    assert d.send("close", arch)["windows"] == 1
    assert d.send("clickLink", spec, "架构设计")["activated"]
    reopened = d.wait("ready")
    d.check("reopen closed parent", reopened["file"] == arch and reopened["windows"] == 2
            and d.state(arch)["window"] != initial[arch]["window"], state=reopened)
    d.stop()


def links(d):
    round_trips(d)
    md, pdf, second = "方案.md", "报告.pdf", "说明 (一).MaRkDown"
    folder = d.data / "资料"
    folder.mkdir()
    shutil.copy(d.data / PDF, folder / pdf)
    (folder / second).write_text(section("前言") + section("参考 章节"))
    other = d.tmp / "同级"
    other.mkdir()
    nearby = "咖啡 Café 100%.md"
    (other / "outside.md").write_text(section("outside"))
    (other / nearby).write_text(section("开篇") + section("目的地"))
    (d.data / nearby).write_text(section("同名"))
    (d.data / "内部.md").symlink_to("资料/" + second)
    (d.data / "循环.md").symlink_to("循环.md")
    (d.data / "跨界").symlink_to("../同级")
    (d.data / "原地").symlink_to(".")
    (d.data / "特殊.md").mkdir()
    os.mkfifo(d.data / "队列.md")
    (d.data / "拒绝.md").write_text(section("涉及读取权限的文档"))
    (d.data / "拒绝.md").chmod(0)
    (d.tmp / "outside.md").write_text(section("outside"))
    (d.data / "外部.md").symlink_to(d.tmp / "outside.md")
    website = "https://example.invalid/report?q=42#cost"
    long_url = website.split("#")[0] + "&text=" + "x" * 300 + "#last"
    source = d.data / md
    text = ("""# 方案

[中文标题](#成本%20估算) [第二节](#成本-估算-1)

| 相关章节 |
| --- |
| [表中链接](#成本-估算-1) |

""" + section("概览") + "# 成本 估算\n\n第一节\n\n" + section("细节")
            + f"""# 成本 估算

第二节正文

## 成本估算

[查看报告](./资料/报告.pdf) [查看说明](资料/说明%20(一).MaRkDown#参考-章节)

[好像是本地文件]({website}) [长地址]({long_url}) [标题缺失](#missing) [文件缺失](没有.md)
[无权限](拒绝.md) [越界](外部.md) [脚本](javascript:run) [程序](tool.app) [无效片段](报告.pdf#part=3)
[循环](循环.md) [换层](原地/../outside.md) [目录跳出](跨界/咖啡%20Café%20100%25.md)
[管道](队列.md) [伪装目录](特殊.md) [绝对](/tmp/拒绝.md) [文件网址](file:///tmp/拒绝.md)
[内部别名](内部.md) [上级](../同级/outside.md) [缺失上级](../不存在.md)
[同级文档](../同级/咖啡%20Cafe%CC%81%20100%25.md#目的地)
[多层返回](资料/../../同级/咖啡%20Café%20100%25.md) [同名本地](咖啡%20Café%20100%25.md)

""" + section("附录"))
    source.write_text(text)
    before = fingerprint(folder)

    def activate(label):
        assert d.send("link", md, label).get("activated"), label

    def dismiss(accept=False):
        state = d.state(md, lambda s: s["sheet"])
        assert state["sheet"], state
        dialog = d.send("confirm" if accept else "dismiss", md)
        assert dialog.get("visible"), dialog
        return "\n".join(dialog["labels"])

    def top(title):
        state = d.state(md, lambda s: s["top"] == title)
        d.check("position " + title, state["top"] == title and state["afterTK2"], state=state)
        return state

    d.launch(md, True, foreground=True)
    initial = d.state(md)
    d.check("no automatic actions", not initial["sheet"] and initial["windows"] == 1 and not initial["handoffs"])
    assert d.send("clickLink", md, "表中链接").get("activated")
    duplicate = top("成本 估算")
    activate("中文标题")
    first = top("成本 估算")
    activate("第二节")
    again = top("成本 估算")
    d.check("distinct duplicate headings", first["fraction"] < duplicate["fraction"]
            and first["topBlock"] < duplicate["topBlock"] == again["topBlock"],
            first=first, duplicate=duplicate, second=again)
    d.send("find", md, "第二节正文")
    assert d.state(md, lambda s: s["hits"] == 1)["hits"] == 1
    assert d.send("heading", md, "成本估算")["index"] > 0
    original = top("成本估算")
    assert d.send("clickLink", md, "查看报告").get("activated")
    opened = d.wait("ready")
    report = d.send("navigation", pdf)
    d.check("T04 open report", opened["file"] == pdf and opened["windows"] == 2 and in_front(report),
            state=report)
    d.send("enterPage", pdf, 42)
    page = d.state(pdf, lambda s: s["page"] == 42)
    d.send("find", pdf, "维护成本")
    match = d.state(pdf, lambda s: s["selection"] == "维护成本")
    number = d.send("copy", pdf, "72846")["copy"]
    d.check("T04 page field, find and copy", page["page"] == match["page"] == 42
            and match["selection"] == "维护成本" and number == "72846", state=match)
    for _ in range(4):
        d.send("activate", md)
        source_window = d.send("navigation", md)
        assert in_front(source_window), source_window
        assert d.send("clickLink", md, "查看报告").get("activated")
        # The focus callback can arrive during mouse tracking. Sample reading state
        # after the window becomes key, then verify it is still in front.
        d.state(pdf, lambda _: in_front(d.send("navigation", pdf)))
        same = {**d.state(pdf), **d.send("navigation", pdf)}
        d.check("reuse report and reading state", same["file"] == pdf and same["windows"] == 2
                and same["window"] == page["window"] and same["page"] == 42 and same["hits"] == match["hits"]
                and same["count"] == match["count"] == "1 / 1" and same["selection"] == number
                and same["bodyFocused"] and in_front(same), state=same, page=page)
    closed = d.send("close", pdf)
    returned = top("成本估算")
    d.check("T04 continue reading", closed["detached"] and returned["windows"] == 1
            and returned["hits"] == original["hits"] == 1 and returned["index"] == original["index"])
    source.write_text(section("新增一") + section("新增二") + text)
    d.wait("updated")
    restored = top("成本估算")
    source.chmod(0)
    error = d.wait("error")
    old = top("成本估算")
    d.check("T04 keep old version", restored["version"] == old["version"] == 2
            and "文件更新失败，当前显示上次读取的内容" in error["reason"], error=error)
    source.chmod(0o600)
    d.wait("updated")
    top("成本估算")
    activate("查看说明")
    assert d.wait("ready")["file"] == second
    linked = d.state(second)
    d.check("relative MD with anchor", linked["top"] == "参考 章节" and linked["windows"] == 2, state=linked)
    d.check("targets unchanged", fingerprint(folder) == before)
    activate("内部别名")
    assert d.wait("focused")["file"] == second
    d.check("safe symlink keeps open Markdown and anchor", d.state(second)["top"] == linked["top"]
            and d.state(second)["window"] == linked["window"])
    (folder / second).unlink()
    (folder / second).symlink_to(d.tmp / "outside.md")
    d.wait("error")
    replaced = d.state(second)
    d.check("no symlink escape on refresh", replaced["warning"] and replaced["version"] == 1
            and replaced["top"] == linked["top"], state=replaced)
    d.send("close", second)
    for label, expected in [("标题缺失", "标题"), ("文件缺失", "找不到"), ("无权限", "权限"),
                            ("越界", "符号链接"), ("换层", "符号链接"), ("目录跳出", "符号链接"),
                            ("循环", "符号链接"), ("管道", "普通文件"), ("伪装目录", "普通文件"),
                            ("缺失上级", "找不到"), ("绝对", "不受支持"), ("文件网址", "不受支持"), ("脚本", "不受支持"), ("程序", "仅支持"), ("无效片段", "不受支持")]:
        activate(label)
        message = dismiss()
        state = d.state(md, lambda s: not s["sheet"])
        d.check(label, expected in message and state["windows"] == 1 and state["top"] == "成本估算"
                and not state["handoffs"], message=message, state=state)
    for selected in ("", md, "拒绝.md"):
        d.send("linkSelection", md, selected)
        activate("无权限")
        assert d.state(md, lambda s: s["sheet"])["sheet"]
        if selected: (d.data / "拒绝.md").chmod(0o600)
        assert "选择文件" in dismiss(True)
        if selected == md:
            time.sleep(.4)
            d.check("permission picker rejects wrong file", "不符" in dismiss())
            (d.data / "拒绝.md").chmod(0)
        elif selected:
            d.check("permission picker revalidates the intended file", d.wait("ready")["file"] == selected)
            d.send("close", selected)
        else:
            assert not d.state(md, lambda s: not s["sheet"])["sheet"]
            d.check("permission cancel preserves source", d.state(md)["windows"] == 1)
    activate("上级")
    assert d.wait("ready")["file"] == "outside.md"
    d.send("close", "outside.md")
    activate("同级文档")
    assert unicodedata.normalize("NFC", d.wait("ready")["file"]) == nearby
    assert d.state(nearby)["top"] == "目的地"
    d.send("focus", nearby)
    d.send("find", nearby, "目的地")
    state = d.state(nearby, lambda s: s.get("selection") == "目的地")
    activate("多层返回")
    assert unicodedata.normalize("NFC", d.wait("focused")["file"]) == nearby
    back = d.state(nearby)
    d.check("sibling composed name and anchor, preserve live match", state["selection"] == "目的地" and all(back[k] == state[k] for k in
            ("window", "fraction", "count", "selection", "hits")), state=state, back=back)
    activate("同名本地")
    assert unicodedata.normalize("NFC", d.wait("ready")["file"]) == nearby
    d.check("namesakes remain separate", d.state("data/" + nearby)["windows"] == 3
            and d.state("data/" + nearby)["window"] != d.state("同级/" + nearby)["window"])
    d.send("close", "同级/" + nearby)
    d.send("close", "data/" + nearby)
    activate("长地址")
    d.check("long URL remains inspectable", long_url in dismiss())
    assert d.send("clickLink", md, "好像是本地文件").get("activated")
    message = dismiss()
    cancelled = d.state(md, lambda s: not s["sheet"])
    d.check("web cancel shows actual target", website in message and not cancelled["handoffs"], message=message)
    activate("好像是本地文件")
    dismiss(True)
    confirmed = d.state(md, lambda s: s["handoffs"] == 1)
    d.check("confirm exact web URL", confirmed["handoffs"] == 1 and confirmed["handedTarget"] == website, state=confirmed)
    chooser = d.send("handoff", md, "arrow cancel")
    cancelled = d.state(md)
    d.check("exclude self and cancel", chooser["excludesSelf"] and md == chooser["original"] and chooser["ids"]
            and chooser["tracking"] and not chooser.get("timedOut") and not chooser["preferred"]
            and not cancelled["sheet"] and cancelled["handoffs"] == 1, menu=chooser)
    d.send("handoff", md, "arrow fail")
    assert d.state(md, lambda s: s["handoffs"] == 2)["handoffs"] == 2
    message = dismiss()
    preserved = d.state(md, lambda s: not s["sheet"])
    d.check("launch failure preserves source", "无法使用" in message and preserved["top"] == "成本估算"
            and preserved["hits"] == 1 and preserved["handedTarget"] == "original", state=preserved)
    d.check("No failed preference", not d.send("handoff", md, "state")["preferred"])
    d.send("handoff", md, "arrow select")
    sent = d.state(md, lambda s: s["handoffs"] == 3 and not s["retained"])
    d.check("handoff original and release linked windows", sent["handoffs"] == 3 and sent["handedTarget"] == "original"
            and sent["windows"] == 1 and not sent["retained"], state=sent)
    copied = d.send("copy", md, "查看报告")["copy"]
    d.check("copy labels without destinations", copied == "查看报告 查看说明", copied=copied)
    d.check("close source", d.send("close", md)["detached"])
    attachment_links(d)
    d.stop()
    pdf_pages(d)


def pdf_pages(d):
    named = "报告 #一.PdF"
    shutil.copyfile(d.data / PDF, d.data / named)
    (d.data / MD).write_text("""# 本地报告

[查看报告](./报告%20%23一.PdF#page=42) [第一页](./报告%20%23一.PdF#page=1)
[默认](sample.pdf) [页码](sample.pdf#page=42) [第三页](sample.pdf#page=3)
[越界](sample.pdf#page=999) [零页](sample.pdf#page=0) [溢出](sample.pdf#page=9223372036854775808)

""" + section("原文现场"))
    d.launch(MD, True)

    def activate(label, event=None):
        assert d.send("link", MD, label)["activated"]
        if event:
            return d.wait(event)

    d.send("find", MD, "原文现场 body 12")
    source = d.state(MD, lambda s: s["hits"] == 1)
    (d.tmp / "target").write_text(f"{named}|42")
    first = activate("查看报告", "ready")
    (d.tmp / "target").unlink()
    d.check("encoded PDF page on first display", first["file"] == named and first["page"] == 42
            and first["windows"] == 2 and d.state(named)["controls"]["input"] == "42")
    d.send("zoom", named)
    original = d.state(named)
    activate("第一页", "focused")
    other = d.state(named)
    d.check("reuse page and keep manual zoom", other["page"] == 1 and other["window"] == original["window"]
            and original["zoomMode"] == other["zoomMode"] == "manual" and abs(original["zoom"] - other["zoom"]) < .0001)
    d.send("close", named)
    for label in ("零页", "溢出"):
        activate(label)
        state = d.state(MD)
        d.check("invalid PDF " + label, "页码无效" in state["hint"] and state["windows"] == 1 and not state["sheet"])
    d.enable_history()
    activate("默认", "ready")
    d.send("enterPage", PDF, 18)
    d.send("zoom", PDF)
    saved = d.state(PDF)
    d.send("close", PDF)
    (d.tmp / "target").write_text(f"{PDF}|42")
    first = activate("页码", "ready")
    (d.tmp / "target").unlink()
    page = d.state(PDF)
    d.check("explicit page overrides history, retains zoom", saved["page"] == 18 and first["page"] == page["page"] == 42
            and page["zoomMode"] == "manual" and abs(page["zoom"] - saved["zoom"]) < .0001, state=page)
    activate("越界", "focused")
    state = d.state(PDF)
    d.check("out of range keeps page", state["page"] == 42 and "超出范围" in state["controls"]["hint"])
    activate("默认", "focused")
    d.check("no fragment keeps reused PDF", d.state(PDF)["page"] == 42)
    d.send("close", PDF)
    d.send("holdRestore", MD, PDF)
    assert d.wait("ready")["page"] == 1 and d.state(PDF, lambda s: s["held"])["held"]
    activate("第三页", "focused")
    d.send("release", PDF)
    d.check("late history cannot override link", d.state(PDF)["page"] == 3)
    d.send("close", PDF)
    d.send("holdOpen", MD, PDF)
    assert d.state(MD, lambda s: s["held"])["held"]
    activate("第三页", "focused")
    activate("页码", "focused")
    d.send("release", MD)
    d.check("last link wins while loading", d.wait("ready")["page"] == 42)
    d.send("close", PDF)
    state = d.state(MD)
    d.check("links preserve source and search", not state["handoffs"] and all(state[k] == source[k] for k in
            ("window", "hits", "index", "topBlock", "fraction", "bodySelection")))
    d.send("holdOpen", MD, PDF)
    assert d.state(MD, lambda s: s["held"])["held"]
    activate("第三页", "focused")
    d.send("close", MD)
    d.send("release", PDF)
    d.check("source close revokes pending page", d.wait("ready")["page"] == 42)
    d.stop()


def attachment_links(d):
    # This test runs with the same nonempty Markdown preference as the previous
    # handoff. Even the real project link is exercised on isolated copies.
    source = "CHANGELOG.md"
    for name in (source, "LICENSE"):
        shutil.copyfile(ROOT.parents[1] / name, d.data / name)
    d.launch(source, foreground=True)
    count = d.state(source)["handoffs"]
    preferred = d.send("handoff", source, "state")["preferred"]

    def follow(label, target):
        nonlocal count
        before = d.state(source)
        recent = d.send("recent", source)
        assert d.send("link", source, label)["activated"]
        count += 1
        after = d.state(source, lambda s: s["handoffs"] == count or s["sheet"])
        path = Path(unquote(urlparse(after["handedTarget"]).path))
        d.check("attachment " + label, after["handoffs"] == count and not after["sheet"]
                and path.resolve() == (d.data / target).resolve()
                and all(before[k] == after[k] for k in ("window", "windows", "fraction", "version"))
                and d.send("recent", source)["names"] == recent["names"]
                and d.send("handoff", source, "state")["preferred"] == preferred)

    follow("MIT License", "LICENSE")
    d.send("close", source)
    source = "附件.md"
    (d.data / "中文 笔记.txt").write_text("你好，Glancy")
    shutil.copyfile(d.data / "sample.png", d.data / "照片 示例.png")
    (d.data / "任务.command").write_text("plain text")
    (d.data / "危险").write_text("#!/bin/sh")
    (d.data / "伪装.png").write_text("text")
    (d.data / "执行.txt").write_text("ordinary text")
    (d.data / "执行.txt").chmod(0o700)
    (d.data / "跳转.txt").symlink_to("../outside.md")
    for path in (ROOT.parents[1] / ".github/workflows/ci.yml", ROOT / "Info.plist",
                 ROOT / "Sources/Glancy/ReaderSession.swift"):
        shutil.copyfile(path, d.data / path.name)
    (d.data / "说明.html").write_text("<html><script>window.close()</script></html>")
    import zipfile
    with zipfile.ZipFile(d.data / "文稿.docx", "w") as doc:
        doc.writestr("word/document.xml", "<document/>")
    (d.data / source).write_text("""# 本地资料

<a href="中文%20笔记.txt">行内附件</a>

| 预览 |
| --- |
| [表格图片](照片%20示例.png) |

[命令文件](任务.command) [危险脚本](危险) [图片伪装](伪装.png)
[执行权限](执行.txt) [越界附件](跳转.txt) [无关联](中文%20笔记.txt)

[工作流](ci.yml) [配置表](Info.plist) [源码](ReaderSession.swift)
[网页附件](说明.html) [办公附件](文稿.docx)

""" + section("正文"))
    d.launch(source, foreground=True)
    follow("行内附件", "中文 笔记.txt")
    follow("表格图片", "照片 示例.png")
    for label, name in [("工作流", "ci.yml"), ("配置表", "Info.plist"), ("源码", "ReaderSession.swift")]:
        follow(label, name)
    for label, name in [("网页附件", "说明.html"), ("办公附件", "文稿.docx")]:
        before = d.state(source)
        assert d.send("link", source, label)["activated"]
        d.state(source, lambda s: s["sheet"])
        labels = " ".join(d.send("dismiss", source)["labels"])
        after = d.state(source, lambda s: not s["sheet"])
        d.check("Finder only " + label, "在访达中显示" in labels and name in labels
                and after["handoffs"] == count and all(before[k] == after[k] for k in
                                                      ("window", "windows", "fraction", "version")), labels=labels)
    for label in ("命令文件", "危险脚本", "图片伪装", "执行权限", "越界附件", "无关联"):
        if label == "无关联":
            d.send("attachmentHandler", source, "none")
        assert d.send("link", source, label)["activated"]
        state = d.state(source, lambda s: s["sheet"])
        assert state["sheet"], label
        message = " ".join(d.send("dismiss", source)["labels"])
        d.check("no dispatch " + label, state["handoffs"] == count and state["windows"] == 1
                and ("在访达中显示" if label == "无关联" else "仅支持") in message, message=message)
    d.send("close", source)


def navigation(d):
    def window(name):
        return {**d.state(name), **d.send("navigation", name)}

    md, pdf = "方案 (甲).MD", "报告 (乙).PdF"
    other = d.tmp / "more"
    other.mkdir()
    shutil.copy(d.data / MD, d.data / md)
    shutil.copy(d.data / PDF, d.data / pdf)
    shutil.copy(d.data / MD, other / md)
    (d.data / "拒绝.txt").write_text("unsupported")
    (d.data / "其他.png").write_bytes(b"")
    before = fingerprint(d.data), fingerprint(other)
    empty = d.launch("", True, event="empty", foreground=True)
    d.check("empty launch", empty["windows"] == 0 and empty["visible"] and empty["keyboard"]
            and empty["button"] == "打开文件", state=empty)
    text = d.send("drop", "", "text")
    d.check("ignore plain text", text["registered"] and not text["accepted"] and text["empty"], state=text)
    batch = d.send("drop", "", f"data/{md}~data/拒绝.txt~data/其他.png~data/{pdf}")
    ready = {d.wait("ready")["file"] for _ in range(2)}
    d.check("mixed file drop", batch["accepted"] and batch["windows"] == 2 and not batch["empty"]
            and ready == {md, pdf}, state=batch)
    alert = d.send("dismiss", pdf)
    message = "\n".join(alert.get("labels", []))
    d.check("each rejected file named", alert.get("visible") and not alert["modal"] and "拒绝.txt" in message
            and "其他.png" in message and ".markdown" in message, state=alert)

    d.check("reader drop targets", window(md)["dropTarget"] and window(pdf)["dropTarget"])
    d.send("jump", pdf, 42)
    d.send("zoom", pdf)
    report = d.state(pdf, lambda s: s["page"] == 42)
    d.launch(md, event="focused")
    d.send("width", md, 650)
    d.send("focus", md)
    d.send("find", md, "Notes")
    assert d.state(md, lambda s: s["hits"] > 1)["hits"] > 1
    d.send("next", md)
    d.send("pageDown", md)
    initial = d.state(md, lambda s: s["fraction"] > 0)
    drop = d.send("drop", md, "more/" + md)
    assert d.wait("ready")["file"] == md
    first, second = window("data/" + md), window("more/" + md)
    d.check("same name different paths", drop["registered"] and drop["accepted"] and drop["windows"] == 3
            and first["window"] != second["window"] and first["subtitle"].endswith("/data")
            and second["subtitle"].endswith("/more") and not second["count"], first=first, second=second)
    d.launch(md, event="focused")
    again = window("data/" + md)
    d.check("refocus preserves reading and search", in_front(again) and again["focused"]
            and again["index"] == 1 and again["windows"] == 3 and again["fraction"] > 0
            and all(initial[k] == again[k] for k in ("window", "version", "width", "top", "count", "selection")),
            before=initial, after=again)
    closed = d.send("close", "more/" + md)
    d.check("close one namesake", closed["detached"] and closed["windows"] == 2 and not window(md)["subtitle"])

    pending = d.send("holdOpen", pdf, HOT)
    assert d.state(HOT, lambda s: s["held"])["held"]
    d.launch(HOT, event="focused")
    loading = window(HOT)
    # A deferred NSWindow can have number -1 until its first presentation.
    # Compare the actual objects as well as every assigned WindowServer ID.
    d.check("repeat during initial read", loading["version"] == 0 and loading["held"] and in_front(loading)
            and loading["windows"] == 3 and loading["samePending"] and loading["window"] > 0
            and pending["window"] in (-1, loading["window"]), pending=pending["window"], state=loading)
    d.launch(pdf, event="focused")
    d.send("release", pdf)
    assert d.wait("ready")["file"] == HOT
    loaded, final = window(HOT), window(pdf)
    d.check("late completion keeps PDF in front", loaded["samePending"] and loaded["window"] == loading["window"] and loaded["version"] == 1
            and in_front(final) and final["page"] == 42 and final["zoom"] == report["zoom"], state=final)
    # This time the first read is still hidden when a newer request arrives.
    assert d.send("close", HOT)["detached"]
    d.send("holdOpen", pdf, HOT)
    assert d.state(HOT, lambda s: s["held"])["held"]
    d.launch(md, event="focused")
    d.send("release", md)
    assert d.wait("ready")["file"] == HOT
    d.check("background first read does not steal focus", in_front(window(md)) and not window(HOT)["front"])
    closed = d.send("close", md)
    d.launch(md)
    reopened = d.state(md)
    d.check("fresh session after close", closed["detached"] and reopened["window"] != initial["window"]
            and reopened["windows"] == 3 and reopened["version"] == 1 and not reopened["count"]
            and d.state(pdf)["page"] == 42, state=reopened)
    d.stop()
    d.check("navigation read-only", before == (fingerprint(d.data), fingerprint(other)))
    direct = d.launch(pdf, True)
    d.check("direct launch", direct["windows"] == 1 and not window(pdf)["empty"])
    last = d.send("close", pdf)
    # An unsolicited empty-window event also fails Driver.wait during the reopen.
    d.launch(md)
    d.check("reopen after last close", last["detached"] and last["windows"] == 0
            and d.state(md)["windows"] == 1 and not window(md)["empty"])


def session(d, system_open=False):
    path = d.data / MD
    source = path.read_text()
    d.launch(MD, True)

    def open_sample(name):
        # Compare the same lifetime assertions with and without AppKit's
        # open-document event, which can retain pre-existing windows (MEM-02).
        if system_open:
            d.launch(name)
            return
        d.send("openSample", PDF if name == MD else MD, name)
        assert d.wait("ready")["file"] == name

    def held(name=MD):
        assert d.state(name, lambda s: s["held"])["held"]

    def prepare(data):
        d.send("holdLoad")
        path.write_bytes(data)
        held()

    def find(name, word):
        d.send("find", name, word)
        state = d.state(name, lambda s: s.get("selection") == word)
        assert state.get("selection") == word
        return state

    d.send("focus")
    find(MD, "English")
    prepare(("Earlier\n\n" + source).encode())
    path.write_text("Later\n\n" + source.replace("English", "Other"))
    d.wait("updated")
    d.send("release")
    latest = d.state(condition=lambda s: s["count"] != "查找中…")
    d.check("late success", latest["version"] == 2 and latest["count"] == "无匹配"
            and not latest["warning"] and latest["focused"], state=latest)

    prepare(b"\xff")
    path.write_text(source)
    d.wait("updated")
    d.send("release")
    recovered = d.state(condition=lambda s: s["count"] == "共 1 处")
    d.check("late failure", recovered["version"] == 3 and not recovered["warning"]
            and recovered["count"] == "共 1 处", state=recovered)

    d.send("hold", MD, "English")
    held()
    path.write_bytes(b"")
    d.wait("error")
    d.send("release")
    stale = d.state()
    d.check("failed refresh keeps active search", stale["warning"] and stale["version"] == 3
            and stale["focused"] and stale["count"] == "1 / 1" and stale.get("selection") == "English",
            state=stale)
    prepare(("Inserted\n\n" + source).encode())
    d.send("anchor", MD, "锚点段落")
    before = d.state()
    d.send("release")
    d.wait("updated")
    moved = d.state(condition=lambda s: s["count"] == "1 / 1")
    d.check("scroll before commit", moved["version"] == 4 and not moved["warning"] and moved["focused"]
            and before["top"] == moved["top"] and moved["top"].startswith("锚点段落")
            and moved.get("selection") == "English" and not moved["visible"], state=moved)

    # An immediate image fill after commit can invalidate estimated heights
    # again on the following display pass, even after the correct first frame.
    first = d.send("measure", MD, "锚点段落 3-6")
    d.images_ready()
    time.sleep(.15)
    settled = d.send("measure", MD, "锚点段落 3-6")
    d.check("stable line after fast image fill", first["visible"] and settled["visible"]
            and abs(first["y"] - settled["y"]) <= 1 and d.state()["top"] == moved["top"],
            first=first, settled=settled)

    # Deliver the prepared result at invalidation, before the next read starts.
    prepare(b"obsolete")
    d.send("releaseOnChange")
    path.write_bytes(b"")
    d.wait("error")
    blocked = d.state()
    d.check("invalidated before debounce", not blocked["held"] and blocked["version"] == 4
            and blocked["warning"] and blocked["top"] == moved["top"]
            and blocked.get("selection") == "English", state=blocked)
    path.write_text(source)
    d.wait("updated")
    resumed = d.state(condition=lambda s: s["count"] == "1 / 1")
    d.check("recover after warning", resumed["count"] == "1 / 1" and resumed["version"] == 5
            and resumed["top"] == moved["top"] and resumed["focused"] and not resumed["warning"]
            and resumed.get("selection") == "English" and not resumed["visible"], state=resumed)

    d.send("hold", MD, "观测记录")
    held()
    find(MD, "English")
    find(MD, "观测记录")
    d.send("next")
    d.send("release")
    current = d.state()
    d.check("Markdown A-B-A", current["index"] == 1 and current.get("selection") == "观测记录", state=current)

    open_sample(PDF)
    find(PDF, "维护成本")
    d.send("replayPDF", PDF)
    held(PDF)
    find(PDF, "72846")
    find(PDF, "维护成本")
    d.send("release", PDF)
    page = d.state(PDF)
    d.check("PDF A-B-A", page["count"] == "1 / 1" and page["hits"] == 1
            and page["selection"] == "维护成本" and d.state()["index"] == 1, state=page)

    pdf = d.data / PDF
    original = pdf.read_bytes()
    d.send("replayPDF", PDF)
    held(PDF)
    pdf.write_bytes(b"")
    d.wait("error")
    failed = d.state(PDF)
    d.check("PDF stale search", failed["version"] == 1 and failed["warning"]
            and failed["selection"] == "维护成本" and failed["page"] == 42, state=failed)
    pdf.write_bytes(original)
    d.wait("updated")
    d.send("release", PDF)
    restored = d.state(PDF, lambda s: s["selection"] == "维护成本")
    d.check("PDF recover and reject old match", restored["version"] == 2 and not restored["warning"]
            and restored["hits"] == 1 and restored["selection"] == "维护成本"
            and restored["page"] == 42, state=restored)
    d.send("rapid", PDF, "维护成本")
    rapid = d.state(PDF, lambda s: s["selection"] == "维护成本")
    d.check("PDF rapid", rapid["hits"] == 1 and rapid["selection"] == "维护成本", state=rapid)

    prepare(source.encode())
    closed = d.send("close", MD, "layouts")
    path.write_text(source.replace("English", "Reopened"))
    open_sample(MD)
    find(MD, "Reopened")
    d.send("release")
    opened = d.state()
    d.check("reopen before old commit", closed["detached"] and closed["trackedLayouts"] > 0 and opened["windows"] == 2
            and opened["version"] == 1 and opened.get("selection") == "Reopened"
            and d.state(PDF)["selection"] == "维护成本", close=closed, state=opened)

    d.send("replayPDF", PDF)
    held(PDF)
    closed = d.send("close", PDF)
    open_sample(PDF)
    find(PDF, "72846")
    d.send("release", PDF)
    reopened = d.state(PDF)
    d.check("PDF close and reopen", closed["detached"] and reopened["version"] == 1
            and reopened["selection"] == "72846" and reopened["hits"] == 1, close=closed, state=reopened)
    d.launch(MD, event="focused")
    d.send("focus")
    d.send("hold", MD, "Alpha")
    held()
    d.send("escape")
    exited = d.state(condition=lambda s: not s["focused"])
    d.send("release")
    cleared = d.state()
    d.check("exit during search", not exited["focused"] and not cleared["count"] and not cleared["hits"]
            and not cleared["bodySelection"] and d.state(PDF)["selection"] == "72846", state=cleared)
    time.sleep(3)  # Same quiet interval as stability checkpoints.
    released = d.state()
    d.check("closed objects released", not released["retained"], state=released)
    if released["retained"]:
        # Keep the 3 s failure. A later observation helps diagnose ownership.
        time.sleep(30)
        d.record("extended observation", state=d.state())


def pdf_anchors(d):
    sheets = [(600, 900, 0), (1000, 460, 0), (560, 800, 90), (600, 900, 180), (720, 420, 270)]
    (d.data / "mixed-sizes.pdf").write_bytes(sizes(sheets))

    def marker():
        return d.send("pdfMarker", name, f"{page} {x} {y}")["xy"]

    def scroll(dx, dy):
        d.send("pdfScroll", name, f"{dx} {dy}")
        time.sleep(.15)

    def replace(data):
        pending = path.with_suffix(".pending")
        pending.write_bytes(data)
        pending.replace(path)

    def settled():
        frame = d.wait(("updated", "timeout"))
        time.sleep(.2)
        state = d.state(name, lambda s: not s["finding"])
        d.check(f"PDF painted {page} {mode} v{frame['version']}", frame["event"] == "updated", frame=frame)
        return state

    def stable(a, b):
        return max(abs(a[0] - b[0]), abs(a[1] - b[1])) <= 1

    # Center of the raster on page 42, then red squares on landscape and rotated sheets.
    for page, mode in ((42, "width"), (42, "page"), (42, "manual"), (2, "page"),
                       (3, "manual"), (4, "manual"), (5, "width")):
        if page == 42:
            name, x, y, rotation = PDF, 177, 361, 0
        else:
            w, h, rotation = sheets[page - 1]
            name, x, y = "mixed-sizes.pdf", w * .45, h * .55
        path = d.data / name
        original = path.read_bytes()
        start_without_history(d, name)
        d.send("enterPage", name, page)
        if mode == "page":
            d.send("fitPage", name)
        elif mode == "manual":
            for _ in range(2 if page == 42 else 3):
                d.send("zoom", name)
        time.sleep(.15)
        mx, my = marker()
        # At high magnification keep the raster and a printed line in the frame.
        target_y = 545 if page == 42 and mode == "manual" else 268
        scroll(mx - 240 if mode == "manual" else 0, my - target_y)
        states = [d.state(name)]
        points = [marker()]
        for i in range(3):
            data = original + f"\n% save {i}\n".encode()
            if i == 1:
                path.write_bytes(data)
            else:
                replace(data)
            states.append(settled())
            points.append(marker())
        vw, vh = states[0]["area"]
        ok = (0 < points[0][0] < vw and 0 < points[0][1] < vh
              and all(stable(points[0], p) for p in points)
              and all(s["page"] == page and s["rotation"] == rotation and s["zoomMode"] == mode
                      and abs(s["zoom"] - states[0]["zoom"]) < .0001 and s["version"] == version
                      and not s["controls"]["hint"] and not s["warning"] for version, s in enumerate(states, 1)))
        d.check(f"PDF anchor {page} {mode} {rotation}", ok, xy=points, states=states)
        if page == 3:
            # The same normalized mark moves from a rotated sheet to a different page size.
            mx, my = marker()
            scroll(mx - vw / 2, my - vh / 2)
            before = marker()
            revised = sheets.copy()
            revised[2] = (880, 660, 180)
            replace(sizes(revised))
            changed = settled()
            x, y = 880 * .45, 660 * .55
            after = marker()
            d.check("PDF normalized point across size and rotation", changed["rotation"] == 180
                    and changed["page"] == 3 and changed["zoomMode"] == mode
                    and abs(changed["zoom"] - states[0]["zoom"]) < .0001
                    and not changed["controls"]["hint"] and stable(before, after), xy=[before, after], state=changed)
        if page == 5:
            # A much shorter last sheet leaves no scroll range below the target.
            revised = sheets.copy()
            revised[4] = (1000, 460, 0)
            replace(sizes(revised))
            clamped = settled()
            d.check("PDF constrained last sheet", clamped["page"] == 5 and clamped["zoomMode"] == mode
                    and "无法精确恢复" in clamped["controls"]["hint"], state=clamped)
        d.stop()

    name, page, x, y, mode = PDF, 42, 177, 361, "width"
    path = d.data / name
    original = path.read_bytes()
    start_without_history(d, name)
    d.send("enterPage", name, 18)
    d.send("holdLoad", name)
    replace(original)
    loading = d.state(name, lambda s: s["held"] and s["warning"])
    assert loading["held"] and loading["warning"]
    d.send("focus", name)
    d.send("find", name, "维护成本")
    found = d.state(name, lambda s: s.get("matchVisible") and not s["finding"])
    assert found["page"] == 42 and found.get("matchVisible")
    scroll(0, marker()[1] - 268)
    before = marker()
    d.send("release", name)
    updated = settled()
    after = marker()
    d.check("PDF search then scroll during replacement", updated["page"] == 42 and updated["focused"]
            and updated["count"] == "1 / 1" and not updated.get("matchVisible")
            and stable(before, after), xy=[before, after], state=updated)
    replace(b"incomplete")
    d.wait("error")
    time.sleep(.2)
    failed = d.state(name)
    old = marker()
    d.check("PDF failed refresh retains point", failed["warning"] and failed["version"] == updated["version"]
            and failed["page"] == 42 and failed["zoom"] == updated["zoom"] and failed["count"] == "1 / 1"
            and stable(after, old), xy=[after, old], state=failed)
    replace(original)
    recovered = settled()
    restored = marker()
    d.check("PDF recovery retains point", not recovered["warning"] and recovered["page"] == 42
            and stable(after, restored), xy=[after, restored], state=recovered)
    d.send("next", name)
    selected = d.state(name, lambda s: s.get("matchVisible"))
    d.check("PDF explicit find after recovery", selected.get("matchVisible")
            and selected["selection"] == "维护成本", state=selected)
    d.stop()


def pdf_refresh(d):
    path = d.data / PDF
    original = path.read_bytes()
    d.launch(PDF, True)

    def finished(hits=1):
        state = d.state(PDF, lambda s: not s["finding"] and s["hits"] == hits, timeout=12)
        assert not state["finding"] and state["hits"] == hits, state
        return state

    def jump(page):
        d.send("jump", PDF, page)
        assert d.state(PDF, lambda s: s["page"] == page)["page"] == page

    def replace(data):
        pending = path.with_suffix(".pending")
        pending.write_bytes(data)
        pending.replace(path)

    def refreshed(label, version, page, hits=1, pages=50):
        d.wait("updated")
        state = finished(hits)
        d.check(label, state["version"] == version and not state["warning"]
                and state["pages"] == pages and state["page"] == page
                and not state["selection"] and state["count"] == f"共 {hits} 处", state=state)

    d.send("find", PDF, "维护成本")
    active = finished()
    d.check("PDF active find", active["selection"] == "维护成本" and active["page"] == 42, state=active)
    jump(18)
    replace(original)
    refreshed("PDF refresh after paging", 2, 18)
    d.send("next", PDF)
    resumed = finished()
    d.check("PDF resume navigation", resumed["selection"] == "维护成本"
            and resumed["page"] == 42, state=resumed)

    d.send("holdLoad", PDF)
    replace(original)
    assert d.state(PDF, lambda s: s["held"])["held"]
    jump(18)
    d.send("release", PDF)
    refreshed("PDF page during load", 3, 18)

    jump(18)
    replace(b"")
    d.wait("error")
    failed = finished()
    d.check("PDF failed refresh after paging", failed["version"] == 3 and failed["warning"]
            and failed["page"] == 18, state=failed)
    replace((d.data / "long.pdf").read_bytes())
    refreshed("PDF recovery after paging", 4, 18, pages=500)
    jump(200)
    replace(original)
    refreshed("PDF shortened to 50 pages", 5, 50)

    d.send("find", PDF, "样本数量")
    finished(49)
    jump(42)  # The only page without this term.
    replace(original)
    refreshed("PDF multiple passive hits", 6, 42, 49)
    # With no current match, resume from the viewport. Exercise both
    # directions at the gap, then wrap at the document boundaries.
    for version, action, page in ((7, "back", 41), (8, "next", 43)):
        d.send(action, PDF)
        state = finished(49)
        d.check("PDF viewport " + action, state["page"] == page and state["selection"] == "样本数量", state=state)
        jump(42)
        replace(original)
        refreshed("PDF passive after " + action, version, 42, 49)
    jump(1)
    for action, page in (("back", 50), ("next", 1)):
        d.send(action, PDF)
        state = finished(49)
        d.check("PDF " + action, state["page"] == page and state["selection"] == "样本数量", state=state)
    d.stop()


def pdf_navigation(d):
    name = "bookmarks.pdf"
    path = d.data / name
    original = path.read_bytes()
    d.launch(PDF, True)
    d.send("enterPage", PDF, 42)
    plain = d.state(PDF)["controls"]
    d.check("PDF without bookmarks", not plain["outline"] and "没有内嵌书签" in plain["tooltip"])
    d.send("openSample", PDF, name)
    assert d.wait("ready")["file"] == name

    def check_page(label, page, total=4, top=None):
        state = d.state(name)
        controls = state["controls"]
        d.check(label, state["page"] == page and state["pages"] == total
                and controls["input"] == str(page) and controls["total"] == f"/ {total}"
                and controls["previous"] == (page > 1) and controls["next"] == (page < total)
                and (top is None or abs(state["pageTop"] - top) < 2), state=state)
        return state

    def replace(data):
        pending = path.with_suffix(".pending")
        pending.write_bytes(data)
        pending.replace(path)

    first = check_page("PDF first page", 1)
    menu = d.send("outline", name)
    d.check("PDF bookmark order", first["controls"]["outline"]
            and menu["titles"] == ["Part I", "Detail", "Off page", "Appendix", "Missing",
                                   "Website", "Remote", "Broken", "Bottom"]
            and menu["levels"] == [0, 1, 2, 1, 0, 0, 0, 0, 0], menu=menu)
    d.send("turnPage", name, "previous")
    check_page("PDF before first", 1)
    d.send("turnPage", name, "next")
    check_page("PDF next page", 2)
    d.send("abandonPage", name, "42")
    discarded = check_page("PDF discard unsubmitted page", 2)
    d.check("PDF Tab to search", discarded["focused"], state=discarded)
    d.send("enterPage", name, "4")
    check_page("PDF last page", 4)
    d.send("turnPage", name, "next")
    check_page("PDF beyond last", 4)
    d.send("turnPage", name, "previous")
    check_page("PDF previous page", 3)
    d.send("heading", name, "Detail")
    detail = check_page("PDF XYZ position", 2, top=580)
    d.check("PDF ignores bookmark zoom", detail["zoom"] == first["zoom"])
    for value in ("0", "-1", "5", "3xyz", "1.5", "+1", "", "9" * 30):
        d.send("enterPage", name, value)
        state = d.state(name)
        d.check("PDF invalid input " + repr(value), "1 到 4" in state["controls"]["hint"]
                and state["controls"]["input"] == "2" and state["page"] == 2
                and state["pageTop"] == detail["pageTop"], state=state)
    for title in ("Missing", "Website", "Remote", "Broken", "Off page"):
        d.send("heading", name, title)
        state = d.state(name)
        d.check("PDF unavailable " + title, "没有可用" in state["controls"]["hint"]
                and not state["handoffs"] and state["windows"] == 2 and state["page"] == 2
                and state["pageTop"] == detail["pageTop"], state=state)
    d.send("heading", name, "Bottom")
    bottom = check_page("PDF bottom page", 3)
    d.check("PDF bottom visible", 30 <= bottom["pageTop"] < 450, state=bottom)
    d.send("heading", name, "Appendix")
    check_page("PDF local GoTo FitH only", 4, top=720)

    for action in ("next", "Detail"):
        d.send("heading", name, "Part I")
        d.send("findThenNavigate", name, action)
        state = d.state(name, lambda s: not s["finding"] and s["hits"] == 12)
        d.check("PDF pending find " + action, state["page"] == 2 and state["count"] == "共 12 处"
                and not state["selection"], state=state)
        d.send("next", name)
        check_page("PDF resume after " + action, 3)
    d.send("holdLoad", name)
    replace(original)
    assert d.state(name, lambda s: s["held"])["held"]
    d.send("heading", name, "Detail")
    d.send("release", name)
    d.wait("updated")
    check_page("PDF bookmark during reload", 2, top=580)
    replace(b"invalid")
    d.wait("error")
    d.send("heading", name, "Appendix")
    failed = check_page("PDF retained destination", 4, top=720)
    d.check("PDF retained menu on failure", failed["warning"] and failed["version"] == 2
            and d.send("outline", name)["titles"] == menu["titles"], state=failed)
    d.send("holdHeading", name, "Part I")
    assert d.state(name)["held"]
    replace((d.data / "short.pdf").read_bytes())
    d.wait("updated")
    d.send("release", name)
    short = check_page("PDF stale menu and shrink", 2, total=2)
    d.check("PDF refreshed menu", not short["warning"] and "最后一页" in short["controls"]["hint"]
            and d.send("outline", name)["titles"] == ["Revised"], state=short)
    d.send("heading", name, "Revised")
    check_page("PDF revised destination", 1, total=2)
    replace((d.data / PDF).read_bytes())
    d.wait("updated")
    d.check("PDF removed bookmarks and window isolation", not d.state(name)["controls"]["outline"]
            and d.state(PDF)["page"] == 42)
    closed = d.send("close", name)
    time.sleep(3)
    released = d.state(PDF)
    d.check("PDF bookmark release", closed["detached"] and not released["retained"], state=released)
    d.stop()


def pdf_zoom(d, system_open=False):
    name = "sizes.pdf"
    path = d.data / name
    original = path.read_bytes()
    # Width and height after rotation, independent of PDFKit's fitted scale.
    sizes = [(600, 900, 0), (1000, 460, 0), (800, 480, 90), (360, 540, 0), (420, 720, 270)]
    start_without_history(d, name)

    def check(label, page, mode, scale=None, width=None):
        state = d.state(name, lambda s: s["page"] == page and s["zoomMode"] == mode
                        and (width is None or abs(s["area"][0] - width) < 1))
        x, y, w, h = state["pageRect"]
        vw, vh = state["area"]
        pw, ph, rotation = sizes[page - 1]
        valid = (state["page"] == page and state["controls"]["input"] == str(page)
                 and state["zoomMode"] == mode and state["rotation"] == rotation
                 and abs(w / pw - state["zoom"]) < .001 and abs(h / ph - state["zoom"]) < .001
                 and (width is None or abs(vw - width) < 1))
        if mode == "manual":
            valid &= x < vw and x + w > 0 and y < vh and y + h > 0
            if scale is not None:
                valid &= abs(scale - state["zoom"]) < .0001
        else:
            valid &= x >= -1 and x + w <= vw + 1 and y < vh and y + h > 0
            if mode == "page":
                valid &= y >= -1 and y + h <= vh + 1 and max(w / vw, h / vh) > .96
            else:
                valid &= w / vw > .96
        d.check(label, valid, state=state)
        return state["zoom"]

    def replace(data):
        pending = path.with_suffix(".pending")
        pending.write_bytes(data)
        pending.replace(path)

    check("PDF default width", 1, "width")
    d.send("nativeNext", name)
    check("PDF native next refits", 2, "width")
    for page in (3, 4, 5):
        d.send("turnPage", name, "next")
        check(f"PDF width sheet {page}", page, "width")
    d.send("fitPage", name)
    check("PDF fit rotated portrait", 5, "page")
    for page in (4, 3, 2, 1):
        d.send("enterPage", name, page)
        check(f"PDF whole sheet {page}", page, "page")
    d.send("heading", name, "Landscape")
    check("PDF fit bookmarked sheet", 2, "page")
    for size in ("540x710", "900x400", "860x710"):
        d.send("size", name, size)
        check("PDF fit " + size, 2, "page", width=int(size.split("x")[0]))
    d.send("find", name, "Sheet 3")
    found = d.state(name, lambda s: s.get("matchVisible") and not s["finding"])
    d.check("PDF rotated hit visible", found.get("matchVisible") and found["selection"] == "Sheet 3", state=found)
    check("PDF fit search result", 3, "page")
    replace(original)
    d.wait("updated")
    check("PDF retain fit on refresh", 3, "page")
    d.send("find", name, "Sheet 4")
    assert d.state(name, lambda s: s.get("matchVisible") and s["page"] == 4).get("matchVisible")
    d.send("fitWidth", name)
    check("PDF fit width on selected hit", 4, "width")
    d.check("PDF visible hit after zoom", d.state(name).get("matchVisible"))
    d.send("enterPage", name, 3)
    d.send("size", name, "540x610")
    width = check("PDF narrow width", 3, "width", width=540)
    d.send("zoom", name)
    enlarged = check("PDF zoom in", 3, "manual")
    d.send("size", name, "980x670")
    check("PDF retain manual on resize", 3, "manual", enlarged, 980)
    d.send("zoomOut", name)
    smaller = check("PDF zoom out", 3, "manual")
    d.check("PDF manual direction", enlarged > width and smaller < enlarged)
    d.send("enterPage", name, 4)
    check("PDF retain manual on jump", 4, "manual", smaller)
    replace(b"invalid")
    d.wait("error")
    check("PDF retain manual on failure", 4, "manual", smaller)
    replace(original)
    d.wait("updated")
    check("PDF retain manual on recovery", 4, "manual", smaller)
    if system_open:
        d.launch(PDF)
    else:
        d.send("openSample", name, PDF)
        assert d.wait("ready")["file"] == PDF
    d.send("fitPage", PDF)
    other = d.state(PDF)
    d.send("heading", name, "Landscape")
    check("PDF independent manual bookmark", 2, "manual", smaller)
    d.send("fitWidth", name)
    check("PDF resume width", 2, "width")
    d.send("holdLoad", name)
    replace((d.data / "short.pdf").read_bytes())
    assert d.state(name, lambda s: s["held"])["held"]
    d.send("enterPage", name, 5)
    d.send("fitPage", name)
    d.send("release", name)
    d.wait("updated")
    short = d.state(name)
    x, y, w, h = short["pageRect"]
    vw, vh = short["area"]
    d.check("PDF refit new geometry after shrink", short["page"] == short["pages"] == 2
            and short["zoomMode"] == "page" and x >= -1 and y >= -1 and x+w <= vw+1 and y+h <= vh+1
            and h > vh * .96 and abs(w/h - 612/1200) < .001, state=short)
    after = d.state(PDF)
    d.check("PDF independent fit window", other["zoomMode"] == after["zoomMode"] == "page"
            and other["zoom"] == after["zoom"] and after["page"] == 1, state=after)
    closed = d.send("close", name)
    time.sleep(3)
    released = d.state(PDF)
    d.check("PDF release after zoom and refit", closed["detached"] and not released["retained"], state=released)
    if system_open and released["retained"]:
        time.sleep(30)
        d.record("PDF extended observation", state=d.state(PDF))
    d.stop()


def session_events(d):
    session(d, system_open=True)
    d.stop()
    create(d.data)
    pdf_zoom(d, system_open=True)


def pdf_text(d):
    create_text_pdfs(d.data)
    name = "scan-first.pdf"
    path = d.data / name
    original = path.read_bytes()
    d.launch(name, True)

    def finished():
        state = d.state(name, lambda s: not s["finding"])
        assert not state["finding"], state
        return state

    def replace(data):
        update = path.with_suffix(".pending")
        update.write_bytes(data)
        update.replace(path)
        d.wait("updated")
        return finished()

    initial = d.state(name)
    d.check("PDF lazy text check", initial["page"] == 1 and not initial["checkedText"])
    d.send("focus", name)
    started = d.send("find", name, "absent")
    missed = finished()
    d.check("PDF miss after scanned cover", started["count"] == "查找中…" and missed["count"] == "无匹配"
            and missed["checkedText"] and not missed["textNotice"] and missed["focused"], state=missed)
    d.send("find", name, "bUdGeT")
    hit = finished()
    copied = d.send("copySelection", name)
    d.check("PDF text after scanned cover", hit["count"] == "1 / 1" and hit["page"] == 2
            and hit["selection"] == "Budget" and copied["copy"] == "Budget" and copied["plain"],
            state=hit, copied=copied)
    d.send("replayPDF", name)
    d.send("zoom", name)
    scan = replace((d.data / "scan.pdf").read_bytes())
    d.send("release", name)
    late = finished()
    d.check("PDF scan after refresh", scan["textNotice"] == "此文档没有可搜索的文本"
            and scan["page"] == 2 and scan["zoomMode"] == "manual" and not scan["hits"]
            and not late["selection"] and late["textNotice"] == scan["textNotice"], state=late)
    d.send("turnPage", name, "previous")
    d.send("zoomOut", name)
    d.send("find", name, "314")
    first = finished()
    d.check("PDF scan remains readable", first["page"] == 1 and first["zoom"] < scan["zoom"]
            and first["textNotice"] == scan["textNotice"] and not first["hits"]
            and d.send("copySelection", name)["copy"] == "unchanged", state=first)
    failed = replace((d.data / "unreadable.pdf").read_bytes())
    d.check("PDF unreadable Unicode mapping", "文本提取失败" in failed["textNotice"]
            and not failed["hits"] and failed["pages"] == 1, state=failed)
    d.send("copy", name, "\ufffd")
    d.check("PDF invalid selection preserves pasteboard", d.send("copySelection", name)["copy"] == "unchanged"
            and "无法复制" in d.state(name)["controls"]["hint"])
    restricted = replace((d.data / "restricted.pdf").read_bytes())
    d.send("find", name, "Budget")
    denied = finished()
    d.check("PDF restricted read only", not restricted["allowsCopy"] and "限制复制" in denied["textNotice"]
            and not denied["hits"] and not denied["checkedText"] and not denied["selection"]
            and d.send("copySelection", name)["copy"] == "unchanged", state=denied)
    restored = replace(original)
    d.check("PDF permissions reset on refresh", restored["allowsCopy"] and not restored["textNotice"]
            and restored["count"] == "共 1 处" and restored["page"] == 1, state=restored)
    d.send("next", name)
    d.send("focus", name)
    d.send("escape", name)
    exited = d.state(name, lambda s: not s["focused"])
    d.check("PDF exit restores focus", exited["bodyFocused"] and not exited["focused"]
            and not exited["count"] and not exited["hits"] and not exited["selection"]
            and exited["page"] == 2, state=exited)
    d.send("openSample", name, PDF)
    assert d.wait("ready")["file"] == PDF
    d.send("find", PDF, "维护成本")
    assert d.state(PDF, lambda s: s["selection"] == "维护成本")["page"] == 42
    d.send("find", name, "nothing")
    closed = d.send("close", name)
    time.sleep(3)
    released = d.state(PDF)
    d.check("PDF text release", closed["detached"] and not released["retained"], state=released)

    for file, reason in [("locked.pdf", "加密"), ("damaged.pdf", "损坏"), ("unknown.pdf", "暂不支持")]:
        error = d.launch(file, event="error")
        state = d.state(file)
        d.check("PDF " + file, reason in error["reason"] and "其他应用" in error["reason"]
                and not state["version"] and state["action"] == "重试" and not state["handoffs"], state=state)
        d.check("PDF no pager " + file, not state["controls"]["visible"] and not state["controls"]["total"])
        if file == "locked.pdf":
            menu = d.send("handoff", file, "error cancel")
            d.check("PDF cancel external open", menu["original"] == file and menu["ids"] and menu["tracking"]
                    and not menu.get("timedOut") and not menu["sheet"] and not menu["preferred"]
                    and not d.state(file)["handoffs"], menu=menu)
        if file == "damaged.pdf":
            d.send("notice", file)
            d.check("PDF retry damaged", reason in d.wait("error")["reason"])
            (d.data / file).write_bytes(original)
            d.wait("ready")
            recovered = d.state(file)
            d.check("PDF pager after repair", recovered["controls"]["visible"]
                    and recovered["controls"]["input"] == "1" and recovered["controls"]["total"] == "/ 2"
                    and recovered["controls"]["next"], state=recovered)
            d.check("PDF repair", recovered["version"] == 1 and recovered["pages"] == 2
                    and not recovered["warning"], state=recovered)
        d.send("close", file)
    other = d.state(PDF)
    d.check("PDF errors isolated", other["page"] == 42 and other["selection"] == "维护成本"
            and other["count"] == "1 / 1" and not other["warning"] and other["windows"] == 1, state=other)
    d.stop()


def pdf_range(d):
    pdf_refresh(d)
    create(d.data)
    pdf_navigation(d)
    pdf_zoom(d)
    pdf_text(d)
    d.trace = True
    pdf_passive(d)


def pdf_passive(d):
    fields = {"form": "6400", "form-cjk-mixed": "研发部 Q4 预算 6400 元", "form-static": "6400"}
    for kind in ("text", "mixed", "highlight", *fields, "action", "form-unsafe", "action-chain"):
        name = f"{kind}.pdf"
        protected = kind in ("form-unsafe", "action-chain")
        before = (d.data / name).read_bytes()
        result = d.launch(name, cold=True, event="error" if protected else "ready")
        d.record("open", kind=kind, sha256=hashlib.sha256((d.data/name).read_bytes()).hexdigest(), **result)
        if protected:
            d.check(kind, "主动内容" in result["reason"] and result["version"] == 0)
            controls = d.state(name)["controls"]
            d.check(kind + " no pager", not controls["visible"] and not controls["total"], controls=controls)
            reason = "表单" if kind == "form-unsafe" else "文档动作"
            d.check(kind + " explanation", reason in result["reason"] and "其他应用" in result["reason"]
                    and not d.state(name)["handoffs"])
            d.send("snapshot", name)
            snapshot, = d.tmp.glob("check-*.png")
            snapshot.rename(d.tmp / f"{kind.split('-')[0]}-blocked.png")
        else:
            if kind == "text":
                controls = d.state(name)["controls"]
                d.check("PDF single page", not controls["previous"] and not controls["next"]
                        and controls["input"] == "1" and controls["total"] == "/ 1", controls=controls)
            d.send("find", name, "Budget")
            match = d.state(name, lambda s: s.get("selection") == "Budget")
            value = d.send("copy", name, "72846")["copy"]
            d.check(kind, match["hits"] == 1 and value == "72846", state=match, copied=value)
            if kind in fields or kind == "action":
                d.send("snapshot", name)
                snapshot, = d.tmp.glob("check-*.png")
                snapshot.rename(d.tmp / f"{kind}-1-1.png")
                if kind in fields:
                    text = fields[kind]
                    d.send("find", name, text)
                    # The explicit 72846 selection still owns the native selection.
                    # Check the actual find hit before making a fresh copy selection.
                    field = d.state(name, lambda s: not s["finding"] and s.get("currentPDF") == text)
                    d.check(kind + " field is searchable and copyable", field["hits"] == 1 and field["currentPDF"] == text
                            and field["hitVisible"] and field["selection"] == "72846" and field["explicitPDF"]
                            and d.send("copy", name, text)["copy"] == text and not field["handoffs"], state=field)
                    if kind != "form":
                        d.send("zoom", name)
                        scaled = d.state(name, lambda s: s["zoom"] > field["zoom"])
                        d.check(kind + " zoom retains field", scaled["zoom"] > field["zoom"] and scaled["page"] == 1
                                and scaled["hits"] == 1 and d.send("copy", name, text)["copy"] == text)
                        time.sleep(.18)
                        d.send("snapshot", name)
                        snapshot, = d.tmp.glob("check-*.png")
                        snapshot.rename(d.tmp / f"{kind}-zoom.png")
            if kind == "mixed":
                d.send("find", name, "314")
                time.sleep(.35)
                scan = d.state(name)
                number = d.send("copy", name, "314")["copy"]
                d.check("raster-only", scan["hits"] == 0 and not number, state=scan, copied=number)
        d.stop()
        d.check(kind + " untouched", (d.data / name).read_bytes() == before)


def environment(driver):
    driver.record("environment", build=driver.app.name, hardware=info(["sysctl", "-n", "machdep.cpu.brand_string", "hw.memsize"]),
                  macOS=info(["sw_vers"]), power=info(["pmset", "-g", "batt"]),
                  modes=info(["pmset", "-g", "custom"]), samples=fingerprint(driver.data),
                  executable=driver.executable_sha256)


def finish(driver):
    for pattern in ("*.png", "*.log"):
        for path in driver.tmp.glob(pattern):
            shutil.copy(path, driver.output)
    driver.record("end", power=info(["pmset", "-g", "batt"]), failedChecks=driver.failures)


def prepare_resize(driver):
    environment(driver)
    live_resize.prepare(driver)


def finish_resize(driver):
    subprocess.run(["defaults", "delete", "org.glancy.reader.bench", driver.tmp.name + ".theme"],
                   capture_output=True)
    finish(driver)


def main(argv=None):
    parser = argparse.ArgumentParser(allow_abbrev=False)
    groups = {"window-size": window_size,
              "remote-images": remote_images, "recent": recent, "workflow": workflow, "feedback": feedback, "settings": settings, "localization": localization, "panel": lambda d: typography(d, scenario=panel), "find": find, "slow-images": slow_images, "sidebar": sidebar, "keyboard": keyboard, "preferences": lambda d: typography(d, scenario=preferences),
              "elements": lambda d: typography(d, scenario=elements), "typography": typography,
              "pointer": lambda d: typography(d, scenario=pointer), "live-resize": live_resize,
              "attachments": lambda d: typography(d, scenario=attachments),
              "tables": lambda d: typography(d, scenario=tables),
              "decorations": lambda d: typography(d, scenario=decorations),
              "math": lambda d: typography(d, scenario=math_checks),
              "html": lambda d: typography(d, scenario=html_checks),
              "mermaid": lambda d: typography(d, scenario=mermaid),
              "syntax": lambda d: typography(d, scenario=syntax),
              "theme": theme, "history": history, "history-input": history_input, "history-startup": history_startup, "files": files, "navigation": navigation, "links": links, "images": images, "hot": hot, "saves": saves, "continuity": continuity,
              "anchors": anchors, "session": session, "session-events": session_events, "pdf": pdf_range,
              "pdf-anchors": pdf_anchors}
    parser.add_argument("group", choices=groups)
    validation.options(parser)
    args = parser.parse_args(argv)
    if args.group == "live-resize":
        plan = validation.select(parser, args, args.group, live_resize.cases(), ["wrap-boundary"],
                                 ["plain-end", "direct-reread", "partial-hold", "partial-split", "wrap-boundary"])
        if os.getenv("GLANCY_BENCH_DRAG") != "1":
            parser.error("阻塞，系统拖窗需要显式设置 GLANCY_BENCH_DRAG=1，未启动应用")
        return validation.execute(plan, prepare_resize, finish_resize)
    if args.list or args.plan or args.case or args.level or args.reuse:
        parser.error("这些选项仅适用于 live-resize 组")
    with result_dir(args.group) as output, workspace(output) as tmp:
        driver = Driver(Path(tmp), output)
        environment(driver)
        try:
            groups[args.group](driver)
        except Exception as exc:
            driver.record("failure", error=str(exc))
            raise
        finally:
            driver.stop()
            if args.group in ("decorations", "tables", "attachments"):
                subprocess.run(["defaults", "delete", "org.glancy.reader.bench", driver.tmp.name + ".theme.layout"],
                               capture_output=True)
            if args.group == "links":
                subprocess.run(["defaults", "delete", "org.glancy.reader.bench", driver.tmp.name + ".theme.markdownApp"],
                               capture_output=True)
            finish(driver)
        if driver.failures:
            raise SystemExit(1)


if __name__ == "__main__":
    main()
