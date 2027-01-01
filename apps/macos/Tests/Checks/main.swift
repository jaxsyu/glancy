import Foundation
import ReaderCore

var passed = 0
func check(_ condition: @autoclosure () -> Bool, _ description: String) {
    guard condition() else { fatalError(description) }
    passed += 1
    print("OK", description)
}

let sample = """
## Chapter 1

跨段🙂 **bold**

| A | B |
| - | - |
| 1 | 末列 |

下一段

~~~swift
    print("Code")
~~~

> Quote

3. ordered
4. list

- item

<script>alert('ignore')</script>
"""
let doc = ReadingDocument(markdown: sample)
let blocks = doc.blocks
check(blocks.count == 10 && blocks[9].text == "<script>alert('ignore')</script>" && blocks[9].spans.isEmpty,
      "show active HTML only as literal text")
check(blocks[0].kind == .heading(2) && blocks[5].kind == .quote, "heading and quote")
check(blocks[6].text == "3. ordered" && blocks[8].text.contains("•"), "list markers")
check(doc.matches("BOLD").first?.local.location == 5, "UTF-16 after emoji")
check(doc.matches("末列").first?.block == 2 && doc.matches("code").first?.block == 4, "embedded search")
check(doc.matches("").isEmpty && doc.matches("item", cancelled: { true }).isEmpty, "empty and cancelled")
let span = NSRange(location: blocks[1].range.location, length: NSMaxRange(blocks[3].range) - blocks[1].range.location)
check(doc.plainText(in: span) == "跨段🙂 bold\nA\tB\n1\t末列\n下一段", "copy across table")
check(doc.plainText(in: blocks[4].range) == "    print(\"Code\")\n", "copy code indentation")
do {
    let list = "1. one\n2. two🙂"
    let spaced = ReadingDocument(markdown: list + String(repeating: "\n", count: 8) + "Next\n\n\n")
    let normal = ReadingDocument(markdown: list + "\n\nNext")
    check(spaced.blocks.map(\.extraBlankLinesAfter) == [0, 6, 0], "preserve repeated blank lines consumed by a list")
    let full = NSRange(location: 0, length: NSMaxRange(normal.blocks.last!.range))
    check(spaced.blocks.map(\.range) == normal.blocks.map(\.range)
          && spaced.plainText(in: full) == normal.plainText(in: full)
          && spaced.matches("Next").first?.block == 2, "visual gaps leave UTF-16, search and copy intact")
    let mixed = ReadingDocument(markdown: "\n\n# A\r\n \t\r\n\r\n\r\n> B\r\n\r\nC\nD  \nE")
    check(mixed.blocks.map(\.extraBlankLinesAfter) == [2, 0, 0] && mixed.blocks.last?.text == "C D\u{2028}E",
          "count whitespace-only lines once, preserve soft and hard breaks")
    let fenced = ReadingDocument(markdown: "~~~\na\n\n\nb\n~~~\n\n\n- item\n\n\n- next\n\nend")
    check(fenced.blocks.map(\.extraBlankLinesAfter) == [1, 1, 0, 0] && fenced.blocks[0].text == "a\n\n\nb\n",
          "respect internal fence newlines and list item boundaries")
    let rich = ReadingDocument(markdown: "Text\n\n\n<div>HTML</div>\n\n\n\n$$\nx\n$$\n\n\nEnd")
    check(rich.blocks.map(\.extraBlankLinesAfter) == [1, 2, 1, 0] && rich.blocks[2].displayMath != nil,
          "apply margins around HTML and display math only once")
}
let anchor = doc.anchor(at: 3, fraction: 0.33)
let moved = ReadingDocument(markdown: "# Intro\n\ntext\n\n" + sample)
check(moved.restore(anchor) == .block(5), "restore paragraph after insertion")
check(ReadingDocument(markdown: "## Chapter 1\n\nother").restore(anchor) == .section(0), "section fallback")
check(ReadingDocument(markdown: "# Replacement").restore(anchor) == .fraction, "fraction fallback")
let west = "# West\n\n## Notes\n\nOld\n\nTwin\n\nNext\n\n"
let twin = ReadingDocument(markdown: west).anchor(at: 3, fraction: 0.2)
let east = west.replacingOccurrences(of: "West", with: "East")
check(ReadingDocument(markdown: east + west).restore(twin) == .block(8), "prefer original parent under repeated headings")
let sibling = west.replacingOccurrences(of: "Old", with: "New")
check(ReadingDocument(markdown: sibling + west).restore(twin) == .block(8), "use adjacent text for identical paths")
let deleted = west.replacingOccurrences(of: "Twin", with: "Changed")
check(ReadingDocument(markdown: east + deleted).restore(twin) == .section(6), "fall back within the original parent")

