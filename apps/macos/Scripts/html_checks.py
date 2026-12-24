"""GlancyBench only. Keep the input identical for before/after measurements."""
import time

from bench import MD

NAME = "HTML 综合测试.md"


def readable(d):
    for trial in range(1, 6):
        ready = d.launch(NAME, True, foreground=True)
        d.record("readable", trial=trial, **ready)
        if trial < 5:
            d.stop()
    d.send("size", NAME, "920x820")
    time.sleep(.4)


def dense(d, interact=None):
    name = "密集 HTML.md"
    (d.data / name).write_text("".join(
        f'<details><summary>第 {i} 组</summary><p>折叠的 <b>段落</b> {i}</p></details>\n\n'
        '<p>行内 <mark>高亮</mark>、<kbd>Tab</kbd>，H<sub>2</sub>O 和 <i>English</i>。</p>\n\n'
        '<table><tr><th>编号</th><th>内容</th></tr><tr><td>02</td><td>表格</td></tr></table>\n\n'
        for i in range(300)))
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
    time.sleep(.5)
    if interact:
        metrics.update(interact(name))
    d.send("openSample", name, MD)
    d.wait("ready")
    old = d.send("close", name, "attachments")
    time.sleep(3)
    closed = d.send("state", MD, "attachments")
    d.record("dense", ready=ready["ms"], peak=old["peakFootprint"], after=closed["footprint"], **metrics)
    d.check("dense window released", old["detached"] and not closed["retained"] and closed["detachedBlocks"],
            retained=closed["retained"])
    d.stop()


