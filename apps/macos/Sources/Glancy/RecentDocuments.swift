import AppKit
#if !GLANCY_BENCH
import CryptoKit
#endif

/// Main-thread request ordering and menu. Only successful displays reach AppKit.
final class RecentDocuments: NSObject, NSMenuDelegate {
    enum Failure: String {
        case read, save, remove, clear

        var message: String {
            switch self {
            case .read: return L10n.text("recent.readFailed")
            case .save: return L10n.text("recent.saveFailed")
            case .remove: return L10n.text("recent.removeFailed")
            case .clear: return L10n.text("recent.clearFailed")
            }
        }
    }

    var statusChanged: (() -> Void)?
    private(set) var failure: Failure? {
        didSet { if failure != oldValue { statusChanged?() } }
    }

    #if GLANCY_BENCH
    func simulateFailure(_ value: Failure) { failure = value }
    let store = BenchRecentDocuments()
    #else
    private var store: NSDocumentController { .shared }
    private let file = RecentFile(directory: URL.applicationSupportDirectory
        .appendingPathComponent("org.glancy.reader.recents", isDirectory: true))
    private let io = DispatchQueue(label: "org.glancy.reader.recents")
    private var restoring = true
    private var needsImport = false
    private var files: [URL] = []
    private var canWrite = true
    private var writeVersion = 0
    private static let removedKey = "reading.recentRemoved"
    private static let clearedKey = "reading.recentCleared"
    private static let ownerKey = "reading.recentOwner"
    private var checkedOwner = false
    private var dockCheck: DockCheck?

    private final class DockCheck {
        let ready = DispatchGroup()
        var owner: Data?
        var eligible = Set<URL>()
    }

    // On the first write after an ad hoc upgrade, macOS can discard the
    // previous owner's entire list. Submit eligible older entries first so
    // the actual opens still land at the top, once each in request order.
    private func prepareDock(for opened: [URL], terminating: Bool) -> Bool {
        if checkedOwner { return true }
        if dockCheck == nil {
            let check = DockCheck()
            dockCheck = check
            io.async(group: check.ready) { [files] in
                guard let owner = RecentList.adHocOwner,
                      UserDefaults.standard.data(forKey: Self.ownerKey) != owner else { return }
                check.owner = owner
                check.eligible = RecentList.dockCandidates(files)
            }
            check.ready.notify(queue: .main) { [weak self] in
                guard let self, self.dockCheck === check else { return }
                self.flush()
            }
        }
        // Leave the whole batch pending until the metadata check completes.
        // Only quit can wait here, when the main-queue callback may never run.
        guard let check = dockCheck,
              check.ready.wait(timeout: terminating ? .distantFuture : .now()) == .success else { return false }
        dockCheck = nil
        checkedOwner = true
        guard let owner = check.owner else { return true }
        let kept = RecentList.entries(opened.reversed() + files, maximum: store.maximumRecentDocumentCount)
        for url in kept.reversed() where check.eligible.contains(url) && !opened.contains(url) {
            store.noteNewRecentDocumentURL(url)
        }
        UserDefaults.standard.set(owner, forKey: Self.ownerKey)
        return true
    }

    private func restore() {
        io.async { [weak self, file] in
            let result = Result { try file.read() }
            DispatchQueue.main.async { [weak self] in
                guard let self, self.restoring else { return }
                self.finishRestore(result)
                self.flush()
            }
        }
    }

    // If a disk update failed, hide just the discarded entries on restart.
    // Never copy the paths into preferences. A successful write retires the markers.
    private static var removed: [Data] {
        UserDefaults.standard.array(forKey: removedKey) as? [Data] ?? []
    }

    private static func removalKey(_ url: URL) -> Data {
        Data(SHA256.hash(data: Data(url.path.utf8)))
    }

    private static func markRemoved(_ url: URL) {
        var entries = removed
        let key = removalKey(url)
        guard !entries.contains(key) else { return }
        entries.append(key)
        UserDefaults.standard.set(entries, forKey: removedKey)
    }

    private func merge(_ saved: [URL], maximum: Int) {
        let excluded = Self.removed
        let kept = excluded.isEmpty ? saved : saved.filter { !excluded.contains(Self.removalKey($0)) }
        files = RecentList.entries(files + kept, maximum: maximum)
        if !excluded.isEmpty { failure = .remove }
    }

    private func finishRestore(_ result: Result<[URL]?, Error>) {
        restoring = false
        if UserDefaults.standard.bool(forKey: Self.clearedKey) {
            failure = .clear
            return
        }
        let retrying = !canWrite
        canWrite = true
        failure = nil
        switch result {
        case .success(.none):
            needsImport = true
            importIfNeeded()
        case .success(let urls?):
            merge(urls, maximum: 10)
            if retrying { save() }
        case .failure:
            canWrite = false
            failure = .read
        }
    }

