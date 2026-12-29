import Foundation
import ReaderCore

// Never deliver fixtures to any application. Check the actual bundled link and
// resolution policy without dispatching the result.
let folder = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
let repository = URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
let source = repository.appendingPathComponent("CHANGELOG.md")
let document = ReadingDocument(markdown: try String(contentsOf: source, encoding: .utf8))
let links = document.blocks.flatMap { block in
    block.spans.compactMap { range, style -> String? in
        guard case .link(let destination) = style, (block.text as NSString).substring(with: range) == "MIT License"
        else { return nil }
        return destination
    }
}
precondition(links.contains("LICENSE"))
let license = try DocumentDirectory(source).resolveDocument("LICENSE")
let original = try LocalAttachment(URL(fileURLWithPath: license, isDirectory: false))
precondition(original.isCurrent && original.url.lastPathComponent == "LICENSE")
print("PASS actual relative license link and safe plaintext")

for name in [".github/workflows/ci.yml", "apps/macos/Info.plist", "apps/macos/Sources/Glancy/ReaderSession.swift",
             "docs/design/prototype/Glancy.html"] {
    let url = repository.appendingPathComponent(name)
    guard let file = try? LocalAttachment(url) else { print("FAIL project attachment", name); exit(1) }
    precondition(file.isCurrent && file.revealOnly == name.hasSuffix(".html"))
    if name.hasSuffix(".html") { precondition(file.application == nil) }
    print("PASS project attachment", name, file.application?.name ?? "Finder")
}

func path(_ name: String) -> URL { folder.appendingPathComponent(name, isDirectory: false) }
func check(_ name: String, _ value: Data, executable: Bool = false) throws {
    let url = path(name)
    try value.write(to: url)
    if executable { try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path) }
    do { _ = try LocalAttachment(url); fatalError("unsafe: " + name) } catch { print("PASS rejected", name) }
}
for name in ["script.sh", "script.py", "run.js", "task.workflow", "tools.command", "setup.pkg", "image.dmg", "sample.app", "shortcut.webloc",
             "launch.url", "document.alias", "example.scpt", "flow.workflow", "unknown.xyz", "trick.txt.command"] {
    try check(name, Data("plain".utf8))
}
try check("EXEC", Data("text".utf8), executable: true)
try check("SHEBANG", Data("#!/bin/sh".utf8))
try check("disguised.txt", Data("\u{feff}  #!/bin/sh".utf8))
try check("binary", Data([0xcf, 0xfa, 0xed, 0xfe, 0]))
try check("fake.png", Data("ordinary text".utf8))
try check("bad.txt", Data([97, 0, 98]))
try check("url", Data("[InternetShortcut]\nURL=https://example.invalid/".utf8))
try check("fake.swift", Data("#!/usr/bin/swift".utf8))
try check("unsafe.yaml", Data([0, 97, 10]))
try check("executable.yml", Data("a: b".utf8), executable: true)
try check("invalid.plist", Data("not a property list".utf8))
try check("fake.docx", Data("plain".utf8))
try check("shebang.html", Data("#!/bin/sh".utf8))
try check("script.conf", Data("<script>alert(1)</script>".utf8))
for (content, reveal) in [(#"{\rtf1\ansi\b Hello\b0 \par}"#, false),
                          (#"{\rtf1\ansi{\field{\fldinst DDE}}}"#, true),
                          (#"{\rtf1{\object\objemb untrusted}}"#, true),
                          (#"{\rtf1\ansi unfinished"#, true)] {
    let target = path("report.rtf")
    try Data(content.utf8).write(to: target)
    let file = try LocalAttachment(target)
    precondition(file.revealOnly == reveal && (!reveal || file.application == nil))
}
print("PASS basic RTF with fail-closed rich destinations")
for (name, bytes) in [
    ("source.cpp", Data("int main() {}".utf8)), ("server.toml", Data("port = 4000".utf8)),
    ("config.plist", try PropertyListSerialization.data(fromPropertyList: ["x": 1], format: .binary, options: 0)),
    ("report.DOCX", Data([80, 75, 3, 4]) + Data(repeating: 0, count: 30)),
    ("sheet.xlsx", Data([80, 75, 3, 4]) + Data(repeating: 0, count: 30)),
    ("slides.ppt", Data([208, 207, 17, 224, 161, 177, 26, 225]) + Data(repeating: 0, count: 512)),
    ("site.html", Data("<html><script>window.close()</script></html>".utf8)),
    ("picture.svg", Data("<svg onload='alert()'/>".utf8))
] {
    let target = path(name)
    try bytes.write(to: target)
    let attachment = try LocalAttachment(target)
    precondition(attachment.isCurrent)
    if ["docx", "xlsx", "ppt", "html", "svg"].contains(target.pathExtension.lowercased()) {
        precondition(attachment.application == nil)
    }
    try bytes.write(to: target, options: .atomic)
    precondition(!attachment.isCurrent)
    print("PASS attachment and replacement", name)
}
let note = path("会议 摘要.txt")
try Data("Hello，世界".utf8).write(to: note)
let attachment = try LocalAttachment(note)
precondition(attachment.isCurrent)
try Data("Hello，世界".utf8).write(to: note, options: .atomic)
precondition(!attachment.isCurrent)
print("PASS replacement invalidates the previous decision")
let copy = try LocalAttachment(note)
try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: note.path)
precondition(!copy.isCurrent)
print("PASS mode change invalidates the previous decision")

// Large property lists exceed the direct handoff budget. Check only the
// prologue for Finder, and reject disguised binaries with the same suffix.
let large = Data(repeating: 65, count: 4 * 1024 * 1024 + 1)
var failed = false
for (name, bytes) in [
    ("large-xml.plist", try PropertyListSerialization.data(fromPropertyList: ["bytes": large], format: .xml, options: 0)),
    ("large-binary.plist", try PropertyListSerialization.data(fromPropertyList: ["bytes": large], format: .binary, options: 0)),
    ("unknown.rtf", Data(#"{\rtf1\ansi\bUnknown text}"#.utf8))
] {
    let target = path(name)
    try bytes.write(to: target)
    guard let item = try? LocalAttachment(target), item.isCurrent, item.revealOnly, item.application == nil else {
        print("FAIL expected Finder only", name)
        failed = true
        continue
    }
    print("PASS Finder only", name)
}
try check("disguised.plist", Data("#! /bin/sh\n".utf8) + large)
if failed { exit(1) }
