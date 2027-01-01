import AppKit
import ReaderCore

setbuf(stdout, nil)

func check(_ condition: @autoclosure () -> Bool, _ message: @autoclosure () -> String = "",
           line: Int = #line) {
    guard condition() else {
        print("FAIL PreviewChecks line", line, message())
        exit(1)
    }
}

let root = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
let sample = """
# 海岸手记 · Field notes

清晨 **六点**，潮水退去。[路线](guide.md) 与 `weather.txt` 只显示文字。

- 海边步道 · East Bay
- [x] 记录潮位

> 风从海上来，云层逐渐变薄。

## 观测记录

| 地点 | 风速 | 能见度 |
| :--- | ---: | :---: |
| 灯塔 | 3 m/s | 12 km |
| Harbour | 5 m/s | 8 km |

```swift
let dawn = "05:48"
print(dawn)
```

![远景](https://example.invalid/image.png) · ![近景](../photo.jpg) · $a+b$
"""
@discardableResult
func fixture(_ name: String, _ text: String) throws -> URL {
    let url = root.appendingPathComponent(name)
    try Data(text.utf8).write(to: url)
    return url
}
func render(_ url: URL) throws -> MarkdownPreview {
    try MarkdownPreview.read(url, task: Operation())
}
func refuse(_ url: URL) {
    do { _ = try render(url); fatalError("unexpected preview") }
    catch { print("blocked", url.lastPathComponent) }
}
let md = try fixture("中文 空格.md", "\u{feff}" + sample)
let second = try fixture("another.MARKDOWN", "# Another\n\n" + String(repeating: "Second paragraph.\n\n", count: 120))
let front = try render(md)
do {
    func listSpacing(_ blanks: Int) throws -> CGFloat {
        let markdown = "1. one\n2. two\n" + String(repeating: "\n", count: blanks) + "Next"
        let page = try render(fixture("spacing.md", markdown))
        let range = (page.source.string as NSString).range(of: "two")
        let style = page.source.attribute(.paragraphStyle, at: range.location, effectiveRange: nil) as! NSParagraphStyle
        return style.paragraphSpacing
    }
    let ordinary = try listSpacing(1)
    let spaced = try listSpacing(7)
    check(abs(ordinary - 13.6) < 0.01 && abs(spaced - ordinary - 6 * 28.9) < 0.01,
          "extra blank lines after a list must use the reader's line height")
}
let first = front.source
let text = first.string as NSString
for value in ["海岸手记", "Field notes", "六点", "路线", "weather.txt", "•", "☑", "风从海上来", "$a+b$"] {
    check(text.contains(value), "missing \(value)")
}
for token in ["# ", "**", "guide.md", "example.invalid", "photo.jpg"] {
    check(!text.contains(token), "unexpected \(token)")
}
first.enumerateAttributes(in: NSRange(location: 0, length: first.length)) { attributes, _, _ in
    check(attributes[.link] == nil)
    if let item = attributes[.attachment] { check(item is BlockAttachment || item is NSTextAttachment) }
}
func attribute<T>(_ key: NSAttributedString.Key, _ value: String) -> T {
    first.attribute(key, at: text.range(of: value).location, effectiveRange: nil) as! T
}
let heading: NSFont = attribute(.font, "海岸手记")
let quote: NSParagraphStyle = attribute(.paragraphStyle, "风从海上来")
check(heading.pointSize == 30 && quote.headIndent == 19 && quote.minimumLineHeight == 28.9)
let tableBlock = front.model.blocks.first { $0.kind == .table }!
let table = front.block(at: tableBlock.range.location)!
table.metrics.fitTable(tableBlock, images: table.images, width: 726, mounted: true)
let cells = table.metrics.table!
check(cells.rows.count == 3 && cells.rows[0].count == 3 && cells.rows[1][1].alignment == .right &&
             cells.rows[1][2].alignment == .center && cells.rows[2][0].alignment == .left)
for word in ["灯塔", "3 m/s", "Harbour"] { check(cells.text.string.contains(word)) }
let code = front.model.blocks.first { $0.language == "swift" }!
let listing = front.block(at: code.range.location)!.metrics.code(code.text)
check((listing.attribute(.font, at: 0, effectiveRange: nil) as! NSFont).isFixedPitch &&
             listing.string == "let dawn = \"05:48\"\nprint(dawn)\n")
check(Set(front.pictures.values.map(\.alt)) == ["近景", "远景"])
check(front.pictures.values.first { $0.alt == "远景" }?.failure == .disabled)
check(front.web == nil)
// Parse the real URL forms without mounting this document in a controller.
// The layout test below substitutes local pixels at the same source offsets.
let webSources = ["http://127.0.0.1/body", "//127.0.0.1/inline", "https://127.0.0.1/cell"]
let webText = """
![正文](\(webSources[0]))

<details>
<summary>插图</summary>
<img src="\(webSources[1])" width="120" alt="折叠图">
</details>

| 图片 | 编号 |
| --- | --- |
| ![单元格](\(webSources[2])) | 1 |
"""
let webPage = try render(fixture("web.md", webText))
let webOrder = try webPage.style.render(webPage.model, task: Operation()).remoteOrder
check(webPage.web != nil && webPage.work.isEmpty)
check(webOrder.map { $0.0 } == ["https://127.0.0.1/body", "https://127.0.0.1/inline", webSources[2]])
let webTargets = webOrder.map { $0.1 }
check(webTargets[0].cell == nil && webPage.pictures[webTargets[0].offset]?.alt == "正文")
check(webTargets[1].cell == nil && webTargets[1].width == 120 &&
      webPage.pictures[webTargets[1].offset]?.alt == "折叠图")
