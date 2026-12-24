"""Observe the composited window before any layout, search or hit testing."""
import time
import subprocess
from collections import Counter

from bench import MD

NOTES = "引用与分隔线.md"
PALETTE = "HTML 颜色.md"
HTML = "HTML 综合测试.md"


class Frame:
    def __init__(self, d, name, label, *, save=False, track=False):
        action = ("save" if save else "") + ("track" if track else "")
        self.info = d.send("decorations", name, action)
        self.width, self.height = self.info["pixels"]
        self.data = (d.tmp / "window.rgba").read_bytes()
        assert len(self.data) == self.width * self.height * 4
        if save:
            image, = d.tmp.glob("check-*.png")
            image.rename(d.output / f"{label}-{self.width}-1.png")
        self.lines = self.info["lines"]
        d.record(label, frame=self.info)

    def pixel(self, x, y):
        start = (y * self.width + x) * 4
        return tuple(self.data[start:start + 3])

    def count(self, color, left, top, width, height, tolerance=5):
        return sum(near(self.pixel(x, y), color, tolerance)
                   for y in range(top, top + height) for x in range(left, left + width))

    def stroke(self, ink, left, top, width, height):
        pixels = (self.pixel(x, y) for y in range(top, top + height) for x in range(left, left + width))
        return min(pixels, key=lambda p: max(abs(a - b) for a, b in zip(p, ink)))

    def common(self, left, top, width, height):
        colors = Counter(self.pixel(x, y) for y in range(top, top + height) for x in range(left, left + width))
        return colors.most_common(1)[0][0]


def dense(d):
    name = "密集引用.md"
    text = "".join(f"> 第 {i} 站，列车在月台停靠三分钟。\n>\n> 风景在变。\n\n---\n\n" for i in range(300))
    (d.data / name).write_text(text + "没有装饰的末段。\n\n" * 100)
    ready = d.launch(name, True, foreground=True)
    d.send("size", name, "854x707")
    time.sleep(.5)
    first = Frame(d, name, "dense-open", track=True)
    timings = {}
    for mode in ("scroll", "resize"):
        timings[mode] = d.send("motion", name, mode)["ms"]
        time.sleep(.3)
    counts = [len(first.lines)]
    for delta in [1400, 3000, -2100, 5500, -3900, -9000, 100000]:
        d.send("mdScroll", name, delta)
        time.sleep(.25)
        frame = Frame(d, name, f"dense-{delta}")
        counts.append(len(frame.lines))
    d.send("mdScroll", name, -100000)
    time.sleep(.3)
    back = Frame(d, name, "dense-back")
    d.send("openSample", name, MD)
    d.wait("ready")
    old = d.send("close", name, "attachments")
    time.sleep(3)
    closed = d.send("state", MD, "attachments")
    d.record("dense", ready=ready["ms"], counts=counts, back=len(back.lines), tracked=frame.info["tracked"],
             peak=old["peakFootprint"], after=closed["footprint"], retained=closed["retained"], **timings)
    d.check("dense views only near viewport", min(counts[:-1]) > 0 and max(counts) < 40 and not frame.lines
            and frame.info["tracked"] == 0 and len(back.lines) > 0, counts=counts, tracked=frame.info["tracked"])
    d.check("dense close", old["detached"] and not closed["retained"], retained=closed["retained"])
    d.stop()


def near(a, b, tolerance=5):
    return max(abs(x - y) for x, y in zip(a, b)) <= tolerance


