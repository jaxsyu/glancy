"""Offline fence coverage in a mounted TextKit 2 view. Only synthetic data."""
import json
import subprocess
import time


TS = """interface Book { title: string; pages: number }
const book: Book = { title: "夜航", pages: 42 };
const label = `📖 e\u0301 · ${book.title} / ${book.pages + 1}`;
"""
PY = '''# 生成一条书签
def bookmark(title: str, page: int = 42) -> str:
    return f"《{title}》 · 第 {page + 1} 页"
'''
SH = r'''mkdir -p "reading notes"
printf '%s\n' "A \"quiet\" night" > "reading notes/title.txt"
'''
# Representative spelling first, followed by other accepted spellings.
CASES = [
    ("TypeScript ts mts cts", TS),
    ("Python py python3 py3", PY),
    ("Bash sh shell zsh", SH),
    ("Swift", 'func page(_ n: Int) -> String {\n\treturn "第 \\(n + 1) 页"\n}\n'),
    ("Objective-C objc objectivec obj-c", '@interface Book : NSObject\n@property NSString *title;\n@end'),
    ("C h", 'int main(void) { return 42; }'),
    ("C++ cpp cxx cc hpp", 'constexpr int answer = 42;'),
    ("C# csharp cs dotnet", 'string title = "星图";'),
    ("Java", 'class Book { int pages = 42; }'),
    ("Kotlin kt kts", 'val title: String = "夜航"'),
    ("Go golang", 'func page() int { return 42 }'),
    ("Rust rs", 'fn page() -> u32 { 42 }'),
    ("Ruby rb", 'def page(n)\n  "Page #{n + 1}"\nend'),
    ("PHP", '<p><?php echo "夜航"; ?></p>'),
    ("Dart", 'final page = 42;'),
    ("JavaScript js mjs cjs", 'const title = "夜航";\nconst label = `Book · ${title}`;'),
    ("JSX react-jsx", 'const name = <b>return {getTitle(42)}</b>;'),
    ("TSX react-tsx", 'const name: JSX.Element = <b>return {getTitle(42)}</b>;'),
    ("HTML xml markup htm svg mathml ssml atom rss", '<book id="42">夜航</book>'),
    ("CSS", '.book { color: #236b42; padding: 12px; }'),
    ("PowerShell ps1 pwsh", 'Get-ChildItem -Path "Books" | Select-Object -First 2'),
    ("SQL", "SELECT title FROM books WHERE id = 42;"),
    ("JSON webmanifest", '{"title": "夜航", "page": 42, "read": true}'),
    ("YAML yml", 'title: "夜航"\npage: 42'),
    ("TOML", '[book]\ntitle = "夜航"\npage = 42'),
    ("INI", '[book]\ntitle=夜航\npage=42'),
    ("Dockerfile docker", 'FROM alpine:3.20\nWORKDIR /books'),
    ("Diff patch", '@@ -1 +1 @@\n-page = 41\n+page = 42'),
    ("Markdown md", '# 夜航\n\n**书签** · `第 42 页`'),
    ("CSV", 'title,page,notes\n"夜航",42,"中文, Emoji 🌙"'),
]
TAIL = 'const shelf = "' + 'reading-room/' * 9 + 'NIGHT-ROW-END";\n'
INERT = '''<script>throw new Error("inert")</script>
<img src="https://example.invalid/book.png">
[链接](https://example.invalid/)
![封面](../cover.png)
'''


def fence(label, source):
    return f"~~~{label}\n{source.rstrip(chr(10))}\n~~~\n\n"


def sample():
    text = "# 夜读手记 · 代码示例\n\n行内代码 `const answer = 42` 仍使用原来的文字色。\n\n"
    for i, (names, source) in enumerate(CASES):
        label = names.split()[0]
        if i == 3:
            text += "## 语言一览\n\n"
        text += fence(label, source)
        if label == "HTML":
            text += fence("XML", '<?xml version="1.0"?>\n<book page="42">夜航</book>')
    text += "## 行尾定位\n\n查找下方长行的最后一个文件名。\n\n" + fence("ts", TAIL)
    text += "## 原样阅读\n\n" + fence("text", "const answer = 42;") + fence("", "let x = 42")
    text += fence("unknown", "return 42") + fence("mermaid", "graph LR\n    Book --> Page")
    text += "$$\na^2 + b^2 = c^2\n$$\n\n" + fence("html", INERT)
    return text


