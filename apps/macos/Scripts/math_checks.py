"""Native math regression, driven only through isolated GlancyBench windows."""
import time

from bench import MD

NAME = "数学公式综合测试.md"


def dense(d, inspect=None):
    name = "密集公式.md"
    (d.data / name).write_text("".join(
        f"第 {i} 组。$E=mc^2$ 与 $x_{i % 9}$ 的测量结果。\n\n"
        r"$$\sum_{k=1}^{n} k = \frac{n(n+1)}{2}$$" + "\n\n" for i in range(300)))
    ready = d.launch(name, True, foreground=True)
    time.sleep(.7)
    metrics = {}
    for mode in ("scroll", "resize"):
        metrics[mode] = d.send("motion", name, mode)["ms"]
        time.sleep(.3)
    metrics["zoom"] = [d.send("layout", name, key)["ms"] for key in ["+", "-"] * 12]
    for delta in [1400, 3000, -2100, 5500, -3900, -9000]:
        d.send("mdScroll", name, delta)
    d.send("top", name)
    time.sleep(.6)
    if inspect:
        inspect(name)
    d.send("openSample", name, MD)
    d.wait("ready")
    old = d.send("close", name, "attachments")
    time.sleep(3)
    closed = d.send("state", MD, "attachments")
    d.record("dense", ready=ready["ms"], peak=old["peakFootprint"], after=closed["footprint"], **metrics)
    d.check("dense window released", old["detached"] and not closed["retained"] and closed["detachedBlocks"],
            retained=closed["retained"])
    d.stop()


