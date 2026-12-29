import Foundation

let folder = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
let ownerFile = folder.appendingPathComponent("previous-owner", isDirectory: false)
if CommandLine.arguments.last == "--save-owner" {
    guard let owner = RecentList.adHocOwner else { fatalError("Missing earlier ad hoc signature") }
    try owner.write(to: ownerFile, options: .withoutOverwriting)
    exit(0)
}
let store = RecentFile(directory: folder.appendingPathComponent("store", isDirectory: true))
let file = store.directory.appendingPathComponent("recent-v1.plist", isDirectory: false)
let first = folder.appendingPathComponent("one/同 名.md", isDirectory: false)
let second = folder.appendingPathComponent("two/同 名.md", isDirectory: false)
let doc = folder.appendingPathComponent("report.PDF", isDirectory: false)
let candidates = [first, second, first, URL(string: "https://example.org/story.md")!,
                  folder.appendingPathComponent("x.sh", isDirectory: false), doc]
let fm = FileManager.default
func check(_ condition: Bool, _ label: String) {
    precondition(condition, label)
    print("PASS", label)
}
func rejected(_ block: () throws -> Void) -> Bool {
    do { try block(); return false } catch { return true }
}

check(try store.read() == nil, "only missing snapshot permits migration")
let filtered = RecentList.entries(candidates, maximum: 8)
check(filtered == [first, second, doc], "local readable types, duplicate paths and namesakes")
check(RecentList.entries(candidates, maximum: 0).isEmpty, "system disabled")
check(RecentList.entries(candidates, maximum: 1) == [first], "lower limit")
check(RecentList.entries((0...12).map { folder.appendingPathComponent("\($0).md", isDirectory: false) },
                         maximum: 20).count == 10, "ten item cap")
try store.write(filtered)
check(try store.read() == filtered, "round trip preserves order without resolving originals")
func mode(_ u: URL) throws -> Int { try fm.attributesOfItem(atPath: u.path)[.posixPermissions] as! Int }
check(try mode(store.directory) == 0o700 && mode(file) == 0o600, "owner-only directory and file")
try store.write([])
check(try store.read() == [], "empty snapshot suppresses reimport")
try Data([1, 2, 3]).write(to: file)
check(rejected { _ = try store.read() }, "malformed snapshot is not first launch")
try fm.removeItem(at: file)
try Data("outside".utf8).write(to: doc)
try fm.createSymbolicLink(at: file, withDestinationURL: doc)
check(rejected { _ = try store.read() }, "refuse symlink read")
try store.write([first])
check(try Data(contentsOf: doc) == Data("outside".utf8), "replacement never follows a link")
try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: store.directory.path)
check(rejected { try store.write([]) } && rejected { _ = try store.read() }, "unsafe directory fails closed")
try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: store.directory.path)
check(try fm.contentsOfDirectory(atPath: store.directory.path) == [file.lastPathComponent], "no staging files")
check(!RecentList.confirmedMissing(doc), "damaged file kept")
try fm.setAttributes([.posixPermissions: 0], ofItemAtPath: doc.path)
check(!RecentList.confirmedMissing(doc), "unreadable file kept")
try fm.removeItem(at: doc)
check(RecentList.confirmedMissing(doc), "confirmed local deletion")
let placeholder = folder.appendingPathComponent(".report.PDF.icloud", isDirectory: false)
try Data().write(to: placeholder)
check(!RecentList.confirmedMissing(doc), "cloud placeholder kept")
try fm.removeItem(at: placeholder)
DispatchQueue.global().asyncAfter(deadline: .now() + .milliseconds(40)) { try! Data().write(to: placeholder) }
check(!RecentList.confirmedMissing(doc), "placeholder arriving during recheck kept")
try fm.removeItem(at: placeholder)
DispatchQueue.global().asyncAfter(deadline: .now() + .milliseconds(45)) { try! Data().write(to: doc) }
check(!RecentList.confirmedMissing(doc), "save gap kept")
check(!RecentList.confirmedMissing(URL(fileURLWithPath: "/Volumes/unmounted/report.pdf", isDirectory: false)),
      "offline volume kept")

try RecentDocuments.checkMigration(in: folder)
