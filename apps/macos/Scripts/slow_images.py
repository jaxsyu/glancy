"""Hold the first file read, independently of the reader's first-frame clock."""
import shutil
import time

from bench import HOT, MD, now


def slow_images(d):
    path = d.data / MD
    picture = d.data / "slow.png"
    shutil.copy(d.data / "sample.png", picture)
    (d.data / "alias.png").symlink_to("slow.png")
    source = """# 阅读实验 · Field notes

复制起点🙂 ![正文色卡](slow.png)

| 观测 | 说明 |
| --- | --- |
| ![表内色卡](alias.png) | 单元格命中 |

复制终点 ![重复色卡](slow.png)

![缺图](gone.png)

![远程](https://example.invalid/blocked.png)

![越界](../more/outside.png)

""" + "".join(f"上半段 {i} · 保留阅读位置。\n\n" for i in range(40)) + "## 阅读目标\n\n" + "".join(
        f"下半段 {i} · 这段文字一直可读。\n\n" for i in range(60))
    path.write_text(source)
    copied = "复制起点🙂 正文色卡\n观测\t说明\n表内色卡\t单元格命中\n复制终点 重复色卡"
    loaded = [True] * 3 + [False] * 3
    (d.tmp / "target").write_text(MD + "|0")
    d.launch(HOT, True, foreground=True)

    def gate(command=""):
        return d.send("imageRead", HOT, command)

    def wait_read():
        end = time.monotonic() + 3
        while time.monotonic() < end:
            state = gate()
            if state["held"]:
                return state
            time.sleep(.02)
        raise AssertionError(state)

    def release():
        assert gate()["held"]
        gate("release")
        time.sleep(.2)
        ended = gate()
        assert ended["end"] > ended["start"]
        return ended

    def save(text):
        pending = path.with_suffix(".pending")
        pending.write_text(text)
        pending.replace(path)
        return now()

    gate("arm")
    sent = now()
    d.send("openSample", HOT, MD)
    ready = d.wait("ready", 20)
    held = wait_read()
    first = d.state(condition=lambda s: s["pendingImages"] == 3)
    d.check("Readable target while file read is blocked", ready["file"] == MD and ready["target"] == 0
            and ready["topBlock"] == 0 and ready["contrast"] >= 22 and ready["scrollable"]
            and held["reads"] == 1 and first["version"] == 1 and first["pendingImages"] == 3
            and not any(first["picture"]) and not first["warning"] and not first["sheet"]
            and all(w in r for w, r in zip(["缺失", "远程", "未授权"], first["imageReasons"][3:])),
            ready=ready, ms=(ready["observed"] - sent) / 1e6, state=first, gate=held)
    (d.tmp / "target").unlink()
    d.send("snapshot")
    d.send("chooseFixture", MD, "cancel")
    d.send("focus")
    d.send("find", MD, "单元格命中")
    table = d.state(condition=lambda s: s.get("fullyVisible"))
    d.check("Table search and UTF-16 copy during read", table["hits"] == 1 and table["focused"]
            and table.get("fullyVisible") and table.get("selection") == "单元格命中"
            and d.send("copy", MD, "复制起点~复制终点")["copy"] == copied, state=table)
    d.send("pageDown")
    down = d.state(condition=lambda s: s["fraction"] > .05)
    d.send("sidebar", MD, "toggle")
    d.send("heading", MD, "阅读目标")
    d.send("width", MD, 580)
    time.sleep(.2)
    jumped = d.state()
    d.send("pageDown")
    d.send("focus")
    time.sleep(.3)
    anchor = d.state()
    marker = anchor["top"]
    before = d.send("measure", MD, marker)
    d.check("Scroll, outline, resize and scroll again while pending", gate()["held"]
            and down["fraction"] > .05 and jumped["top"] == "阅读目标" and jumped["viewport"] == 580
            and marker.startswith("下半段") and before["visible"] and anchor["focused"],
            down=down, jumped=jumped, anchor=anchor)
    time.sleep(max(0, 5.1 - (now() - held["start"]) / 1e9))
    ended = release()
    after = d.images_ready()
    point = d.send("measure", MD, marker)
    selection = d.send("copySelection")
    d.check("One read for three references, including symlink", ended["end"] - ended["start"] >= 5e9
            and ended["reads"] == 1 and after["picture"] == loaded, gate=ended, state=after)
    d.check("Latest line, explicit selection, query and focus survive fill",
            point["visible"] and abs(point["y"] - before["y"]) <= 1 and marker == after["top"]
            and anchor["bodySelection"] == after["bodySelection"] > 0 and after["focused"]
            and after["count"] == "1 / 1" and after["index"] == 0 and after["version"] == after["attempts"] == 1
            and selection["plain"] and selection["copy"] == copied,
            before=before, after=point, state=after, selection=selection)
    d.send("top")
    time.sleep(.3)
    d.send("snapshot")
    d.check("Body and table painted after fill", d.send("cards", MD, 3)["rows"] == 3)

    # Replace the *open* file. A late success must not overwrite a new decode error.
    gate("arm")
    save(source + "旧版\n")
    d.wait("updated")
    wait_read()
    bad = picture.with_suffix(".pending")
    bad.write_bytes(b"invalid")
    bad.replace(picture)
    save(source + "中间版\n")
    time.sleep(.04)
    stamp = save(source + "最终版\n")
    updated = d.wait("updated")
    current = d.images_ready()
    d.check("Burst commits and reads the replacement before old read returns", gate()["held"]
            and updated["version"] == 3 and 0 < updated["observed"] - stamp < 1e9
            and all("解码" in reason for reason in current["imageReasons"][:3])
            and d.send("copy", MD, "最终版")["copy"] == "最终版", saved=stamp, update=updated, state=current)
    release()
    late = d.state()
    d.check("Stale success discarded", late["version"] == 3 and not any(late["picture"])
            and late["imageReasons"] == current["imageReasons"], state=late)

    shutil.copy(d.data / "sample.png", picture)
    gate("arm")
    save(source)
    d.wait("updated")
    wait_read()
    d.send("trackImages")
    assert d.send("close")["detached"]
    d.send("openSample", HOT, MD)
    d.wait("ready")
    reopened = d.images_ready()
    time.sleep(3)
    keeper = d.state(HOT)
    d.check("Close releases old reader while read is held and reopen is independent", gate()["held"]
            and not keeper["retained"] and keeper["picture"] == [True, False] and keeper["version"] == 1
            and reopened["picture"] == loaded and reopened["version"] == 1, keeper=keeper, state=reopened)
    release()
    d.check("No old result after reopen", d.images_ready()["picture"] == loaded and not d.state(HOT)["retained"])

    # The refresh starts at the saved heading, well below the first eight PNGs.
    d.send("heading", MD, "阅读目标")
    time.sleep(.15)
    assert d.state()["top"] == "阅读目标"
    prefix = ""
    for i in range(8):
        shutil.copy(picture, d.data / f"early{i}.png")
        prefix += f"![前文{i}](early{i}.png)\n\n"
    priority = prefix + source[source.index("上半段 0"):].replace(
        "下半段 2 ·", "![视口内](slow.png)\n\n下半段 2 ·")
    gate("arm")
    save(priority)
    d.wait("updated")
    order = wait_read()
    visible = d.state()
    d.check("Visible image scheduled ahead of offscreen references",
            order["preceding"] <= 1 and visible["top"] == "阅读目标" and not visible["picture"][-1],
            gate=order, state=visible)

    # Cancelling the next candidate must leave no abandoned loading card.
    d.send("holdLoad")
    save(source)
    loading = d.state(condition=lambda s: s["held"] and s["action"] == "取消")
    assert loading["held"] and loading["action"] == "取消"
    d.send("notice")
    d.send("release")
    cancelled = d.images_ready()
    d.check("Cancelled refresh resumes outstanding images on the displayed revision", gate()["held"]
            and cancelled["version"] == visible["version"] and "取消" in cancelled["message"]
            and cancelled["picture"] == [True] * 9, state=cancelled)
    release()
    d.send("notice")
    d.wait("updated")
    retried = d.images_ready()
    d.check("Retry displays the new revision", retried["version"] == visible["version"] + 1
            and not retried["warning"] and retried["picture"] == loaded, state=retried)