def units(text):
    return len(text.encode("utf-16-le")) // 2


def color(block, text, word, kind):
    start = units(text[:text.index(word)])
    end = start + units(word)
    return any(a <= start and end <= a + b and c == kind for a, b, c in block["runs"])


def syntax(d, resize, capture):
    name = "语法高亮.md"
    source = sample()
    (d.output / name).write_text(source)
    path = d.data / name
    path.write_text(source)

    def inspect(file=name, label=None):
        until = time.monotonic() + 3
        while True:
            state = d.send("syntax", file)
            items = {b["label"]: b for b in state["blocks"]}
            if (label is None or label in items) and items and not any(b["pending"] for b in items.values()):
                return state, items
            if time.monotonic() > until:
                raise AssertionError((label, state))
            time.sleep(.03)

    def find(word):
        d.send("focus", name)
        d.send("find", name, word)
        return d.state(name, lambda s: s.get("currentMarkdown") == word and s.get("fullyVisible"))

    # All of these must remain plain, even with data that looks like JavaScript.
    plain = "untagged.md"
    labels = ["text", "", "unknown", "mermaid", "math", "constructor", "../javascript", "plaintext"]
    (d.data / plain).write_text("".join(fence(label, "const n = 42;") for label in labels) * 2)
    d.launch(plain, True, foreground=True)
    seen = set()
    for label in labels:
        d.send("mdScroll", plain, 90)
        time.sleep(.05)
        status, items = inspect(plain)
        seen.update(items)
        d.check("no engine " + (label or "unmarked"), status["started"] == 0 and not any(
            b["eligible"] or b["runs"] for b in items.values()))
    d.check("all fallback labels mounted", seen == set(labels), mounted=sorted(seen))
    d.launch(name, foreground=True)
    d.send("size", name, "880x755")
    time.sleep(.3)
    start, items = inspect(label="TypeScript")
    ts, py, sh = (items[k] for k in ("TypeScript", "Python", "Bash"))
    d.check("UTF-16 interface, type, template and interpolation",
            all(color(ts, TS, word, kind) for word, kind in [
                ("interface", 1), ("Book", 2), ("number", 2), ('"夜航"', 3),
                ("42", 4), ("📖 e\u0301", 3), ("${", 1), ("1", 4)]), block=ts)
    d.check("Python f-string", all(color(py, PY, word, kind) for word, kind in [
        ("# 生成一条书签", 5), ("def", 1), ("bookmark", 2), ("int", 2), ("《", 3), ("1", 4)]), block=py)
    d.check("Bash commands, quotes and escape", all(color(sh, SH, word, kind) for word, kind in [
        ("mkdir", 2), ("printf", 2), ("reading notes", 3), (r"%s\n", 3)]), block=sh)
    capture(name, "浅色", "light")
    capture(name, "深色", "dark")
    assert d.send("material", name, "contrast")["solid"]
    capture(name, "深色", "contrast")
    _, strong = inspect(label="TypeScript")
    d.check("increased contrast", all(strong[k]["strong"] == len(strong[k]["runs"]) > 0
                                      for k in ("TypeScript", "Python", "Bash")))
    d.send("material", name, "reset")
    same, dark = inspect()
    d.check("theme reuses runs", start["started"] == same["started"] and
            ts["runs"] == dark["TypeScript"]["runs"] and start["started"] < 10, status=start)
    d.check("local selection", d.send("syntaxSelect", name, "title: string; pages: number")["copy"]
            == "title: string; pages: number")
    capture(name, "深色", "selection")
    find("title: string")
    d.send("overlap", name, "clear")
    d.send("find", name)
    d.send("top", name)
    hit = find("bookmark")
    d.check("find function", hit.get("fullyVisible") and hit["count"] == "1 / 1" and hit["selection"] == "bookmark")
    capture(name, "浅色", "find")
    d.check("explicit overlap", d.send("overlap", name)["explicit"])
    capture(name, "浅色", "overlap")
    d.send("overlap", name, "clear")
    d.send("find", name)
    d.send("layout", name, "+")
    time.sleep(.25)
    scaled, changed = inspect()
    d.check("rescale preserves tokens", scaled["started"] == same["started"]
            and changed["TypeScript"]["height"] > ts["height"] and changed["TypeScript"]["runs"] == ts["runs"])
    d.send("layout", name, "global")
    copied = d.send("codeCopy", name, "interface Book")
    d.check("exact fenced copy", copied["copy"] == TS and copied["button"] == "已复制")
    copied = d.send("copy", name, "行内代码~mkdir")["copy"]
    d.check("cross-block copy", all(word in copied for word in ["const answer = 42", TS, PY, SH])
            and "已复制" not in copied and "\ufffc" not in copied)
    # Reflow deliberately respects an explicit outer selection over following
    # a hit. End the cross-block selection before testing automatic following.
    find("行内代码")
    assert d.send("overlap", name, "clear")["length"] == 0
    tail = find("NIGHT-ROW-END")
    small = resize(name, 580)
    d.check("horizontal scroll", all(s.get("fullyVisible") and s["offset"] > 0 and s["outerX"] == 0
            and s.get("selection") == "NIGHT-ROW-END" for s in (tail, small)), wide=tail, narrow=small)
    d.check("same active code hit after resize",
            all(s.get("mounted") and s["focused"] and s["count"] == "1 / 1" and s["index"] == 0
                and s.get("currentMarkdown") == "NIGHT-ROW-END" for s in (tail, small))
            and (tail["block"], tail["local"]) == (small["block"], small["local"]), wide=tail, narrow=small)
    capture(name, "深色", "tail")
    d.send("find", name)
    resize(name, 880)
    away, blocks = inspect()
    d.check("unmounted start", "TypeScript" not in blocks)
    d.send("top", name)
    time.sleep(.3)
    back, blocks = inspect(label="TypeScript")
    d.check("remount from cache", blocks["TypeScript"]["runs"] == ts["runs"]
            and blocks["TypeScript"]["painted"] > ts["painted"] and back["started"] == away["started"],
            before=away["started"], after=back["started"])
    capture(name, "深色", "remount")

    # Exercise the exact native colour runs for every spelling, including hooks.
    aliases = "aliases.md"
    entries = [(alias.upper(), body) for names, body in CASES for alias in names.split()]
    (d.data / aliases).write_bytes(("\ufeff" + "".join(
        f"## Case {i}\n\n" + fence(label, body) for i, (label, body) in enumerate(entries)
    ).replace("\n", "\r\n")).encode())
    d.launch(aliases, foreground=True)
    assert len(CASES) == 30
    i = 0
    for names, body in CASES:
        expected = None
        for alias in names.split():
            label = alias.upper()
            assert d.send("heading", aliases, f"Case {i}")["index"] >= 0
            time.sleep(.055)
            info, mounted = inspect(aliases, label)
            item = mounted[label]
            if expected is None:
                expected = item["runs"]
            d.check("language " + label, item["intact"] and expected and item["runs"] == expected
                    and max(a + b for a, b, _ in expected) <= units(body.rstrip("\n") + "\n")
                    and info["queued"] <= 25 and info["cached"] <= 64, block=item)
            if label in ("JSX", "TSX"):
                d.check("JSX text hook " + label, not color(item, body, "return", 1)
                        and color(item, body, "getTitle", 2))
            if label == "PHP":
                d.check("PHP placeholders", color(item, body, "<p>", 1) and color(item, body, "echo", 1)
                        and color(item, body, '"夜航"', 3))
            i += 1
    d.send("close", aliases)
    d.check("no network or image requests", d.send("networkImages", name)["queries"] == 0
            and d.send("networkImages", name)["requests"] == 0 and not d.state(name)["picture"])
    d.send("close", plain)

    # A new revision must never receive a previous attachment's callback.
    d.send("focus", name)
    find("bookmark")
    updated = source.replace("page + 1", "page + 23")
    swap = path.with_suffix(".pending")
    swap.write_text(updated)
    swap.replace(path)
    d.wait("updated")
    refreshed = d.state(name, lambda s: s.get("currentMarkdown") == "bookmark" and s.get("fullyVisible"))
    _, blocks = inspect(label="Python")
    d.check("refresh and restore hit", refreshed["version"] == 2 and refreshed.get("fullyVisible")
            and refreshed["count"] == "1 / 1" and refreshed["topBlock"] == hit["topBlock"]
            and color(blocks["Python"], PY.replace("page + 1", "page + 23"), "23", 4)
            and blocks["Python"]["intact"], state=refreshed)
    swap.write_text(updated.replace("生成一条书签", "保存一条书签"))
    swap.replace(path)
    d.wait("updated")
    invalid = d.state(name, lambda s: s["count"] == "共 1 处")
    d.check("changed hit context only keeps count", invalid["version"] == 3 and invalid["index"] == -1
            and invalid["count"] == "共 1 处" and not d.send("copyHit", name)["copy"])

    odd = "limits.md"
    multiline = 'def log():\n\ttext = """中文 🌙\n\nsecond"""\n\treturn text\n\n'
    body = ("# Limits\n\n~~~py extra\n" + multiline + "~~~\n\n"
            + fence("js", "const long = '" + "z" * 513 + "';")
            + fence("json", ("[1,2,3,4,5,6,7,8,9],\n" * 300))
            + fence("csv", "row,2,3,4,5,6,7,8,9,\n" * 190)
            + fence("swift", "// block size\n" + ("let n = 1\n" * 1700))
            + "~~~ts\nconst tail = 'not closed\n")
    (d.data / odd).write_text(body)
    d.launch(odd, foreground=True)
    _, blocks = inspect(odd, "py")
    d.check("tabs, blank lines, terminal newline", d.send("codeCopy", odd, "def log")["copy"] == multiline
            and color(blocks["py"], multiline, "second", 3) and blocks["py"]["intact"])
    for label, word, eligible in [("js", "const long", False), ("json", "[1,2", True),
                                  ("csv", "row,2", True), ("swift", "// block", False)]:
        d.send("anchor", odd, word)
        time.sleep(.15)
        _, blocks = inspect(odd, label)
        b = blocks[label]
        expected = body.split("~~~" + label + "\n", 1)[1].split("~~~", 1)[0]
        d.check("bounded fallback " + label, b["intact"] and b["eligible"] == eligible and not b["runs"]
                and d.send("codeCopy", odd, word)["copy"] == expected, block=b)
    d.send("anchor", odd, "const tail")
    time.sleep(.2)
    _, blocks = inspect(odd, "ts")
    d.check("open fence and literal", blocks["ts"]["intact"] and
            d.send("codeCopy", odd, "const tail")["copy"] == "const tail = 'not closed\n")
    d.send("close", odd, "attachments")
    time.sleep(3)
    old = d.send("state", name, "attachments")
    d.check("close releases views", not old["retained"] and old["detachedBlocks"],
            retained=old["retained"], oldBlocks=old["oldBlocks"])

    # Independently exercise the signed helper with data-only stdin. Extra
    # punctuation must discard even the first number's valid colour range.
    helper = d.app / "Contents/Helpers/GlancySyntax"
    messages = [["json", "1," + "[]" * 2500], ["csv", "a," * 1537],
                ["javascript", "throw new Error('not executed')"], ["swift", "let n = 1"]]
    result = subprocess.run([helper], cwd=d.tmp, input="".join(json.dumps(pair) + "\n" for pair in messages),
                            text=True, capture_output=True, timeout=5, check=True)
    values = [json.loads(line) for line in result.stdout.splitlines()]
    d.check("token and run limits, inert script, next request", values[:2] == [[], []] and
            len(values) == 4 and values[2][:3] == [0, 5, 1] and values[3] == [0, 3, 1, 8, 1, 4]
            and not result.stderr)

    # Long identifiers can keep one regex busy past the deadline. Whether
    # this Mac finishes or times out, cancellation must free the next request.
    slow = "backlog.md"
    (d.data / slow).write_text(fence("ts", ("x" * 500 + "\n") * 30) * 4)
    d.launch(slow, foreground=True)
    d.send("mdScroll", slow, 800)
    d.send("close", slow, "attachments")
    swap.write_text(updated.replace("page + 23", "page + 77"))
    swap.replace(path)
    d.wait("updated")
    final, blocks = inspect(label="Python")
    d.check("next revision after closing busy window", final["version"] == 4 and final["queued"] == 0
            and blocks["Python"]["intact"] and color(blocks["Python"], PY.replace("page + 1", "page + 77"), "77", 4))
    time.sleep(3)
    closed = d.send("state", name, "attachments")
    d.check("release after cancellation", not closed["retained"] and closed["detachedBlocks"],
            retained=closed["retained"], oldBlocks=closed["oldBlocks"])