def math_checks(d, resize, capture):
    import shutil
    import subprocess
    name = NAME
    path = d.data / name
    original = path.read_text()
    shutil.copy(path, d.output / name)

    def inspect(index=0, action="", file=name):
        return d.send("math", file, f"{index}:{action}")

    def wait(index=0, file=name, *, inline=False, source=False):
        end = time.monotonic() + 5
        while True:
            result = inspect(index, file=file)
            if inline:
                if any(result["painted"]):
                    return result
            elif not result["busy"] and result.get("intact") and result.get("source") == source:
                if source or result["drawn"]:
                    return result
            if time.monotonic() > end:
                raise AssertionError(result)
            time.sleep(.03)

    def go(title):
        d.send("anchor", name, title)
        time.sleep(.35)

    def shot(label, retina=False):
        time.sleep(.25)
        d.send("snapshot", name, "retina" if retina else "")
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / f"{label}-1-1.png")

    for trial in range(1, 6):
        ready = d.launch(name, True, foreground=True)
        d.record("readable", trial=trial, **ready)
        first = wait(inline=True)
        d.record("paint", trial=trial, ms=(min(t for t in first["painted"] if t) - ready["sent"]) / 1e6,
                 request=(first["request"] - ready["sent"]) / 1e6,
                 helper=(first["reply"] - first["request"]) / 1e6,
                 receipt=(first["time"] - ready["sent"]) / 1e6)
        if trial != 5:
            d.stop()
    d.send("size", name, "920x740")
    time.sleep(.35)
    expected = [r"\int_0^1 x^2 \, dx = \frac{1}{3}", "\\begin{bmatrix}\n1 & 2 \\\\\n3 & 4\n\\end{bmatrix}",
                r"\frac{19}{24} \times 100\% \approx 79.2\%"]
    for index, tex in enumerate(expected):
        result = wait(index)
        d.check("formal display " + str(index), result["drawn"] and not result["source"]
                and result["map"] and result["intact"], drawn=result["drawn"])
        inspect(index, "leave")
    capture(name, "浅色", "light")
    capture(name, "深色", "dark")
    inspect(0, "contrast")
    shot("contrast")
    inspect(0, "normal")
    d.send("theme", name, "浅色")
    inline = inspect(0, "menu")
    d.check("inline baseline, source menu", inline["menu"] == ["查看源码", "复制源码"]
            and 0 < inline["sizes"][0][1] <= 27.2 and inline["sizes"][0][2] < 0, bounds=inline["sizes"][0])
    d.check("inline copy", inspect(0, "inline")["copy"] == "E = mc^2")
    inspect(0, "close")
    inspect(0, "body")
    d.send("key", name, "tab")
    focused = inspect()["key"]
    d.send("key", name, "return")
    d.check("keyboard popover", focused and inspect()["popover"])
    inspect(0, "close")
    partial = inspect(0, "partial")
    d.check("one selected attachment", partial["copy"] == "$E = mc^2$")
    copied = d.send("copy", name, "质能关系~79.2")["copy"]
    d.check("cross block copy with delimiters", "$E = mc^2$" in copied and copied.count("$$") == 6
            and all(tex in copied for tex in expected) and "\ufffc" not in copied)
    inspect(0, "body")
    for index, tex in enumerate(expected):
        copy = inspect(index, "copy")
        d.check("special copy " + str(index), copy["copy"] == "\n" + tex + "\n" and copy["feedback"] == "已复制")
    d.send("focus", name)
    d.send("find", name, "bmatrix")
    search = d.state(name, lambda s: s.get("fullyVisible") and s.get("selection") == "bmatrix")
    d.check("matrix hit opens source", search["count"] == "1 / 2" and search["focused"] and inspect(1)["source"])
    shot("find-matrix")
    d.send("key", name, "esc")
    time.sleep(.25)
    d.check("exit restores math", not inspect(1)["source"])
    inspect(1, "leave")
    hidden = inspect(1)
    hover = inspect(1, "hover")
    d.check("hover without reflow", not hidden["visible"] and hover["visible"] and hidden["y"] == hover["y"])
    focus = inspect(1, "focus")
    inspect(1, "leave")
    d.check("keyboard controls", focus["focus"] and inspect(1)["visible"])
    d.send("key", name, "return")
    shot("source")
    switched = inspect(1)
    d.send("key", name, "return")
    time.sleep(.3)
    back = inspect(1)
    d.check("source toggle in place", switched["source"] and switched["mode"] == "公式" and not back["source"]
            and all(abs(state["y"] - hover["y"]) <= 1 for state in (switched, back)))
    inspect(1, "body")
    d.check("blur hides controls", not inspect(1)["visible"])
    d.send("focus", name)
    d.send("find", name, "bmatrix")
    d.state(name, lambda s: s.get("fullyVisible"))
    inspect(1, "toggle")
    inspect(1, "toggle")
    d.send("key", name, "esc")
    d.check("manual source survives find", inspect(1)["source"])
    path.write_text(original + "\n\n追加文字，原矩阵应保持源码。\n")
    d.wait("updated")
    kept = wait(1, source=True)
    d.check("manual source survives external save", kept["drawn"] == 0 and kept["mode"] == "公式"
            and inspect(1, "copy")["copy"] == "\n" + expected[1] + "\n")
    inspect(1, "toggle")
    wait(1)
    go("9.1")
    repeated = inspect()
    d.check("repeat offsets and cache", repeated["map"] and repeated["inline"] >= 10
            and len(set(repeated["offsets"])) == repeated["inline"]
            and repeated["painted"][0] == repeated["painted"][2], count=repeated["inline"])
    shot("inline", True)
    d.check("link after emoji and math", d.send("link", name, "分段函数").get("activated"))
    go("9.2")
    for i in range(3, 7):
        d.check("complex display " + str(i), wait(i)["drawn"] > 0)
    shot("complex", True)
    go("9.3")
    for i in range(7, 11):
        d.check("fence or operator " + str(i), wait(i)["drawn"] > 0)
    d.check("fence indentation", inspect(7, "copy")["copy"] == "  \\sum_{i=1}^{n} i = \\frac{n(n+1)}{2}\n")
    go("9.4")
    resize(name, 360)
    go("9.4")
    wide = wait(11)
    pan = inspect(11, "pan")
    d.check("local wide scroll", pan["pan"] > 0 and wide["width"] > 360
            and pan["scroll"] == wide["scroll"] and d.state(name)["outerX"] == 0, width=wide["width"], pan=pan["pan"], y=[wide["scroll"], pan["scroll"]])
    shot("narrow")
    resize(name, 920)
    go("9.5")
    shot("fallback")
    for i in (12, 13):
        d.check("bad input " + str(i), wait(i, source=True)["drawn"] == 0)
    neg = d.send("copy", name, "价格~行内回退")["copy"]
    d.check("currency, code, invalid TeX", all(t in neg for t in ("$5 和 $10", "$not_math$", "$$$错误$$$",
            r"$\unknown{x}$", r"$\sqrt{a$", "$y=x+1$")))
    inspect(0, "body")
    d.send("focus", name)
    d.send("find", name, "x_1")
    positions = []
    for n in range(3):
        if n:
            d.send("key", name, "return")
        hit = d.state(name, lambda s: s.get("fullyVisible") and s.get("index") == n)
        positions.append(hit["local"])
        d.check("inline hit " + str(n), hit["hits"] == 3 and hit["selection"] == "x_1" and hit["focused"])
    d.check("distinct locations", len(set(positions)) == 3)
    shot("find-inline")
    path.write_text("新增段落\n\n" + original)
    d.wait("updated")
    refreshed = d.state(name, lambda s: s.get("fullyVisible") and s["index"] == 2)
    d.check("saved hit and anchor", refreshed["focused"] and refreshed["selection"] == "x_1")
    d.send("key", name, "esc")
    time.sleep(.4)
    d.check("restore inline after find", inspect()["map"] and inspect()["inline"] >= 5)
    go("9.6")
    time.sleep(.45)
    mixed = d.send("copy", name, "混排开始~混排结束")["copy"]
    d.check("table code math and diagram copy", all(value in mixed for value in (
        "$x^2$", "距离\t$s=vt$", "let speed = 12", "graph LR", "$v=s/t$")) and "\ufffc" not in mixed)
    inspect(0, "body")
    d.send("top", name)
    time.sleep(.5)
    wait(0)
    for delta in (890, 1900, -450, 1100, -4200):
        d.send("mdScroll", name, delta)
    time.sleep(.45)
    remount = wait(1)
    d.check("remount", remount["map"] and remount["inline"] >= 1 and remount["drawn"] > 0)
    before = remount["sizes"][0][0]
    d.send("layout", name, "+")
    time.sleep(.25)
    larger = inspect()["sizes"][0][0]
    d.send("layout", name, "12")
    time.sleep(.25)
    small = inspect()["sizes"][0][0]
    d.send("layout", name, "32")
    time.sleep(.25)
    large = inspect()["sizes"][0][0]
    d.check("local and global formula size", small < before < larger < large,
            widths=[small, before, larger, large])
    shot("large", True)
    d.send("layout", name, "reset")
    notes = "排版测试.md"
    d.launch(notes, foreground=True)
    d.send("anchor", notes, "在座率等于")
    time.sleep(.6)
    d.check("real typesetting sample", wait(0, notes)["drawn"] and
            inspect(0, "copy", notes)["copy"].strip() == expected[-1])
    d.check("no external requests", d.send("networkImages", name)["queries"] == 0
            and d.send("networkImages", name)["requests"] == 0)
    d.stop()

    # Confirm image targets still point at their own attachments after
    # replacing the preceding TeX. An image inside TeX is never a request.
    mixed = "图文公式.md"
    tail = "\n\n重复的对照正文用于测量窗口中的文本笔画，标记为 Glancy 数学测试。\n" * 60
    excess = "x" * 4097
    (d.data / mixed).write_text("前文🙂 $a^2$ ![色卡甲](sample.png) $b^2$ ![色卡乙](sample.png) 末尾\n\n"
                                r"$\unknown{![禁止](https://example.invalid/test.png)}$" + "\n\n"
                                + "$$" + excess + "$$\n\n后文" + tail)
    d.launch(mixed, True, foreground=True)
    wait(file=mixed, inline=True)
    time.sleep(.35)
    pictures = d.images_ready(mixed)
    status = inspect(file=mixed)
    copied = d.send("copy", mixed, "前文~后文")["copy"]
    d.check("image positions and literal image in TeX", pictures["picture"] == [True, True]
            and status["inline"] == 2 and status["map"] and "\ufffc" not in copied
            and "$a^2$ 色卡甲 $b^2$ 色卡乙" in copied and "![禁止]" in copied
            and d.send("networkImages", mixed)["queries"] == 0
            and d.send("networkImages", mixed)["requests"] == 0, images=pictures["picture"])
    d.check("oversize source intact", status["source"] and not status["drawn"]
            and "$$" + excess + "$$" in copied and inspect(0, "copy", mixed)["copy"] == excess)
    d.stop()

    # Hold a completed response in Bench only. A newer document must be
    # authoritative even after the old helper returns or the window closes.
    delayed = "延迟.md"
    path = d.data / delayed
    path.write_text("无公式的文档直接显示普通段落。" + tail)
    d.launch(delayed, True, foreground=True)
    d.check("no work for plain text", inspect(file=delayed)["started"] == 0 and
            subprocess.run(["pgrep", "-P", str(d.pid), "-x", "GlancyMath"], capture_output=True).returncode == 1)
    path.write_text("$$x^2$$" + tail + "\n\n$$y^2$$" + tail)
    d.wait("updated")
    wait(0, delayed)
    d.send("holdMath", delayed)
    d.send("anchor", delayed, "$$y")
    d.state(delayed, lambda s: s["held"])
    path.write_text("$$x^2$$" + tail + "\n\n" + r"$$\unknown{y}$$" + tail)
    d.wait("updated")
    d.send("release", delayed)
    d.send("anchor", delayed, r"$$\unknown")
    time.sleep(.3)
    late = wait(1, delayed, source=True)
    d.check("late drawing discarded after save", not late["drawn"] and late["intact"])
    d.send("openSample", delayed, MD)
    d.wait("ready")
    d.send("holdMath", delayed)
    d.send("top", delayed)
    d.state(delayed, lambda s: s["held"])
    d.send("close", delayed, "attachments")
    d.send("release", MD)
    time.sleep(3)
    closed = d.send("state", MD, "attachments")
    idle = subprocess.run(["pgrep", "-P", str(d.pid), "-x", "GlancyMath"], capture_output=True)
    d.check("late reply and idle exit", not closed["retained"] and idle.returncode == 1 and not idle.stderr,
            retained=closed["retained"])
    d.stop()

    def cache_check(file):
        state = wait(0, file)
        d.check("bounded reusable viewport cache", state["cache"] <= 12 * 1024 * 1024
                and state["started"] <= 11 and state["reused"] > state["started"] and state["map"],
                cache=state["cache"], started=state["started"], reused=state["reused"])
    dense(d, cache_check)
    helper_limits(d)