    private func importIfNeeded() {
        guard needsImport, enabled, store.maximumRecentDocumentCount > 0 else { return }
        needsImport = false
        merge(store.recentDocumentURLs, maximum: store.maximumRecentDocumentCount)
        save()
    }

    private func save(removing url: URL? = nil, clearing: Bool = false) {
        guard canWrite, !needsImport else {
            // Do not replace unreadable history with a partial session.
            if let url { Self.markRemoved(url) }
            return
        }
        writeVersion += 1
        io.async { [weak self, file, files, writeVersion] in
            var problem: Failure?
            do {
                try file.write(files)
                UserDefaults.standard.removeObject(forKey: Self.clearedKey)
                UserDefaults.standard.removeObject(forKey: Self.removedKey)
            } catch {
                if clearing || UserDefaults.standard.bool(forKey: Self.clearedKey) {
                    UserDefaults.standard.set(true, forKey: Self.clearedKey)
                    UserDefaults.standard.removeObject(forKey: Self.removedKey)
                    problem = .clear
                } else {
                    if let url { Self.markRemoved(url) }
                    problem = Self.removed.isEmpty ? .save : .remove
                }
            }
            DispatchQueue.main.async { [weak self, problem] in
                guard let self, self.writeVersion == writeVersion else { return }
                self.failure = problem
            }
        }
    }
    #endif

    private final class Request {
        let url: URL
        var displayed: Bool?
        init(_ url: URL) { self.url = url }
    }

    private var selections: [URL: UUID] = [:]
    private var pending: [Request] = []
    private var scheduled = false
    private final class LinkRequest { var removed = Set<URL>() }
    private lazy var resolving = NSHashTable<LinkRequest>.weakObjects()
    private weak var opener: AppDelegate?

    var enabled: Bool {
        get { ReadingPreferences.recordsRecentDocuments }
        set {
            ReadingPreferences.recordsRecentDocuments = newValue
            if !newValue { invalidate() }
            #if !GLANCY_BENCH
            if newValue { importIfNeeded() }
            #endif
        }
    }

    // The target is not known until path and permission checks finish.
    func linkRegistration() -> ((URL) -> Bool)? {
        guard enabled else { return nil }
        let request = LinkRequest()
        resolving.add(request)
        return { [weak self] url in
            self?.resolving.contains(request) == true && !request.removed.contains(url)
        }
    }

    func begin(_ url: URL) -> ReaderSession.OpenCompletion? {
        selections[url] = nil
        guard enabled, store.maximumRecentDocumentCount > 0 else { return nil }
        let request = Request(url)
        pending.append(request)
        return { [weak self, weak request] displayed in
            guard let self, let request else { return }
            request.displayed = displayed
            // Let the window present first. Drain in request order, even if a
            // PDF finished before the Markdown that preceded it in a drop.
            guard !self.scheduled else { return }
            self.scheduled = true
            DispatchQueue.main.async { [weak self] in self?.flush() }
        }
    }

    func flush(terminating: Bool = false) {
        scheduled = false
        #if !GLANCY_BENCH
        defer { if terminating { io.sync {} } }
        if restoring {
            guard terminating else { return }
            // A very fast quit before the read callback can still have displayed a document.
            guard failure == .read || pending.contains(where: { $0.displayed == true }) else { return }
            finishRestore(io.sync { Result { try file.read() } })
        }
        #endif
        let count = terminating ? pending.count : pending.prefix { $0.displayed != nil }.count
        guard count > 0 else { return }
        let opened = pending.prefix(count).compactMap { $0.displayed == true ? $0.url : nil }
        guard !opened.isEmpty else { pending.removeFirst(count); return }
        guard enabled, store.maximumRecentDocumentCount > 0 else { invalidate(); return }
        #if !GLANCY_BENCH
        guard prepareDock(for: opened, terminating: terminating) else { return }
        #endif
        pending.removeFirst(count)
        for url in opened {
            guard enabled, store.maximumRecentDocumentCount > 0 else { return }
            store.noteNewRecentDocumentURL(url)
            #if !GLANCY_BENCH
            files = RecentList.entries([url] + files, maximum: store.maximumRecentDocumentCount)
            #endif
        }
        #if !GLANCY_BENCH
        save()
        #endif
    }

    private func invalidate() {
        resolving.removeAllObjects()
        #if !GLANCY_BENCH
        dockCheck = nil
        #endif
        selections.removeAll()
        pending.removeAll()
    }

