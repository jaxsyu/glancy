// Compiled only into RecentChecks. No real defaults, system registry, windows or file opens.
private extension URL {
    static var applicationSupportDirectory: URL { URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true) }
}

private final class Registry {
    static let shared = Registry()
    var maximumRecentDocumentCount = 2
    var items: [URL] = []
    var imports = 0
    var ownerChanged = false
    var notes: [URL] = []
    var clears = 0
    var recentDocumentURLs: [URL] { imports += 1; return items }
    func noteNewRecentDocumentURL(_ url: URL) {
        precondition(Thread.isMainThread)
        // sharedfilelistd may still show the old owner's list right up to the
        // first write by a differently signed replacement.
        if ownerChanged { items.removeAll(); ownerChanged = false }
        notes.append(url)
        items.removeAll { $0 == url }
        items.insert(url, at: 0)
    }
    func clearRecentDocuments(_ sender: Any?) { clears += 1; items.removeAll() }
}

private final class Preferences {
    static let standard = Preferences()
    private let lock = NSLock()
    private var flags = Set<String>()
    private var data = [String: Data]()
    private var arrays = [String: [Data]]()
    func array(forKey key: String) -> [Any]? { lock.withLock { arrays[key] } }
    func set(_ value: [Data], forKey key: String) { lock.withLock { arrays[key] = value } }
    func data(forKey key: String) -> Data? { lock.withLock { data[key] } }
    func set(_ value: Data, forKey key: String) { lock.withLock { data[key] = value } }
    func resetOwner() { lock.withLock { data.removeAll() } }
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
    func removeObject(forKey key: String) {
        lock.withLock { flags.remove(key); data[key] = nil; arrays[key] = nil }
    }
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
        RunLoop.main.run(until: Date().addingTimeInterval(0.01))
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

        // A build from before owner tracking saved only the path snapshot.
        Preferences.standard.resetOwner()
        for file in [a, b, c, d] { try Data().write(to: file, options: .withoutOverwriting) }
        try disk.write([a, b, c])
        system.maximumRecentDocumentCount = 4
        system.items = [a, b, c]
        system.ownerChanged = true
        system.notes = []
        let clears = system.clears
        let upgraded = start()
        check(system.notes.isEmpty && system.items == [a, b, c], "empty launch does not touch Dock records")
        upgraded.begin(d)!(false)
        upgraded.settle()
        check(system.notes.isEmpty && system.ownerChanged, "failed open cannot consume upgrade")
        upgraded.begin(d)!(true)
        let limit = Date().addingTimeInterval(3)
        while system.notes.isEmpty && Date() < limit { RunLoop.main.run(until: Date().addingTimeInterval(0.01)) }
        check(!system.notes.isEmpty, "upgrade registers while running without waiting for quit")
        upgraded.settle()
        check(try disk.read() == [d, a, b, c], "menu survives first successful open")
        check(system.items == [d, a, b, c], "first registration after owner change retains all four")
        check(system.clears == clears && system.notes == [c, b, a, d], "restore oldest first without a clear")
        check(RecentList.adHocOwner != nil && UserDefaults.standard.data(forKey: ownerKey) == RecentList.adHocOwner,
              "record the registering signature")

        system.items = []
        system.notes = []
        let unchanged = start()
        unchanged.begin(c)!(true)
        unchanged.settle()
        check(system.notes == [c] && system.items == [c], "same build respects a system-side clear")

        let previousOwner = try Data(contentsOf: ownerFile)
        check(!previousOwner.isEmpty && previousOwner != RecentList.adHocOwner,
              "two ad hoc executables with the same identifier have distinct owners")
        func replaceBuild(with files: [URL], maximum: Int = 4) throws -> RecentDocuments {
            try disk.write(files)
            UserDefaults.standard.set(previousOwner, forKey: ownerKey)
            system.maximumRecentDocumentCount = maximum
            system.items = files
            system.ownerChanged = true
            system.notes = []
            return start()
        }
        let next = try replaceBuild(with: [a, b, c], maximum: 3)
        let early = next.begin(b)!, late = next.begin(d)!
        late(true)
        next.flush()
        check(system.notes.isEmpty, "a later success cannot start a partial upgrade")
        early(true)
        next.settle()
        check(system.notes == [a, b, d] && system.items == [d, b, a],
              "changed signature applies lower limit and excludes newly opened URLs")