def html_checks(d, resize, capture):
    readable(d)
    doc = (d.data / NAME).read_text()
    state = d.images_ready(NAME)
    d.check("README local images and table image", state["picture"] == [True]*4
            and state["imageSizes"][0] == [120, 82] and state["imageSizes"][3][0] == 32,
            sizes=state["imageSizes"])

    def h(action="", name=NAME):
        return d.send("html", name, action)

    def key(value):
        assert d.send("key", NAME, value)["delivered"]

    def anchor(title):
        d.send("anchor", NAME, title)
        time.sleep(.35)

    def find(word):
        d.send("focus", NAME)
        d.send("find", NAME, word)
        return d.state(NAME, lambda s: s.get("currentMarkdown") == word and s.get("fullyVisible"))

    def snap(label):
        time.sleep(.25)
        d.send("snapshot", NAME)
        image, = d.tmp.glob("check-*.png")
        image.rename(d.output / (label + "-1-1.png"))

    capture(NAME, "浅色", "light")
    initial = h()
    sub, sup = h("style:2"), h("style:x2")
    d.check("formal inline offsets", sub["shift"] < 0 < sup["shift"] and sub["size"] == sup["size"] < 16
            and h("style:Cmd")["mono"], sizes=[sub["size"], sup["size"]], shifts=[sub["shift"], sup["shift"]])
    title, bold, italic = h("style:HTML 容器测试"), h("style:粗体"), h("style:斜体")
    d.check("container, local heading and traits", title["indent"] == bold["indent"] == 16
            and title["size"] > bold["size"] and bold["bold"] and italic["italic"], title=title, italic=italic)
    ink = d.send("embedInfo", NAME)["ink"]
    d.check("painted native table", ink.get("table-2", 0) >= 10 and h("style:内容 A2")["table"], ink=ink)
    h("body")
    key("tab")
    focus = h()
    key("space")
    opened = h()
    key("return")
    closed = h()
    click = h("click")
    positions = [s.get("y", -999) for s in (initial, focus, opened, closed, click)]
    d.check("disclosure pointer, keyboard, accessibility and anchor",
            initial["opened"] == [False, False, True] and focus.get("focus")
            and focus["label"] == "点击展开 HTML details" and opened["expanded"] and not closed["expanded"]
            and click["expanded"] and opened["length"] > closed["length"]
            and max(positions) - min(positions) <= 1, positions=positions, opened=opened)
    h("body")
    capture(NAME, "深色", "expanded")
    d.send("material", NAME, "contrast")
    snap("contrast")
    d.send("material", NAME, "reset")
    d.send("theme", NAME, "浅色")
    h("click")
    table = h("menu:列 A")
    inline = h("show:蓝色")
    d.check("context actions preserve native menus and original source", inline.get("popover")
            and len(inline["menu"]) > 2 and inline["menu"][-2:] == ["查看 HTML 源码", "复制 HTML 源码"]
            and inline.get("copy") == '<span style="color: #2563eb;">蓝色 span</span>'
            and table.get("copy") == doc[doc.index("<table>"):doc.index("</table>")+8], source=inline.get("copy"))
    time.sleep(.3)
    d.send("htmlPanel", NAME)
    popup, = d.tmp.glob("check-*.png")
    popup.rename(d.output / "source-1-1.png")
    h("close")
    time.sleep(.25)
    text = d.send("copy", NAME, "下面是常见~内容 A2")["copy"]
    d.check("visible selection skips folded text and attributes",
            all(s in text for s in ("蓝色 span、高亮 mark、H2O、x2", "HTML 容器测试", "列 A\t列 B\n内容 A1\t内容 B1\n内容 A2\t内容 B2"))
            and "内部的内容" not in text and "<" not in text, text=text)
    h("body")
    hit = find("高亮 mark")
    picked = h("select:高亮 mark")
    d.check("mark, current hit and selection", hit.get("fullyVisible") and h("style:高亮 mark")["mark"]
            and picked["copy"] == "高亮 mark")
    snap("highlight")
    key("esc")
    h("body")
    hit = find("第一步")
    d.check("hidden Markdown hit", hit["hits"] == 1 and hit.get("fullyVisible") and hit["focused"]
            and hit["selection"] == "第一步" and h("state:1")["opened"][1], hit=hit)
    snap("found")
    key("esc")
    d.check("temporary open restored", not h()["opened"][1])
    find("第一步")
    anchor("行内与块级")
    before = d.send("measure", NAME, "行内与块级")
    key("esc")
    time.sleep(.3)
    after = d.send("measure", NAME, "行内与块级")
    d.check("manual scroll outranks temporary hit", before["visible"] and after["visible"]
            and abs(before["y"] - after["y"]) <= 1 and not h()["opened"][1], y=[before["y"], after["y"]])
    anchor("Glancy")
    capture(NAME, "深色", "readme")
    d.check("center and copy alt", h("style:Glancy")["center"]
            and "Glancy Logo\n项目主页 版本\n安装说明 · 使用文档" in d.send("copy", NAME, "Glancy~使用文档")["copy"])
    h("body")
    link = h("imageLink")
    sheet = d.state(NAME, lambda s: s["sheet"])
    labels = d.send("dismiss", NAME).get("labels", []) if sheet["sheet"] else []
    d.check("only the linked badge reaches browser confirmation", link.get("activated") and not link["sibling"]
            and 365 < link["imageFrame"][0] < 370 and "https://example.com" in labels, labels=labels, link=link)
    time.sleep(.4)
    d.send("theme", NAME, "浅色")
    assert d.send("link", NAME, "安装说明 ·").get("activated")
    target = d.state(NAME, lambda s: s["top"] == "安装说明")
    d.check("HTML heading anchor", target["top"] == "安装说明")
    # The shared readiness probe requires both readable ink and a real scroll range.
    with (d.data / "说明.md").open("a") as target_file:
        target_file.write("\n\n本地说明的临时测试副本，用于核对第二个阅读窗口。\n" * 48)
    assert d.send("link", NAME, "使用文档").get("activated")
    opened = d.wait("ready")
    d.check("HTML relative document link", opened["file"] == "说明.md" and opened["windows"] == 2)
    d.send("close", "说明.md")
    d.send("activate", NAME)
    time.sleep(.4)
    anchor("安装说明 ·")
    h("click:1")
    h("body")
    find("第二步")
    key("esc")
    d.check("manual choice survives find", h()["opened"][1])
    resize(NAME, 360)
    for size in (12, 32):
        d.send("layout", NAME, size)
        time.sleep(.3)
        d.send("top", NAME)
        time.sleep(.25)
        snap("narrow-" + str(size))
        d.check("narrow layout " + str(size), h()["map"] and h()["opened"][1]
                and d.state(NAME)["outerX"] == 0 and h("style:Cmd")["size"] < size)
    d.send("layout", NAME, "reset")
    # The five-column sample now fits at 16 pt. Require real overflow
    # at a larger size, retaining the original pin and last-column checks.
    resize(NAME, 660)
    h("body")
    last = find("HTML-COLUMN-END")
    time.sleep(.4)
    narrow = resize(NAME, 580)
    d.check("adaptive HTML final cell", all(s.get("fullyVisible") and s.get("pinned") == 0
            and s["offset"] == s["outerX"] == 0 and s["selection"] == "HTML-COLUMN-END" for s in (last, narrow)),
            last=last, narrow=narrow)
    d.send("layout", NAME, "30")
    last = resize(NAME, 660)
    narrow = resize(NAME, 580)
    d.check("native wide table final cell", last.get("fullyVisible") and last.get("pinned", 0) > 0
            and narrow.get("fullyVisible") and narrow.get("pinned", 0) > 0 and narrow["offset"] > 0 and narrow["outerX"] == 0
            and narrow["selection"] == "HTML-COLUMN-END", last=last, narrow=narrow)
    snap("table")
    d.send("layout", NAME, "reset")
    key("esc")
    d.check("table cell selection", h("select:HTML-COLUMN-END").get("copy") == "HTML-COLUMN-END")
    rows = d.send("copy", NAME, "序号~尾行")["copy"]
    d.check("copy styled cells", "01\t图标\t安装说明\t横向滚动" in rows and "\n02\t尾行" in rows)
    resize(NAME, 920)
    h("body")
    anchor("行内与块级")
    time.sleep(.6)
    d.check("typeset math after folded text", h()["math"] > 0 and h()["map"]
            and "$E=mc^2$" in d.send("copy", NAME, "中文🙂")["copy"])
    h("body")
    snap("mixed")
    unknown = h("menu:可读 &")
    d.check("unknown tag preserves spelling", unknown.get("copy") == "<X-note title='A &amp; B'>可读 &amp; 完整</X-note>")
    h("body")
    pre = find("HTML-PRE-END")
    d.check("pre local scroll and verbatim copy", pre.get("fullyVisible") and pre["offset"] > 0
            and '    if (x < 10) {\n        print("<b>保留标签</b>")' in d.send("codeCopy", NAME, "HTML-PRE-END")["copy"])
    key("esc")
    anchor("行内示例")
    time.sleep(.7)
    snap("fallback")
    d.check("inert fallback and no external requests",
            "<script>禁止执行()</script>" in d.send("copy", NAME, "禁止执行")["copy"]
            and not d.send("networkImages", NAME)["queries"] and not d.send("networkImages", NAME)["requests"])
    for delta in (-1000, 450, 2400, -5000):
        d.send("mdScroll", NAME, delta)
    anchor("Glancy")
    d.check("disclosure remount", h("state:1").get("expanded") and h()["map"])
    d.send("fullscreen", NAME, "toggle")
    time.sleep(1.4)
    full = d.send("fullscreen", NAME)["full"]
    if full:
        d.send("fullscreen", NAME, "toggle")
        time.sleep(1.4)
    d.check("full screen and return", full and not d.send("fullscreen", NAME)["full"] and h()["opened"][1])
    path = d.data / NAME
    path.write_text("外部新增\n\n" + doc)
    d.wait("updated")
    d.check("unambiguous refresh", h()["opened"][1])
    path.write_text(doc.replace("查看安装说明", "查看其他说明"))
    d.wait("updated")
    d.check("changed details resets", not h()["opened"][1])
    d.stop()
    network(d, h)

    def toggles(name):
        results = [h("toggle", name) for _ in range(24)]
        d.check("bounded disclosure mounts and mapping", all(0 < r["buttons"] < 20 and r["map"]
                and r["opened"][0] == (i % 2 == 0) for i, r in enumerate(results)))
        return dict(toggle=[r["ms"] for r in results])
    dense(d, toggles)


