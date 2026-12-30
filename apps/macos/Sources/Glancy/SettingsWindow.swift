import AppKit
import UniformTypeIdentifiers

extension AppDelegate {
    @objc func showSettings() { presentSettings(about: false) }
    @objc func showAbout() { presentSettings(about: true) }

    private func presentSettings(about: Bool) {
        (NSApp.keyWindow?.windowController as? ReaderWindow)?.dismissMore(restore: true)
        if settings == nil { settings = SettingsController(app: self) }
        settings?.present(about: about)
    }
}

private final class SettingsWindow: NSWindow {
    override func sendEvent(_ event: NSEvent) {
        if let controller = windowController as? SettingsController, attachedSheet == nil {
            if event.type == .keyDown, event.modifierFlags.intersection([.command, .control, .option]).isEmpty,
               (firstResponder as? NSTextView)?.hasMarkedText() != true, controller.handleKey(event) { return }
            if event.type == .leftMouseDown, controller.mouseDownInForm(event) { return }
        }
        super.sendEvent(event)
    }
}

private final class SettingsSurface: NSView {
    override var isFlipped: Bool { true }
    override var mouseDownCanMoveWindow: Bool { true }
    private static let paper = MarkdownStyle.color(0xF3F4F6, 0x242528)
    private static let header = MarkdownStyle.color(0xE8F0FB, 0x323944)

    override func draw(_ dirtyRect: NSRect) {
        Self.paper.setFill()
        bounds.fill()
        if !NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast {
            NSGradient(starting: Self.header, ending: Self.paper)?
                .draw(in: NSRect(x: 0, y: 0, width: bounds.width, height: 75), angle: 90)
        }
    }
}

final class SettingsController: NSWindowController, NSWindowDelegate {
    private enum Page: Int, CaseIterable { case general, reading, privacy, about }
    private unowned let app: AppDelegate
    private weak var origin: NSWindow?
    private let root = SettingsSurface()
    private let tabs = Page.allCases.map {
        SettingsTab(frame: NSRect(x: 149 + 67 * $0.rawValue, y: 10, width: 62, height: 54))
    }
    private var page = Page.general
    private var form = PanelContent()
    private var order: [NSControl] = []
    private var reading: ReadingControls?
    private var appearances: [NSButton] = []
    private let languages: [AppLanguage?] = [nil, .simplifiedChinese, .english]
    private weak var languagePicker: NSPopUpButton?
    private var pickers: [NSPopUpButton] = []
    private weak var remoteSwitch: NSSwitch?
    private weak var recentSwitch: NSSwitch?
    private weak var recentStatus: NSTextField?
    private weak var recentRetry: NSButton?
    private weak var memorySwitch: NSSwitch?
    private weak var memoryStatus: NSTextField?
    private weak var clearButton: NSButton?
    private weak var retryButton: NSButton?
    private weak var accessButton: NSButton?
    private weak var memoryError: NSTextField?
    private var footnotes: [(NSView, CGFloat)] = []
    private weak var updateStatus: NSTextField?
    private var lookup = 0
    private(set) var keyboardNavigation = false {
        didSet { tabs.forEach { $0.needsDisplay = true } }
    }

