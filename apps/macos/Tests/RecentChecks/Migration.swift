// Compiled only into RecentChecks. No real defaults, system registry, windows or file opens.
private extension URL {
    static var applicationSupportDirectory: URL { URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true) }
}

private final class Registry {
    static let shared = Registry()
    var maximumRecentDocumentCount = 2
    var items: [URL] = []
    var imports = 0
    var recentDocumentURLs: [URL] { imports += 1; return items }
    func noteNewRecentDocumentURL(_ url: URL) {
        items.removeAll { $0 == url }
        items.insert(url, at: 0)
    }
    func clearRecentDocuments(_ sender: Any?) { items.removeAll() }
}

private final class Preferences {
    static let standard = Preferences()
    private let lock = NSLock()
    private var flags = Set<String>()
    func bool(forKey key: String) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return flags.contains(key)
    }
    func set(_ value: Bool, forKey key: String) {
        lock.lock()
        defer { lock.unlock() }
        if value { flags.insert(key) } else { flags.remove(key) }
    }
    func removeObject(forKey key: String) { set(false, forKey: key) }
}

enum ReaderSession { typealias OpenCompletion = (Bool) -> Void }
final class AppDelegate {
    func openDocuments(_ urls: [URL], recordRecent: Bool, reserved: ReaderSession.OpenCompletion?) {
        fatalError("Migration must never open a document")
    }
}
enum ReadingPreferences { static var recordsRecentDocuments = false }
enum L10n {
    static func text(_ key: String) -> String { key }
    static func format(_ key: String, _ a: String, _ b: String) -> String { a + b }
}

extension RecentDocuments {
    private typealias NSDocumentController = Registry
    private typealias UserDefaults = Preferences

    private func settle() {
        let deadline = Date().addingTimeInterval(3)
        while restoring && Date() < deadline { RunLoop.main.run(until: Date().addingTimeInterval(0.01)) }
        precondition(!restoring)
        flush(terminating: true)
    }

    static func checkMigration(in root: URL) throws {
        let system = Registry.shared
        let fm = FileManager.default
        func start(wait: Bool = true) -> RecentDocuments {
            let recent = RecentDocuments()
            precondition(recent.file.directory.deletingLastPathComponent().path == root.path)
            precondition(recent.store === system && UserDefaults.standard === Preferences.standard)
            recent.restore()
            if wait { recent.settle() }
            return recent
        }
        func url(_ name: String) -> URL { root.appendingPathComponent(name, isDirectory: false) }
        let a = url("old-a.md"), b = url("old-b.pdf"), c = url("other.markdown"), d = url("later.md")
        let old = [a, b, a, c, url("other.txt"), URL(string: "https://example.invalid/not.md")!]
        system.items = old
        let first = start()
        let disk = first.file
        check(system.imports == 0 && first.files.isEmpty, "recording off defers import")
        check(try disk.read() == nil, "deferred import leaves no snapshot")
        system.maximumRecentDocumentCount = 0
        first.enabled = true
        check(system.imports == 0 && first.begin(c) == nil, "zero limit prevents import and registration")
        system.maximumRecentDocumentCount = 2
        first.enabled = true
        first.settle()
        check(system.imports == 1 && first.files == [a, b], "import once in system order with lower limit")
        check(try disk.read() == [a, b], "initial import written to disk")

        system.items = [d]
        let second = start()
        check(system.imports == 1 && second.files == [a, b], "new system items cannot replace snapshot")
        let earlier = second.begin(c)!, later = second.begin(d)!
        later(true)
        second.flush()
        check(second.files == [a, b] && system.items == [d], "later success waits for preceding result")
        earlier(true)
        second.settle()
        check(try disk.read() == [d, c] && system.items == [d, c], "both lists preserve request order")
        let obsolete = second.begin(a)!
        second.clear()
        obsolete(true)
        second.settle()
        check(try disk.read() == [] && system.items.isEmpty, "clear supersedes pending registration")
        system.items = old
        let third = start()
        check(system.imports == 1 && third.files.isEmpty, "explicit clear blocks reimport")
        let slow = third.begin(a)!
        third.enabled = false
        third.enabled = true
        slow(true)
        third.settle()
        check(third.files.isEmpty && system.items == old, "late success cannot cross off-on")
        third.begin(d)!(false)
        third.settle()
        check(third.files.isEmpty && system.items == old, "failed display never registers")

        let path = disk.directory.appendingPathComponent("recent-v1.plist", isDirectory: false)
        try disk.write([a, b])
        try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: disk.directory.path)
        third.clear()
        third.settle()
        try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: disk.directory.path)
        check(try disk.read() == [a, b] && start().files.isEmpty, "failed clear cannot revive old bytes")
        let recovered = start()
        recovered.begin(c)!(true)
        recovered.settle()
        check(start().files == [c], "storage recovery permits new records")
        let invalid = Data([1, 2, 3])
        try invalid.write(to: path)
        let damaged = start()
        damaged.begin(b)!(true)
        damaged.settle()
        check(try damaged.files == [b] && Data(contentsOf: path) == invalid && system.imports == 1,
              "corruption preserves in-session reading without reimport")
        damaged.clear()
        damaged.settle()
        check(try disk.read() == [], "intentional clear repairs corrupt snapshot")
        try fm.removeItem(at: path)
        system.items = old
        let interrupted = start(wait: false)
        interrupted.clear()
        interrupted.settle()
        RunLoop.main.run(until: Date().addingTimeInterval(0.1))
        check(try disk.read() == [] && interrupted.files.isEmpty && system.imports == 1, "clear before restore wins")

        try disk.write([b, c])
        system.items = []
        let quitting = start(wait: false)
        quitting.begin(a)!(true)
        _ = quitting.begin(d)
        quitting.flush(terminating: true)
        check(try disk.read() == [a, b] && system.items == [a], "immediate quit commits only displayed documents")
        check(start().files == [a, b] && system.imports == 1, "late restore cannot undo a fast quit")
        check([a, b, c, d].allSatisfy { !fm.fileExists(atPath: $0.path) }, "no originals created")
    }
}