check(webTargets[2].cell != nil && webPage.block(at: webTargets[2].offset)?.images[webTargets[2].cell!]?.alt == "单元格")
let other = try render(second)
check(other.source.string.hasPrefix("Another") && !other.source.string.contains("海岸手记"))
check(front.hasLines && front.hasBackgrounds && !other.hasLines && !other.hasBackgrounds)
let taskPage = try render(fixture("tasks.md", "- [ ] 出航\n- [x] 靠岸\n  - 日志\n\n~~~swift\nlet value = 1\n~~~"))
check(!taskPage.hasLines && !taskPage.hasBackgrounds)
for (i, span) in ["`date`", "<kbd>Shift</kbd>", "<mark>黄</mark>",
                  "<span style=\"background-color: #113355\">颜色</span>",
                  "<div style=\"border: 1px solid #113355; padding: 4px\">内容</div>"].enumerated() {
    let page = try render(fixture("decoration\(i).md", span))
    check(page.hasBackgrounds, "missing background for \(span)")
}
let complex = try render(fixture("complex.md", "~~~mermaid\ngraph TD\nA-->B\n~~~\n\n<script>noop()</script>"))
check(complex.source.string.contains("noop()") && !complex.source.string.contains("graph TD"))
let empty = try render(fixture("empty.md", ""))
check(empty.source.length > 0)
let capped = try render(fixture("large.md", String(repeating: "中文", count: 180000)))
check(capped.source.length == 360001 && !capped.source.string.contains("�"))
let long = try render(fixture("long.md", String(repeating: "# Text\n", count: 5000)))
check(long.source.string.hasSuffix("Text\n") && !long.source.string.contains("# Text"))
check(long.source.string.split(separator: "\n").filter { $0 == "Text" }.count == 5000)
let lastFont = long.source.attribute(.font, at: long.source.length - 3, effectiveRange: nil) as! NSFont
check(lastFont.pointSize == 30)
let singleBlock = try render(fixture("single.md", "~~~\n" + String(repeating: "line\n", count: 5000) + "# Text\n"))
check(singleBlock.model.blocks.last!.text.hasSuffix("# Text\n"))
let complete = "# 保留标题\n\n~~~swift\nprint(42)\n~~~\n\n| X | Y |\n| --- | --- |\n| 1 | 2 |\n\n"
let count = MarkdownPreview.lineLimit + 1
for (index, tail) in [
    "~~~text\n" + String(repeating: "未完行\n\n", count: count / 2),
    "| 未完表 | 第二列 |\n| --- | --- |\n" + String(repeating: "| 1 | 2 |\n", count: count),
    "未完段" + String(repeating: "🙂中文", count: MarkdownPreview.byteLimit / 10 + 2),
    "~~~text\r\n" + String(repeating: "未完 CRLF\r\n", count: count),
    "$$\n" + String(repeating: "未完 a+b\n", count: count)
].enumerated() {
    let prefix = try render(fixture("partial\(index).md", complete + tail))
    check(prefix.source.string.contains("仅预览开头") && prefix.source.string.contains("保留标题"))
    check(prefix.model.blocks.contains { $0.text.contains("print(42)") } &&
                 prefix.model.blocks.contains { $0.text.contains("X\tY\n1\t2") })
    check(!prefix.source.string.contains("未完") && !prefix.source.string.contains("�") && prefix.source.length < 200)
}
let giant = try render(fixture("giant.md", "~~~\n" + String(repeating: "🙂\n", count: count)))
check(giant.source.string.hasPrefix("首段过长") && !giant.source.string.contains("�"))
let dense = try render(fixture("dense.md", complete + String(repeating: "![图](a.png)", count: 2050)))
check(dense.source.string.contains("仅预览开头") && dense.source.string.contains("保留标题") && dense.pictures.isEmpty)
check(!long.measureAhead && !singleBlock.measureAhead && !dense.measureAhead)
let largeGrid = try render(fixture("large-grid.md", "| A | B |\n| - | - |\n" +
    String(repeating: "| A | B |\n", count: 72)))
check(!largeGrid.measureAhead, "a dense grid is not a cheap one-character block")
print("PASS long headings, complete UTF-8, fence, table, formula and attachment boundaries")