let line = doc.anchor(at: 1, localOffset: 5, viewportOffset: -7.5, fraction: 0.42)
check(moved.restore(line) == .block(3) && line.localOffset == 5 && line.viewportOffset == -7.5
      && line.fraction == 0.42, "retain UTF-16 and signed viewport offsets")
let tableAnchor = doc.anchor(at: 2, localOffset: 12, viewportOffset: -32, fraction: 1.2)
let cellAnchor = doc.anchor(at: 2, localOffset: 6, viewportOffset: 8, fraction: 0.2)
check(cellAnchor.localOffset == 6 && moved.restore(cellAnchor) == .block(4)
      && doc.anchor(at: 4, localOffset: 6, fraction: 0).localOffset == 0, "valid table offset and unchanged code anchor")
check(tableAnchor.localOffset == 0 && tableAnchor.fraction == 1, "clamp outer attachment offset and overscroll")
check(ReadingDocument(markdown: "").restore(line) == .fraction, "empty destination")
let repeated = ReadingDocument(markdown: "# Notes\n\na\n\nTwin\n\nb\n\nc\n\nTwin\n\nd")
let secondTwin = repeated.anchor(at: 5, fraction: 0.5)
check(ReadingDocument(markdown: "# Notes\n\nc\n\nTwin\n\nd\n\na\n\nTwin\n\nb").restore(secondTwin) == .block(2),
      "neighbors outrank numeric position within one section")
let preamble = ReadingDocument(markdown: "original\n\nnext").anchor(at: 0, fraction: 0)
check(ReadingDocument(markdown: "# Added\n\noriginal\n\nnext").restore(preamble) == .block(1),
      "a new heading above the original paragraph preserves its neighboring text")
check(ReadingDocument(markdown: "# Other\n\nTwin\n\nunrelated").restore(twin) == .fraction,
      "an unrelated duplicate cannot replace a deleted section")

func checkOutline() {
    let document = ReadingDocument(markdown: """
    前言🙂

    # **方案**🙂
    ### 同名

    ~~~markdown
    # 代码里的标题
    ~~~

    ###### 细节
    #### 补充
    ##### 备注
    ## 同名

    第一段

    ## 同名

    第二段

    # 附录
    """)
    let blocks = document.blocks
    let outline = MarkdownOutline(document)
    let entries = outline.entries
    check(entries.map(\.title) == ["方案🙂", "同名", "细节", "补充", "备注", "同名", "同名", "附录"],
          "outline uses rendered heading text and ignores fenced code")
    check(entries.map(\.level) == [1, 3, 6, 4, 5, 2, 2, 1], "preserve H1–H6 and skipped levels")
    check(entries.map(\.parentIndex) == [nil, 0, 1, 1, 3, 0, 0, nil], "nearest shallower parent and sibling reset")
    check(entries.map(\.occurrence) == [1, 1, 1, 1, 1, 2, 3, 1], "number repeated titles in reading order")
    check(entries.map(\.block) == [1, 2, 4, 5, 6, 7, 9, 11], "distinct heading block targets")
    check(entries.allSatisfy {
        $0.range == blocks[$0.block].range && outline.currentSection(atBlock: $0.block) == $0
            && outline.currentSection(atUTF16Offset: $0.range.location) == $0
    }, "each heading starts its own section at its exact UTF-16 position")
    check(outline.currentSection(atBlock: 0) == nil &&
          outline.currentSection(atUTF16Offset: entries[0].range.location - 1) == nil, "preamble has no section")
    check(outline.currentSection(atBlock: 3) == entries[1] &&
          outline.currentSection(atUTF16Offset: entries[2].range.location - 1) == entries[1],
          "code and the separator before the next heading stay in the preceding section")
    check(outline.currentSection(atBlock: 8) == entries[5] &&
          outline.currentSection(atUTF16Offset: blocks[10].range.location + 1) == entries[6],
          "body text selects the correct identical sibling")
    let finalNewline = NSMaxRange(blocks[11].range)
    check(outline.currentSection(atUTF16Offset: finalNewline) == entries[7] &&
          outline.currentSection(atUTF16Offset: finalNewline + 1) == nil, "final newline and end boundary")
    check(outline.currentSection(atBlock: -1) == nil && outline.currentSection(atBlock: blocks.count) == nil &&
          outline.currentSection(atUTF16Offset: -1) == nil && outline.currentSection(atUTF16Offset: NSNotFound) == nil,
          "reject invalid outline positions")

    let sampleOutline = MarkdownOutline(doc)
    check(sampleOutline.entries.count == 1 && sampleOutline.entries[0].parentIndex == nil &&
          sampleOutline.currentSection(atUTF16Offset: doc.blocks[2].range.location)?.block == 0 &&
          sampleOutline.currentSection(atBlock: doc.blocks.count - 1)?.block == 0,
          "initial H2 is a root covering the table and final paragraph")
    for text in ["", "无标题\n\n    # 缩进代码"] {
        let empty = MarkdownOutline(ReadingDocument(markdown: text))
        check(empty.entries.isEmpty && empty.currentSection(atBlock: 0) == nil &&
              empty.currentSection(atUTF16Offset: 0) == nil, "no section in empty or heading-free text")
    }
}
checkOutline()

