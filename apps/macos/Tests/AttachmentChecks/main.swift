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

func path(_ name: String) -> URL { folder.appendingPathComponent(name, isDirectory: false) }
func check(_ name: String, _ value: Data, executable: Bool = false) throws {
    let url = path(name)
    try value.write(to: url)
    if executable { try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path) }
    do { _ = try LocalAttachment(url); fatalError("unsafe: " + name) } catch { print("PASS rejected", name) }
}
for name in ["script.sh", "tools.command", "setup.pkg", "image.dmg", "sample.app", "shortcut.webloc",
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
