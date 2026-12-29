import AppKit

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
func render(_ url: URL) throws -> NSAttributedString {
    try MarkdownPreview.read(url, task: Operation())
}
func refuse(_ url: URL) {
    do { _ = try render(url); fatalError("unexpected preview") }
    catch { print("blocked", url.lastPathComponent) }
}
let md = try fixture("中文 空格.md", "\u{feff}" + sample)
let second = try fixture("another.MARKDOWN", "# Another\n\n" + String(repeating: "Second paragraph.\n\n", count: 120))
let first = try render(md)
let text = first.string as NSString
for value in ["海岸手记", "Field notes", "六点", "路线", "weather.txt", "•", "☑", "风从海上来",
              "灯塔", "3 m/s", "Harbour", "print(dawn)", "远景", "近景", "$a+b$"] {
    precondition(text.contains(value), "missing \(value)")
}
for token in ["# ", "**", "guide.md", "example.invalid", "photo.jpg", "\u{fffc}"] {
    precondition(!text.contains(token), "unexpected \(token)")
}
first.enumerateAttributes(in: NSRange(location: 0, length: first.length)) { attributes, _, _ in
    precondition(attributes[.link] == nil && attributes[.attachment] == nil)
}
func attribute<T>(_ key: NSAttributedString.Key, _ value: String) -> T {
    first.attribute(key, at: text.range(of: value).location, effectiveRange: nil) as! T
}
let heading: NSFont = attribute(.font, "海岸手记")
let code: NSFont = attribute(.font, "print(dawn)")
let quote: NSParagraphStyle = attribute(.paragraphStyle, "风从海上来")
let cell: NSParagraphStyle = attribute(.paragraphStyle, "3 m/s")
precondition(heading.pointSize == 30 && code.isFixedPitch)
precondition(text.contains("let dawn = \"05:48\"\nprint(dawn)\n"))
let codeStyle: NSParagraphStyle = attribute(.paragraphStyle, "print(dawn)")
precondition(codeStyle.textBlocks.first?.backgroundColor == MarkdownBase.surface)
precondition(quote.textBlocks.first?.borderColor(for: .minX) == MarkdownBase.divider)
precondition(quote.headIndent == 13 && quote.textBlocks.count == 1)
precondition(cell.alignment == .right && (cell.textBlocks.first as? NSTextTableBlock)?.table.numberOfColumns == 3)
let other = try render(second)
precondition(other.string.hasPrefix("Another") && !other.string.contains("海岸手记"))
let complex = try render(fixture("complex.md", "```mermaid\ngraph TD\nA-->B\n```\n\n<script>noop()</script>"))
precondition(complex.string.contains("graph TD") && complex.string.contains("noop()"))
let empty = try render(fixture("empty.md", ""))
precondition(empty.length > 0)
let capped = try render(fixture("large.md", String(repeating: "中文", count: 180000)))
precondition(capped.length < 360000 && capped.length > 349000 && !capped.string.contains("�"))
let long = try render(fixture("long.md", String(repeating: "# Text\n", count: 5000)))
precondition(long.string.hasSuffix("Text\n") && !long.string.contains("# Text"))
precondition(long.string.split(separator: "\n").filter { $0 == "Text" }.count == 4096)
let lastFont = long.attribute(.font, at: long.length - 3, effectiveRange: nil) as! NSFont
precondition(lastFont.pointSize == 30)
let singleBlock = try render(fixture("single.md", "~~~\n" + String(repeating: "line\n", count: 5000) + "# Text\n"))
precondition(singleBlock.string.hasSuffix("# Text\n"))
let complete = "# 保留标题\n\n~~~swift\nprint(42)\n~~~\n\n| X | Y |\n| --- | --- |\n| 1 | 2 |\n\n"
for (index, tail) in [
    "~~~text\n" + String(repeating: "未完行\n\n", count: 3200),
    "| 未完表 | 第二列 |\n| --- | --- |\n" + String(repeating: "| 1 | 2 |\n", count: 4800),
    "未完段" + String(repeating: "🙂中文", count: 60000),
    "~~~text\r\n" + String(repeating: "未完 CRLF\r\n", count: 4500)
].enumerated() {
    let prefix = try render(fixture("partial\(index).md", complete + tail))
    precondition(prefix.string.contains("仅预览开头") && prefix.string.contains("保留标题"))
    precondition(prefix.string.contains("print(42)") && prefix.string.contains("X\nY\n1\n2\n"))
    precondition(!prefix.string.contains("未完") && !prefix.string.contains("�") && prefix.length < 200)
}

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
let previewText = try render(preview)
let position = (previewText.string as NSString).range(of: "\u{fffc}").location
precondition(position != NSNotFound && !previewText.string.contains("潮位%20图.png"))
let picture = previewText.attribute(.attachment, at: position, effectiveRange: nil) as? NSTextAttachment
precondition(picture?.image?.accessibilityDescription == "潮位变化" && picture!.image!.size.width <= 750)
print("PASS formatted long prefix", previewText.length, "UTF-16 units", Date().timeIntervalSince(began), "seconds")
let imageAlias = root.appendingPathComponent("alias.png")
try FileManager.default.createSymbolicLink(at: imageAlias, withDestinationURL: chart)
try png.write(to: root.appendingPathComponent("chart.png"))
try Data(repeating: 0, count: 4 * 1024 * 1024 + 1).write(to: root.appendingPathComponent("large.png"))
for path in ["alias.png", "../chart.png", "missing.png", "large.png", "https://example.invalid/chart.png",
             "file://" + root.path + "/chart.png", root.path + "/chart.png", "%2e%2e/chart.png"] {
    let alt = try render(fixture("fallback.md", "![替代说明](\(path))"))
    precondition(alt.string == "替代说明\n", path)
}
let many = try render(fixture("many.md", (0..<10).map { i in
    try png.write(to: root.appendingPathComponent("chart\(i).png"))
    return "![图\(i)](chart\(i).png)"
}.joined(separator: "\n\n")))
precondition(many.string.filter { $0 == "\u{fffc}" }.count == 8 && many.string.contains("图9"))
let repeated = try render(fixture("repeat.md", String(repeating: "![重复](chart.png)\n\n", count: 20)))
precondition(repeated.string.filter { $0 == "\u{fffc}" }.count == 16 &&
             repeated.string.components(separatedBy: "重复").count == 5)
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
precondition(mkfifo(pipe.path, 0o600) == 0)
refuse(pipe)
let cancelled = Operation()
cancelled.cancel()
do { _ = try MarkdownPreview.read(md, task: cancelled); fatalError("cancelled preview") }
catch is CancellationError {}
print("PASS native Markdown, inert links, source, alt text, input bounds, local files and cancellation")