func rematch(_ original: String, _ revised: String, _ index: Int = 0, word: String = "维护成本") -> Int? {
    let old = ReadingDocument(markdown: original)
    let hit = old.matches(word)[index]
    let new = ReadingDocument(markdown: revised)
    return new.restoredIndex(of: hit, from: old, in: new.matches(word))
}
let pair = "甲项维护成本，乙项维护成本"
check(rematch("成本估算 · 维护成本", "导言\n\n成本估算 · 维护成本") == 0, "keep unique hit")
check(rematch(pair, "丙项维护成本\n\n" + pair, 1) == 2, "renumber second local hit")
check(rematch(pair, "🙂丙项维护成本，" + pair, 1) == 2, "shift inside UTF-16 paragraph")
check(rematch(pair, "甲项维护成本", 1) == nil, "deleted local hit")
// The last hit has no right context. Its 12 left UTF-16 units also occur
// before the first hit in this paragraph. Removing the second clause must
// not silently select the first one.
let sharedTail = "设备年度巡检与日常保养的维护成本"
let firstClause = "甲" + sharedTail
let sameParagraph = firstClause + "，乙" + sharedTail
check(rematch(sameParagraph, firstClause, 1) == nil, "deleted local hit with a shared left context")
check(rematch(sameParagraph, "前言\n\n" + sameParagraph, 1) == 1, "intact paragraph keeps second hit")
check(rematch("乙项维护成本", "甲项维护成本") == nil, "different context at same offset")
check(rematch(pair, pair + "\n\n" + pair, 1) == nil, "indistinguishable paragraphs")
// An unchanged paragraph already owned the surviving hit before the edit.
// Keep its identity, even if the deleted paragraph shares one side of the hit.
let shortLine = "维护成本：100 元"
let equipment = "设备维护成本：100 元"
let similar = shortLine + "\n\n" + equipment
check(rematch(similar, equipment, 0) == nil, "deleted first hit must not adopt a surviving suffix")
check(rematch(similar, equipment, 1) == 0, "retained second hit becomes first")
check(rematch("设备维护成本\n\n设备维护成本预算", "设备维护成本预算", 0) == nil,
      "deleted first hit must not adopt a surviving prefix")
let repeats = "甲\n\n维护成本\n\n乙\n\n维护成本\n\n丙"
check(rematch(repeats, "甲\n\n维护成本\n\n乙\n\n丙", 1) == nil, "do not adopt a surviving identical paragraph")
check(rematch(repeats, "甲\n\n维护成本\n\n乙\n\n丙") == 0, "retain the surviving paragraph")
check(rematch(west, east + west, word: "Twin") == 1, "match with full heading path")
check(rematch(west, sibling + west, word: "Twin") == 1, "match with adjacent paragraphs")
check(rematch(west, east + deleted, word: "Twin") == nil, "never use section fallback for hits")
check(rematch(sample, "导言\n\n" + sample, word: "末列") == 0, "table local range")
let survey = """
## 山地样线

| 地点 | 植物 | 记录 |
|:---|:---|:---|
| 北坡 | 山茶花 | 清晨盛开 |
| 湖畔 | 雪松 | 风向偏北 |
| 林缘 | 枫香 | 叶片已红 |
"""
let revisedSurvey = survey.replacingOccurrences(of: "风向偏北", with: "风向偏南")
check(rematch(survey, revisedSurvey, word: "雪松") == 0, "keep a table hit beside a changed cell")
let insertedTree = survey.replacingOccurrences(of: "山茶花", with: "雪松 🌲 与山茶花")
check(rematch(survey, insertedTree, word: "雪松") == 1, "renumber a later table hit past an edited UTF-16 cell")
check(rematch(insertedTree, survey, word: "雪松") == nil, "a removed table hit cannot adopt the surviving one")
check(rematch(survey, revisedSurvey.replacingOccurrences(of: "湖畔", with: "山谷"), word: "雪松") == nil,
      "a changed row and value do not identify the old hit")
check(rematch(survey, survey.replacingOccurrences(of: "湖畔", with: "山谷"), word: "雪松") == nil,
      "changing a row label does not identify the old hit")
let oldSurvey = ReadingDocument(markdown: survey)
let tallerSurvey = ReadingDocument(markdown: insertedTree)
let tree = oldSurvey.anchor(at: 1, localOffset: oldSurvey.matches("雪松")[0].local.location,
                            viewportOffset: -6.25, fraction: 0.3)
