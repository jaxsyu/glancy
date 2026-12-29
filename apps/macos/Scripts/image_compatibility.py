"""Six section 5 references, with a distinct, generated color strip for each asset."""
import struct
import zlib

REMOTE = "https://dummyimage.com/640x240/e8eef7/294766.png&text=Yworld+Remote+Image"


def strip(path, index, width=560, height=72, *, stripes=False):
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))

    def rgb(color):
        return bytes.fromhex(color)

    color = rgb(["267786", "d28448", "5269ae", "936187", "294766"][index])
    pale = bytes((value + 4 * 255) // 5 for value in color)
    row = color * (80 + 68 * index) + pale * (width - 80 - 68 * index)
    if stripes:
        row = (color * 8 + pale * 8) * (width // 16)
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">2I5B", width, height, 8, 2, 0, 0, 0))
                     + chunk(b"IDAT", zlib.compress((b"\0" + row) * height)) + chunk(b"IEND", b""))


def local_resolution(d):
    import time
    from bench import MD, HOT

    strip(d.data / "slow.png", 0, 2880, 480, stripes=True)
    (d.data / "detail.png").symlink_to("slow.png")
    detail = '<img src="./detail.png" width="720" alt="细条纹">'
    thumb = '<img src="slow.png" width="72" alt="缩略图">\n\n'
    scores = []
    for name, prefix in [(MD, thumb), (HOT, "")]:
        (d.data / name).write_text("# 本地图片清晰度\n\n" + prefix + detail + "\n\n正文。\n" * 100)
        d.launch(name, name == MD)
        state = d.images_ready(name)
        time.sleep(.24)
        width, height = d.send("decorations", name, "save")["pixels"]
        pixels = (d.tmp / "window.rgba").read_bytes()
        # Count high-contrast transitions across the centre of the 720 pt image.
        rows = []
        for y in range(85, height - 45):
            start = (y * width + width // 2 - 300) * 4
            red = pixels[start:start + 2400:4]
            rows.append(sum(abs(a - b) > 55 for a, b in zip(red, red[1:])))
        scores.append(sorted(rows)[-60])
        d.check("Local alias size " + name, state["picture"] == [True] * (2 if prefix else 1)
                and state["imageSizes"][-1] == [720, 120] and state["topBlock"] == 0, state=state)
    d.check("Large alias retains standalone stripe contrast", scores[1] >= 270 and scores[0] >= .97 * scores[1],
            transitions=scores)
    d.stop()


def compatibility(d):
    assets = d.tmp / "assets"
    (assets / "nested").mkdir(parents=True)
    for index, filename in enumerate(["sample-image.png", "image with spaces.png", "中文图片.png",
                                      "nested/nested-image.png"]):
        strip(assets / filename, index)
    source = f"""# 图片兼容性 · 5

5.1 ![普通相对路径图片](../assets/sample-image.png)

5.2 ![空格文件名图片](../assets/image%20with%20spaces.png)

5.3 ![中文文件名图片](../assets/%E4%B8%AD%E6%96%87%E5%9B%BE%E7%89%87.png)

5.4 ![嵌套目录图片](../assets/nested/nested-image.png)

5.5 <img src="../assets/中文图片.png" alt="HTML img 本地图片" width="420">

5.6 ![网络图片]({REMOTE})

"""
    return source + "继续阅读。\n\n" * 60


def remote_images(d):
    import subprocess

    try:
        exercise(d)
    finally:
        d.stop()
        key = ["org.glancy.reader.bench", d.tmp.name + ".theme.remoteImages"]
        if subprocess.run(["defaults", "read", *key], capture_output=True).returncode == 0:
            subprocess.run(["defaults", "delete", *key], check=True)


def exercise(d):
    import time
    from bench import MD, HOT, now

    path = d.data / MD
    base = "https://images.glancy.dev"
    tail = "继续阅读。\n\n" * 80

    def stats():
        return d.send("networkImages")

    def ui(arg=""):
        return d.send("settings", MD, arg)

    def replace(source):
        d.send("top")
        path.write_text(source + "\n\n" + tail)
        d.wait("updated")

    def group(names, reasons):
        source = "\n\n".join(f"![案例{i}]({base}/{name})" for i, name in enumerate(names))
        replace(source)
        state = d.images_ready()
        d.check(" + ".join(names), len(state["picture"]) == len(names) and
                all(word in reason for word, reason in zip(reasons, state["imageReasons"]))
                and not any(state["picture"]), state=state)

    path.write_text(compatibility(d))
    ready = d.launch(MD, True, foreground=True)
    state = d.images_ready()
    elapsed = (now() - ready["sent"]) / 1e6
    d.check("5.1–5.6 with isolated transport", state["picture"] == [True] * 6 and stats()["dynamic"] == 1
            and state["imageSizes"][:5] == [[560, 72]] * 4 + [[420, 54]]
            and not state["sheet"], state=state, ready=ready["ms"], settled=elapsed)
    d.send("top")
    time.sleep(.35)
    d.send("snapshot")
    copy = d.send("copy", MD, "5.1~5.6")["copy"]
    d.check("HTML and Markdown alt text", "5.3 中文文件名图片" in copy and "5.5 HTML img 本地图片" in copy, copy=copy)

    signed = "images.glancy.dev/a%2Fb?sig=x%2By%3D&q=1%26b"
    before = stats()
    replace(f"""![甲](http://{signed})

| 图片 | 同一来源 |
| --- | --- |
| ![乙](//{signed}) | 列 |

<img src="https://{signed.replace('&', '&amp;')}" width="220" alt="丙">

![跳转]({base}/redirect)""")
    state = d.images_ready()
    count = stats()
    d.check("HTTPS upgrade, signed URL, redirect and single request across table/body",
            state["picture"] == [True] * 4 and count["requests"] - before["requests"] == 3
            and count["signed"] == 2 and not count["unsafe"], state=state, stats=count)

    before = stats()
    replace("""![系统代理](https://proxy.glancy.dev/x)

![域名映射](https://mapping.glancy.dev/x)

![映射变化](https://changed-mapping.glancy.dev/x)""")
    state = d.images_ready()
    d.check("Load via system proxy or mapped DNS, reject changed direct peer",
            state["picture"] == [True, True, False] and "远程" in state["imageReasons"][2]
            and stats()["requests"] - before["requests"] == 3, state=state)
    before = stats()
    replace("""![内网跳转](https://proxy.glancy.dev/private)

![证书失败](https://mapping.glancy.dev/tls)""")
    state = d.images_ready()
    d.check("Reject private redirect via proxy and TLS failure with mapped DNS",
            state["picture"] == [False, False] and "远程" in state["imageReasons"][0]
            and "安全连接" in state["imageReasons"][1] and stats()["requests"] - before["requests"] == 2
            and not stats()["unsafe"], state=state)

    for names, reasons in [
        (["offline", "timeout", "tls", "missing"], ["网络", "超时", "安全连接", "缺失"]),
        (["bad", "corrupt", "html"], ["响应", "解码", "格式"]),
        (["large", "stream", "loop"], ["限制"] * 3),
        (["private", "plain"], ["远程"] * 2),
    ]:
        group(names, reasons)

    for hosts in [["127.0.0.1", "10.2.3.4", "172.16.3.4", "192.168.1.2", "169.254.1.2"],
                  ["[::1]", "[fe80::1]", "[::ffff:127.0.0.1]", "[fd00::1]", "[2001:db8::1]"],
                  ["localhost", "nas.local", "2130706433", "0x7f000001", "198.18.0.1"],
                  ["198.19.1.10", "mixed-mapping.glancy.dev"],
                  ["user:pass@images.glancy.dev", "mixed.glancy.dev", "100.64.0.1", "192.0.2.1"]]:
        before = stats()
        replace("\n\n".join(f"![目标](https://{host}/x)" for host in hosts))
        state = d.images_ready()
        d.check("Reject " + hosts[-1], state["picture"] == [False] * len(hosts)
                and stats()["requests"] == before["requests"], state=state, stats=stats())
    replace("![测试](https://changed.glancy.dev/x)\n\n![不支持](ftp://images.glancy.dev/asset)")
    state = d.images_ready()
    d.check("Reject changed peer and FTP", state["picture"] == [False, False]
            and "远程" in state["imageReasons"][0] and "路径" in state["imageReasons"][1], state=state)
    replace(f"![重试]({base}/retry)")
    state = d.images_ready()
    d.send("retryImage", MD, base + "/retry")
    retried = d.state(condition=lambda s: s["picture"] == [True])
    d.check("Retry without reload", "缺失" in state["imageReasons"][0] and retried["picture"] == [True]
            and state["attempts"] == retried["attempts"], state=retried)

    replace("""<img alt="等比" width=560 height=36 src="../assets/sample-image.png">

| 图 |
| --- |
| <img width=720 alt='表格' src='../assets/sample-image.png'> |""")
    state = d.images_ready()
    d.check("Fit both dimensions and cap table width", state["picture"] == [True, True]
            and state["imageSizes"][0] == [280, 36] and state["imageSizes"][1][0] == 288, state=state)
    # Only the first remote reference may be fetched outside the viewport.
    # Do not advance to a later one on completion or skip a hidden/table first.
    distant = "# 文首\n\n" + tail + "## 图像目标\n\n"
    before = stats()
    replace(distant + f"![远图]({REMOTE})")
    state = d.state(condition=lambda s: s["picture"] == [True])
    count = stats()
    d.check("First remote body image starts before scrolling",
            state["topBlock"] == 0 and state["picture"] == [True] and not count["unsafe"]
            and all(count[k] == before[k] + 1 for k in ("queries", "dynamic", "requests")),
            state=state, before=before, after=count)
    d.send("heading", MD, "图像目标")
    state = d.images_ready()
    d.check("Reading the prefetched image does not redownload",
            state["picture"] == [True] and stats()["requests"] == count["requests"], state=state)

    before = stats()
    replace(distant + f"![远甲]({base}/first)\n\n![远乙]({base}/second)")
    d.state(condition=lambda s: s["picture"][0])
    time.sleep(.3)
    state = d.state()
    d.check("Finishing the first remote image never walks the document",
            state["topBlock"] == 0 and state["picture"] == [True, False]
            and stats()["requests"] == before["requests"] + 1, state=state)
    for kind, first in [
        ("table", f"| 图 |\n| --- |\n| ![表图]({base}/row) |"),
        ("hidden", f'<details><summary>收起</summary><p><img src="{base}/closed"></p></details>'),
    ]:
        before = stats()
        replace(distant + first + f"\n\n![远乙]({base}/second)")
        time.sleep(.3)
        count = stats()
        d.check(f"No substitution for a {kind} first remote image",
                all(count[k] == before[k] for k in ("queries", "requests")), before=before, after=count)

    before = stats()
    replace(f"![近]({base}/near)\n\n" + tail + f"## 目标\n\n![远]({base}/far)")
    state = d.state(condition=lambda s: s["picture"][0])
    time.sleep(.3)
    d.check("Defer distant image", state["picture"] == [True, False] and
            stats()["requests"] == before["requests"] + 1, state=state)
    d.send("heading", MD, "目标")
    d.check("Load on scroll", d.images_ready()["picture"] == [True, True])
    many = "| 图片 | 序号 |\n| --- | --- |\n" + "".join(f"| ![图]({base}/row{i}) | {i} |\n" for i in range(55))
    replace(many)
    state = d.state(condition=lambda s: s["picture"][0] and s["picture"][5])
    time.sleep(.25)
    d.check("Defer distant rows in a tall table", state["picture"][0] and not d.state()["picture"][-1], state=state)
    slow = f"![慢图]({base}/slow)\n\n![本地](sample.png)\n\n"
    replace(slow)
    (d.data / HOT).write_text(slow + tail)
    d.launch(HOT)
    time.sleep(.25)
    active = stats()
    d.check("Local queue unaffected", all(d.state(n)["picture"] == [False, True] for n in (MD, HOT)))
    d.enable_history()
    ui("menu")
    ui("隐私")
    time.sleep(.25)
    assert ui()["remote"]
    disabled = ui("remote")
    time.sleep(.25)
    state = d.images_ready()
    d.check("Disable cancels both windows, independent of history", not disabled["remote"]
            and disabled["memory"] and disabled["recent"] and stats()["cancelled"] >= 2
            and all("已关闭" in d.images_ready(n)["imageReasons"][0] for n in (MD, HOT)),
            before=active, stats=stats(), state=state)
    (d.data / HOT).write_text(f'离线正文\n\n<img src="{base}/off" alt="远图">\n\n![本地](sample.png)\n\n' + tail)
    assert d.wait("updated")["file"] == HOT
    other = d.images_ready(HOT)
    d.check("Disabled in second window keeps HTML remote off and local content readable",
            other["picture"] == [False, True] and "已关闭" in other["imageReasons"][0]
            and d.send("copy", HOT, "离线正文")["copy"] == "离线正文", state=other)
    replace(f"![补图]({base}/resume)")
    time.sleep(.25)
    state = d.images_ready()
    count = stats()
    d.check("Disabled has no DNS or requests", active["queries"] == count["queries"] and
            active["requests"] == count["requests"] and "已关闭" in state["imageReasons"][0] and not count["unsafe"],
            before=active, after=count)
    d.stop()
    d.launch(MD, True, foreground=True)
    ui("menu")
    ui("隐私")
    time.sleep(.25)
    state = d.images_ready()
    count = stats()
    d.check("Disabled survives relaunch", not ui()["remote"] and not count["queries"] and
            not count["requests"] and "已关闭" in state["imageReasons"][0], stats=count)
    assert ui("remote")["remote"]
    assert d.send("key", MD, "esc")["delivered"] and not ui()["open"]
    state = d.state(condition=lambda s: s["picture"] == [True])
    d.check("Enable fills existing revision", state["picture"] == [True] and state["version"] == 1
            and stats()["requests"] == 1, state=state)
    replace(slow)
    time.sleep(.18)
    replace("![现版](sample.png)")
    state = d.images_ready()
    d.check("Refresh cancels remote and retains new revision", state["picture"] == [True]
            and stats()["cancelled"] == 1 and not stats()["unsafe"], state=state)

    d.send("activate")
    d.send("width", MD, 580)
    # Prose now wraps. Keep the manual 120 pt pan meaningful with four date columns.
    wide = "Long column " * 15
    replace(f"""# 图片回填

| 图 | 横向滚动 | 初测 | 复测 | 核对 | 存档 | 标记 |
| --- | --- | --- | --- | --- | --- | --- |
| ![表格]({base}/slow) | {wide} | 2026-10-01 | 2026-10-02 | 2026-10-03 | 2026-10-04 | 滚动命中 |""")
    d.send("focus")
    d.send("find", MD, "滚动命中")
    assert d.state(condition=lambda s: s.get("fullyVisible")).get("fullyVisible")
    d.send("panX", MD, 120)
    time.sleep(.2)
    pan = d.state()
    filled = d.state(condition=lambda s: s["picture"] == [True], timeout=7)
    d.check("Table pan, selection and hit survive delayed HTTPS fill",
            pan["pendingImages"] == 1 and filled["picture"] == [True]
            and all(abs(s["offset"] - 120) <= 1 and s["count"] == "1 / 1"
                    and s["selection"] == "滚动命中" and not s["visible"] for s in [pan, filled])
            and pan["attempts"] == filled["attempts"], before=pan, after=filled)
    (d.data / HOT).write_text(slow + tail)
    d.send("openSample", MD, HOT)
    d.wait("ready")
    time.sleep(.2)
    count = stats()["cancelled"]
    assert d.send("trackImages", HOT)["tracked"] > 0
    assert d.send("close", HOT)["detached"]
    time.sleep(3)
    released = d.state()
    d.check("Close cancels HTTPS and releases batch", stats()["cancelled"] == count + 1
            and not released["retained"], state=released, stats=stats())

    # A slow first remote image above the new reading position must not
    # delay opening, editing the query, copying or rewrapping the document.
    d.stop()
    path.write_text(distant + f"![等待]({base}/slow)\n\n" +
                    "".join(f"航段记录 {i:03d}\n\n" for i in range(70)))
    ready = d.launch(MD, True, foreground=True)
    d.state(condition=lambda s: s["menuReady"])
    before = stats()
    d.send("focus")
    d.send("find", MD, "航段记录 031")
    found = d.state(condition=lambda s: s.get("fullyVisible"))
    copied = d.send("copy", MD, "航段记录 031")["copy"]
    d.send("width", MD, 620)
    time.sleep(.2)
    anchor = d.state()
    marker = anchor["top"]
    point = d.send("measure", MD, marker)
    d.check("Read, search, copy and resize during slow prefetch",
            ready["scrollable"] and ready["topBlock"] == 0 and before["requests"] == 1
            and found.get("fullyVisible") and copied == "航段记录 031" and point["visible"]
            and anchor["pendingImages"] == 1 and anchor["viewport"] == 620,
            state=anchor, stats=before)
    final = d.state(condition=lambda s: s["picture"] == [True], timeout=7)
    updated = d.send("measure", MD, marker)
    d.check("Delayed first remote preserves the same line after rewrap",
            final["picture"] == [True] and final["count"] == "1 / 1" and final["top"] == marker
            and updated["visible"] and abs(updated["y"] - point["y"]) <= 1
            and stats()["requests"] == 1, before=point, after=updated, state=final)
