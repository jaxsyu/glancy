import AppKit

extension URL {
    // Standardizing the whole URL can change a system alias when the file
    // appears or disappears. Only normalize the containing directory.
    var readerKey: URL {
        deletingLastPathComponent().standardizedFileURL.appendingPathComponent(lastPathComponent, isDirectory: false)
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private(set) var readers: [URL: ReaderWindow] = [:]
    private(set) var emptyWindow: NSWindow?
    private(set) var rejectedWindow: NSWindow?
    private weak var openButton: NSButton?
    private weak var dropHint: NSTextField?
    private var rejectedNames: [String] = []
    let recent = RecentDocuments()
    private weak var preferredReader: ReaderWindow?
    private(set) lazy var remember = NSMenuItem(title: "", action: #selector(toggleMemory), keyEquivalent: "")
    private(set) lazy var clearMemory = NSMenuItem(title: "", action: #selector(confirmClear), keyEquivalent: "")
    var settings: SettingsController?
    var failedMemoryAction: MemoryAction?
    var memoryBusy = true
    private var cascadePoint = NSPoint.zero

    func applicationWillFinishLaunching(_ notification: Notification) {
        #if GLANCY_BENCH
        if ProcessInfo.processInfo.environment["GLANCY_BENCH_DIR"] != nil && Probe.shared == nil { exit(2) }
        #endif
        L10n.apply(ReadingPreferences.language)
        let theme = ReadingPreferences.theme
        NSApp.appearance = theme.appearance
        makeMenu(theme: theme)
        observeMemory()
        #if GLANCY_BENCH
        Probe.shared?.install(self)
        #endif
    }

    func applicationShouldOpenUntitledFile(_ sender: NSApplication) -> Bool {
        if readers.isEmpty { showEmptyWindow() }
        return false
    }

    private func showEmptyWindow() {
        if let emptyWindow {
            emptyWindow.makeKeyAndOrderFront(nil)
            return
        }
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 320),
                              styleMask: [.titled, .closable, .miniaturizable], backing: .buffered, defer: false)
        window.title = "Glancy"
        window.isReleasedWhenClosed = false
        window.isRestorable = false
        window.tabbingMode = .disallowed
        window.delegate = self
        let root = FileDropView(opener: self)
        window.contentView = root
        let button = NSButton(title: L10n.text("open.file"), target: self, action: #selector(choose))
        button.keyEquivalent = "\r"
        button.controlSize = .large
        button.bezelColor = .controlAccentColor
        button.image = NSImage(systemSymbolName: "folder", accessibilityDescription: nil)
        button.imagePosition = .imageLeading
        button.font = .systemFont(ofSize: 14, weight: .medium)
        button.widthAnchor.constraint(equalToConstant: 136).isActive = true
        let mark = GlancyMark.view()
        mark.widthAnchor.constraint(equalToConstant: GlancyMark.size.width).isActive = true
        mark.heightAnchor.constraint(equalToConstant: GlancyMark.size.height).isActive = true
        mark.setAccessibilityElement(false)
        let hint = NSTextField(labelWithString: L10n.text("open.drop"))
        hint.textColor = .secondaryLabelColor
        openButton = button
        dropHint = hint
        let stack = NSStackView(views: [mark, button, hint])
        stack.spacing = 12
        stack.setCustomSpacing(24, after: mark)
        stack.orientation = .vertical
        stack.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: root.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: root.centerYAnchor)
        ])
        window.initialFirstResponder = button
        emptyWindow = window
        window.center()
        window.makeKeyAndOrderFront(nil)
        #if GLANCY_BENCH
        Probe.shared?.empty(window)
        #endif
    }

    func windowWillClose(_ notification: Notification) {
        if notification.object as? NSWindow === rejectedWindow {
            rejectedWindow = nil
            rejectedNames = []
        } else { emptyWindow = nil }
    }

    // CFBundleDocumentTypes has no NSDocumentClass. AppKit delivers file
    // events here in preference to openFile/openFiles, including on cold launch.
    func application(_ sender: NSApplication, open urls: [URL]) {
        openDocuments(urls)
    }

    @discardableResult
    func openDocuments(_ urls: [URL], fromLink: Bool = false, heading: String? = nil,
                       pdfPage: (() -> Int?)? = nil, recordRecent: Bool = true, reserved: ReaderSession.OpenCompletion? = nil) -> Bool {
        #if GLANCY_BENCH
        let received = DispatchTime.now().uptimeNanoseconds
        #else
        let received: UInt64? = nil
        #endif
        var rejected: [String] = []
        var target: ReaderWindow?
        for url in urls {
            guard url.isSupportedDocument else {
                rejected.append(url.lastPathComponent)
                continue
            }
            target = openDocument(url, fromLink: fromLink, received: received)
            if recordRecent { target?.session.requestedOpen(reserved: reserved) }
            if target?.pdf != nil { target?.navigateToPDFPage(pdfPage) }
            else { target?.navigateToHeading(heading) }
        }
        if target != nil { emptyWindow?.close() }
        if !rejected.isEmpty { showRejected(rejected) }
        return target != nil
    }

    // A batch error must never put a modal sheet over a readable document.
    private func showRejected(_ names: [String]) {
        let window = rejectedWindow ?? NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 340),
            styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = "Glancy"
        window.isReleasedWhenClosed = false
        window.isRestorable = false
        window.minSize = NSSize(width: 360, height: 320)
        window.delegate = self
        rejectedNames = names
        updateRejection(in: window)
        if rejectedWindow == nil { window.center() }
        rejectedWindow = window
        window.makeKeyAndOrderFront(nil)
    }

    private func updateRejection(in window: NSWindow) {
        let root = FileDropView(opener: self)
        window.contentView = root
        let button = NSButton(title: L10n.text("open.chooseAgain"), target: self, action: #selector(choose))
        button.keyEquivalent = "\r"
        let files = rejectedNames.joined(separator: L10n.text("open.fileSeparator"))
        let notice = OpeningNotice(L10n.text("open.unsupported"), detail: L10n.format("open.unsupportedDetail", files),
                                   symbol: "doc", buttons: [button])
        notice.frame = root.bounds
        notice.autoresizingMask = [.width, .height]
        root.addSubview(notice)
        window.initialFirstResponder = button
    }

    private func openDocument(_ url: URL, fromLink: Bool, received: UInt64?) -> ReaderWindow {
        let key = url.readerKey
        if let controller = readers[key] {
            preferredReader = controller
            controller.focus()
            #if GLANCY_BENCH
            Probe.shared?.focused(controller)
            #endif
            return controller
        }
        // Keep the canonical path for O_NOFOLLOW_ANY even if the registry key
        // uses a system alias such as /tmp.
        let controller = ReaderWindow(url: fromLink ? url : url.standardizedFileURL, fromLink: fromLink,
                                      registrationKey: key)
        readers[key] = controller
        preferredReader = controller
        controller.closed = { [weak self, weak controller] in
            guard let self, let controller else { return }
            let key = controller.registrationKey
            guard self.readers[key] === controller else { return }
            self.readers[key] = nil
            if self.preferredReader === controller { self.preferredReader = nil }
            self.updateTitles(for: key.lastPathComponent)
        }
        let cascade = readers.count > 1 ? cascadePoint : nil
        controller.start(opener: self, received: received, cascadeFrom: cascade)
        if let window = controller.window {
            if let cascade {
                updateTitles(for: key.lastPathComponent)
                window.cascadeTopLeft(from: cascade)
            }
            cascadePoint = NSPoint(x: window.frame.minX + 22, y: window.frame.maxY - 22)
        }
        return controller
    }

    func moved(_ reader: ReaderWindow, to key: URL) {
        let oldKey = reader.registrationKey
        guard readers[oldKey] === reader, readers[key] == nil else { return }
        readers[oldKey] = nil
        reader.registrationKey = key
        readers[key] = reader
        reader.window?.title = reader.url.lastPathComponent
        reader.bar.updateName(reader.url)
        reader.locationPanel?.update(reader.url)
        reader.applicationMenu?.cancelTracking()
        reader.refreshExternalButton()
        updateTitles(for: oldKey.lastPathComponent)
        updateTitles(for: reader.url.lastPathComponent)
    }

    func present(_ reader: ReaderWindow) {
        guard let window = reader.window, !window.isVisible, !window.isMiniaturized else { return }
        // A slower first read must not take focus back from a later request.
        if let front = preferredReader?.window, front !== window, front.isVisible {
            window.order(.below, relativeTo: front.windowNumber)
        } else {
            window.makeKeyAndOrderFront(nil)
        }
    }

    private func updateTitles(for name: String) {
        let matches = readers.values.filter { $0.window?.title == name }
        for reader in matches {
            reader.window?.subtitle = matches.count > 1 ? reader.url.deletingLastPathComponent().path : ""
        }
    }

    @objc func choose() {
        (NSApp.keyWindow?.windowController as? ReaderWindow)?.dismissMore(restore: true)
        let panel = NSOpenPanel()
        panel.message = L10n.text("open.prompt")
        panel.allowsMultipleSelection = true
        #if GLANCY_BENCH
        if let probe = Probe.shared {
            panel.directoryURL = probe.sampleHome
            probe.documentPicker = panel
        }
        #endif
        panel.begin { [weak self] response in
            self?.finishChoosing(response == .OK ? panel.urls : [])
        }
    }

    func finishChoosing(_ urls: [URL]) {
        guard !urls.isEmpty, openDocuments(urls), urls.allSatisfy(\.isSupportedDocument) else { return }
        rejectedWindow?.close()
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        recent.flush(terminating: true)
        ReadingPreferences.flush()
        for reader in readers.values { reader.session.history.save(final: true) }
        guard let writes = HistoryWrites.last else { return .terminateNow }
        // AppKit waits in a nested modal loop, possibly inside a main-queue
        // event. A main-queue task cannot reliably finish that same event.
        let reply = { sender.reply(toApplicationShouldTerminate: true) }
        Task.detached {
            await writes.value
            RunLoop.main.perform(inModes: [.modalPanel, .default]) { reply() }
        }
        return .terminateLater
    }

    private weak var themeMenu: NSMenu?

    @objc private func chooseTheme(_ sender: NSMenuItem) {
        if let theme = sender.representedObject as? ReadingPreferences.Theme { changeTheme(theme) }
    }

    func changeTheme(_ theme: ReadingPreferences.Theme) {
        guard ReadingPreferences.theme != theme else { return }
        ReadingPreferences.theme = theme
        NSApp.appearance = theme.appearance
        settings?.refreshGeneral()
        for item in themeMenu?.items ?? [] {
            item.state = item.representedObject as? ReadingPreferences.Theme == theme ? .on : .off
        }
        for reader in readers.values { reader.preferencesPanel?.controls.refresh() }
    }

    func changeLanguage(_ preference: AppLanguage?) {
        ReadingPreferences.language = preference
        guard L10n.apply(preference) else { return }
        makeMenu(theme: ReadingPreferences.theme)
        settings?.refreshLanguage()
        openButton?.title = L10n.text("open.file")
        dropHint?.stringValue = L10n.text("open.drop")
        if let rejectedWindow { updateRejection(in: rejectedWindow) }
        for reader in readers.values { reader.refreshLanguage() }
    }

    private func makeMenu(theme: ReadingPreferences.Theme) {
        let main = NSMenu()
        func menu(_ title: String) -> NSMenu {
            let item = main.addItem(withTitle: title, action: nil, keyEquivalent: "")
            let menu = NSMenu(title: title)
            item.submenu = menu
            return menu
        }
        let application = menu("Glancy")
        application.autoenablesItems = false
        application.addItem(withTitle: L10n.text("menu.settings"), action: #selector(showSettings), keyEquivalent: ",").target = self
        application.addItem(.separator())
        let themes = NSMenu(title: L10n.text("menu.theme"))
        application.addItem(withTitle: themes.title, action: nil, keyEquivalent: "").submenu = themes
        themeMenu = themes
        for value in ReadingPreferences.Theme.allCases {
            let item = themes.addItem(withTitle: value.title, action: #selector(chooseTheme(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = value
            item.state = value == theme ? .on : .off
        }
        application.addItem(.separator())
        // Reuse the observed menu items, including their current busy and check states.
        remember.title = L10n.text("privacy.remember")
        clearMemory.title = L10n.text("privacy.clearPositions")
        for item in [remember, clearMemory] {
            if let previous = item.menu { previous.removeItem(item) }
            else { item.target = self; item.isEnabled = false }
            application.addItem(item)
        }
        application.addItem(.separator())
        application.addItem(withTitle: L10n.text("menu.quit"), action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        let file = menu(L10n.text("menu.file"))
        file.addItem(withTitle: L10n.text("menu.open"), action: #selector(choose), keyEquivalent: "o").target = self
        recent.install(in: file, opener: self)
        file.addItem(withTitle: L10n.text("menu.chooseImage"), action: #selector(ReaderWindow.chooseImage), keyEquivalent: "")
        file.addItem(withTitle: L10n.text("menu.openWith"), action: #selector(ReaderWindow.chooseApplication), keyEquivalent: "")
        file.addItem(withTitle: L10n.text("common.close"), action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        let edit = menu(L10n.text("menu.edit"))
        edit.addItem(withTitle: L10n.text("menu.cut"), action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: L10n.text("common.copy"), action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: L10n.text("menu.paste"), action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: L10n.text("menu.selectAll"), action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        edit.addItem(.separator())
        edit.addItem(withTitle: L10n.text("menu.find"), action: #selector(ReaderWindow.focusSearch), keyEquivalent: "f")
        edit.addItem(withTitle: L10n.text("find.next"), action: #selector(ReaderWindow.nextMatch), keyEquivalent: "g")
        edit.addItem(withTitle: L10n.text("find.previous"), action: #selector(ReaderWindow.previous), keyEquivalent: "G")
        makeDisplayMenu(menu(L10n.text("menu.view")))
        makeReadingMenu(menu(L10n.text("menu.typography")))
        let windows = menu(L10n.text("menu.window"))
        windows.addItem(withTitle: L10n.text("menu.minimize"), action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        windows.addItem(withTitle: L10n.text("menu.zoom"), action: #selector(NSWindow.performZoom(_:)), keyEquivalent: "")
        windows.addItem(withTitle: L10n.text("menu.fullScreen"), action: #selector(NSWindow.toggleFullScreen(_:)), keyEquivalent: "f")
            .keyEquivalentModifierMask = [.command, .control]
        NSApp.windowsMenu = windows
        NSApp.mainMenu = main
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.regular)
app.run()