let shifted = tallerSurvey.remappedTableAnchor(tree)
check(shifted?.localOffset == tallerSurvey.matches("雪松")[1].local.location && shifted?.viewportOffset == -6.25
      && shifted?.fraction == 0.3, "restore the same table line past a longer cell")
let flower = oldSurvey.anchor(at: 1, localOffset: oldSurvey.matches("山茶花")[0].local.location, fraction: 0)
check(tallerSurvey.remappedTableAnchor(flower) == nil, "never claim a changed cell is unchanged")
for invalid in [survey.replacingOccurrences(of: "植物", with: "树种"),
                survey.replacingOccurrences(of: "| 湖畔 | 雪松 | 风向偏北 |\n", with: ""),
                revisedSurvey + "\n\n新段落", revisedSurvey.replacingOccurrences(of: "林缘", with: "东坡")] {
    check(ReadingDocument(markdown: invalid).remappedTableAnchor(tree) == nil,
          "reject a changed table header, shape, neighbor or second cell")
}
check(rematch(sample, "导言\n\n" + sample, word: "code") == 0, "code local range")
let titled = "# 预算\n\n" + equipment
check(rematch(similar, titled, 0) == nil, "new heading must not hide a surviving hit's owner")
check(rematch(similar, titled, 1) == 0, "unchanged hit under a new heading")
check(rematch(shortLine, equipment) == 0, "allow an edit when no other block owned the hit")
let appendix = "\n\n# 附录\n\n" + equipment
check(rematch("# 预算\n\n" + shortLine + appendix, titled + appendix) == 0,
      "a different heading does not own the edited hit")
let sharedStart = "维护成本用于设备年度巡检与日常保养"
check(rematch(sharedStart + "甲，" + sharedStart + "乙", sharedStart + "乙") == nil,
      "deleted local hit with a shared right context")
let sharedBoth = sharedTail + "用于设备年度巡检与日常保养"
check(rematch("甲" + sharedBoth + "，乙" + sharedBoth, "甲" + sharedBoth, 1) == nil,
      "deleted local hit with shared context on both sides")
let prefix = "设备年度巡检与日常保养的"
check(rematch("甲" + prefix + "COST，乙" + prefix + "cost", "甲" + prefix + "COST", 1, word: "cost") == nil,
      "case-insensitive hits share the same context")

check(ImageSource("图/雨%20天.PNG") == .local("图/雨 天.PNG"), "encoded image path")
check(ImageSource("../x.webp") == .local("../x.webp") && ImageSource("x.JPEG") == .local("x.JPEG"), "supported formats")
check(ImageSource("a.gif") == .local("a.gif") && ImageSource("/tmp/a.png") == .local("/tmp/a.png")
      && ImageSource("file:///tmp/a%20b.jpg") == .local("/tmp/a b.jpg"), "absolute and file images")
for path in ["", "a%00.png", "a%5Cb.png", "data:image/png,x", "a%XX.jpg", "file://server/a.png",
             "%2Ftmp/img.png", "%2F%CC%81a.png", "a%5C%CC%81b.png", "file:%CC%81a.png",
             "https%3A//remote/a.jpg", "https:%CC%81a.png", "javascript:alert(1)", "ftp://x/y"] {
    check(ImageSource(path) == .invalid, "invalid image path")
}
for prefix in ["http:", "https:", ""] {
    let rest = "//host/a%2Fb?q=4%26x&sig=abc%2B%3D"
    check(ImageSource(prefix + rest) == .remote("https:" + rest), "preserve URL escapes")
}
check(ImageSource("//%CC%81host/a.png") == .remote("https://%CC%81host/a.png"), "combining mark cannot hide authority")
let pictures = ReadingDocument(markdown: """
前🙂![第一张](a.png)**中![第二张](b.jpg)后**

| 图片 | 说明 |
| --- | --- |
| 🙂![色卡](图.webp) | ![缺失](gone.png)尾 |
""")
let body = pictures.blocks[0], table = pictures.blocks[1]
check(pictures.plainText(in: body.range) == "前🙂第一张中第二张后", "copy image alt with nested emphasis")
check(pictures.plainText(in: NSRange(location: 3, length: 1)) == "第一张", "copy only one image")
check(table.range.length == 1 && pictures.plainText(in: table.range) == "图片\t说明\n🙂色卡\t缺失尾", "copy table alt")
let cell = (table.text as NSString).range(of: "🙂\u{fffc}")
check(table.plainText(in: cell) == "🙂色卡", "copy within table")
check(pictures.plainText(in: NSUnionRange(body.range, table.range)) == "前🙂第一张中第二张后\n图片\t说明\n🙂色卡\t缺失尾",
      "copy images across blocks")

