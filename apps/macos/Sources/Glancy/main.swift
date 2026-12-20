import AppKit

extension URL {
    static func supportsDocumentExtension(_ value: String) -> Bool {
        ["md", "markdown", "pdf"].contains(value.lowercased())
    }

    var isSupportedDocument: Bool {
        isFileURL && !hasDirectoryPath && Self.supportsDocumentExtension(pathExtension)
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private(set) var readers: [URL: ReaderWindow] = [:]
    private(set) var emptyWindow: NSWindow?
    private weak var preferredReader: ReaderWindow?
    private(set) lazy var remember = NSMenuItem(title: "记住阅读位置", action: #selector(toggleMemory), keyEquivalent: "")
    private(set) lazy var clearMemory = NSMenuItem(title: "清除阅读记录…", action: #selector(confirmClear), keyEquivalent: "")
    var externalApps: [Bool: URL] = [:] // Per format, for this launch only.
    private var cascadePoint = NSPoint.zero

    func applicationWillFinishLaunching(_ notification: Notification) {
        let theme = ReadingPreferences.theme
        NSApp.appearance = theme.appearance
        makeMenu(theme: theme)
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
        let button = NSButton(title: "打开文件", target: self, action: #selector(choose))
        button.keyEquivalent = "\r"
        let hint = NSTextField(labelWithString: "将 Markdown 或 PDF 拖到这里")
        hint.textColor = .secondaryLabelColor
        let stack = NSStackView(views: [button, hint])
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
        emptyWindow = nil
    }

    func application(_ sender: NSApplication, open urls: [URL]) {
        openDocuments(urls)
    }

    @discardableResult
    func openDocuments(_ urls: [URL], fromLink: Bool = false, heading: String? = nil) -> Bool {
        #if GLANCY_BENCH
        let received = DispatchTime.now().uptimeNanoseconds
        #else
        let received: UInt64? = nil
        #endif
        var rejected: [String] = []
        var target: ReaderWindow?
        for url in urls {
            guard url.isSupportedDocument else {
                rejected.append(url.isFileURL ? url.path : url.lastPathComponent)
                continue
            }
            target = openDocument(url, fromLink: fromLink, received: received)
            target?.navigateToHeading(heading)
        }
        if target != nil { emptyWindow?.close() }
        if !rejected.isEmpty {
            let alert = NSAlert()
            alert.messageText = "无法打开以下项目，仅支持 Markdown（.md、.markdown）和 PDF（.pdf）文件"
            alert.informativeText = rejected.joined(separator: "\n")
            if let window = target?.window ?? emptyWindow ?? NSApp.mainWindow {
                alert.beginSheetModal(for: window)
            } else {
                DispatchQueue.main.async { alert.runModal() }
            }
        }
        return target != nil
    }

    private func openDocument(_ url: URL, fromLink: Bool, received: UInt64?) -> ReaderWindow {
        let key = url.standardizedFileURL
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
        let controller = ReaderWindow(url: fromLink ? url : key, fromLink: fromLink)
        readers[key] = controller
        preferredReader = controller
        controller.closed = { [weak self, weak controller] in
            guard let self, self.readers[key] === controller else { return }
            self.readers[key] = nil
            if self.preferredReader === controller { self.preferredReader = nil }
            self.updateTitles(for: key.lastPathComponent)
        }
        controller.start(opener: self, received: received)
        if let window = controller.window {
            if readers.count > 1 {
                updateTitles(for: key.lastPathComponent)
                window.cascadeTopLeft(from: cascadePoint)
            }
            cascadePoint = NSPoint(x: window.frame.minX + 22, y: window.frame.maxY - 22)
        }
        return controller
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

    @objc private func choose() {
        let panel = NSOpenPanel()
        panel.message = "可选择一个或多个 Markdown（.md、.markdown）或 PDF（.pdf）文件。"
        panel.allowsMultipleSelection = true
        panel.begin { [weak self] response in
            if response == .OK { self?.openDocuments(panel.urls) }
        }
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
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

    @objc private func toggleMemory() {
        changeMemory(enabled: remember.state != .on)
    }

    private var alertWindow: NSWindow? {
        NSApp.keyWindow ?? NSApp.orderedWindows.first(where: { $0.isVisible && $0.canBecomeKey }) ?? emptyWindow
    }

    @objc private func confirmClear() {
        let alert = NSAlert()
        alert.messageText = "清除所有阅读记录？"
        alert.informativeText = "此操作无法撤销。当前阅读位置和记忆开关将保持不变。"
        alert.addButton(withTitle: "取消")
        alert.addButton(withTitle: "清除").hasDestructiveAction = true
        let decide: (NSApplication.ModalResponse) -> Void = { [weak self] response in
            if response == .alertSecondButtonReturn { self?.changeMemory(enabled: nil) }
        }
        if let window = alertWindow {
            alert.beginSheetModal(for: window, completionHandler: decide)
        } else {
            decide(alert.runModal())
        }
    }

    private func changeMemory(enabled: Bool?) {
        remember.isEnabled = false
        clearMemory.isEnabled = false
        for reader in readers.values { reader.session.history.forget() }
        HistoryWrites.submit { store in
            let success: Bool
            if let enabled { success = await store.setEnabled(enabled) }
            else { success = await store.clear() }
            DispatchQueue.main.async {
                self.remember.isEnabled = true
                self.clearMemory.isEnabled = true
                if success {
                    if let enabled { self.remember.state = enabled ? .on : .off }
                    return
                }
                let alert = NSAlert()
                alert.messageText = enabled == true ? "无法开启阅读位置记忆" : "未能清除阅读记录"
                alert.informativeText = "无法写入本地存储。请检查磁盘空间和访问权限后重试。"
                alert.addButton(withTitle: "知道了")
                if let window = self.alertWindow {
                    alert.beginSheetModal(for: window)
                } else { alert.runModal() }
            }
        }
    }

    private weak var themeMenu: NSMenu?

    @objc private func chooseTheme(_ sender: NSMenuItem) {
        if let theme = sender.representedObject as? ReadingPreferences.Theme { changeTheme(theme) }
    }

    func changeTheme(_ theme: ReadingPreferences.Theme) {
        guard ReadingPreferences.theme != theme else { return }
        ReadingPreferences.theme = theme
        NSApp.appearance = theme.appearance
        for item in themeMenu?.items ?? [] {
            item.state = item.representedObject as? ReadingPreferences.Theme == theme ? .on : .off
        }
        for reader in readers.values { reader.preferencesPanel?.refresh() }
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
        let themes = NSMenu(title: "主题")
        application.addItem(withTitle: themes.title, action: nil, keyEquivalent: "").submenu = themes
        themeMenu = themes
        for value in ReadingPreferences.Theme.allCases {
            let item = themes.addItem(withTitle: value.title, action: #selector(chooseTheme(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = value
            item.state = value == theme ? .on : .off
        }
        application.addItem(.separator())
        for item in [remember, clearMemory] {
            item.target = self
            item.isEnabled = false
            application.addItem(item)
        }
        Task { @MainActor in
            remember.state = await HistoryWrites.store.isEnabled ? .on : .off
            remember.isEnabled = true
            clearMemory.isEnabled = true
        }
        application.addItem(.separator())
        application.addItem(withTitle: "退出 Glancy", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        let file = menu("文件")
        file.addItem(withTitle: "打开…", action: #selector(choose), keyEquivalent: "o").target = self
        file.addItem(withTitle: "选择文中图片…", action: #selector(ReaderWindow.chooseImage), keyEquivalent: "")
        file.addItem(withTitle: "用其他应用打开…", action: #selector(ReaderWindow.chooseApplication), keyEquivalent: "")
        file.addItem(withTitle: "关闭", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        let edit = menu("编辑")
        edit.addItem(withTitle: "剪切", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "复制", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "粘贴", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "全选", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        edit.addItem(.separator())
        edit.addItem(withTitle: "查找…", action: #selector(ReaderWindow.focusSearch), keyEquivalent: "f")
        edit.addItem(withTitle: "下一个", action: #selector(ReaderWindow.nextMatch), keyEquivalent: "g")
        edit.addItem(withTitle: "上一个", action: #selector(ReaderWindow.previous), keyEquivalent: "G")
        makeDisplayMenu(menu("显示"))
        makeReadingMenu(menu("排版"))
        let windows = menu("窗口")
        windows.addItem(withTitle: "最小化", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        windows.addItem(withTitle: "缩放窗口", action: #selector(NSWindow.performZoom(_:)), keyEquivalent: "")
        windows.addItem(withTitle: "进入全屏幕", action: #selector(NSWindow.toggleFullScreen(_:)), keyEquivalent: "f")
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
