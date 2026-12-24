"""Exercise tracking and hit testing in the foreground Bench window only."""
import time

from decorations import Frame


def pointer(d, resize, capture):
    name = "指针.md"
    sample = """# 窗口指针

晴天 [阅读指引](#图表) 沿海小径

[![徽标](assets/badge.png)](#图表)

| 站名 | 方向 |
| --- | --- |
| 东港 | [下一站](#图表) |

~~~swift
let tide = 12
~~~

<details>
<summary>展开说明</summary>
正文
</details>

$$x^2 + y^2 = 1$$

## 图表

~~~mermaid
flowchart LR
  A[Departure] --> B[Harbour] --> C[Bay] --> D[Shore] --> E[Arrival]
~~~

"""
    (d.data / name).write_text(sample + "海面上的晨雾逐渐散去。\n\n" * 55
                              + "潮水在午后慢慢退去。\n\n" + "小船渐渐靠岸。\n\n" * 55)
    d.launch(name, True, foreground=True)
    d.send("size", name, "920x780")
    d.images_ready(name)

    def point(target, expected, control=False):
        result = d.send("pointer", name, target)
        d.check("cursor " + target, result.get("cursor") == expected and (not control or result["target"]),
                result=result)
        return result

    def diagram(command):
        return d.send("diagram", name, command)

    time.sleep(.6)
    Frame(d, name, "mixed", save=True)
    for token, cursor in [("晴天", "text"), ("阅读指引", "link"), ("margin", "arrow"),
                          ("picture", "link"), ("东港", "text"), ("下一站", "link"), ("tide", "text")]:
        point(token, cursor)
    for button in ["copy", "disclosure", "math"]:
        point(button, "arrow", True)
    original = point("阅读指引", "link")
    # Put a known row of text, not an inter-paragraph gap, under the same point.
    marker = "潮水在午后"
    d.send("anchor", name, marker)
    time.sleep(.25)
    y = d.send("measure", name, marker)["windowY"]
    d.send("mdScroll", name, y + 12 - original["point"][1])
    time.sleep(.4)
    Frame(d, name, "stationary", save=True)
    point("current", "text")
    d.send("mdScroll", name, -9999)
    time.sleep(.4)
    point("current", "link")
    point("copy", "arrow", True)
    d.send("heading", name, "图表")
    for _ in range(60):
        if diagram("0:").get("painted"): break
        time.sleep(.1)
    time.sleep(.3)
    Frame(d, name, "diagram", save=True)
    for i in range(6): point(f"button{i}", "arrow", True)
    point("canvas", "arrow", True)
    for _ in range(6): diagram("0:+")
    time.sleep(.2)
    point("canvas", "open", True)
    point("drag", "closed", True)
    point("button4", "arrow", True)
    diagram("0:open")
    time.sleep(.4)
    point("window-canvas", "arrow", True)
    for _ in range(7): diagram("window:+")
    point("window-canvas", "open", True)
    point("window-drag", "closed", True)
    point("window-button4", "arrow", True)
    diagram("window:close")
    d.send("activate", name)
    diagram("0:source")
    time.sleep(.35)
    point("Departure", "text")
    point("button0", "arrow", True)
    resize(name, 580)
    point("button4", "arrow", True)
    d.send("fullscreen", name, "toggle")
    time.sleep(1.3)
    point("button4", "arrow", True)
    d.send("fullscreen", name, "toggle")
    time.sleep(1.3)
    d.stop()