func checkSyntax() {
    let source = #"""
    # 计划🙂

    3. [X] ~~已**完成**~~
       - [ ] 待办🙂
         1. 子项

            续段
    4. 后续

    > - [x] 引用任务

    前🙂 ~~删除~~ 后 `~~保留~~`

    | 版本 | 内容 |
    | --- | --- |
    | 🙂~~旧~~ | <img alt='图' src="a.png"/>末列 |

    ~~~mermaid
    graph TD
        A --> B["~~原文~~"]
    # 非标题
    ~~~

    ~~~math
      \sum_{i=1}^n i
    ~~~

    **行内** $a *b* + \{x\} -- c$ 和 \(x_1 + \[y\]\) ~~尾部~~

    $$
      \begin{aligned}
        a &= b \\
        c &= \{x_{i}^2\}
      \end{aligned}
    $$

    \[
      x *y* z
    \]

    ## 末节
    """#
    let base = ReadingDocument(markdown: source)
    let b = base.blocks
    check(b[1...5].map(\.text) == ["3. ☑  已完成", "    ☐  待办🙂", "        1. 子项", "           续段", "4. 后续"]
          && b[6].kind == .quote && b[6].text == "☑  引用任务", "ordered tasks, nested items and continuation indent")
    check(b[1].list?.ordered == true && b[1].list?.checked == true
          && b[2].list?.depth == 1 && b[2].list?.checked == false && b[3].list?.depth == 2
          && b[4].list?.continuation == true && b[5].list?.checked == nil && b[6].list?.checked == true,
          "list styling preserves hierarchy and read-only task state")
    let rule = ReadingDocument(markdown: "> ────────\n\n---").blocks
    check(!rule[0].isRule && rule[1].isRule && rule[0].text == rule[1].text, "distinguish a rule from quoted text")
    let quotes = ReadingDocument(markdown: """
    > first
    >
    > second

    > separate

    <blockquote><p>one</p><p>two</p></blockquote>
    <blockquote>three</blockquote>
    <hr>
    """).blocks
    check(quotes.map(\.startsQuote) == [true, false, true, true, false, true, false]
          && quotes.last?.isRule == true, "preserve Markdown and HTML quote boundaries across adjacent paragraphs")
    func struck(_ block: Block) -> [String] {
        block.spans.compactMap { range, style in
            guard case .strikethrough = style else { return nil }
            return (block.text as NSString).substring(with: range)
        }
    }
    check(struck(b[1]) == ["已完成"] && struck(b[7]) == ["删除"] && b[7].text.hasSuffix("~~保留~~"),
          "strikethrough spans survive nesting and skip inline code")
    check(struck(b[8]) == ["旧"] && base.plainText(in: b[8].range) == "版本\t内容\n🙂旧\t图末列",
          "table strike and HTML image use local UTF-16 offsets")
    let table = ReadingDocument(markdown: "a|b|c|d\n---|:---:|---:|:---\n1|2|3|4").blocks[0]
    check(table.alignments == [.left, .center, .right, .left] && table.text == "a\tb\tc\td\n1\t2\t3\t4",
          "source alignments do not change table coordinates")
    check(b[9].language == "mermaid", "keep fence language apart from code")
    check(base.plainText(in: b[9].range) == "graph TD\n    A --> B[\"~~原文~~\"]\n# 非标题\n"
          && base.plainText(in: b[10].range) == "  \\sum_{i=1}^n i\n", "literal Mermaid and math code blocks")
    check(b[11].text == #"行内 $a *b* + \{x\} -- c$ 和 \(x_1 + \[y\]\) 尾部"# && struck(b[11]) == ["尾部"],
          "inline math preserves escapes and operators alongside Markdown")
    let display = String(source[source.range(of: "$$")!.lowerBound..<source.range(of: "\n\n##")!.lowerBound])
    check(base.plainText(in: NSUnionRange(b[12].range, b[13].range)) == display.replacingOccurrences(of: "\n\n", with: "\n"),
          "display math preserves indentation, line breaks and delimiters")
    check(MarkdownOutline(base).entries.map(\.title) == ["计划🙂", "末节"], "no outline entries from literal content")
    for bom in ["", "\u{feff}"] {
        for newline in ["\n", "\r\n"] {
            let bytes = Data((bom + source.replacingOccurrences(of: "\n", with: newline)).utf8)
            let copy = ReadingDocument(markdown: String(data: bytes, encoding: .utf8)!)
            check(copy.blocks.map(\.text) == b.map(\.text) && copy.blocks.map(\.range) == b.map(\.range)
                  && MarkdownOutline(copy).entries == MarkdownOutline(base).entries, "UTF-8 with/without BOM, LF/CRLF")
        }
    }
    let continuation = ReadingDocument(markdown: "开头\n  <b>hello</b> 完\n\n- [ ] 任务\n  $x *y* z$ end")
    check(continuation.blocks.map(\.text) == ["开头 hello 完", "☐  任务 $x *y* z$ end"],
          "adjust inline source columns for extra indentation and list continuation")
    let escaped = ReadingDocument(markdown: "| 列 |\n| -- |\n  | xxx \\| <i>abc</i> $x *y* z$ 末尾 |")
    check(escaped.blocks.first?.text == "列\nxxx | abc $x *y* z$ 末尾",
          "escaped table pipes do not shift later HTML and formula boundaries")
    let tasks = ReadingDocument(markdown: "- [ ] 保留 [x] 示例\n- [x] \n- [ ]\n> - [X] **引用**\n> - \\[x] 字面")
    check(tasks.blocks.map(\.text) == ["☐  保留 [x] 示例", "☑  ", "☐  ", "☑  引用", "•  [x] 字面"],
          "only an unescaped leading task marker determines state, including empty items")
    check(ReadingDocument(markdown: "价格 $5 **苹果** $10").blocks.first?.text == "价格 $5 苹果 $10",
          "currency amounts do not hide Markdown")
    let mixed = "**头** $x *y* z$ 和 $1 *2* 3$ **尾**"
    check(ReadingDocument(markdown: mixed).blocks.first?.text == "头 $x *y* z$ 和 $1 *2* 3$ 尾",
          "adjacent formulas sharing a text node")
    let split = "$$\n  a *b* c\n\n# 非标题\n\n  x -- y\n$$"
    let literal = ReadingDocument(markdown: split)
    check(literal.blocks.map(\.text) == [split] && MarkdownOutline(literal).entries.isEmpty,
          "blank lines and Markdown blocks inside display math stay verbatim")
    let changed = ReadingDocument(markdown: "导言\n\n" + source)
    for word in ["待办🙂", "末列", "graph TD", #"\{x_{i}^2\}"#] {
        let hit = base.matches(word)[0]
        check(changed.restore(base.anchor(at: hit.block, fraction: 0.5)) == .block(hit.block + 1)
              && changed.restoredIndex(of: hit, from: base, in: changed.matches(word)) == 0, "restore anchor and hit " + word)
    }
}
checkSyntax()

func checkHTML() {
    let document = ReadingDocument(markdown: """
    <IMG ALT='色卡🙂' src = "图%20片/卡.PNG" />

    前🙂<img src='a.jpg' alt="内联">后

    <img src="https://example.invalid/r.png" alt="远程">
    """)
    let b = document.blocks
    func picture(_ index: Int, _ offset: Int, _ source: ImageSource, _ alt: String) -> Bool {
        guard b.indices.contains(index), b[index].spans.count == 1,
              case let .image(actual, label, _) = b[index].spans[0].1 else { return false }
        return actual == source && label == alt && b[index].spans[0].0 == NSRange(location: offset, length: 1)
    }
    check(picture(0, 0, .local("图 片/卡.PNG"), "色卡🙂") && picture(1, 3, .local("a.jpg"), "内联")
          && picture(2, 0, .remote("https://example.invalid/r.png"), "远程"), "single img shares Markdown image classification")
    check(document.plainText(in: NSUnionRange(b[0].range, b[2].range)) == "色卡🙂\n前🙂内联后\n远程", "HTML image copy")
    let styled = ReadingDocument(markdown: "<IMG src='file:///tmp/a.gif' width=420 HEIGHT='310' title='A &amp; B' alt='&#x56fe;&#49;'>")
    if case let .image(src, alt, options)? = styled.blocks.first?.spans.first?.1 {
        check(src == .local("/tmp/a.gif") && alt == "图1" && options.width == 420 && options.height == 310
              && options.title == "A & B", "safe HTML attributes and entities")
    } else { check(false, "styled HTML image missing") }
    let rendered = [
        ("<div>\n<img src='a.png'>\n**仍可读**\n</div>", " **仍可读**", 1),
        ("前 <span>**保留**<img src='a.png'></span> 后", "前 保留 后", 1),
        ("前 <b>内容</b> 后", "前 内容 后", 0),
        ("前 <img src='a.png'> <img src='b.png'> 后", "前   后", 2),
        ("前 <i><i>嵌套</i><img src='a.png'></i> 后", "前 嵌套 后", 1),
        ("<img src='a.png'><img src='b.png'>", "", 2),
        ("<img src='a.png'>\n<img src='b.png'>", " ", 2)
    ]
    for (raw, expected, count) in rendered {
        let doc = ReadingDocument(markdown: raw)
        let block = doc.blocks[0]
        let images = block.spans.compactMap { _, style -> ImageSource? in
            if case let .image(source, _, _) = style { return source }
            return nil
        }
        check(doc.blocks.count == 1 && images == Array([ImageSource.local("a.png"), .local("b.png")].prefix(count))
              && doc.plainText(in: block.range) == expected && block.html != nil && doc.matches("<").isEmpty,
              "HTML copy and safe images " + raw)
        if raw.contains("<i>") {
            check(block.spans.filter { if case .emphasis = $0.1 { return true }; return false }.count == 2,
                  "nested italics kept")
        } else if raw.contains("保留") || raw.contains("<b>") {
            check(block.spans.contains { if case .bold = $0.1 { return true }; return false }, "inner bold kept")
        }
    }
    for raw in [
        "<!-- 注释 -->", "<script>if (a < b) x++</script>",
        "<img src='a.png' onerror='run()'>", "<img src='a.png' style='display:none'>",
        "<img src='a.png' SRC='b.png'>", "<img alt='无路径'>", "<img src='javascript:run()'>",
        "<img src='data:image/png,x'>", "<img src='file://server/a.png'>", "<img width='0' src='a.png'>", "<img src='a.png' srcset='r.png'>"
    ] {
        let doc = ReadingDocument(markdown: raw)
        check(doc.blocks.count == 1 && doc.blocks[0].spans.isEmpty && doc.plainText(in: doc.blocks[0].range) == raw
              && doc.matches(raw).count == 1, "literal HTML " + raw)
    }
}
checkHTML()
checkHTMLFragments()
func checkLinks() {
    let doc = ReadingDocument(markdown: """
    [**成本**](#成本%20估算) [查阅][报告]

    | 资料 |
    | --- |
    | [网站](https://example.invalid/?a=1&b=2) |

    [报告]: <./资料/报告 (新).PDF>

    # 成本 估算
    ## 成本 估算
    ## Cost: A_B!
    ## COST A_B
    ## cost-a_b-1
    """)
    let links = doc.blocks.flatMap(\.spans).compactMap { _, style -> String? in
        if case let .link(target) = style { return target }
        return nil
    }
    check(links == ["#成本%20估算", "./资料/报告 (新).PDF", "https://example.invalid/?a=1&b=2"],
          "retain nested, reference and table destinations")
    check(doc.plainText(in: doc.blocks[0].range) == "成本 查阅" && doc.matches("example.invalid").isEmpty,
          "destinations excluded from copy and search")
    let outline = MarkdownOutline(doc)
    check(outline.heading(for: "成本 估算") == outline.entries[0] &&
          outline.heading(for: "成本-估算-1") == outline.entries[1], "Chinese and repeated anchors")
    check(outline.heading(for: "cost-a_b") == outline.entries[2] &&
          outline.heading(for: "cost-a_b-1") == outline.entries[3] &&
          outline.heading(for: "cost-a_b-1-1") == outline.entries[4] &&
          outline.heading(for: "missing") == nil, "slug punctuation, case and collisions")
    check(MarkdownLink("#%E6%88%90%E6%9C%AC%20估算") == .heading("成本 估算") &&
          MarkdownLink("资料/a%20%23%2520.md#一") == .document("资料/a #%20.md", heading: "一"),
          "decode links once after splitting fragments")
    check(MarkdownLink("%2E%2E/资料/Cafe%CC%81%20%25.md#标题") == .document("../资料/Café %.md", heading: "标题"),
          "explicit relative parent with composed filename and literal percent")
    check(MarkdownLink("doc.pdf#page=3") == .pdf("doc.pdf", page: 3) &&
          MarkdownLink("./报告%20%231.PdF#page=42") == .pdf("./报告 #1.PdF", page: 42) &&
          MarkdownLink("../资料/报告.pdf#page=1") == .pdf("../资料/报告.pdf", page: 1) &&
          MarkdownLink("报告.pdf") == .document("报告.pdf", heading: nil) &&
          MarkdownLink("note.md#page=3") == .document("note.md", heading: "page=3"), "local PDF pages only")
    for bad in ["", "0", "-1", "+3", "%203", "3.5", "1&zoom=100", "３", "1x", "9223372036854775808"] {
        check(MarkdownLink("doc.pdf#page=" + bad) == .invalidPage, "reject invalid PDF page " + bad)
    }
    for bad in ["%2F%2Fremote/doc.pdf", "..%2F%5Cfile.md", "%66ile%3A///x.md", "../a%0Ab.md",
                "", "#", "//host/a.md", "https://user@evil.invalid", "file:///tmp/a.md",
                "javascript:run()", "mailto:a@b", "a%00.md", "doc.pdf#section=3", "a%GG.md",
                "/tmp/doc.pdf#page=3", "file:///doc.pdf#page=3", "doc.pdf#page=3#x", "doc.pdf?x#page=3",
                "a.md?op=1", "%2Ftmp/a.md", "smb://host/a.md", "https:///missing"] {
        check(MarkdownLink(bad) == .unsupported, "reject invalid or unsafe link " + bad)
    }
}
checkLinks()

func checkMath() {
    let body = #"""
    前🙂 $a_1 *b* \{x\}$，\(x_1 + x_2\) $x$$x$ [后](#go) **末**

    > 引用 $q$

    - [x] 任务 $r$

    $$  x^2  $$

    \[
      a &= b \\
      c &= d
    \]

    ```math
      x^2
    ```

    ~~~MATH
    y_2
    ~~~

    # 标题 $z$

    | 原文 |
    |---|
    | $z$ |

    价格 $5 和 $10，转义 \$x\$，`$z$`、[地址](https://example.invalid/$x$) 与 ![图]($y$)。

    未闭合 $x，空白 $ $ 和 $$$错$$$。

    <span title="$x$">文字</span>

    ~~~mermaid
    $x$
    ~~~
    """#
    for newline in ["\n", "\r\n"] {
        let doc = ReadingDocument(markdown: "\u{feff}" + body.replacingOccurrences(of: "\n", with: newline))
        let b = doc.blocks
        let inline = b.flatMap { block in block.inlineMath.map { $0.source(in: block.text as NSString) } }
        check(inline == [#"a_1 *b* \{x\}"#, "x_1 + x_2", "x", "x", "q", "r"], "only inline text starts math")
        let displays = b.compactMap { $0.displayMath?.source(in: $0.text as NSString) }
        check(displays == ["  x^2  ", "\n  a &= b \\\\\n  c &= d\n", "  x^2\n", "y_2\n"], "display delimiters and fences")
        check(b[0].inlineMath.first?.range.location == 4 && b[0].text.hasSuffix("后 末")
              && b[0].spans.contains(where: { range, style in
                  if case .link = style { return (b[0].text as NSString).substring(with: range) == "后" }
                  return false
              }), "UTF-16 inline and trailing link")
        check(doc.matches("$x$").prefix(2).map(\.local) == b[0].inlineMath.suffix(2).map(\.range),
              "adjacent repeated formulas stay distinct")
        check(b[3].embedded && b[3].kind == .paragraph && b[7].text == "标题 $z$" && b[8].text == "原文\n$z$",
              "stable kind and special contexts")
        check(doc.plainText(in: NSUnionRange(b[3].range, b[6].range)) ==
              "$$  x^2  $$\n\\[\n  a &= b \\\\\n  c &= d\n\\]\n  x^2\ny_2\n", "cross formula plain text")
    }
    for literal in ["$$ $$", "$$$z$$$", #"\(  \)"#, "$ $", #"\[  \]"#, #"\$x\$"#] {
        let block = ReadingDocument(markdown: literal).blocks[0]
        check(block.inlineMath.isEmpty && block.displayMath == nil, "no empty or escaped formula " + literal)
    }
    let unmatched = ReadingDocument(markdown: "$$\n未闭合\n\n普通段落\n\n$$\nx^2\n$$")
    check(unmatched.blocks.count == 3 && unmatched.blocks[0].displayMath == nil &&
          unmatched.blocks[1].text == "普通段落" && unmatched.blocks[2].displayMath != nil,
          "unclosed display cannot consume a later standalone formula")
    let malformed = ReadingDocument(markdown: "$$x$$y$$\n\n$$a$$\n\n$$b$$")
    check(malformed.blocks.count == 3 && malformed.blocks[0].displayMath == nil &&
          malformed.blocks.dropFirst().allSatisfy { $0.displayMath != nil }, "do not merge standalone displays")
    // Generated with a05c473's Anchor.position and a synthetic, reversible
    // digest to check the old paragraph identity and in-source local offsets.
    let digest: ReadingDocument.Digest = { kind, text in Data(((kind == .paragraph ? "p" : "") + text).utf8) }
    let old = [
        #"{"viewportOffset":-4,"next":"JCQKXGZyYWN7MX17Mn0KJCQ=","path":[],"localOffset":7,"index":0,"block":"cOWJjfCfmYIgJHheMiQg57uT5bC+","fraction":0.3}"#,
        #"{"path":[],"viewportOffset":-4,"localOffset":7,"index":1,"next":"5ZCO5paH","fraction":0.3,"block":"cCQkClxmcmFjezF9ezJ9CiQk","previous":"5YmN8J+ZgiAkeF4yJCDnu5PlsL4="}"#,
        #"{"viewportOffset":-4,"path":[],"localOffset":1,"index":2,"fraction":0.3,"block":"cOWQjuaWhw==","previous":"JCQKXGZyYWN7MX17Mn0KJCQ="}"#
    ]
    let doc = ReadingDocument(markdown: "新增\n\n前🙂 $x^2$ 结尾\n\n$$\n\\frac{1}{2}\n$$\n\n后文")
    for (i, encoded) in old.enumerated() {
        let marker = try! JSONDecoder().decode(ReadingDocument.Position.self, from: Data(encoded.utf8))
        check(doc.restore(marker, digest: digest) == .block(i + 1), "D11.7 math position \(i)")
    }
}
checkMath()
print("\(passed) checks passed")
