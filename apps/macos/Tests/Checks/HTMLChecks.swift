import Foundation
import ReaderCore

func checkHTMLFragments() {
    for newline in ["\n", "\r\n"] {
        let div = """
        <DiV style="border: 1px solid #9ca3af; border-radius: 8px; padding: 16px; margin: 12px 0;">
          <h3>局部</h3>
          <p>标题 &amp; 说明</p>
        </DiV>
        """.replacingOccurrences(of: "\n", with: newline)
        let inline = "<SpAn style='color: #2563eb;'>蓝色🙂<mark>文字</mark></SpAn>"
        let source = ["<h1 align='center'>首页</h1>", div, "🙂" + inline + " $x$ **粗**",
                      "# 首页"].joined(separator: newline + newline)
        let doc = ReadingDocument(markdown: "\u{feff}" + source)
        let b = doc.blocks
        let outline = MarkdownOutline(doc)
        check(outline.entries.map(\.title) == ["首页", "首页"] && outline.heading(for: "首页-1")?.block == 4
              && b[0].html?.alignment == .center && b[1].presentation == .heading(3), "top-level HTML headings only")
        check(b[1].html?.source == div && b[2].html?.source == div && b[1].html?.first == true
              && b[2].html?.last == true && b[1].html?.box?.padding == 16 && b[1].html?.box?.radius == 8
              && b[1].html?.box?.borderColor == 0x9ca3af && b[2].text == "标题 & 说明", "box and exact source")
        check(b[3].html?.original(at: 3) == inline && b[3].html?.original(at: 0) == nil
              && b[3].text == "🙂蓝色🙂文字 $x$ 粗" && b[3].inlineMath.first?.range.location == 9
              && doc.matches("2563eb").isEmpty && doc.matches("文字").count == 1, "inline source and logical UTF-16")
    }
    let details = """
    <details open>
    <summary>说明</summary>

    **第一步** $x+y$

    - 第二步

    ```html
    </details>
    <img src='forbidden'>
    ```

    </details>
    """
    let doc = ReadingDocument(markdown: details + "\n\n## 下一节")
    check(doc.disclosures.count == 1 && doc.disclosures[0].open && doc.disclosures[0].summary == 0
          && doc.disclosures[0].end == 4 && doc.blocks[0].html?.source == details
          && doc.blocks[1].inlineMath.count == 1 && doc.blocks[2].list != nil
          && doc.blocks[3].language == "html" && doc.blocks[3].spans.isEmpty
          && doc.matches("第二步").count == 1 && doc.blocks.last?.kind == .heading(2), "AST split and quoted closing tags")
    let nested = ReadingDocument(markdown: "<details><summary>外</summary><details open><summary>内</summary>\n\n$$x^2$$\n\n</details></details>")
    check(nested.disclosures.map(\.summary) == [0, 1] && nested.blocks.last?.displayMath != nil,
          "display formula remains a math attachment across nested disclosures")
    // An empty inline element passes fragment validation but contributes no visible summary.
    let automatic = "<details><summary><span></span></summary><p>🙂inside</p></details>"
    let explicitTitle = "<details open><summary>详情</summary><p>after</p></details>"
    let pair = automatic + "\n\n" + explicitTitle
    let original = ReadingDocument(markdown: pair)
    let translated = ReadingDocument(markdown: pair, defaultSummary: "Details")
    check(original.blocks.map(\.text) == ["详情", "🙂inside", "详情", "after"]
          && translated.blocks.map(\.text) == ["Details", "🙂inside", "详情", "after"]
          && translated.blocks[0].html?.source == automatic && translated.blocks[2].html?.source == explicitTitle,
          "only generated summaries change, HTML source stays intact")
    check(translated.disclosures.map(\.open) == [false, true]
          && translated.disclosures.map(\.summary) == [0, 2]
          && translated.disclosures.map(\.range) == [NSRange(location: 8, length: 9), NSRange(location: 20, length: 6)]
          && translated.matches("Details").map(\.block) == [0] && translated.matches("详情").map(\.block) == [2]
          && translated.matches("inside").first?.local == NSRange(location: 2, length: 6)
          && translated.plainText(in: translated.disclosures[0].range) == "🙂inside\n"
          && translated.plainText(in: NSRange(location: 0, length: 25)) == "Details\n🙂inside\n详情\nafter",
          "translated summary keeps fold, hit and copy ranges aligned")
    let live = original.replacingDefaultSummary(with: "Details")
    check(live?.blocks.map(\.text) == translated.blocks.map(\.text)
          && live?.blocks.map(\.range) == translated.blocks.map(\.range)
          && live?.disclosures.map(\.range) == translated.disclosures.map(\.range)
          && live?.matches("Details").map(\.block) == [0] && live?.matches("详情").map(\.block) == [2]
          && live?.replacingDefaultSummary(with: "Details") == nil
          && live?.replacingDefaultSummary(with: "详情")?.blocks.map(\.range) == original.blocks.map(\.range)
          && original.blocks[0].text == "详情", "changing the generated title in place matches a fresh parse")
    let fallback = ReadingDocument(markdown: "<details><summary></summary><p>🙂</p></details>")
    check(fallback.disclosures.isEmpty && fallback.replacingDefaultSummary(with: "Details") == nil,
          "literal HTML fallback is never relabeled")
    let nestedSource = "<details><summary><span></span></summary><details open>" +
        "<summary><span></span></summary><p>🙂</p></details></details>"
    let layered = ReadingDocument(markdown: nestedSource)
    let shifted = layered.replacingDefaultSummary(with: "Details")
    let expected = ReadingDocument(markdown: nestedSource, defaultSummary: "Details")
    check(layered.disclosures.count == 2 && shifted?.disclosures.map(\.range) == expected.disclosures.map(\.range)
          && shifted?.blocks.map(\.range) == expected.blocks.map(\.range)
          && shifted?.blocks.first?.html?.source == layered.blocks.first?.html?.source,
          "nested generated titles move both fold boundaries without editing source")
    let digest: ReadingDocument.Digest = { _, text in Data(text.utf8) }
    for i in 0...1 {
        let saved = original.anchor(at: i, fraction: 0).position(digest: digest)
        check(translated.anchor(at: i, fraction: 0).position(digest: digest) == saved
              && translated.restore(saved, digest: digest) == .block(i), "stable summary and neighbor positions \(i)")
    }
    let bad = "<div>未闭合\n\n## 后续"
    let kept = ReadingDocument(markdown: bad)
    check(kept.blocks.map(\.text) == ["<div>未闭合", "后续"] && kept.blocks.last?.kind == .heading(2),
          "unmatched opening never consumes later blocks")
    let pre = ReadingDocument(markdown: "<pre><code>  a\n    <img src='x'> &amp; b\n</code></pre>")
    check(pre.blocks[0].kind == .code && pre.blocks[0].text == "  a\n    <img src='x'> & b\n"
          && pre.blocks[0].spans.isEmpty, "pre never activates code examples")
    for literal in ["`<img src='sample.png'>`", "\\<img src='sample.png'>"] {
        let mixed = ReadingDocument(markdown: "前 <b>\(literal)</b> <CODE>![示例](x.png)</CODE> 后")
        let visible = literal.first == "`" ? "<img src='sample.png'>" : "<img src=‘sample.png’>"
        check(mixed.blocks[0].text == "前 \(visible) ![示例](x.png) 后"
              && mixed.blocks[0].html?.original(at: 2) == "<b>\(literal)</b> <CODE>![示例](x.png)</CODE>"
              && !mixed.blocks[0].spans.contains { if case .image = $0.1 { return true }; return false },
              "adjacent HTML code keeps Markdown examples inert")
    }
    let mixed = ReadingDocument(markdown: "前 <span>**粗体** $x$ <code>**源码**</code></span> 后")
    check(mixed.blocks[0].text == "前 粗体 $x$ **源码** 后" && mixed.blocks[0].inlineMath.count == 1
          && mixed.blocks[0].spans.count == 2, "only the code element is literal")
    let table = ReadingDocument(markdown: """
    <table><thead><tr><th>A</th><th align=right>B</th></tr></thead>
    <tbody><tr><td><a href="#首页"><img alt="🙂" src="a.png"></a></td><td><b>末列</b></td></tr></tbody>
    <tfoot><tr><td>结束</td><td>42</td></tr></tfoot></table>
    """)
    let block = table.blocks[0]
    let colored = ReadingDocument(markdown: """
    <table><tr><th style="background-color:#fee">首</th><th>列</th></tr>
    <tr><td style="background-color:teal"></td><td style="background-color:#e0f2fe">🙂尾</td></tr></table>
    """).blocks[0]
    let fills = colored.html?.cellBackgrounds
    check(fills?[0]?.first?.color == 0xffeeee && fills?[1]?.first?.range.length == 0
          && fills?[1]?.last?.color == 0xe0f2fe && fills?[1]?.last?.range == NSRange(location: 5, length: 3),
          "table backgrounds retain empty columns and UTF-16 ranges")
    check(block.kind == .table && block.alignments == [.left, .right] && block.html?.cells[1][1] == .right
          && block.spans.count == 5 && table.matches("末列").first?.local.location == 6
          && table.plainText(in: block.range) == "A\tB\n🙂\t末列\n结束\t42", "HTML table hit, cells, image link and copy")
    let rawBreak = "<table><tr><td><i>line<br>more</i></td></tr></table>"
    let explicit = ReadingDocument(markdown: rawBreak)
    let cell = explicit.blocks[0]
    check(explicit.blocks.count == 1 && cell.kind == .table && cell.text == "line\u{2028}more"
          && cell.html?.original(at: 6) == rawBreak && cell.html?.cells == [[.left]]
          && cell.spans.count == 1 && cell.spans[0].0 == NSRange(location: 0, length: 9)
          && explicit.matches("more").first?.local == NSRange(location: 5, length: 4)
          && explicit.plainText(in: cell.range) == cell.text, "styled br stays inside one HTML cell")
    for raw in ["| A<br>B | C |\n| --- | --- |\n| 🙂<br/>x | y |",
                "<table><tr><th>A<br>B</th><th>C</th></tr><tr><td>🙂<br/>x</td><td>y</td></tr></table>"] {
        let doc = ReadingDocument(markdown: raw)
        let table = doc.blocks[0]
        check(doc.blocks.count == 1 && table.kind == .table && table.alignments.count == 2
              && doc.plainText(in: table.range) == "A\u{2028}B\tC\n🙂\u{2028}x\ty"
              && doc.matches("x").first?.local == NSRange(location: 9, length: 1),
              "Markdown and HTML explicit lines preserve columns, rows and UTF-16")
    }
    let unknown = ReadingDocument(markdown: "前 <x-note>可读 &amp; &lt;img&gt;</x-note> 后")
    check(unknown.blocks[0].text == "前 可读 & <img> 后" && unknown.blocks[0].spans.isEmpty
          && unknown.blocks[0].html?.original(at: 2) == "<x-note>可读 &amp; &lt;img&gt;</x-note>", "unknown inert text")
    let image = "<img src='https://example.invalid/private'>"
    let rejected = [
        "<div>" + image + "<script>1</script></div>",
        "<object>\n\n![不加载](test.png)\n\n</object>",
        "<details onclick='bad()'><summary>标题</summary>\n\n[不跳转](a.md)\n\n</details>",
        "<video>![hidden](private.png)</video>",
        "<table><tr><td><i>line<br onclick='bad()'>more</i></td></tr></table>",
        "<table><tr><td><code>a\tb</code></td></tr></table>",
        "<table><tr><td><code>a\nb</code></td></tr></table>",
        "<iframe>" + image + "</iframe>", "<form><button>go</button></form>",
        "<div><b>" + image + "</div></b>", "<svg>" + image + "</svg>",
        "<a href='java&#x73;cript:bad()'>" + image + "</a>",
        "<span style='background-color:url(https://example.invalid)'>" + image + "</span>",
        "<div style='@import url(https://example.invalid)'>" + image + "</div>",
        "<div style='padding:-1px'>" + image + "</div>", "<div style='margin:9000px'>" + image + "</div>",
        "<div style='color:#fff;color:red'>" + image + "</div>",
        "<div><img src='ok'><img src='bad' oNeRrOr='x'></div>",
        "<table><tr><td rowspan=2>" + image + "</td></tr></table>",
        "<table><tr><td colspan=2>数据</td></tr></table>",
        "<table><tr><td><table><tr><td>" + image + "</td></tr></table></td></tr></table>",
        "<table><tr>" + String(repeating: "<td>1</td>", count: 65) + "</tr></table>",
        String(repeating: "<div>", count: 33) + image + String(repeating: "</div>", count: 33),
        "<div>" + String(repeating: "<br>", count: 4097) + image + "</div>",
        "<div>" + image + String(repeating: "a", count: 262144) + "</div>"
    ]
    for (i, raw) in rejected.enumerated() {
        let doc = ReadingDocument(markdown: raw)
        check(doc.blocks.count == 1 && doc.blocks[0].text == raw && doc.blocks[0].spans.isEmpty
              && doc.blocks[0].html == nil && doc.disclosures.isEmpty, "all-or-nothing HTML fallback \(i)")
    }
}
