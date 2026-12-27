import AppKit

/// Only pending opens live here. AppKit owns the list, including across launches.
final class RecentDocuments: NSObject, NSMenuDelegate {
    #if GLANCY_BENCH
    let store = BenchRecentDocuments()
    #else
    private var store: NSDocumentController { .shared }
    #endif

    private final class Request {
        let url: URL
        var displayed: Bool?
        init(_ url: URL) { self.url = url }
    }

    private var pending: [Request] = []
    private var scheduled = false
    private var generation = 0
    private weak var opener: AppDelegate?

    var enabled: Bool {
        get { ReadingPreferences.recordsRecentDocuments }
        set {
            ReadingPreferences.recordsRecentDocuments = newValue
            if !newValue { invalidate() }
        }
    }

    // A link may still be resolving when the user stops or clears recording.
    var currentGeneration: Int? { enabled ? generation : nil }

    func begin(_ url: URL) -> ReaderSession.OpenCompletion? {
        guard enabled else { return nil }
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
        let count = terminating ? pending.count : pending.prefix { $0.displayed != nil }.count
        guard count > 0 else { return }
        let finished = pending.prefix(count)
        pending.removeFirst(count)
        for request in finished where request.displayed == true {
            guard enabled, store.maximumRecentDocumentCount > 0 else { return }
            store.noteNewRecentDocumentURL(request.url)
        }
    }

    private func invalidate() {
        generation += 1
        pending.removeAll()
    }

    @objc func clear() {
        invalidate()
        store.clearRecentDocuments(nil)
    }

    func install(in file: NSMenu, opener: AppDelegate) {
        self.opener = opener
        let menu = NSMenu(title: L10n.text("menu.openRecent"))
        menu.autoenablesItems = false
        menu.delegate = self
        file.addItem(withTitle: menu.title, action: nil, keyEquivalent: "").submenu = menu
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        let limit = min(10, store.maximumRecentDocumentCount)
        var seen = Set<URL>()
        var visible: [URL] = []
        if limit > 0 {
            for url in store.recentDocumentURLs where url.isSupportedDocument && seen.insert(url).inserted {
                visible.append(url)
                if visible.count == limit { break }
            }
        }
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
        }
        if !visible.isEmpty { menu.addItem(.separator()) }
        let clear = menu.addItem(withTitle: L10n.text("menu.clearRecent"), action: #selector(clear), keyEquivalent: "")
        clear.target = self
        clear.isEnabled = !visible.isEmpty || !pending.isEmpty
    }

    @objc private func openRecent(_ item: NSMenuItem) {
        guard let url = item.representedObject as? URL else { return }
        opener?.openDocuments([url])
    }
}