if CommandLine.arguments.count == 3 {
    let output = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
    _ = NSApplication.shared
    let controller = PreviewController()
    let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 780, height: 720),
                          styleMask: [.borderless], backing: .buffered, defer: false)
    let scroll = controller.view as! NSScrollView
    window.contentView!.addSubview(scroll)
    let view = scroll.documentView as! NSTextView
    precondition(!view.isEditable && !view.isAutomaticLinkDetectionEnabled && !view.isAutomaticDataDetectionEnabled)
    func waitFor(_ complete: @autoclosure () -> Bool) {
        let deadline = Date().addingTimeInterval(6)
        while !complete() && Date() < deadline { RunLoop.current.run(until: Date().addingTimeInterval(0.01)) }
        precondition(complete(), "timed out")
    }
    var callbacks = [String]()
    controller.preparePreviewOfFile(at: preview) { error in
        precondition((error as? CocoaError)?.code == .userCancelled)
        callbacks.append("cancelled")
    }
    controller.preparePreviewOfFile(at: second) { error in
        precondition(error == nil)
        callbacks.append("second")
    }
    waitFor(callbacks.count == 2)
    precondition(callbacks == ["cancelled", "second"] && view.string == other.string)
    view.layoutManager?.ensureLayout(for: view.textContainer!)
    view.scrollToEndOfDocument(nil)
    precondition(scroll.contentView.bounds.minY > 100)
    controller.preparePreviewOfFile(at: md) { error in
        precondition(error == nil)
        callbacks.append("first")
    }
    waitFor(callbacks.count == 3)
    precondition(view.string == first.string && scroll.contentView.bounds.minY == 0)
    for (name, appearance) in [("light", NSAppearance.Name.aqua), ("dark", .darkAqua)] {
        window.appearance = NSAppearance(named: appearance)
        window.setContentSize(NSSize(width: 780, height: 720))
        scroll.layoutSubtreeIfNeeded()
        view.layoutManager?.ensureLayout(for: view.textContainer!)
        let bitmap = scroll.bitmapImageRepForCachingDisplay(in: scroll.bounds)!
        scroll.cacheDisplay(in: scroll.bounds, to: bitmap)
        let png = bitmap.representation(using: .png, properties: [:])!
        try png.write(to: output.appendingPathComponent(name + ".png"), options: .atomic)
        print("rendered", name, Int(scroll.bounds.width), Int(scroll.bounds.height), "bytes", png.count)
    }
    var illustratedReady = false
    controller.preparePreviewOfFile(at: preview) { error in
        precondition(error == nil)
        illustratedReady = true
    }
    waitFor(illustratedReady)
    for (name, appearance, width) in [("long-light", NSAppearance.Name.aqua, 780), ("long-dark", .darkAqua, 360)] {
        window.appearance = NSAppearance(named: appearance)
        window.setContentSize(NSSize(width: width, height: 720))
        scroll.autoresizingMask = []
        scroll.setFrameSize(NSSize(width: width, height: 720))
        controller.viewDidLayout()
        scroll.layoutSubtreeIfNeeded()
        precondition(Int(scroll.bounds.width) == width)
        view.layoutManager?.ensureLayout(for: view.textContainer!)
        view.scrollToBeginningOfDocument(nil)
        precondition(view.layoutManager!.usedRect(for: view.textContainer!).width <= scroll.contentSize.width)
        let bitmap = scroll.bitmapImageRepForCachingDisplay(in: scroll.bounds)!
        scroll.cacheDisplay(in: scroll.bounds, to: bitmap)
        try bitmap.representation(using: .png, properties: [:])!.write(to: output.appendingPathComponent(name + ".png"))
        print("rendered", name, Int(scroll.bounds.width), Int(scroll.bounds.height))
    }
    controller.preparePreviewOfFile(at: second) { error in
        precondition((error as? CocoaError)?.code == .userCancelled)
        callbacks.append("closed")
    }
    controller.viewDidDisappear()
    precondition(callbacks.last == "closed")
    print("PASS switching, scrolling, read-only, light/dark and closing")
}
