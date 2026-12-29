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
precondition(long.string.hasSuffix("# Text\n"))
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
    window.contentViewController = controller
    let scroll = controller.view as! NSScrollView
    let view = scroll.documentView as! NSTextView
    precondition(!view.isEditable && !view.isAutomaticLinkDetectionEnabled && !view.isAutomaticDataDetectionEnabled)
    func waitFor(_ complete: @autoclosure () -> Bool) {
        let deadline = Date().addingTimeInterval(6)
        while !complete() && Date() < deadline { RunLoop.current.run(until: Date().addingTimeInterval(0.01)) }
        precondition(complete(), "timed out")
    }
    var callbacks = [String]()
    controller.preparePreviewOfFile(at: md) { error in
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
    controller.preparePreviewOfFile(at: second) { error in
        precondition((error as? CocoaError)?.code == .userCancelled)
        callbacks.append("closed")
    }
    controller.viewDidDisappear()
    precondition(callbacks.last == "closed")
    print("PASS switching, scrolling, read-only, light/dark and closing")
}