def network(d, h):
    import subprocess
    name = MD
    path = d.data / name
    tail = "\n\n用于窗口采样的正文，在远程图片加载前即可滚动与查找。\n" * 60
    blocked = """<div><img src="slow.png"><img src="https://images.glancy.dev/rejected"><script>bad()</script></div>

反引号与代码 <b>`<img src="slow.png">`</b> <code>示例</code>

转义与代码 <b>\\<img src="https://images.glancy.dev/escaped"></b> <code>示例</code>

<iframe><a href="https://example.com"><img src="https://images.glancy.dev/iframe"></a></iframe>

<div style="background-color:url(https://images.glancy.dev/css)">保留原文</div>"""
    remote = '<p align="center"><img src="http://images.glancy.dev/slow" width="120" alt="模拟远程"></p>'
    path.write_text('# 测试图片的访问边界\n\n<details><summary>仅展开后读取</summary>' + remote
                    + '</details>\n\n' + blocked + tail)
    (d.data / "slow.png").write_bytes((d.data / "sample.png").read_bytes())
    try:
        d.launch(name, True, foreground=True)
        time.sleep(.55)
        before = d.send("networkImages")
        d.check("no hidden DNS or rejected image reads", not before["queries"] and not before["requests"]
                and not d.send("imageRead")["reads"] and d.state()["picture"] == [False], stats=before)
        h("click", name)
        time.sleep(.4)
        d.send("focus")
        d.send("find", name, "正文")
        hit = d.state(condition=lambda s: s.get("fullyVisible"))
        selected = d.send("copy", name, "用于窗口采样")["copy"]
        d.send("anchor", name, "用于窗口采样")
        time.sleep(.3)
        mark = d.send("measure", name, "用于窗口采样")
        state = d.state(condition=lambda s: not s["pendingImages"], timeout=7)
        after = d.send("measure", name, "用于窗口采样")
        stats = d.send("networkImages")
        d.check("HTTPS upgrade, asynchronous fill, hit and selection", stats["requests"] == 1 and not stats["unsafe"]
                and state["picture"] == [True] and state.get("hits") == hit["hits"] == 60
                and selected == d.send("copySelection")["copy"] and mark["visible"] and after["visible"]
                and 0 < mark["y"] < 30 and abs(mark["y"] - after["y"]) <= 1,
                stats=stats, y=[mark["y"], after["y"]], state=state)
        d.send("settings", name, "menu")
        d.send("settings", name, "隐私")
        time.sleep(.3)
        assert not d.send("settings", name, "remote")["remote"]
        path.write_text('# 图片开关关闭\n\n' + remote.replace("/slow", "/off") + "\n\n" + blocked + tail)
        d.wait("updated")
        state = d.images_ready()
        disabled = d.send("networkImages")
        d.check("disabled means no new DNS or request", "已关闭" in state["imageReasons"][0]
                and disabled["queries"] == stats["queries"] and disabled["requests"] == stats["requests"],
                stats=disabled)
    finally:
        d.stop()
        key = ["org.glancy.reader.bench", d.tmp.name + ".theme.remoteImages"]
        if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
            subprocess.run(["defaults", "delete", *key], check=True)
