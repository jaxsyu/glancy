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
check(blocks.count == 9, "skip active HTML")
check(blocks[0].kind == .heading(2) && blocks[5].kind == .quote, "heading and quote")
check(blocks[6].text == "3. ordered" && blocks[8].text.contains("•"), "list markers")
check(doc.matches("BOLD").first?.local.location == 5, "UTF-16 after emoji")
check(doc.matches("末列").first?.block == 2 && doc.matches("code").first?.block == 4, "embedded search")
check(doc.matches("").isEmpty && doc.matches("item", cancelled: { true }).isEmpty, "empty and cancelled")
let span = NSRange(location: blocks[1].range.location, length: NSMaxRange(blocks[3].range) - blocks[1].range.location)
check(doc.plainText(in: span) == "跨段🙂 bold\nA\tB\n1\t末列\n下一段", "copy across table")
check(doc.plainText(in: blocks[4].range) == "    print(\"Code\")\n", "copy code indentation")
let anchor = doc.anchor(at: 3, fraction: 0.33)
let moved = ReadingDocument(markdown: "# Intro\n\ntext\n\n" + sample)
check(moved.restore(anchor) == 5, "restore paragraph after insertion")
check(ReadingDocument(markdown: "## Chapter 1\n\nother").restore(anchor) == 0, "section fallback")
check(ReadingDocument(markdown: "# Replacement").restore(anchor) == nil, "fraction fallback")
let west = "# West\n\n## Notes\n\nOld\n\nTwin\n\nNext\n\n"
let twin = ReadingDocument(markdown: west).anchor(at: 3, fraction: 0.2)
let east = west.replacingOccurrences(of: "West", with: "East")
check(ReadingDocument(markdown: east + west).restore(twin) == 8, "prefer original parent under repeated headings")
let sibling = west.replacingOccurrences(of: "Old", with: "New")
check(ReadingDocument(markdown: sibling + west).restore(twin) == 8, "use adjacent text for identical paths")
let deleted = west.replacingOccurrences(of: "Twin", with: "Changed")
check(ReadingDocument(markdown: east + deleted).restore(twin) == 6, "fall back within the original parent")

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

for path in ["https://remote/image.png", "//remote/a.jpg", "file:///tmp/img.png", "%2Ftmp/img.png", "../a.svg"] {
    check([.invalid, .remote, .unsupported].contains(ImageSource(path)), "reject \(path)")
}
check(ImageSource("图/雨%20天.PNG") == .local("图/雨 天.PNG"), "encoded image path")
check(ImageSource("../x.webp") == .local("../x.webp") && ImageSource("x.JPEG") == .local("x.JPEG"), "supported formats")
check(ImageSource("https%3A//remote/a.jpg") == .remote && ImageSource("//host/a.png") == .remote, "remote images")
check(ImageSource("https:%CC%81a.png") == .remote && ImageSource("//%CC%81host/a.png") == .remote,
      "combining marks preserve remote delimiters")
for path in ["", "a%00.png", "a%5Cb.png", "data:image/png,x", "a%XX.jpg", "/tmp/a.png",
             "%2F%CC%81a.png", "a%5C%CC%81b.png", "file:%CC%81a.png"] {
    check(ImageSource(path) == .invalid, "invalid image path")
}
check(ImageSource("a.gif") == .unsupported, "unsupported format")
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
print("\(passed) checks passed")