    init(app: AppDelegate) {
        self.app = app
        let window = SettingsWindow(contentRect: NSRect(x: 0, y: 0, width: 560, height: 440),
                                    styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView],
                                    backing: .buffered, defer: false)
        super.init(window: window)
        app.recent.statusChanged = { [weak self] in self?.refreshRecent() }
        window.titleVisibility = .hidden
        window.titlebarAppearsTransparent = true
        window.titlebarSeparatorStyle = .none
        window.isReleasedWhenClosed = false
        window.isRestorable = false
        window.tabbingMode = .disallowed
        window.collectionBehavior = [.fullScreenAuxiliary]
        window.contentView = root
        window.delegate = self
        for (i, tab) in tabs.enumerated() {
            tab.tag = i
            tab.target = self
            tab.action = #selector(selectTab(_:))
            root.addSubview(tab)
        }
        configureTabs()
        show(.general)
        window.center()
    }

    private func configureTabs() {
        window?.title = L10n.text("settings.title")
        // AppKit localizes textformat.size using the system language, even with an app override.
        let readingSymbol = L10n.current == .english ? "book" : "textformat.size"
        let sections = [(L10n.text("settings.general"), "gearshape"), (L10n.text("settings.reading"), readingSymbol),
                        (L10n.text("settings.privacy"), "lock.shield"), (L10n.text("settings.about"), "info.circle")]
        for (tab, item) in zip(tabs, sections) { tab.configure(item.0, symbol: item.1) }
    }

    func refreshLanguage() {
        let focused = window?.firstResponder === languagePicker
        configureTabs()
        show(page, refreshing: true)
        // Changing the window title also resets AppKit's compact title bar.
        root.alignWindowButtons()
        if focused, let languagePicker { move(to: languagePicker) }
    }

    required init?(coder: NSCoder) { nil }

    func present(about: Bool) {
        guard let window else { return }
        if about, window.attachedSheet == nil { show(.about) }
        if let key = NSApp.keyWindow, key !== window, key.sheetParent == nil { origin = key }
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
        if NSApp.currentEvent?.type == .keyDown { keyboardNavigation = true }
    }

    func windowWillClose(_ notification: Notification) {
        let restore = window?.isKeyWindow == true
        window?.makeFirstResponder(nil)
        lookup += 1
        app.settings = nil
        if restore, let origin, origin.isVisible { origin.makeKeyAndOrderFront(nil) }
    }

    func windowDidBecomeKey(_ notification: Notification) {
        root.alignWindowButtons()
        refreshApplications()
        refreshPrivacy()
        tabs.forEach { $0.needsDisplay = true }
        form.needsDisplay = true
    }

    func windowDidResignKey(_ notification: Notification) {
        tabs.forEach { $0.needsDisplay = true }
        form.needsDisplay = true
    }

    func fitPage() {
        guard let window else { return }
        var frame = window.frame
        let height = form.frame.height + 75
        guard height != frame.height else { return }
        frame.origin.y = frame.maxY - height
        frame.size.height = height
        window.setFrame(window.constrainFrameRect(frame, to: window.screen), display: true)
        // During layout AppKit can still be using the previous page's title bar coordinates.
        root.alignWindowButtons()
    }

    @objc private func selectTab(_ sender: NSButton) {
        if let page = Page(rawValue: sender.tag) { show(page) }
    }

    private func show(_ section: Page, refreshing: Bool = false) {
        let tab = tabs[section.rawValue]
        move(to: tab)
        for item in tabs {
            item.state = item === tab ? .on : .off
            item.setAccessibilityValue(item === tab)
        }
        guard refreshing || section != page || form.superview == nil else { return }
        footnotes = []
        lookup += 1
        form.removeFromSuperview()
        order = []
        pickers = []
        appearances = []
        reading = nil
        page = section
        if section == .reading {
            let controls = ReadingControls(app: app)
            reading = controls
            form = controls.content
            order = controls.order
        } else {
            form = PanelContent(frame: NSRect(x: 0, y: 0, width: 560, height: 360))
            switch section {
            case .general:
                general()
                if window?.isKeyWindow == true { refreshApplications() }
            case .privacy: privacy()
            case .about: about()
            case .reading: break
            }
        }
        form.frame.origin.y = 75
        root.addSubview(form)
        fitPage()
        if !refreshing && window?.isVisible == true && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
            form.wantsLayer = true
            let fade = CABasicAnimation(keyPath: "opacity")
            fade.fromValue = 0
            fade.toValue = 1
            fade.duration = 0.13
            form.layer?.add(fade, forKey: "reveal")
        }
    }

    private func move(to target: NSControl) {
        if let reading, order.contains(target) { reading.move(to: target); return }
        window?.makeFirstResponder(target)
        tabs.forEach { $0.needsDisplay = true }
        form.focus = order.contains(target) ? target : nil
    }

    fileprivate func mouseDownInForm(_ event: NSEvent) -> Bool {
        keyboardNavigation = false
        form.focus = nil
        return reading?.handleMouseDown(event) ?? false
    }

    fileprivate func handleKey(_ event: NSEvent) -> Bool {
        keyboardNavigation = true
        let current = reading?.current ?? window?.firstResponder as? NSControl
        let key = event.keyCode
        if let current, order.contains(current), reading?.handleKey(event) == true { return true }
        if key == 53 { window?.performClose(nil); return true }
        if key == 48 {
            let all = (tabs + order).filter { $0.isEnabled && !$0.isHiddenOrHasHiddenAncestor }
            let i = all.firstIndex { $0 === current } ?? page.rawValue
            move(to: all[(i + (event.modifierFlags.contains(.shift) ? -1 : 1) + all.count) % all.count])
            return true
        }
        if let picker = languagePicker, current === picker, key == 125 || key == 126 {
            let index = picker.indexOfSelectedItem + (key == 125 ? 1 : -1)
            if languages.indices.contains(index) {
                picker.selectItem(at: index)
                picker.sendAction(picker.action, to: picker.target)
            }
            return true
        }
        if key == 123 || key == 124 {
            for buttons in [tabs, appearances] {
                guard let i = buttons.firstIndex(where: { $0 === current }) else { continue }
                let next = buttons[(i + (key == 123 ? -1 : 1) + buttons.count) % buttons.count]
                move(to: next)
                next.performClick(nil)
                return true
            }
        }
        if let current, key == 36 || key == 76 || (key == 49 && current is NSSwitch) {
            current.performClick(nil)
            return true
        }
        return false
    }

    @discardableResult
    private func label(_ text: String, _ y: CGFloat, x: CGFloat = 38, width: CGFloat = 320,
                       size: CGFloat = 13, weight: NSFont.Weight = .regular, note: Bool = false) -> NSTextField {
        let label = NSTextField(labelWithString: text)
        label.font = .systemFont(ofSize: size, weight: weight)
        label.frame = NSRect(x: x, y: y, width: width, height: ceil(size * 1.5))
        if note { label.textColor = MarkdownStyle.secondary }
        form.addSubview(label)
        return label
    }

    @discardableResult
    private func button(_ title: String, _ action: Selector, _ frame: NSRect, link: Bool = false) -> NSButton {
        let b = ToolbarButton(frame: frame)
        b.isBordered = false
        b.title = title
        b.font = .systemFont(ofSize: 13)
        b.target = self
        b.action = action
        b.focusRingType = .none
        b.contentTintColor = link ? .linkColor : .labelColor
        if !link { form.wells.append(frame) }
        form.addSubview(b)
        order.append(b)
        return b
    }

    private func toggle(_ title: String, _ hint: String, _ y: CGFloat, action: Selector) -> NSSwitch {
        label(title, y + 13)
        label(hint, y + 35, width: 434, size: 12, note: true)
        let control = NSSwitch(frame: NSRect(x: 484, y: y + 19, width: 38, height: 28))
        control.setAccessibilityLabel(title)
        control.target = self
        control.action = action
        control.focusRingType = .none
        form.addSubview(control)
        order.append(control)
        return control
    }
}