        let concurrent = try replaceBuild(with: [a, b, c])
        let hold = DispatchSemaphore(value: 0)
        concurrent.io.async { _ = hold.wait(timeout: .now() + 3) }
        concurrent.begin(a)!(true)
        concurrent.flush()
        concurrent.begin(d)!(true)
        concurrent.flush()
        check(system.notes.isEmpty, "new opens wait behind the same owner check")
        hold.signal()
        concurrent.settle()
        check(system.notes == [c, b, a, d], "repeated first URL and concurrent new open each register once")

        let twin = url("other/old-a.md")
        try fm.createDirectory(at: twin.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data().write(to: twin)
        let missing = url("missing.md"), link = url("link.pdf"), directory = url("directory.md")
        try fm.createSymbolicLink(at: link, withDestinationURL: b)
        try fm.createDirectory(at: directory, withIntermediateDirectories: false)
        let mixed = try replaceBuild(with: [twin, missing, link, directory, a], maximum: 10)
        mixed.begin(c)!(true)
        mixed.settle()
        check(system.items == [c, twin, a], "keep namesakes and skip missing, symlink and directory")
        check(try disk.read() == [c, twin, missing, link, directory, a], "skipped paths remain in local snapshot")
        let cloud = url("Library/CloudStorage/Example/note.md"), unreadable = url("blocked.pdf")
        try fm.createDirectory(at: cloud.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data().write(to: cloud)
        try Data().write(to: unreadable)
        try fm.setAttributes([.posixPermissions: 0], ofItemAtPath: unreadable.path)
        check(RecentList.dockCandidates([a, cloud, unreadable]) == [a],
              "cloud storage and unreadable files are not resubmitted")

        let limited = try replaceBuild(with: [b, a])
        let pause = DispatchSemaphore(value: 0)
        limited.io.async { _ = pause.wait(timeout: .now() + 3) }
        limited.begin(d)!(true)
        limited.flush()
        system.maximumRecentDocumentCount = 0
        pause.signal()
        limited.settle()
        check(try disk.read() == [b, a] && system.notes.isEmpty && limited.dockCheck == nil,
              "a zero limit during validation discards the pending upgrade")

        // Hold the metadata check until the user has stopped or cleared recording.
        for clear in [false, true] {
            let changing = try replaceBuild(with: [b, a])
            let gate = DispatchSemaphore(value: 0)
            changing.io.async { _ = gate.wait(timeout: .now() + 3) }
            changing.begin(d)!(true)
            changing.flush()
            check(changing.dockCheck != nil && system.notes.isEmpty, "registration waits off the main thread")
            if clear { changing.clear() }
            else { changing.enabled = false; changing.enabled = true }
            gate.signal()
            changing.settle()
            RunLoop.main.run(until: Date().addingTimeInterval(0.04))
            let expected = clear ? [] : [b, a]
            check(try disk.read() == expected && system.items == expected && system.notes.isEmpty,
                  clear ? "clear cancels upgrade" : "off-on cancels upgrade")
        }
        let cleared = start()
        cleared.begin(c)!(true)
        cleared.settle()
        check(system.notes == [c] && system.items == [c], "upgrade cannot resurrect a cleared snapshot")

        let disabled = try replaceBuild(with: [b, a], maximum: 0)
        check(disabled.begin(c) == nil && system.notes.isEmpty, "no upgrade writes at zero system limit")
        system.maximumRecentDocumentCount = 3
        let quickQuit = start(wait: false)
        _ = quickQuit.begin(c)
        quickQuit.begin(b)!(true)
        quickQuit.flush(terminating: true)
        check(system.notes == [a, b] && system.items == [b, a], "quit preserves history and skips unfinished opens")
        RunLoop.main.run(until: Date().addingTimeInterval(0.05))
        check(system.notes == [a, b] && system.imports == 1, "no duplicate registration or new system import")

        let managed = try replaceBuild(with: [a, twin, c])
        let originalClears = system.clears
        let oldLink = managed.linkRegistration()!
        let oldOpen = managed.begin(twin)!
        managed.begin(d)!(true)
        managed.remove(twin)
        check(!oldLink(twin) && oldLink(a) && managed.linkRegistration()!(twin),
              "exclude only the removed target from earlier link resolutions")
        oldOpen(true)
        managed.flush(terminating: true)
        check(try disk.read() == [d, a, c] && start().files == [d, a, c],
              "late completion and fast quit cannot revive a namesake")
        check(system.notes == [c, a, d] && system.clears == originalClears && fm.fileExists(atPath: twin.path),
              "first registration preserves eligible neighbors without touching the original")
        managed.begin(twin)!(true)
        managed.settle()
        check(start().files == [twin, d, a, c], "a new explicit open records the removed URL")
        let beforeStop = managed.linkRegistration()!
        managed.enabled = false
        managed.remove(c)
        managed.enabled = true
        managed.settle()
        check(!beforeStop(a) && start().files == [twin, d, a] && system.items == [twin, d, a, c],
              "remove while off leaves the system registry untouched")

        let checking = try replaceBuild(with: [a, b, c])
        let gate = DispatchSemaphore(value: 0)
        checking.io.async { _ = gate.wait(timeout: .now() + 3) }
        checking.begin(b)!(true)
        checking.flush()
        checking.remove(b)
        gate.signal()
        checking.settle()
        check(try disk.read() == [a, c] && system.items == [a, b, c] && system.notes.isEmpty,
              "pending owner validation cannot replay a removed entry")
        checking.begin(d)!(true)
        checking.settle()
        check(system.notes == [c, a, d], "the next registration checks the updated snapshot")

        func protect(_ writable: Bool) throws {
            try fm.setAttributes([.posixPermissions: writable ? 0o700 : 0o755], ofItemAtPath: disk.directory.path)
        }
        try protect(false)
        checking.begin(b)!(true)
        checking.settle()
        check(checking.failure == .save && checking.files == [b, d, a, c], "save failure keeps live entries")
        try protect(true)
        checking.retry()
        checking.settle()
        check(try disk.read() == [b, d, a, c] && checking.failure == nil, "save retry writes the latest state")
        try protect(false)
        checking.remove(d)
        checking.remove(a)
        checking.settle()
        check(checking.failure == .remove && checking.files == [b, c], "failed removals remain visible as errors")
        try protect(true)
        let restart = start()
        check(try disk.read() == [b, d, a, c] && restart.files == [b, c] && restart.failure == .remove,
              "restart masks failed removals without losing neighbors")
        restart.retry()
        restart.settle()
        check(try disk.read() == [b, c] && restart.failure == nil && UserDefaults.standard.array(forKey: removedKey) == nil,
              "retry repairs disk and drops suppression markers")
        try protect(false)
        restart.clear()
        restart.settle()
        check(restart.failure == .clear && start().failure == .clear, "failed clear remains explicit across restarts")
        let clearCount = system.clears
        try protect(true)
        restart.retry()
        restart.settle()
        check(try disk.read() == [] && restart.failure == nil && system.clears == clearCount,
              "retry clears only local storage")

        try disk.write([b, c, d])
        try protect(false)
        let unavailable = start()
        unavailable.begin(a)!(true)
        unavailable.begin(b)!(true)
        unavailable.settle()
        unavailable.remove(b)
        unavailable.retry()
        unavailable.settle()
        check(unavailable.failure == .read && unavailable.files == [a], "read retry retains live changes on failure")
        try protect(true)
        unavailable.retry()
        unavailable.settle()
        check(try disk.read() == [a, c, d] && unavailable.failure == nil && system.imports == 1,
              "read retry merges earlier records, excluding in-session removals")
        try protect(false)
        let racing = start()
        try protect(true)
        racing.retry()
        racing.clear()
        racing.settle()
        check(try disk.read() == [] && racing.files.isEmpty && racing.failure == nil,
              "late read retry cannot undo a clear")
    }
}