// Custom tide chart. The extension is allowed to read this sibling only
// when the current sandbox already grants access.
let chart = root.appendingPathComponent("潮位 图.png")
let canvas = CGContext(data: nil, width: 1240, height: 320, bitsPerComponent: 8, bytesPerRow: 0,
                       space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
canvas.setFillColor(red: 0.90, green: 0.95, blue: 0.97, alpha: 1)
canvas.fill(CGRect(x: 0, y: 0, width: 1240, height: 320))
for (i, color) in [(0, CGColor(red: 0.38, green: 0.70, blue: 0.75, alpha: 1)),
                   (1, CGColor(red: 0.09, green: 0.32, blue: 0.45, alpha: 1))] {
    canvas.move(to: .zero)
    for x in 0...1240 {
        let y = 155 - Double(i) * 64 + 65 * sin(Double(x) / 117 + Double(i))
        canvas.addLine(to: CGPoint(x: Double(x), y: y))
    }
    canvas.addLine(to: CGPoint(x: 1240, y: 0))
    canvas.setFillColor(color)
    canvas.fillPath()
}
let png = NSBitmapImageRep(cgImage: canvas.makeImage()!).representation(using: .png, properties: [:])!
try png.write(to: chart)
let lead = "# 海岸手记 · Field notes\n\n清晨 **六点**，潮水退去。沿着步道向东，能看到两座灯塔。\n\n"
let illustrated = lead + "![潮位变化](潮位%20图.png)\n\n## 观测记录" + sample.components(separatedBy: "## 观测记录")[1]
let preview = try fixture("观测手册.markdown", illustrated + "\n\n" + String(repeating: "沿岸记录 · Coastal observations.\n\n", count: 5600))
let began = Date()
let previewPage = try render(preview)
let previewText = previewPage.source
let position = (previewText.string as NSString).range(of: "\u{fffc}").location
check(position != NSNotFound && !previewText.string.contains("潮位%20图.png"))
check(previewPage.pictures[position]?.loading == true && previewPage.finished.isEmpty)
print("PASS lazy full document", previewText.length, "UTF-16 units", Date().timeIntervalSince(began), "seconds")
do {
    let picture = "![coast](chart.png)\n\n"
    let sizing = try render(fixture("sizing.md", "Start\n\n" + String(repeating: picture, count: 12) +
        String(repeating: "~~~mermaid\nflowchart TD\nA-->B\n~~~\n\n", count: 4) +
        String(repeating: "$$\nx^2\n$$\n\n", count: 6) +
        "| Place |\n| - |\n| ![bay](chart.png) |\n"))
    var hidden = MathProjection()
    hidden.fold([NSRange(location: sizing.work[0].offset, length: 1)])
    var headers = 0, charts = 0, equations = 0
    while let (job, index) = sizing.nextJob(in: 0..<1, map: hidden, lookAhead: false) {
        check(!hidden.isHidden(job.offset))
        switch job.kind {
        case .dimensions: headers += 1; check(index == nil)
        case .diagram: charts += 1; check(index != nil)
        case .formula: equations += 1; check(index != nil)
        default: fatalError("unexpected early render")
        }
    }
    check(headers == 7 && charts == 2 && equations == 4 && sizing.finished.isEmpty)
    check(previewPage.nextJob(in: 0..<1, map: MathProjection(), lookAhead: false) == nil)
    let ahead = try render(fixture("ahead.md", "Start\n\n" + String(repeating: picture, count: 6)))
    var map = MathProjection()
    let top = 0..<ahead.work[0].offset
    check(ahead.next(in: top, map: map) == nil, "stationary first screen stays lazy")
    check(ahead.next(in: top, map: map, lookAhead: true) == 0)
    map.fold([NSRange(location: ahead.work[0].offset, length: 1)])
    check(ahead.next(in: top, map: map, lookAhead: true) == 1, "never prepare folded content")
    ahead.finished = IndexSet(0..<3)
    check(ahead.next(in: top, map: map, lookAhead: true) == nil, "completion must not advance the window")
    let target = ahead.work[4].offset
    check(ahead.next(in: target..<(target + 1), map: map, lookAhead: true) == 4, "visible job wins after a jump")
    for body in [String(repeating: "P\n\n", count: 25) + picture, String(repeating: "x", count: 2048) + "\n\n" + picture,
                 "| Place |\n| - |\n| ![coast](chart.png) |\n\n"] {
        let page = try render(fixture("outside.md", "Start\n\n" + body))
        check(page.work.count == 1 && page.next(in: 0..<5, map: MathProjection(), lookAhead: true) == nil,
              "read-ahead must stay local and exclude table cells")
    }
}
let imageAlias = root.appendingPathComponent("alias.png")
try FileManager.default.createSymbolicLink(at: imageAlias, withDestinationURL: chart)
try png.write(to: root.appendingPathComponent("chart.png"))
try Data(repeating: 0, count: 20 * 1024 * 1024 + 1).write(to: root.appendingPathComponent("large.png"))
let images = PreviewImages(md, task: Operation())
do {
    let downloaded = try images.downloaded(png, scale: 2)
    check(downloaded.pixels.width == 1240 && downloaded.pixels.height == 320)
    check(downloaded.original.size.width == 750 && downloaded.rounded == nil)
    do { _ = try images.downloaded(Data("not an image".utf8), scale: 2); fatalError("decoded non-image data") }
    catch ImageFailure.decode {}
    do {
        _ = try images.downloaded(Data(count: PreviewWebImages.singleLimit + 1), scale: 2)
        fatalError("accepted oversized remote image")
    } catch ImageFailure.limit {}
    print("PASS remote image targets, bounded decoding and invalid responses")
}
try Data("This is a text file, not a picture".utf8).write(to: root.appendingPathComponent("false.png"))
do { _ = try images.picture(.local("false.png")); fatalError("accepted text as image") }
catch ImageFailure.unsupported {}
try png.write(to: root.appendingPathComponent("no-extension"))
let sniffed = try images.picture(.local("no-extension"))
check(sniffed.original.size.width == 750)
let pipeImage = root.appendingPathComponent("pipe.png")
check(mkfifo(pipeImage.path, 0o600) == 0)
for path in ["alias.png", "../chart.png", "missing.png", "large.png", "https://example.invalid/chart.png", "pipe.png",
             "file://" + root.path + "/chart.png", root.path + "/chart.png", "%2e%2e/chart.png", "../a/../chart.png",
             "../../outside/secret.png", ".//chart.png", "sub/../chart.png", "%2Fchart.png", "bad%00png", "a%0Ab"] {
    do { _ = try images.picture(ImageSource(path)); fatalError("unexpected \(path)") }
    catch let reason as ImageFailure {
        if case .local(let relative) = ImageSource(path) {
            check((try? images.dimensions(relative)) == nil, "header accepted an unsafe or missing path")
        }
        check(!reason.message.isEmpty && !reason.message.hasPrefix("preview."))
        if path == "missing.png" { check(reason == .missing) }
        if path == "large.png" { check(reason == .limit) }
        if path.hasPrefix("https") { check(reason == .disabled) }
        let alt = Illustration(.failure(reason), alt: "替代说明", options: ImageOptions())
        check(alt.label.contains("替代说明") && alt.label.contains(reason.message))
    }
}
let nested = root.appendingPathComponent("图件 区/层")
let docs = root.appendingPathComponent("docs")
for target in [nested, docs] { try FileManager.default.createDirectory(at: target, withIntermediateDirectories: true) }
try png.write(to: nested.appendingPathComponent("潮位 图.png"))
try png.write(to: docs.appendingPathComponent("%20.png"))
let sibling = PreviewImages(docs.appendingPathComponent("report.md"), task: Operation())
let headerSize = try sibling.dimensions("../图件 区/层/潮位 图.png")
let decoded = try sibling.picture(ImageSource("../图件%20区/层/%E6%BD%AE%E4%BD%8D%20图.png"))
check(headerSize == decoded.original.size)
check(decoded.rounded == nil, "preview must not cache a second bitmap for rounded corners")
let small = Illustration(.success(decoded), alt: "潮位变化", options: ImageOptions(width: 90))
let big = Illustration(.success(try sibling.picture(ImageSource("%2e%2e/图件 区/层/潮位 图.png"))),
                       alt: "潮位变化", options: ImageOptions(width: 420))
check(small.attachment.bounds.width == 90 && abs(big.attachment.bounds.width - 420) <= CGFloat(420).ulp &&
             abs(big.attachment.bounds.height - 420 * 320 / 1240.0) < 0.01 &&
             big.attachment.image?.accessibilityDescription == "潮位变化")
check(decoded.original.cgImage(forProposedRect: nil, context: nil, hints: nil)?.width == 1240)
let once = try sibling.picture(ImageSource("%2520.png"))
check(once.original.size.width == 750)
try FileManager.default.createSymbolicLink(at: root.appendingPathComponent("redirect"), withDestinationURL: nested)
check((try? sibling.picture(ImageSource("../redirect/潮位 图.png"))) == nil)
let target = root.appendingPathComponent("replace.png")
try png.write(to: target)
let (info, open) = try LocalFile.readOnly(target.path)
try FileManager.default.removeItem(at: target)
try FileManager.default.createSymbolicLink(at: target, withDestinationURL: chart)
check(!PreviewImages.unchanged(target.path, info) && (try? images.picture(.local("replace.png"))) == nil)
try open.close()
let bitmap = NSBitmapImageRep(cgImage: canvas.makeImage()!)
for (type, ext) in [(NSBitmapImageRep.FileType.jpeg, "jpg"), (.gif, "gif")] {
    try bitmap.representation(using: type, properties: [:])!.write(to: root.appendingPathComponent("raster." + ext))
    let value = try images.picture(.local("raster." + ext))
    check(value.original.size.width == 750)
}
try Data(base64Encoded: "UklGRhwAAABXRUJQVlA4TA8AAAAvAAAAAAcQ/Y/+ByKi/wEA")!.write(to: root.appendingPathComponent("tiny.webp"))
let web = try images.picture(.local("tiny.webp"))
check(web.original.size == NSSize(width: 1, height: 1))
// Verify the actual decoder output, not just the presence of an attachment.
func swatch(_ color: CGColor) -> CGImage {
    let renderer = CGContext(data: nil, width: 2400, height: 120, bitsPerComponent: 8, bytesPerRow: 0,
                             space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    renderer.clear(CGRect(x: 0, y: 0, width: 2400, height: 120))
    renderer.setFillColor(color)
    renderer.fill(CGRect(x: 40, y: 0, width: 2360, height: 120))
    return renderer.makeImage()!
}
let translucent = NSBitmapImageRep(cgImage: swatch(CGColor(red: 0, green: 1, blue: 0, alpha: 0.5)))
try translucent.representation(using: .png, properties: [:])!.write(to: root.appendingPathComponent("tint.png"))
for (scale, pixels) in [(1, 750), (2, 1500), (3, 1800)] {
    let cache = PreviewImages(md, task: Operation())
    let tint = try cache.picture(.local("tint.png"), scale: CGFloat(scale))
    let again = try cache.picture(.local("./tint.png"), scale: CGFloat(scale))
    check(tint.original === again.original)
    let raster = NSBitmapImageRep(cgImage: tint.original.cgImage(forProposedRect: nil, context: nil, hints: nil)!)
    check(raster.pixelsWide == pixels && raster.colorAt(x: 2, y: 10)!.alphaComponent == 0)
    let green = raster.colorAt(x: 80, y: 10)!.usingColorSpace(.deviceRGB)!
    check(abs(green.alphaComponent - 0.5) < 0.02 && green.greenComponent > 0.9 && green.redComponent < 0.1)
}
let animated = NSMutableData()
let gif = CGImageDestinationCreateWithData(animated, "com.compuserve.gif" as CFString, 2, nil)!
for color in [CGColor(red: 1, green: 0, blue: 0, alpha: 1), CGColor(red: 0, green: 0, blue: 1, alpha: 1)] {
    CGImageDestinationAddImage(gif, swatch(color), nil)
}
check(CGImageDestinationFinalize(gif))
try animated.write(to: root.appendingPathComponent("two.gif"))
let frame = try images.picture(.local("two.gif")).original
let still = NSBitmapImageRep(cgImage: frame.cgImage(forProposedRect: nil, context: nil, hints: nil)!)
let red = still.colorAt(x: 80, y: 10)!.usingColorSpace(.deviceRGB)!
check(red.redComponent > 0.9 && red.blueComponent < 0.1)
print("PASS transparency, original color, scale-dependent detail, shared image and static first GIF frame")

let many = try render(fixture("many.md", (0..<10).map { i in
    try png.write(to: root.appendingPathComponent("chart\(i).png"))
    return "![图\(i)](chart\(i).png)"
}.joined(separator: "\n\n")))
let repeated = try render(fixture("repeat.md", String(repeating: "![重复](chart.png)\n\n", count: 20)))
for page in [many, repeated] {
    check(page.work.count == (page === many ? 10 : 20))
    for job in page.work {
        guard case .picture(.success(let value)) = page.resources.prepare(job, scale: 2, dark: false, contrast: false)
        else { fatalError("missing image") }
        check(value.original.size.width == 750)
    }
}
print("PASS sibling directories, encoded names, replacement, special files, 4 raster types, reuse and image limits")
refuse(try fixture("not.pdf", sample))
refuse(try fixture("binary.md", "hello\0world"))
let invalid = root.appendingPathComponent("invalid.md")
try Data([0xff, 0x80]).write(to: invalid)
refuse(invalid)
refuse(URL(string: "https://example.invalid/test.md")!)
let alias = root.appendingPathComponent("alias.md")
try FileManager.default.createSymbolicLink(at: alias, withDestinationURL: md)
refuse(alias)
let pipe = root.appendingPathComponent("pipe.md")
check(mkfifo(pipe.path, 0o600) == 0)
refuse(pipe)
let cancelled = Operation()
cancelled.cancel()
do { _ = try MarkdownPreview.read(md, task: cancelled); fatalError("cancelled preview") }
catch is CancellationError {}
print("PASS native Markdown, inert links, source, alt text, input bounds, local files and cancellation")

func prepared(_ page: MarkdownPreview, _ job: PreviewJob) -> PreviewJob.Output {
    page.resources.prepare(job, scale: 2, dark: false, contrast: false)
}
let diagramPage = try render(root.appendingPathComponent("Mermaid 综合测试.md"))
let diagrams = diagramPage.work.filter { if case .diagram = $0.kind { return true }; return false }
check(diagrams.count == 23)
for (i, job) in diagrams.enumerated() {
    guard case .diagram(let diagram) = prepared(diagramPage, job) else { fatalError("diagram \(i) failed") }
    check(diagram.size.width > 40 && diagram.size.height > 20)
    for dark in [false, true] {
        check(diagram.image(dark: dark, contrast: false)?.representations.isEmpty == false)
    }
}
for input in ["flowchart TD\nX{bad -->[", "flowchart LR\nA-->B\nclick A \"https://example.invalid/\"", String(repeating: "a", count: 16385)] {
    guard case .failed = prepared(complex, PreviewJob(offset: 0, kind: .diagram(input))) else { fatalError("unsafe diagram") }
}
guard case .diagram = prepared(complex, complex.work[0]) else { fatalError("diagram recovery") }
check(DiagramSVG("<svg><script>alert(1)</script></svg>") == nil)
print("PASS signed service · Mermaid 23 cases, 11 families, palettes, refusal and recovery")
let formulas = try render(root.appendingPathComponent("数学公式综合测试.md"))
var success = 0, rejected = 0
for job in formulas.work {
    guard case let .formula(run) = job.kind else { continue }
    let tex = run.request.tex
    check(!tex.contains("not_math") && !tex.contains("价格") && !tex.contains("5 和"))
    let bad = ["\\input", "\\unknown", "\\frac{x}", "\\sqrt{a"].contains { tex.trimmingCharacters(in: .whitespacesAndNewlines).hasPrefix($0) }
    if case .formula(let value) = prepared(formulas, job) {
        check(!bad && value.bounds(17).width > 0 && value.bounds(17).height > 0)
        success += 1
    } else {
        check(bad, "valid math rejected \(tex)")
        rejected += 1
    }
}
check(success > 22 && rejected == 4)
print("PASS signed service · math", success, "rendered", rejected, "safe fallbacks")
let pathological = String(repeating: String(repeating: "x", count: 500) + "\n", count: 30)
let watchdog = Date()
let guarded = try PreviewWorker(kind: .syntax).request(["typescript", pathological])
check(guarded == Data("[]".utf8))
let recovery = try PreviewWorker(kind: .syntax).request(["swift", "let n = 1"])
check(!SyntaxInput("swift", "let n = 1")!.runs(recovery).isEmpty && Date().timeIntervalSince(watchdog) < 3.5)
let languages = try JSONDecoder().decode([[String]].self, from: Data(contentsOf: root.appendingPathComponent("syntax.json")))
check(languages.count == 30)
var aliases = 0
for item in languages {
    var first: [[Int]]?
    for alias in item[0].split(separator: " ") {
        let input = SyntaxInput(alias.uppercased(), item[1])!
        guard case .syntax(let runs) = prepared(front, PreviewJob(offset: 0, kind: .syntax(input))) else { fatalError("syntax failure") }
        let values = runs.map { [$0.range.location, $0.range.length, $0.kind.rawValue] }
        if first == nil { first = values }
        check(!values.isEmpty && values == first, "alias \(alias)")
        aliases += 1
    }
}
check(SyntaxInput("unknown", "echo 1") == nil && SyntaxInput("js", String(repeating: "a", count: 513)) == nil)
print("PASS signed service ·", languages.count, "language groups,", aliases, "spellings")
for name in ["HTML 综合测试.md", "表格综合测试.md"] {
    let page = try render(root.appendingPathComponent(name))
    let tables = page.model.blocks.filter { $0.kind == .table }
    check(!tables.isEmpty)
    for table in tables {
        let item = page.block(at: table.range.location)!
        item.metrics.fitTable(table, images: item.images, width: 310, mounted: true)
        let grid = item.metrics.table!
        check(grid.edges.last! >= 309 && grid.rows.allSatisfy { !$0.isEmpty } && !grid.rowBottoms.isEmpty)
        grid.text.enumerateAttribute(.link, in: NSRange(location: 0, length: grid.text.length)) { link, _, _ in check(link == nil) }
    }
    print("PASS", name, tables.count, "rich tables")
}

if CommandLine.arguments.contains("--idle") {
    // The other calls used short-lived connections. An outstanding client
    // must keep its renderer even after their retirement deadline.
    let client = NSXPCConnection(serviceName: PreviewOperation.service)
    client.remoteObjectInterface = NSXPCInterface(with: PreviewRendering.self)
    client.resume()
    let signal = DispatchSemaphore(value: 0)
    let remote = client.remoteObjectProxyWithErrorHandler { _ in fatalError("lost active client") } as! PreviewRendering
    remote.ready { signal.signal() }
    check(signal.wait(timeout: .now() + 3) == .success)
    let pid = client.processIdentifier
    check(pid > 0)
    Thread.sleep(forTimeInterval: 12.5)
    remote.ready { signal.signal() }
    check(signal.wait(timeout: .now() + 3) == .success && client.processIdentifier == pid)
    client.invalidate()
    let limit = DispatchTime.now() + 16
    while kill(pid, 0) == 0 && DispatchTime.now() < limit { Thread.sleep(forTimeInterval: 0.1) }
    check(kill(pid, 0) != 0 && errno == ESRCH, "idle renderer did not exit")
    let start = Date()
    let runs = try PreviewWorker(kind: .syntax).request(["swift", "let n = 1"])
    check(runs == recovery && Date().timeIntervalSince(start) < 3.5)
    print("PASS renderer kept an active connection, retired at idle and relaunched with identical output")
}

if CommandLine.arguments.count > 2 && CommandLine.arguments[2] != "--idle" {
    let output = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
    _ = NSApplication.shared
    let controller = PreviewController()
    let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 780, height: 720),
                          styleMask: [.borderless], backing: .buffered, defer: false)
    let scroll = controller.view as! NSScrollView
    window.contentView!.addSubview(scroll)
    window.orderBack(nil)
    let view = scroll.documentView as! ReadingText
    check(!view.isEditable && !view.isAutomaticLinkDetectionEnabled && !view.isAutomaticDataDetectionEnabled)
    func waitFor(_ complete: @autoclosure () -> Bool) {
        let deadline = Date().addingTimeInterval(6)
        while !complete() && Date() < deadline { RunLoop.current.run(until: Date().addingTimeInterval(0.01)) }
        check(complete(), "timed out")
    }
    // A numeric loopback address must fail before DNS or any connection.
    // Cancel before the first handshake callback and keep the owner alive.
    do {
        let blocked = "https://127.0.0.1/blocked"
        let cancelled = PreviewDownload()
        cancelled.start(blocked, limit: 1024, allowed: { true }) { _ in
            fatalError("cancelled request delivered a reply")
        }
        cancelled.cancel()
        for (allowed, expected) in [(true, ImageFailure.remote), (false, .disabled)] {
            let download = PreviewDownload()
            var failure: ImageFailure?
            download.start(blocked, limit: 1024, allowed: { allowed }) { result in
                guard case .failure(let reason) = result else { fatalError("loopback request succeeded") }
                check(failure == nil)
                failure = reason
            }
            withExtendedLifetime(download) { waitFor(failure != nil) }
            check(failure == expected)
        }
        withExtendedLifetime(cancelled) {}
        print("PASS signed download service, blocked endpoint, disabled policy and cancellation")
    }
    func settle() {
        window.contentView?.layoutSubtreeIfNeeded()
        view.textLayoutManager?.textViewportLayoutController.layoutViewport()
        controller.schedule()
        func ready() -> Bool {
            guard let page = controller.page, let range = view.sync() else { return false }
            return page.next(in: range, map: view.mathMap) == nil
        }
        waitFor(ready())
        window.contentView?.layoutSubtreeIfNeeded()
        window.displayIfNeeded()
        check(ready())
        for surface in view.mounted.values {
            surface.layoutSubtreeIfNeeded()
            check(surface.frame.intersects(view.visibleRect.insetBy(dx: 0, dy: -80)) && !surface.subviews.isEmpty)
        }
    }
    var callbacks = [String]()
    controller.preparePreviewOfFile(at: preview) { error in
        check((error as? CocoaError)?.code == .userCancelled)
        callbacks.append("cancelled")
    }
    controller.preparePreviewOfFile(at: second) { error in
        check(error == nil)
        callbacks.append("second")
    }
    waitFor(callbacks.count == 2)
    check(callbacks == ["cancelled", "second"] && view.string == other.source.string)
    view.textLayoutManager?.textViewportLayoutController.layoutViewport()
    view.scrollToEndOfDocument(nil)
    check(scroll.contentView.bounds.minY > 100)
    controller.preparePreviewOfFile(at: md) { error in
        check(error == nil)
        callbacks.append("first")
    }
    waitFor(callbacks.count == 3)
    check(view.string == first.string && scroll.contentView.bounds.minY == 0)
    for (name, appearance) in [("light", NSAppearance.Name.aqua), ("dark", .darkAqua)] {
        window.appearance = NSAppearance(named: appearance)
        window.setContentSize(NSSize(width: 780, height: 720))
        scroll.layoutSubtreeIfNeeded()
        settle()
        check(view.mounted[tableBlock.range.location]?.item.metrics.table?.rows.count == 3)
        check(view.mounted[code.range.location]?.item.syntax.isEmpty == false)
        let bitmap = scroll.bitmapImageRepForCachingDisplay(in: scroll.bounds)!
        scroll.cacheDisplay(in: scroll.bounds, to: bitmap)
        let png = bitmap.representation(using: .png, properties: [:])!
        try png.write(to: output.appendingPathComponent(name + ".png"), options: .atomic)
        print("rendered", name, Int(scroll.bounds.width), Int(scroll.bounds.height), "bytes", png.count)
    }
    var illustratedReady = false
    controller.preparePreviewOfFile(at: preview) { error in
        check(error == nil)
        illustratedReady = true
    }
    waitFor(illustratedReady)
    waitFor(controller.page?.pictures[position]?.loading == false)
    let picture = controller.page?.pictures[position]?.attachment
    check(picture?.image?.accessibilityDescription == "潮位变化" && picture!.image!.size.width <= 750)
    func checkPicture(_ offset: Int, width: CGFloat) {
        let pixels = min(1240, Int(750 * window.backingScaleFactor))
        guard let panel = view.pictures[offset], let layer = panel.layer else { fatalError("missing picture layer") }
        panel.displayIfNeeded()
        layer.displayIfNeeded()
        check(abs(panel.bounds.width - width) < 1 && layer.cornerRadius == 8 && layer.masksToBounds)
        check(panel.hitTest(NSPoint(x: panel.frame.midX, y: panel.frame.midY)) == nil)
        guard let content = layer.contents, CFGetTypeID(content as CFTypeRef) == CGImage.typeID else {
            fatalError("expected the source bitmap on the visible layer")
        }
        let raster = content as! CGImage
        check(raster.width == pixels, "expected \(pixels) pixels, got \(raster.width) at \(width) pt")
        check(raster === controller.page?.pictures[offset]?.pixels)
    }
    for (name, appearance, width) in [("long-light", NSAppearance.Name.aqua, 780), ("long-dark", .darkAqua, 360)] {
        window.appearance = NSAppearance(named: appearance)
        window.setContentSize(NSSize(width: width, height: 720))
        scroll.autoresizingMask = []
        scroll.setFrameSize(NSSize(width: width, height: 720))
        controller.viewDidLayout()
        scroll.layoutSubtreeIfNeeded()
        check(Int(scroll.bounds.width) == width)
        view.textLayoutManager?.textViewportLayoutController.layoutViewport()
        view.scrollToBeginningOfDocument(nil)
        settle()
        check(view.textContainer!.containerSize.width <= scroll.contentSize.width)
        checkPicture(position, width: min(view.textContainer!.containerSize.width, 750))
        check(view.mounted.values.contains { $0.item.block.kind == .table && $0.frame.width <= CGFloat(width) })
        let bitmap = scroll.bitmapImageRepForCachingDisplay(in: scroll.bounds)!
        scroll.cacheDisplay(in: scroll.bounds, to: bitmap)
        try bitmap.representation(using: .png, properties: [:])!.write(to: output.appendingPathComponent(name + ".png"))
        print("rendered", name, Int(scroll.bounds.width), Int(scroll.bounds.height))
    }
    func openPage(_ name: String, _ body: String) throws {
        var complete = false
        controller.preparePreviewOfFile(at: try fixture(name, body)) { error in
            check(error == nil)
            complete = true
        }
        waitFor(complete)
        settle()
    }
    weak var previousPage = controller.page
    let previousLayer = view.pictures[position]!.layer
    try openPage("marked.md", "- [ ] 出航\n- [x] 靠岸\n\n" + String(repeating: "日志\n\n", count: 100))
    waitFor(previousPage == nil)
    check(picture?.image == nil, "old image retained")
    check(previousLayer?.contents == nil && view.pictures.isEmpty)
    check(!view.drawsBackground)
    let boxes = view.accessibleTaskBoxes()
    check(boxes.count == 2)
    let markers = boxes.map { box -> NSView in
        let frame = view.convert(window.convertFromScreen(box.accessibilityFrame()), from: nil)
        let marker = view.subviews.first { abs($0.frame.midX - frame.midX) < 1 && abs($0.frame.midY - frame.midY) < 1 }
        check(marker != nil && marker?.hitTest(NSPoint(x: frame.midX, y: frame.midY)) == nil)
        return marker!
    }
    view.scrollToEndOfDocument(nil)
    settle()
    check(view.accessibleTaskBoxes().isEmpty && markers.allSatisfy { $0.superview == nil })
    view.scrollToBeginningOfDocument(nil)
    settle()
    check(view.accessibleTaskBoxes().count == 2)
    try openPage("tags.md", "行内 `code` 和 <mark>标记</mark>，按下 <kbd>Shift</kbd>。\n\n" +
                 String(repeating: "日志\n\n", count: 100))
    check(!view.drawsBackground && view.accessibleTaskBoxes().isEmpty)
    check(scroll.documentView === view && view.backgrounds?.superview === scroll.contentView)
    check(view.backgrounds?.layer?.sublayers?.count == 3)
    let darkFill = (view.backgrounds?.layer?.sublayers?.first as? CAShapeLayer)?.fillColor
    window.appearance = NSAppearance(named: .aqua)
    settle()
    let lightFill = (view.backgrounds?.layer?.sublayers?.first as? CAShapeLayer)?.fillColor
    check(darkFill != nil && lightFill != nil && darkFill != lightFill)
    view.scrollToEndOfDocument(nil)
    settle()
    check(view.backgrounds?.layer?.sublayers?.isEmpty != false)
    view.scrollToBeginningOfDocument(nil)
    settle()
    check(view.backgrounds?.layer?.sublayers?.count == 3)
    print("PASS viewport task markers, inline decorations and release of the previous page and image")
    try openPage("reuse.md", """
    <img src="chart.png" width="140" alt="图一">

    <details>
    <summary>插图</summary>
    <img src="chart.png" width="220" alt="图二">
    </details>

    末行
    """)
    let offsets = controller.page!.pictures.keys.sorted()
    check(offsets.count == 2 && view.pictures.count == 1)
    checkPicture(offsets[0], width: 140)
    controller.disclosures!.buttons.values.first!.performClick(nil)
    settle()
    check(view.pictures.count == 2)
    checkPicture(offsets[1], width: 220)
    check(controller.page?.pictures[offsets[0]]?.pixels === controller.page?.pictures[offsets[1]]?.pixels)
    let hidden = view.pictures[offsets[1]]!
    controller.disclosures!.buttons.values.first!.performClick(nil)
    settle()
    check(view.pictures.count == 1 && hidden.superview == nil && hidden.layer?.contents == nil)
    print("PASS original image resolution, resize, disclosure, reuse and offscreen layer cleanup")
    let localText = webSources.reduce(webText) { $0.replacingOccurrences(of: $1, with: "chart.png") }
    try openPage("visibility.md", localText + "\n\n![后续图](chart.png)\n\n" +
                 String(repeating: "日志\n\n", count: 100) + "![末图](chart.png)\n\n末行")
    check(controller.page?.web == nil)
    check(webTargets.map(view.showsImage) == [true, false, true])
    // Only ask for the next index. The controller renders local images and
    // never starts a web request or consults the user's network preference.
    func reference(_ alt: String, _ name: String) -> (String, MarkdownStyle.Target) {
        let offset = controller.page!.pictures.first { $0.value.alt == alt }!.key
        return ("https://127.0.0.1/" + name, MarkdownStyle.Target(offset: offset, cell: nil, width: 750))
    }
    let later = reference("后续图", "later")
    let last = reference("末图", "last")
    let foldedFirst = PreviewWebLoader([webOrder[1], last])
    let tableFirst = PreviewWebLoader([webOrder[2], later])
    check(tableFirst.next(in: view.sync()!, text: view) == 0)
    for open in [true, false] {
        controller.disclosures!.buttons.values.first!.performClick(nil)
        settle()
        check(webTargets.map(view.showsImage) == [true, open, true])
        check(foldedFirst.next(in: view.sync()!, text: view) == (open ? 0 : nil))
    }
    view.scrollToEndOfDocument(nil)
    settle()
    check(!webTargets.contains(where: view.showsImage))
    check(!view.showsImage(later.1) && view.showsImage(last.1))
    let endRange = last.1.offset..<(last.1.offset + 1)
    check(PreviewWebLoader(webOrder).next(in: endRange, text: view) == 0, "first image was not prefetched")
    check(PreviewWebLoader([webOrder[1], later]).next(in: endRange, text: view) == nil,
          "a folded first image must not promote a later image")
    check(tableFirst.next(in: endRange, text: view) == nil, "a table must not promote a later image")
    check(PreviewWebLoader(webOrder + [last]).next(in: endRange, text: view) == webOrder.count,
          "visible image must take priority over first-image prefetch")
    print("PASS remote target visibility, folding and viewport exclusion with local pixels")
    print("PASS first remote image prefetch, visible priority and folded/table exclusions")
    let lines = String(repeating: "沿岸记录\n\n", count: 28)
    try openPage("approaching.md", lines + "![潮位](chart.png)\n\n" + lines + "![远处](chart.png)")
    let upcoming = controller.page!.pictures.keys.sorted()
    check(scroll.contentView.bounds.origin == .zero, "switching from the end keeps the new preview's top inset")
    check(upcoming.count == 2 && controller.page!.finished.isEmpty && view.pictures.isEmpty)
    let selected = NSRange(location: 25, length: 3)
    view.setSelectedRange(selected)
    scroll.contentView.scroll(to: NSPoint(x: 0, y: 160))
    scroll.reflectScrolledClipView(scroll.contentView)
    settle()
    let y = scroll.contentView.bounds.minY
    waitFor(controller.page?.pictures[upcoming[0]]?.pixels != nil)
    settle()
    check(controller.page?.pictures[upcoming[1]]?.loading == true && view.pictures.isEmpty)
    check(y > 0 && abs(scroll.contentView.bounds.minY - y) < 1 && view.selectedRange() == selected)
    print("PASS prepared a nearby bitmap without mounting distant views, moving text or changing the selection")
    do {
        let listing = "~~~text\n" + String(repeating: "Tides and currents\n", count: 16) + "~~~\n\n"
        let graphics = "~~~mermaid\nflowchart TD\nA-->B-->C-->D\n~~~\n\n$$\nx^2\n$$\n\n"
        // The host can be shorter than the requested preview before the
        // opening animation completes. Each result used to add this clip.
        let initial = scroll.frame.size
        scroll.setFrameSize(NSSize(width: initial.width, height: initial.height + 18))
        controller.viewDidLayout()
        try openPage("extent.md", lines + listing + "![近岸](chart.png)\n\n" +
            "<img src=\"chart.png\" width=\"170\" alt=\"远岸\">\n\n" + lines + graphics + lines + "最后一行")
        let page = controller.page!
        waitFor(page.finished.count == 2)
        settle()
        check(view.visibleRect.minY > 0 && scroll.contentView.bounds.minY == 0,
              "cropping the opening panel must not scroll the first heading away")
        scroll.setFrameSize(initial)
        controller.viewDidLayout()
        settle()
        check(scroll.contentView.bounds.minY == 0)
        check(page.pictures.count == 2 && page.pictures.values.allSatisfy(\.loading) && view.pictures.isEmpty)
        check(page.model.blocks.contains { $0.isMermaid && page.block(at: $0.range.location)?.diagram != nil })
        let clip = scroll.contentView
        let extent = view.frame.height
        let bar = scroll.verticalScroller!
        let fraction = bar.knobProportion
        check(extent > clip.bounds.height * 4 && abs(fraction * extent - clip.bounds.height) < 1)
        view.setSelectedRange(selected)
        var progress = bar.doubleValue
        for step in stride(from: CGFloat(0), to: extent, by: 180) {
            let target = min(step, extent - clip.bounds.height)
            clip.scroll(to: NSPoint(x: 0, y: target))
            scroll.reflectScrolledClipView(clip)
            settle()
            check(abs(view.frame.height - extent) < 1 && abs(clip.bounds.minY - target) < 1,
                  "scrolling or resolving an image changed the document extent")
            check(bar.doubleValue >= progress && abs(bar.knobProportion - fraction) < 0.001,
                  "the native thumb moved backwards or changed length")
            progress = bar.doubleValue
            if progress == 1 { break }
        }
        check(progress == 1 && view.selectedRange() == selected && page.pictures.values.allSatisfy { $0.pixels != nil })
        let last = (view.string as NSString).range(of: "最后一行")
        check(last.location != NSNotFound)
        let end = view.convert(window.convertFromScreen(view.firstRect(forCharacterRange: last, actualRange: nil)), from: nil)
        check(end.height > 0 && view.visibleRect.contains(end))
        view.scrollToBeginningOfDocument(nil)
        settle()
        check(clip.bounds.minY == 0 && abs(view.frame.height - extent) < 1)
        print("PASS stable native preview thumb, deferred images, final line and return to top", extent)
    }
    try openPage("fold.md", """
    <details>
    <summary>航程</summary>
    <p>折叠内容</p>
    </details>

    时间 $x^2$ 和 $a+b$ · 末行

    ~~~mermaid
    flowchart LR
    A[启航] --> B[到达]
    ~~~
    """)
    check(controller.page?.formulas.count == 2 && !view.string.contains("折叠内容"))
    let selection = (view.string as NSString).range(of: "末行")
    view.setSelectedRange(selection)
    for open in [true, false] {
        let button = controller.disclosures!.buttons.values.first!
        button.performClick(nil)
        settle()
        check(view.string.contains("折叠内容") == open && (view.string as NSString).substring(with: view.selectedRange()) == "末行")
    }
    let diagram = view.mounted.values.first { $0.item.diagram != nil }!
    let oldFormula = controller.page!.formulas.values.first!
    check(oldFormula.image != nil)
    let canvas = diagram.subviews.compactMap { $0 as? DiagramCanvas }.first!
    canvas.scale(400)
    check(canvas.percent == 400 && canvas.move(dx: 75, dy: 0))
    canvas.step(0)
    check(canvas.percent == 100 && canvas.zoom.pan == .zero)
    let row = "| **A** | B | C | D | E | F | G | H |"
    try openPage("wide.md", row + "\n|" + String(repeating: " --- |", count: 8) +
        "\n| ![潮位](chart.png) | 2 | 3 | 4 | 5 | 6 | 7 | LAST |\n\n~~~unknown\n" + String(repeating: "ab  ", count: 60) + "END\n~~~")
    check(view.mounted.count == 2)
    check(diagram.item.diagram == nil && oldFormula.image == nil, "old drawing retained")
    let oldTable = view.mounted.values.first { $0.item.block.kind == .table }!.item
    for surface in view.mounted.values {
        let strip = surface.subviews.compactMap { $0 as? NSScrollView }.first!
        let width = strip.documentView!.bounds.width
        check(width > strip.bounds.width)
        strip.contentView.scroll(to: NSPoint(x: width - strip.bounds.width, y: 0))
        check(abs(strip.contentView.bounds.maxX - width) < 1)
        if let grid = surface.item.metrics.table {
            check(strip.documentView?.wantsUpdateLayer == false)
            check(grid.text.string.contains("LAST") && !grid.imageFrames.isEmpty &&
                  surface.item.images.values.first?.attachment.image?.accessibilityDescription == "潮位")
        } else {
            check((strip.documentView as? NSTextView)?.string.hasSuffix("END") == true)
        }
    }
    print("PASS mounted views, selections, details, diagram zoom/pan, horizontal table and code, table image")
    controller.preparePreviewOfFile(at: second) { error in
        check((error as? CocoaError)?.code == .userCancelled)
        callbacks.append("closed")
    }
    controller.viewDidDisappear()
    check(oldTable.images.isEmpty && oldTable.metrics.table == nil, "old table contents retained")
    check(callbacks.last == "closed")
    print("PASS switching, scrolling, read-only, light/dark and closing")
}