// MARK: - General

extension SettingsController {
    private func general() {
        form.frame.size.height = 437
        form.cards = [NSRect(x: 23, y: 14, width: 514, height: 241), NSRect(x: 23, y: 302, width: 514, height: 92)]
        form.separators = [119, 187, 348]
        label(L10n.text("settings.appearance"), 56, width: 100)
        for (i, theme) in ReadingPreferences.Theme.allCases.enumerated() {
            let b = AppearanceButton(frame: NSRect(x: 242 + i*96, y: 26, width: 88, height: 84))
            b.configure(theme)
            b.tag = i
            b.target = self
            b.action = #selector(chooseTheme(_:))
            appearances.append(b)
            form.addSubview(b)
            order.append(b)
        }
        refreshGeneral()
        let title = L10n.text("language.title")
        label(title, 142, width: 160)
        let language = NSPopUpButton(frame: NSRect(x: 335, y: 141, width: 180, height: 24))
        language.isBordered = false
        language.focusRingType = .none
        language.setAccessibilityLabel(title)
        language.addItems(withTitles: [L10n.text("language.system"), L10n.text("language.chinese"),
                                       L10n.text("language.english")])
        language.selectItem(at: languages.firstIndex(of: ReadingPreferences.language) ?? 0)
        language.target = self
        language.action = #selector(selectLanguage(_:))
        form.addSubview(language)
        form.wells.append(NSRect(x: 327, y: 139, width: 195, height: 28))
        order.append(language)
        languagePicker = language
        toggle(L10n.text("settings.rememberSidebar"), L10n.text("settings.sidebarHint"), 187,
               action: #selector(sidebar(_:))).state = ReadingPreferences.remembersSidebar ? .on : .off
        label(L10n.text("external.openWith"), 274, x: 27, weight: .semibold)
        for (index, format) in ["Markdown", "PDF"].enumerated() {
            let y = CGFloat(302 + index*46)
            label(format, y + 14)
            let picker = NSPopUpButton(frame: NSRect(x: 335, y: y + 11, width: 180, height: 24))
            picker.isBordered = false
            picker.tag = index
            picker.setAccessibilityLabel(L10n.format("external.format", format))
            picker.target = self
            picker.focusRingType = .none
            picker.action = #selector(selectApplication(_:))
            pickers.append(picker)
            order.append(picker)
            form.wells.append(NSRect(x: 327, y: y + 9, width: 195, height: 28))
            form.addSubview(picker)
        }
        label(L10n.text("external.hint"), 402, x: 27, width: 506, size: 12, note: true)
    }

    @objc private func selectLanguage(_ sender: NSPopUpButton) {
        guard languages.indices.contains(sender.indexOfSelectedItem) else { return }
        app.changeLanguage(languages[sender.indexOfSelectedItem])
    }

    @objc private func sidebar(_ control: NSSwitch) { ReadingPreferences.remembersSidebar = control.state == .on }
    @objc private func chooseTheme(_ control: NSButton) {
        let value = ReadingPreferences.Theme.allCases[control.tag]
        if value == ReadingPreferences.theme { refreshGeneral() }
        else { app.changeTheme(value) }
    }

    func refreshGeneral() {
        for (button, theme) in zip(appearances, ReadingPreferences.Theme.allCases) {
            let selected = theme == ReadingPreferences.theme
            button.state = selected ? .on : .off
            button.setAccessibilityValue(selected)
        }
    }

    func refreshReading() { reading?.refresh() }

    func refreshApplications() {
        for picker in pickers {
            let pdf = picker.tag == 1
            let types: [UTType] = pdf ? [.pdf] : [UTType(filenameExtension: "md"), UTType(filenameExtension: "markdown"),
                                                UTType("public.markdown"),
                                                UTType("net.daringfireball.markdown")].compactMap { $0 }
            let workspace = NSWorkspace.shared
            let urls = Set(types.flatMap { workspace.urlsForApplications(toOpen: $0) })
            let preferred = ReadingPreferences.externalID(pdf: pdf)
            picker.autoenablesItems = false
            picker.removeAllItems()
            picker.addItem(withTitle: L10n.text("external.none"))
            let choices = ExternalApplication.choices(urls.sorted { $0.lastPathComponent < $1.lastPathComponent })
            for application in choices {
                let item = NSMenuItem(title: application.name, action: nil, keyEquivalent: "")
                item.representedObject = application.url
                item.image = application.icon(size: 16)
                picker.menu?.addItem(item)
                if preferred == application.id { picker.select(item) }
            }
            if let preferred, !choices.contains(where: { $0.id == preferred }) {
                picker.addItem(withTitle: L10n.text("external.unavailable"))
                picker.selectItem(at: picker.numberOfItems - 1)
                picker.lastItem?.isEnabled = false
            }
        }
    }

    @objc private func selectApplication(_ picker: NSPopUpButton) {
        var id: String?
        if picker.indexOfSelectedItem != 0 {
            guard let url = picker.selectedItem?.representedObject as? URL,
                  let choice = ExternalApplication(url) else { refreshApplications(); return }
            id = choice.id
        }
        app.setExternalApplication(id, pdf: picker.tag == 1)
    }
}

// MARK: - Privacy

extension SettingsController {
    var showingPrivacy: Bool { page == .privacy && window?.isKeyWindow == true }