    @objc func retry() {
        #if GLANCY_BENCH
        failure = nil
        #else
        guard let failure else { return }
        if failure == .read {
            guard !restoring else { return }
            restoring = true
            restore()
        } else {
            save()
        }
        #endif
    }

    @objc private func removeRecent(_ item: NSMenuItem) {
        if let url = item.representedObject as? URL { remove(url) }
    }

    private func remove(_ url: URL) {
        selections[url] = nil
        pending.removeAll { $0.url == url }
        for request in resolving.allObjects { request.removed.insert(url) }
        #if GLANCY_BENCH
        store.remove(url)
        #else
        dockCheck = nil
        files.removeAll { $0 == url }
        save(removing: url)
        #endif
        flush()
    }

    @objc func clear() {
        invalidate()
        store.clearRecentDocuments(nil)
        #if !GLANCY_BENCH
        restoring = false
        needsImport = false
        canWrite = true
        files.removeAll()
        save(clearing: true)
        #endif
    }

    func install(in file: NSMenu, opener: AppDelegate) {
        #if !GLANCY_BENCH
        // Rebuilding localized menus must not reload or re-import history.
        if self.opener == nil { restore() }
        #endif
        self.opener = opener
        let menu = NSMenu(title: L10n.text("menu.openRecent"))
        menu.autoenablesItems = false
        menu.delegate = self
        file.addItem(withTitle: menu.title, action: nil, keyEquivalent: "").submenu = menu
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        #if GLANCY_BENCH
        let files = store.recentDocumentURLs
        #else
        importIfNeeded()
        #endif
        let visible = RecentList.entries(files, maximum: store.maximumRecentDocumentCount)
        let removal = NSMenu(title: L10n.text("menu.removeRecent"))
        removal.autoenablesItems = false
        for url in visible {
            let name = url.lastPathComponent
            let matches = visible.filter { $0.lastPathComponent == name }
            var title = name
            if matches.count > 1 {
                let folder = url.deletingLastPathComponent().pathComponents
                var depth = 1
                while depth < folder.count && matches.contains(where: {
                    $0 != url && $0.deletingLastPathComponent().pathComponents.suffix(depth) == folder.suffix(depth)
                }) { depth += 1 }
                let suffix = NSString.path(withComponents: Array(folder.suffix(depth)))
                title = L10n.format("menu.recentItem", name, suffix)
            }
            let item = menu.addItem(withTitle: title, action: #selector(openRecent(_:)), keyEquivalent: "")
            item.toolTip = url.path
            item.representedObject = url
            item.target = self
            let remove = removal.addItem(withTitle: title, action: #selector(removeRecent(_:)), keyEquivalent: "")
            remove.toolTip = url.path
            remove.representedObject = url
            remove.target = self
        }
        if !visible.isEmpty { menu.addItem(.separator()) }
        if let failure {
            menu.addItem(withTitle: failure.message, action: nil, keyEquivalent: "").isEnabled = false
            let retry = menu.addItem(withTitle: L10n.text("common.retry"), action: #selector(retry), keyEquivalent: "")
            retry.target = self
            menu.addItem(.separator())
        }
        if !visible.isEmpty {
            let hint = L10n.text("menu.removeRecentHint")
            removal.addItem(.separator())
            removal.addItem(withTitle: hint, action: nil, keyEquivalent: "").isEnabled = false
            let item = menu.addItem(withTitle: removal.title, action: nil, keyEquivalent: "")
            item.submenu = removal
            item.setAccessibilityHelp(hint)
        }
        let clear = menu.addItem(withTitle: L10n.text("menu.clearRecent"), action: #selector(clear), keyEquivalent: "")
        clear.target = self
        clear.isEnabled = !files.isEmpty || !pending.isEmpty || failure == .read
    }

    @objc private func openRecent(_ item: NSMenuItem) {
        guard let url = item.representedObject as? URL else { return }
        // Reserve request order before the asynchronous check. A later explicit
        // open of the same URL, Clear or turning recording off supersedes it.
        let completion = begin(url)
        let token = UUID()
        selections[url] = token
        DispatchQueue.global(qos: .userInitiated).async {
            let missing = RecentList.confirmedMissing(url)
            DispatchQueue.main.async { [weak self] in
                guard let self, self.selections[url] == token, let opener = self.opener else {
                    completion?(false)
                    return
                }
                self.selections[url] = nil
                if missing {
                    completion?(false)
                    self.remove(url)
                    return
                }
                opener.openDocuments([url], recordRecent: completion != nil, reserved: completion)
            }
        }
    }
}
