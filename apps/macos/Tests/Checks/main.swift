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
for path in ["https://remote/image.png", "//remote/a.jpg", "file:///tmp/img.png", "%2Ftmp/img.png", "../a.svg"] {
    check(localImage(path, relativeTo: URL(fileURLWithPath: "/tmp/test.md")) == nil, "reject \(path)")
}
print("\(passed) checks passed")