def helper_limits(d):
    import base64
    import json
    import subprocess
    from bench import now
    tool = d.app / "Contents/Helpers/GlancyMath"
    valid = [r"E = mc^2", r"\frac{19}{24} \times 100\% \approx 79.2\%", r"\frac{1}{3}",
             r"\vec{x}+\overline{AB}+\underline{pq}", r"\sqrt{x}", r"\text{中文}"]
    bad = ["x" * 4097, r"\sqrt{" * 25 + "x" + "}" * 25, r"\begin{matrix}" + "1&" * 18 + r"0\end{matrix}",
           r"\frac{x}", r"\sqrt{", r"\rule{1000000em}{20000em}", r"\input{no-file}",
           r"\includegraphics{https://example.invalid}", r"\def\x{1}", r"\foo", "x" * 2000]
    with subprocess.Popen([tool], cwd=d.tmp, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                          text=True) as proc:
        times, rss, bars, rendered = [], [], [], []
        for tex in valid + bad + valid[:1]:
            start = now()
            print(json.dumps(dict(tex=tex, display=True)), file=proc.stdin, flush=True)
            item = json.loads(proc.stdout.readline())
            times.append((now() - start) / 1e6)
            rss.append(int(subprocess.check_output(["ps", "-p", str(proc.pid), "-o", "rss="])))
            rendered.append(item is not None)
            if item:
                pixels = base64.b64decode(item["pixels"])
                width = item["width"]
                assert len(pixels) == width * item["height"] <= 2_000_000
                if tex == r"\frac{1}{3}":
                    bars = [i for i in range(item["height"]) if max(pixels[i*width+7:(i+1)*width-7]) < 160]
        proc.stdin.close()
        d.check("signed renderer and limits", proc.wait(timeout=4) == 0 and not proc.stderr.read()
                and rendered == [True] * len(valid) + [False] * len(bad) + [True] and len(bars) >= 2,
                times=times, rss=rss, bars=bars, rendered=rendered)