    private func privacy() {
        form.separators = [110, 280]
        label(L10n.text("privacy.recent"), 14, x: 27, weight: .semibold)
        recentSwitch = toggle(L10n.text("privacy.recordRecent"), L10n.text("privacy.recentHint"), 42,
                              action: #selector(toggleRecent))
        recentStatus = label("", 128, width: 298, note: true)
        recentRetry = button(L10n.text("common.retry"), #selector(retryRecent),
                             NSRect(x: 278, y: 122, width: 56, height: 30), link: true)
        button(L10n.text("privacy.clearRecent"), #selector(clearRecent),
               NSRect(x: 346, y: 122, width: 176, height: 30))
        label(L10n.text("privacy.positions"), 184, x: 27, weight: .semibold)
        memorySwitch = toggle(L10n.text("privacy.remember"), L10n.text("privacy.rememberHint"), 212,
                              action: #selector(toggleMemory))
        memoryStatus = label("", 298, width: 298, note: true)
        clearButton = button(L10n.text("privacy.clearPositions"), #selector(clear),
                             NSRect(x: 346, y: 292, width: 176, height: 30))
        memoryError = label("", 357, width: 400, size: 12)
        memoryError?.textColor = MarkdownStyle.color(0xAD301E, 0xFF998B)
        memoryError?.maximumNumberOfLines = 2
        memoryError?.cell?.wraps = true
        memoryError?.frame.size.height = 40
        retryButton = button(L10n.text("common.retry"), #selector(retry),
                             NSRect(x: 470, y: 358, width: 52, height: 29), link: true)
        accessButton = button(L10n.text("privacy.access"), #selector(requestAccess),
                              NSRect(x: 393, y: 358, width: 129, height: 29), link: true)
        let hint = label(L10n.text("privacy.rememberOff"), 343,
                         x: 27, width: 506, size: 12, note: true)
        let start = form.subviews.count
        remoteSwitch = toggle(L10n.text("privacy.remote"), L10n.text("privacy.remoteHint"), 378,
                              action: #selector(toggleRemote))
        let remoteViews = form.subviews.dropFirst(start)
        let lock = NSImageView(frame: NSRect(x: 27, y: 480, width: 25, height: 25))
        lock.image = NSImage(systemSymbolName: "lock.shield", accessibilityDescription: nil)
        lock.imageScaling = .scaleProportionallyUpOrDown
        lock.contentTintColor = .secondaryLabelColor
        form.addSubview(lock)
        let title = label(L10n.text("privacy.local"), 469, x: 65, weight: .semibold)
        let note = label(L10n.text("privacy.localHint"),
                         492, x: 65, width: 462, size: 12, note: true)
        note.cell?.wraps = true
        note.maximumNumberOfLines = 2
        note.frame.size.height = 40
        let movable: [NSView] = [hint, lock, title, note] + remoteViews
        footnotes = movable.map { ($0, $0.frame.minY) }
        refreshPrivacy()
    }

    @objc private func toggleRemote() {
        ReadingPreferences.loadsRemoteImages = remoteSwitch?.state == .on
        for reader in app.readers.values { reader.session.images?.remotePreferenceChanged() }
    }

    @objc private func toggleRecent() {
        app.recent.enabled = recentSwitch?.state == .on
    }

    @objc private func clearRecent() { app.recent.clear() }

    @objc private func retryRecent() { app.recent.retry() }

    private func refreshRecent() {
        guard page == .privacy, let recentStatus else { return }
        let failure = app.recent.failure
        recentStatus.stringValue = failure?.message ?? L10n.text("privacy.recentOff")
        recentStatus.textColor = failure == nil ? MarkdownStyle.secondary : MarkdownStyle.color(0xAD301E, 0xFF998B)
        recentStatus.frame.size.width = failure == nil ? 298 : 232
        recentStatus.cell?.wraps = true
        recentStatus.maximumNumberOfLines = 2
        let size = recentStatus.attributedStringValue.size()
        let height: CGFloat = size.width > recentStatus.bounds.width - 4 ? 38 : 20
        recentStatus.frame.size.height = height
        recentStatus.frame.origin.y = 138 - height / 2
        if failure == nil, window?.firstResponder === recentRetry, let recentSwitch { move(to: recentSwitch) }
        recentRetry?.isHidden = failure == nil
        recentRetry?.setAccessibilityHelp(failure?.message)
    }

    @objc private func toggleMemory() {
        memorySwitch?.state = app.remember.state
        app.toggleMemory()
    }

    @objc private func clear() { app.confirmClear() }

    @objc private func retry() { app.retryMemory() }

    @objc private func requestAccess() {
        guard showingPrivacy, let window, window.attachedSheet == nil,
              accessButton?.isEnabled == true, HistoryWrites.status?.canRequestAccess == true else { return }
        let alert = NSAlert()
        alert.messageText = L10n.text("privacy.accessTitle")
        alert.informativeText = L10n.text("privacy.accessInfo")
        alert.addButton(withTitle: L10n.text("common.cancel")).keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: L10n.text("privacy.confirmAccess"))
        alert.beginSheetModal(for: window) { [weak self] response in
            guard response == .alertSecondButtonReturn, let self, self.page == .privacy,
                  self.window?.isVisible == true else { return }
            self.app.retryMemory(.requestExisting)
        }
    }

    func refreshPrivacy() {
        guard page == .privacy else { return }
        let failure = app.failedMemoryAction
        let ready = !app.memoryBusy
        let unavailable = HistoryWrites.status?.unavailable == true
        let failed = failure != nil || unavailable
        let canRequest = failure == nil && HistoryWrites.status?.canRequestAccess == true
        remoteSwitch?.state = ReadingPreferences.loadsRemoteImages ? .on : .off
        refreshRecent()
        recentSwitch?.state = app.recent.enabled ? .on : .off
        memorySwitch?.state = app.remember.state
        memorySwitch?.isEnabled = app.remember.isEnabled && failure == nil
        clearButton?.isEnabled = app.clearMemory.isEnabled && failure == nil
        retryButton?.isHidden = !failed
        retryButton?.isEnabled = ready && failed
        retryButton?.frame.origin.x = canRequest ? 334 : 470
        accessButton?.isHidden = !canRequest
        accessButton?.isEnabled = ready && canRequest
        memoryError?.frame.size.width = canRequest ? 290 : 424
        memoryError?.isHidden = !failed
        let offset: CGFloat = failed ? 68 : 0
        form.frame.size.height = 550 + offset
        form.cards = [42, 212].map { NSRect(x: 23, y: $0, width: 514, height: 122) }
        if failed { form.cards.append(NSRect(x: 23, y: 346, width: 514, height: 56)) }
        form.cards.append(NSRect(x: 23, y: 378 + offset, width: 514, height: 68))
        for (view, top) in footnotes { view.frame.origin.y = CGFloat(top) + offset }
        form.needsDisplay = true
        fitPage()
        lookup += 1
        let request = lookup
        if let failure {
            memoryStatus?.stringValue = failure == .enable ? L10n.text("privacy.enableFailed") : L10n.text("privacy.clearFailed")
            switch failure {
            case .enable: memoryError?.stringValue = L10n.text("privacy.enableError")
            case .disable: memoryError?.stringValue = L10n.text("privacy.disableError")
            case .clear: memoryError?.stringValue = L10n.text("privacy.clearError")
            }
            if ready, let retryButton { move(to: retryButton) }
        } else if HistoryWrites.status?.enabled == nil {
            memoryStatus?.stringValue = ready ? L10n.text("privacy.settingsUnavailable") : L10n.text("privacy.checking")
            memoryError?.stringValue = L10n.text("privacy.checkStorage")
        } else if ready {
            if let reason = HistoryWrites.status?.failure {
                let detail: String
                switch reason {
                case .storage: detail = L10n.text("privacy.storage")
                case .key(.locked): detail = L10n.text("privacy.locked")
                case .key(.permission): detail = L10n.text("privacy.denied")
                case .key(.missing): detail = L10n.text("privacy.missing")
                case .key(.unavailable(let code)): detail = L10n.format("privacy.unavailable", Int(code))
                }
                memoryError?.stringValue = L10n.format("privacy.paused", detail)
            }
            Task { @MainActor [weak self] in
                // A completed clear invalidates this refresh before it can request a key.
                guard self?.lookup == request else { return }
                await HistoryWrites.store.checkAccess()
                let saved = await HistoryWrites.store.hasRecords
                guard let self, self.lookup == request else { return }
                self.memoryStatus?.stringValue = saved.map { $0 ? L10n.text("privacy.saved") : L10n.text("privacy.empty") }
                    ?? L10n.text("privacy.unreadable")
                self.clearButton?.isEnabled = saved != false
            }
        }
    }

    func memoryChanged(_ action: AppDelegate.MemoryAction) {
        guard page == .privacy else { return }
        if action != .enable {
            lookup += 1
            memoryStatus?.stringValue = L10n.text("privacy.cleared")
            clearButton?.isEnabled = false
        }
        if let memorySwitch { move(to: memorySwitch) }
    }
}

// MARK: - About

extension SettingsController {
    private func about() {
        form.frame.size.height = 338
        let mark = GlancyMark.view()
        mark.setFrameOrigin(NSPoint(x: 231, y: 17))
        form.addSubview(mark)
        let info = Bundle.main.infoDictionary
        let version = info?["CFBundleShortVersionString"] as? String ?? "—"
        let build = info?["CFBundleVersion"] as? String ?? "—"
        label("Glancy", 118, x: 0, width: 560, size: 25, weight: .semibold).alignment = .center
        let versionText = label(L10n.format("about.version", version, build), 155,
                                x: 0, width: 560, size: 12.5, note: true)
        versionText.alignment = .center
        versionText.isSelectable = true
        label(L10n.text("about.description"), 191, x: 0, width: 560).alignment = .center
        button(L10n.text("about.checkUpdates"), #selector(checkUpdates),
               NSRect(x: 206, y: 227, width: 148, height: 31))
        updateStatus = label("", 268, x: 0, width: 560, size: 12, note: true)
        updateStatus?.alignment = .center
        form.separators = [285]
        for (i, title) in [L10n.text("about.project"), L10n.text("about.report"), L10n.text("about.notices")].enumerated() {
            let b = button(title, #selector(aboutLink(_:)), NSRect(x: 55 + i*152, y: 297, width: 146, height: 27), link: true)
            b.tag = i
            if i < 2 {
                b.image = NSImage(systemSymbolName: "arrow.up.right", accessibilityDescription: nil)
                b.imagePosition = .imageTrailing
            }
        }
    }

    @objc private func checkUpdates() {
        let message = L10n.text("about.unavailable")
        updateStatus?.stringValue = message
        form.frame.size.height = 365
        form.separators = [312]
        for link in order.dropFirst() { link.frame.origin.y = 324 }
        form.needsDisplay = true
        fitPage()
        NSAccessibility.post(element: form, notification: .announcementRequested,
                             userInfo: [.announcement: message, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
    }

    @objc private func aboutLink(_ sender: NSButton) {
        guard let window, window.attachedSheet == nil else { return }
        move(to: sender)
        if sender.tag == 2 { showNotices(in: window); return }
        let project = "https://github.com/jaxsyu/glancy"
        guard let target = URL(string: sender.tag == 0 ? project : project + "/issues") else { return }
        WebLink.confirm(target, in: window) { [weak self] browser in
            guard let self, self.window?.isVisible == true else { return }
            guard let browser, ExternalApplication(browser) != nil else { self.browserFailed(); return }
            #if GLANCY_BENCH
            if Probe.shared?.interceptHandoff(target, original: Bundle.main.bundleURL) != false { self.browserFailed() }
            #else
            NSWorkspace.shared.open([target], withApplicationAt: browser, configuration: .init()) { [weak self] app, error in
                if error != nil || app == nil { DispatchQueue.main.async { self?.browserFailed() } }
            }
            #endif
        }
    }

    private func browserFailed() {
        guard let window, window.isVisible else { return }
        let alert = NSAlert()
        alert.messageText = L10n.text("error.browser")
        alert.addButton(withTitle: L10n.text("common.done")).keyEquivalent = "\u{1b}"
        alert.beginSheetModal(for: window)
    }

    private func showNotices(in window: NSWindow) {
        let alert = NSAlert()
        alert.messageText = L10n.text("about.noticeTitle")
        alert.informativeText = L10n.text("about.noticeInfo")
        let scroll = NSTextView.scrollableTextView()
        scroll.frame = NSRect(x: 0, y: 0, width: 415, height: 285)
        if let text = scroll.documentView as? NSTextView {
            text.isEditable = false
            text.isSelectable = true
            text.isRichText = false
            text.font = .systemFont(ofSize: 12)
            text.textContainerInset = NSSize(width: 10, height: 10)
            text.string = [("Glancy", "Glancy-LICENSE.txt"),
                           ("Swift Markdown", "NOTICE.txt"), ("Swift Markdown", "LICENSE.txt"), ("swift-cmark", "COPYING"),
                           ("Prism 1.30.0", "Prism-LICENSE.txt"), ("Mermaid 13.0.0", "Mermaid-LICENSE.txt"),
                           ("SwiftMath 1.8.1 · Latin Modern Math 1.959", "SwiftMath-LICENSE.txt")]
                .map { name, file in
                    let path = Bundle.main.url(forResource: file, withExtension: nil)
                    let body = path.flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? L10n.text("about.noticeMissing")
                    return name + " · " + file + "\n\n" + body
                }.joined(separator: "\n\n")
        }
        alert.accessoryView = scroll
        alert.addButton(withTitle: L10n.text("common.done")).keyEquivalent = "\u{1b}"
        alert.beginSheetModal(for: window)
    }
}

#if GLANCY_BENCH
extension SettingsController {
    func inspect(_ action: String, pasteboard: NSPasteboard) -> [String: Any] {
        guard let window else { return [:] }
        if let sheet = window.attachedSheet, ["dismiss", "confirm"].contains(action) {
            window.endSheet(sheet, returnCode: action == "confirm" ? .alertSecondButtonReturn : .cancel)
        } else if let index = ["tab general", "tab reading", "tab privacy", "tab about"].firstIndex(of: action) {
            tabs[index].performClick(nil)
        } else if let picker = languagePicker,
                  let index = languages.firstIndex(where: { "language " + ($0?.rawValue ?? "system") == action }) {
            picker.selectItem(at: index)
            picker.sendAction(picker.action, to: picker.target)
        } else if let selector = ["clearPositions": #selector(clear), "clearRecent": #selector(clearRecent),
                                  "retry": #selector(retry), "access": #selector(requestAccess)][action] {
            order.first { $0.action == selector && !$0.isHidden }?.performClick(nil)
        } else if !action.isEmpty, let button = (tabs + order.compactMap { $0 as? NSButton }).first(where: {
            !($0 is NSPopUpButton) && $0.title == action && !$0.isHidden
        }) {
            button.performClick(nil)
        } else if action == "remote" {
            remoteSwitch?.performClick(nil)
        } else if action == "recent" {
            recentSwitch?.performClick(nil)
        } else if action == "memory" {
            memorySwitch?.performClick(nil)
        } else if action == "sidebar" {
            order.first { $0 is NSSwitch }?.performClick(nil)
        } else if action == "missing" {
            app.setExternalApplication("org.glancy.bench.absent", pdf: false)
            refreshApplications()
        } else if action.hasPrefix("pick") {
            let parts = action.split(separator: " ")
            let picker = pickers[parts[1] == "md" ? 0 : 1]
            if parts[2] == "none" || picker.numberOfItems > 1 {
                picker.selectItem(at: parts[2] == "none" ? 0 : 1)
            }
            picker.sendAction(picker.action, to: picker.target)
        }
        let editor = window.firstResponder as? NSTextView
        let focus = reading?.current ?? window.firstResponder as? NSControl
        let popup = pickers.flatMap { $0.itemArray.compactMap { $0.representedObject as? URL } }
        var result: [String: Any] = ["open": window.isVisible, "number": window.windowNumber,
            "selected": tabs.filter { $0.state == .on }.map(\.title),
            "appearance": appearances.filter { $0.state == .on }.map(\.title),
            "page": tabs[page.rawValue].title, "width": window.frame.width, "key": window.isKeyWindow,
            "tab": tabs.first { $0 === focus }?.title ?? "", "input": editor?.string ?? "",
            "length": editor?.selectedRange().length ?? 0, "sidebar": ReadingPreferences.remembersSidebar,
            "theme": ReadingPreferences.theme.title, "pdfPage": ReadingPreferences.pdfFitPage,
            "remote": remoteSwitch?.state == .on,
            "recent": recentSwitch?.state == .on,
            "recentRetry": recentRetry?.isHidden == false,
            "recentStatus": recentStatus?.stringValue ?? "",
            "memory": memorySwitch?.state == .on, "history": memoryStatus?.stringValue ?? "",
            "clear": clearButton?.isEnabled == true, "error": memoryError?.isHidden == false,
            "ready": !app.memoryBusy, "sheet": window.attachedSheet != nil,
            "failure": memoryError?.isHidden == false ? memoryError?.stringValue ?? "" : "",
            "retry": retryButton?.isEnabled == true, "canToggle": memorySwitch?.isEnabled == true,
            "access": accessButton?.isEnabled == true && accessButton?.isHidden == false,
            "update": updateStatus?.stringValue ?? "", "apps": pickers.map { $0.titleOfSelectedItem ?? "" },
            "choices": pickers.map { $0.numberOfItems }, "excludesSelf": popup.allSatisfy { ExternalApplication($0) != nil }]
        result["language"] = ReadingPreferences.language?.rawValue ?? "system"
        result["systemLanguage"] = L10n.system.rawValue
        result["currentLanguage"] = L10n.current.rawValue
        result["buttonCenters"] = [NSWindow.ButtonType.closeButton, .miniaturizeButton, .zoomButton]
            .compactMap { window.standardWindowButton($0) }.map { $0.convert($0.bounds, to: root).midY }
        result["buttons"] = order.compactMap { $0 as? NSButton }.filter { !$0.isHidden }.map(\.title)
        result["clipped"] = form.clippedLabels
        if let picker = languagePicker {
            result["languageItems"] = picker.itemTitles
            result["languageTitle"] = picker.titleOfSelectedItem
            result["languageHint"] = picker.accessibilityHelp() ?? ""
            result["menus"] = NSApp.mainMenu?.items.map(\.title)
            result["commands"] = NSApp.mainMenu?.items.flatMap { $0.submenu?.items.map(\.title) ?? [] }
            result["tabs"] = tabs.map(\.title)
            result["languageLabel"] = picker.accessibilityLabel()
            result["languageFocused"] = focus === picker
        }
        if let reading { result["controls"] = reading.inspect(action) }
        if let sheet = window.attachedSheet {
            func labels(_ node: NSView) -> [String] {
                if let button = node as? NSButton { return [button.title] }
                if let text = node as? NSTextField { return [text.stringValue] }
                if let text = node as? NSTextView {
                    if action == "copyNotices", page == .about, !text.isFieldEditor, text.isSelectable, !text.isEditable {
                        text.selectAll(nil)
                        pasteboard.clearContents()
                        if text.writeSelection(to: pasteboard, types: text.writablePasteboardTypes) {
                            result["copy"] = pasteboard.string(forType: .string)
                        }
                        text.moveToEndOfDocument(nil)
                    }
                    return [String(text.string.prefix(100))]
                }
                return node.subviews.flatMap(labels)
            }
            result["labels"] = sheet.contentView.map(labels)
        }
        return result
    }
}
#endif