def rails(d, name, label, dark, *, save=False, expected=None, track=False, selected=0):
    f = Frame(d, name, label, save=save, track=track)
    rail = (104, 110, 120) if dark else (200, 205, 212)
    rule = (69, 71, 78) if dark else (223, 225, 230)
    paper = (32, 33, 35) if dark else (255, 255, 255)
    shown = []
    for _, x, y, width, height in f.lines:
        if y < 65 or y + height > f.height:
            continue
        left, top = round(x), round(y)
        if width == 3:
            rows = range(top + 1, round(y + height) - 1)
            painted = all(near(f.pixel(i, j), rail) for j in rows for i in range(left, left + 3))
            # Verify ink beside the rail, with the 16 pt inner gap untouched.
            if len(shown) < selected:
                # AppKit fills continuation indents with its inactive selection
                # while the field owns focus. The 16 pt band must stay uniform.
                gap = all(near(f.pixel(left + 3, j), f.pixel(i, j))
                          for j in rows for i in range(left + 4, left + 19))
                gap = gap and f.count((180, 215, 255), left + 19, top, 60, 18) > 200
            else:
                gap = all(near(f.pixel(left + 12, j), paper) for j in rows)
            ink = any(not near(f.pixel(i, j), paper, 40) for j in rows for i in range(left + 18, left + 80))
            shown.append(painted and gap and ink)
        else:
            points = range(left + 3, left + int(width) - 3, 13)
            shown.append(height == 1 and all(near(f.pixel(i, top), rule)
                         and near(f.pixel(i, top - 1), paper) and near(f.pixel(i, top + 1), paper) for i in points))
    d.check(label + " pixels", all(shown) and (expected is None or len(shown) == expected)
            and len({tuple(line[1:]) for line in f.lines}) == len(f.lines), checks=shown, lines=f.lines)
    return f


def excerpts(d):
    name = NOTES
    d.launch(name, True, foreground=True)
    initial = Frame(d, name, "initial")
    time.sleep(1)
    idle = Frame(d, name, "idle")
    d.check("open and idle", len(initial.lines) == len(idle.lines) == 8
            and all(any(near(f.pixel((f.width - 630) // 2 + 1, 160), color)
                        for color in [(104, 110, 120), (200, 205, 212)]) for f in (initial, idle)))
    d.send("size", name, "854x707")
    d.send("theme", name, "深色")
    time.sleep(.45)
    first = rails(d, name, "start", True, save=True, expected=8, track=True)
    # A partial redraw below the first page followed by a cached return used
    # to leave the old views at the bottom. No search or proactive layout.
    for n in range(500, 2251, 250):
        d.send("mdScroll", name, n - 250)
        time.sleep(.075)
        for _ in range(5):
            d.send("mdScroll", name, 50)
            time.sleep(.026)
        time.sleep(.12)
        away = Frame(d, name, f"away-{n}")
        d.send("mdScroll", name, -n)
        time.sleep(.25)
        rails(d, name, f"return-{n}", True, expected=8)
        if n == 750:
            d.check("offscreen released", not away.lines and not away.info["tracked"])
    time.sleep(1)
    settled = rails(d, name, "settled", True, save=True, expected=8)
    d.check("task, list, code, mark, key and link intact",
            settled.count((145, 153, 163), 112, 495, 22, 54, 32) > 10
            and settled.count((189, 194, 202), 146, 561, 13, 15, 85) > 3
            and settled.count((52, 54, 59), 176, 528, 40, 21) > 250
            and settled.count((97, 82, 30), 226, 528, 33, 21) > 200
            and settled.count((43, 45, 49), 274, 528, 38, 21) > 160
            and any(settled.count((80, 120, 163), 321, y, 64, 1, 35) > 40 for y in range(544, 550)))
    d.check("stable cached text and geometry", first.lines == settled.lines
            and all(first.pixel(x, y) == settled.pixel(x, y) for x in range(112, 710, 2) for y in range(130, 565, 2)))
    for i in (0, 4):
        a, b, c = first.lines[i:i + 3]
        x = round(a[1]) + 1
        d.check(f"continuous then separate {i}", abs(a[2] + a[4] - b[2]) < .1
                and abs(c[2] - b[2] - b[4] - 18) < .1
                and all(near(first.pixel(x, y), (104, 110, 120)) for y in range(round(a[2]), round(b[2] + b[4])))
                and all(near(first.pixel(x, y), (32, 33, 35)) for y in range(round(b[2] + b[4]), round(c[2]))))
    d.send("theme", name, "浅色")
    time.sleep(.4)
    light = rails(d, name, "light", False, expected=8, save=True)
    d.send("material", name, "contrast")
    time.sleep(.4)
    rails(d, name, "high-contrast", True, expected=8)
    d.send("material", name, "reset")
    time.sleep(.35)
    for action, arg, label in [("size", "580x707", "narrow"), ("size", "854x707", "wide"),
                               ("layout", "20", "larger"), ("layout", "16 480", "column"),
                               ("layout", "16 630", "restore")]:
        d.send(action, name, arg)
        time.sleep(.35)
        f = rails(d, name, label, False, expected=8)
        d.check(label + " alignment", f.lines[0][1] == (f.width - f.lines[3][3]) / 2 and
                (label != "restore" or f.lines == light.lines))
    for label, full in (("full", True), ("restored", False)):
        d.send("fullscreen", name, "toggle")
        time.sleep(1.3)
        f = rails(d, name, label, False, expected=8)
        d.check(label + " screen", d.send("fullscreen", name)["full"] == full)
        d.check(label + " keeps top inset", f.info["y"] == 0, y=f.info["y"])
    d.send("anchor", name, "抵达")
    time.sleep(.8)
    folded = rails(d, name, "folded", False, save=True, expected=3)
    state = d.send("html", name, "toggle:0")
    time.sleep(.4)
    d.send("anchor", name, "抵达")
    time.sleep(.35)
    opened = rails(d, name, "expanded", False, save=True, expected=6)
    d.check("formula and disclosure offsets", state["opened"] == [True] and state["map"] and state["math"] == 2
            and [line[0] for line in folded.lines] == [line[0] for line in opened.lines[-3:]], state=state)
    d.send("html", name, "toggle:0")
    d.send("mdScroll", name, -10000)
    time.sleep(.35)
    d.send("focus", name)
    d.send("find", name, "地图")
    found = d.state(name, lambda s: s.get("currentMarkdown") == "地图")
    time.sleep(.3)
    rails(d, name, "found", False, expected=8)
    copied = d.send("copy", name, "一张车票~有人带着书")["copy"]
    time.sleep(.3)
    rails(d, name, "selected", False, save=True, expected=8, selected=2)
    d.check("find and copy", found["hits"] == 3 and "等车的人。\n有人带着书" in copied and "地图" in copied)
    d.send("find", name)
    d.send("html", name, "body")
    d.send("top", name)
    path = d.data / name
    original = path.read_text()
    path.write_text("# 新版\n\n" + "仅正文，无引用和分隔线。\n\n" * 75)
    d.wait("updated")
    time.sleep(.3)
    plain = Frame(d, name, "removed")
    d.check("save removes lines", not plain.lines and not plain.info["tracked"])
    path.write_text(original)
    d.wait("updated")
    d.send("mdScroll", name, -10000)
    time.sleep(.35)
    rails(d, name, "refresh", False, expected=8)
    d.send("openSample", name, MD)
    d.wait("ready")
    d.send("close", name, "attachments")
    time.sleep(3)
    retained = d.send("state", MD, "attachments")["retained"]
    d.check("close original", not retained, retained=retained)
    d.launch(name, foreground=True)
    time.sleep(.3)
    rails(d, name, "reopen", False, expected=8)
    d.stop()


def plain(d):
    name = "长引用.md"
    # No attachments, disclosures, links, formulas or plain paragraphs.
    (d.data / name).write_text("> " + "清晨的列车穿过河谷。" * 290 + "\n>\n> 长引用的末段。\n\n---\n\n"
                               + "> 此处另起一段。\n\n---\n\n" * 50)
    d.launch(name, True, foreground=True)
    initial = Frame(d, name, "long-initial")
    d.check("long quote mounted once", len(initial.lines) == 1 and not initial.info["mounted"])
    d.send("size", name, "854x707")
    d.send("theme", name, "深色")
    time.sleep(.4)
    for i, delta in enumerate([0, 600, 550, -500, 4200, -10000]):
        for _ in range(20 if i == 1 else 1):
            d.send("mdScroll", name, delta // 20 if i == 1 else delta)
            time.sleep(.025)
        time.sleep(.25)
        f = Frame(d, name, f"long-{i}", save=i == 2)
        if i == 4:
            d.check("long quote removed", f.lines and all(line[0] > 0 for line in f.lines))
        else:
            d.check(f"long quote pixels {i}", len(f.lines) == 1 and f.lines[0][0] == 0
                    and all(near(f.pixel(113, y), (104, 110, 120)) and near(f.pixel(116, y), (32, 33, 35))
                            for y in range(100, 697)))
    d.stop()


def cached_return(d, name, label, distance):
    start = Frame(d, name, label + "-before-scroll")
    d.send("mdScroll", name, 450)
    time.sleep(.25)
    away = Frame(d, name, label + "-away")
    d.send("mdScroll", name, -450)
    time.sleep(.3)
    back = Frame(d, name, label + "-back", save=True)
    changed = sum(not near(start.pixel(x, y), back.pixel(x, y), 2)
                  for x in range(112, 742, 3) for y in range(135, 573, 3))
    d.check(label + " pixels after return", away.info["y"] > distance and back.info["y"] == 0
            and not changed, changed=changed, draw=[away.info["draw"], back.info["draw"]])
    return back


def markers(d):
    name = "短列表.md"
    text = (d.data / NOTES).read_text()
    tasks = text[text.index("- [x]"):text.index("## 途中记录")]
    (d.data / name).write_text("# 阅读摘录\n\n" + tasks + "反方向的列车即将发车。\n\n" * 16)
    d.launch(name, True, foreground=True)
    d.send("size", name, "854x707")
    d.send("theme", name, "深色")
    time.sleep(.45)
    cached_return(d, name, "tasks", 150)
    d.send("focus", name)
    d.send("find", name, "站名")
    time.sleep(.4)
    found = cached_return(d, name, "task-match", 150)
    d.check("inline code hit survives", found.count((255, 197, 107), 175, 170, 44, 35) > 300)
    copied = d.send("copy", name, "站名")["copy"]
    time.sleep(.3)
    selected = cached_return(d, name, "task-selection", 150)
    d.check("list copy and selection survive", "站名" in copied and "出发" in copied
            and selected.count((49, 94, 140), 175, 170, 44, 35) > 300)
    d.stop()


def contrast(ink, fill):
    def luminance(rgb):
        def linear(v):
            v /= 255
            return v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4
        return .05 + sum(k * linear(v) for k, v in zip((.2126, .7152, .0722), rgb))
    a, b = luminance(ink), luminance(fill)
    return max(a, b) / min(a, b)


def colors(d):
    for name, label in [(HTML, "formal"), (PALETTE, "colors")]:
        d.launch(name, True, foreground=True)
        d.send("size", name, "854x707")
        time.sleep(.5)
        if name == HTML:
            d.send("anchor", name, "行内与块级排版")
        word = "浅蓝底与强调"
        for action, arg, suffix in [("theme", "浅色", "light"), ("theme", "深色", "dark"),
                                    ("material", "contrast", "high-dark"), ("material", "reset", "reset-dark"),
                                    ("material", "contrastLight", "high-light")]:
            d.send(action, name, arg)
            time.sleep(.45)
            dark = suffix.endswith("dark")
            tag = label + "-" + suffix
            f = Frame(d, name, tag, save=suffix != "reset-dark")
            y = 225 if name == HTML else 138
            blue = f.common(117, y, 85, 3)
            style = d.send("html", name, "style:" + word)
            ink = f.stroke(style["ink"], 112, y + 4, 98, 18)
            d.check(tag + " emphasis", style["bold"] and style["italic"] and style["underline"] == 1
                    and near(blue, (30, 71, 102) if dark else (224, 242, 254), 4)
                    and f.count(style["ink"], 112, y + 4, 98, 18) > 50
                    and contrast(style["ink"], blue) >= 4.5 and contrast(ink, blue) >= 4.5,
                    color=blue, stroke=ink, ratio=round(contrast(ink, blue), 3), style=style)
            if name == HTML:
                continue
            # Sample blank strips and character strokes independently. The
            # cell samples include its padding, outside the glyph background.
            tests = [
                ("琥珀色", (406, 204, 50, 12), (124, 193, 146, 21), (254, 226, 176)),
                ("深蓝的夜空", (117, 286, 139, 2), (115, 289, 140, 16), (9, 26, 64)),
                ("灰色石板", (280, 286, 99, 2), (277, 289, 106, 16), (119, 119, 119)),
                ("路边的树", (404, 286, 100, 2), (401, 289, 110, 16), (175, 233, 180)),
                ("第一站", (300, 336, 40, 12), (130, 334, 44, 18), (224, 242, 254)),
                ("第二站", (540, 336, 40, 12), (458, 334, 44, 18), (245, 246, 248)),
                ("晚霞映红", (300, 378, 40, 12), (130, 378, 93, 17), (139, 37, 71)),
                ("绿叶与花", (540, 378, 40, 12), (458, 378, 57, 17), (175, 233, 180)),
                ("浅蓝色的车票", (130, 422, 83, 15), (130, 422, 83, 15), (224, 242, 254)),
                ("蓝天和白云", (400, 480, 40, 12), (122, 489, 80, 19), (224, 242, 254)),
                ("另一站", (220, 489, 42, 2), (217, 492, 47, 15), (139, 37, 71)),
                ("查看旅程", (433, 547, 40, 12), (200, 550, 65, 17), (20, 37, 57)),
            ]
            for text, sample, glyphs, source in tests:
                ink = d.send("html", name, "style:" + text)["ink"]
                fill = f.common(*sample)
                stroke = f.stroke(ink, *glyphs)
                ratio = contrast(stroke, fill)
                strokes = f.count(ink, *glyphs, tolerance=9)
                target = 6.9 if suffix.startswith("high") and source != (119, 119, 119) else 4.5
                d.check(tag + " " + text, strokes >= 4 and ratio >= 4.5 and contrast(ink, fill) >= target
                        and (text != "第二站" or dark or near(stroke, (116, 34, 77), 2))
                        and (dark or near(fill, source, 2))
                        and (source != (224, 242, 254) or near(fill, blue, 2)),
                        fill=fill, ink=ink, stroke=stroke, strokes=strokes, ratio=round(ratio, 3))
            border = (139, 144, 155) if dark else (162, 133, 96)
            mark = (97, 82, 30) if dark else (255, 241, 165)
            code = (52, 54, 59) if dark else (239, 240, 243)
            key = (43, 45, 49) if dark else (245, 246, 248)
            d.check(tag + " container and nested marks",
                    all(near(f.pixel(x, y), border) for x in (112, 741) for y in range(185, 256))
                    and f.count(mark, 161, 233, 33, 22) > 250
                    and f.count(key, 212, 234, 38, 20) > 200 and f.count(code, 275, 234, 53, 20) > 250
                    and f.count(mark, 332, 547, 32, 22) > 250 and f.count(code, 370, 548, 54, 22) > 260)
        d.send("material", name, "reset")
        if name == HTML:
            word, area = "浅蓝底与强调", (112, 225, 98, 24)
        else:
            word, area = "浅蓝色的车票", (130, 419, 84, 20)
            time.sleep(.35)
            cached_return(d, name, "palette", 200)
        d.send("focus", name)
        d.send("find", name, word)
        time.sleep(.35)
        found = Frame(d, name, label + "-found", save=True)
        copied = d.send("html", name, "select:" + word).get("copy")
        time.sleep(.3)
        selected = Frame(d, name, label + "-selected", save=True)
        d.check(label + " match and selection", found.count((255, 197, 107), *area) > 400
                and selected.count((49, 94, 140), *area) > 400 and copied == word)
        d.stop()


def decorations(d, _resize, _capture):
    dense(d)
    d.launch(NOTES, True, foreground=True)
    d.send("size", NOTES, "854x707")
    d.send("theme", NOTES, "浅色")
    time.sleep(.4)
    current = rails(d, NOTES, "default", False, save=True, expected=8)
    d.check("new default quote and rule", current.lines[0][1] == 52 and current.lines[3][3] == 750,
            lines=current.lines)
    d.send("layout", NOTES, "16 480")
    d.send("layout", NOTES, "reset")
    time.sleep(.4)
    restored = rails(d, NOTES, "reset", False, expected=8)
    d.check("reset alignment", restored.lines == current.lines)
    d.stop()
    # Preserve the original system appearance and 16/630 pixel fixtures from
    # launch. A forced light -> dark transition changes first-frame antialiasing.
    subprocess.run(["defaults", "delete", "org.glancy.reader.bench", d.tmp.name + ".theme"], check=True)
    subprocess.run(["defaults", "write", "org.glancy.reader.bench", d.tmp.name + ".theme.layout",
                    "-dict", "size", "-int", "16", "width", "-int", "630"], check=True)
    excerpts(d)
    plain(d)
    markers(d)
    colors(d)
