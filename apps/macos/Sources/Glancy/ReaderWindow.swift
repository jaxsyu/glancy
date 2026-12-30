import AppKit
import PDFKit
import UniformTypeIdentifiers

// Only direct input may start recording again after a clear. Bounds and
// page notifications alone also fire during refresh and automatic layout.
private final class DocumentWindow: NSWindow {
    #if GLANCY_BENCH
    override var mouseLocationOutsideOfEventStream: NSPoint {
        if let probe = Probe.shared, probe.pointerWindow === self, let point = probe.pointer { return point }
        return super.mouseLocationOutsideOfEventStream
    }
    #endif

    override func makeFirstResponder(_ responder: NSResponder?) -> Bool {
        let result = super.makeFirstResponder(responder)
        (contentView as? ReaderSurface)?.updateFocus()
        return result
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if event.modifierFlags.contains(.command) {
            (windowController as? ReaderWindow)?.dismissMore(restore: true)
        }
        // Also accept the unshifted key next to minus on US keyboards.
        if event.modifierFlags.intersection([.command, .option, .shift, .control]) == .command,
           event.charactersIgnoringModifiers == "=", let reader = windowController as? ReaderWindow,
           attachedSheet == nil, reader.canZoom(inward: true) {
            reader.enlarge()
            return true
        }
        return super.performKeyEquivalent(with: event)
    }

    override func sendEvent(_ event: NSEvent) {
        #if GLANCY_BENCH
        if event.type == .scrollWheel, event.phase.contains(.began), let trace = ScrollProbe.active,
           trace.stages != nil {
            // A sample taken by the sender may precede actual window delivery.
            trace.note("windowWheelBegin", nil, event.scrollingDeltaY)
        }
        let recording = ScrollProbe.active?.live
        if recording?.mark(event, in: self) == true { return }
        let input = recording?.begin(event, in: self)
        defer { if let input { recording?.end(input, event) } }
        #endif
        if let reader = windowController as? ReaderWindow,
           let body: NSView = reader.markdown?.view ?? reader.pdf?.view {
            let previous = reader.handlingMouseDown
            if [.leftMouseDown, .rightMouseDown, .otherMouseDown].contains(event.type) {
                reader.handlingMouseDown = true
            } else if event.type == .keyDown { reader.handlingMouseDown = false }
            defer { reader.handlingMouseDown = previous }
            if let popup = reader.activePanel {
                let point = event.locationInWindow
                let inside = popup.bounds.contains(popup.convert(point, from: nil))
                if [.leftMouseDown, .rightMouseDown, .otherMouseDown].contains(event.type) {
                    if inside {
                        if reader.preferencesPanel?.controls.handleMouseDown(event) != true { super.sendEvent(event) }
                        return
                    }
                    let bar = reader.bar
                    let button: NSButton = reader.morePanel != nil ? bar.more :
                        (reader.locationPanel == nil ? bar.preferences : bar.filename)
                    let onButton = !button.isHiddenOrHasHiddenAncestor && button.bounds.contains(button.convert(point, from: nil))
                    reader.dismissPanel(restore: true)
                    if onButton || !bar.bounds.contains(bar.convert(point, from: nil)) { return }
                } else if inside && (event.type == .scrollWheel || event.type == .magnify) {
                    if event.type == .scrollWheel { popup.scrollContent(event) }
                    return
                }
            }
            let panel = reader.surface?.visibleSidebar
            let insidePanel = panel.map { $0.bounds.contains($0.convert(event.locationInWindow, from: nil)) } ?? false
            if panel?.floating == true, !insidePanel,
               [.leftMouseDown, .rightMouseDown, .otherMouseDown].contains(event.type) {
                reader.surface?.dismissOverlay()
                let bar = reader.bar
                let point = event.locationInWindow
                if !bar.bounds.contains(bar.convert(point, from: nil))
                    || bar.outline.bounds.contains(bar.outline.convert(point, from: nil)) { return }
            }
            switch event.type {
            case .scrollWheel, .magnify, .keyDown, .leftMouseDown: reader.markdown?.cancelFullScreenTransition()
            default: break
            }
            switch event.type {
            case .scrollWheel, .magnify:
                if !insidePanel, body.bounds.contains(body.convert(event.locationInWindow, from: nil)) {
                    if event.type == .magnify || event.scrollingDeltaY != 0 || event.phase == .began {
                        reader.markdown?.cancelHeading()
                    }
                    if event.type == .scrollWheel && !event.momentumPhase.isEmpty { break }
                    if event.type == .magnify, let md = reader.markdown {
                        if let canvas = contentView?.hitTest(event.locationInWindow) as? DiagramCanvas {
                            canvas.magnify(with: event)
                            return
                        }
                        md.magnify(by: event.magnification, phase: event.phase)
                        reader.preferencesPanel?.controls.refresh()
                        return
                    }
                    reader.pdf?.userMoved()
                    reader.session.history.userAction()
                }
            case .keyDown:
                // Space, Home/End, Page Up/Down and the four arrows in the body.
                let scrolling = (firstResponder as? NSView).map { $0 === body || $0.isDescendant(of: body) } == true
                    && [49, 115, 116, 119, 121, 123, 124, 125, 126].contains(event.keyCode)
                if scrolling { reader.markdown?.cancelHeading() }
                if reader.handleKey(event) { return }
                if scrolling { reader.session.history.userAction() }
            case .leftMouseDown:
                if !insidePanel, body.bounds.contains(body.convert(event.locationInWindow, from: nil)) {
                    reader.markdown?.cancelHeading()
                    reader.pdf?.userMoved()
                }
                if !insidePanel, let scroller = contentView?.hitTest(event.locationInWindow) as? NSScroller {
                    // With a temporary floor the thumb can land beyond the
                    // current TextKit extent. Let the bounded pass yield to
                    // the new viewport once it has a real text range.
                    if let markdown = reader.markdown, scroller === markdown.view.verticalScroller,
                       markdown.geometry?.provisionalHeight == nil { markdown.geometry = nil }
                    reader.session.history.userAction()
                }
            default: break
            }
            super.sendEvent(event)
            return
        }
        super.sendEvent(event)
    }
}

private final class PageErrorHint: NSTextField {
    private static let fill = MarkdownStyle.color(0xF8F8FA, 0x303135)

    override var intrinsicContentSize: NSSize {
        let label = super.intrinsicContentSize
        return NSSize(width: label.width + 24, height: max(label.height, 18) + 14)
    }

    override func draw(_ dirtyRect: NSRect) {
        let shape = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 12, yRadius: 12)
        Self.fill.setFill()
        shape.fill()
        NSColor.separatorColor.setStroke()
        shape.lineWidth = 0.75
        shape.stroke()
        let inset = (bounds.height - super.intrinsicContentSize.height) / 2
        cell?.draw(withFrame: bounds.insetBy(dx: 12, dy: inset), in: self)
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

final class ReaderWindow: NSWindowController, NSWindowDelegate, NSTextFieldDelegate, NSMenuItemValidation {
    let session: ReaderSession
    var registrationKey: URL
    var url: URL { session.url }
    var markdown: MarkdownReader? { session.markdown }
    var pdf: PDFReader? { session.pdf }
    private(set) lazy var bar = ReaderToolbar(self)
    var handlingMouseDown = false
    var preferencesPanel: ReadingPanel?
    var locationPanel: LocationPanel?
    var morePanel: MorePanel?
    weak var applicationMenu: NSMenu?
    var applicationLookup = 0
    var activePanel: ReaderPanel? {
        if let morePanel { return morePanel }
        return preferencesPanel ?? locationPanel
    }
    var field: NSTextField { bar.field }
    private var page: NSTextField { bar.page }
    var outlineButton: NSButton { bar.outline }
    var surface: ReaderSurface? { window?.contentView as? ReaderSurface }
    private(set) var announcement = ""
    private var feedbackButtons: [NSButton] {
        surface?.banner?.buttons ?? surface?.opening?.buttons ?? []
    }
    private weak var pageHint: NSTextField?
    private lazy var pageEditor: PageEditor = {
        let editor = PageEditor()
        editor.isFieldEditor = true
        return editor
    }()
    private lazy var searchEditor: SearchEditor = {
        let editor = SearchEditor()
        editor.drawsBackground = false
        editor.focusRingType = .none
        editor.isFieldEditor = true
        return editor
    }()
    private var lastQuery = ""
    private lazy var textNotice = NSTextField(wrappingLabelWithString: "")
    private(set) weak var opener: AppDelegate?
    private var presented = false
    private var liveResizeStart: NSSize?
    var pendingHeading: String?
    var closed: (() -> Void)?
    #if GLANCY_BENCH
    private static var lastProbeID = 0
    private(set) var probeFullScreen = false
    let probeID: Int = {
        ReaderWindow.lastProbeID += 1
        return ReaderWindow.lastProbeID
    }()
    var version: Int { session.revision }
    var countLabel: String { bar.count.stringValue }
    var positionHint: String { pageHint?.stringValue ?? "" }
    var pdfTextNotice: String { pdf == nil || textNotice.isHidden ? "" : textNotice.stringValue }
    private var noticeAction: NSButton? {
        feedbackButtons.first { $0.action == #selector(retryReading) || $0.action == #selector(cancelReading) }
    }
    var noticeButton: String { noticeAction?.title ?? "" }
    func enterPage(_ value: String) {
        page.stringValue = value
        page.sendAction(page.action, to: page.target)
    }
    func abandonPage(_ value: String) {
        page.selectText(nil)
        page.currentEditor()?.string = value
        page.currentEditor()?.insertTab(nil)
    }
    func turnPage(_ forward: Bool) { (forward ? bar.nextPage : bar.previousPage).performClick(nil) }
    var pageControls: [String: Any] {
        ["visible": !page.isHiddenOrHasHiddenAncestor, "input": page.stringValue, "total": bar.pages.stringValue, "hint": pageHint?.stringValue ?? "",
         "previous": bar.previousPage.isEnabled, "next": bar.nextPage.isEnabled,
         "outline": outlineButton.isEnabled, "tooltip": outlineButton.toolTip ?? ""]
    }
    func clickNotice() { noticeAction?.performClick(nil) }
    #endif

    init(url: URL, fromLink: Bool, registrationKey: URL) {
        self.registrationKey = registrationKey
        session = ReaderSession(url: url, fromLink: fromLink)
        super.init(window: nil)
    }

    func start(opener: AppDelegate, received: UInt64?, cascadeFrom: NSPoint?) {
        self.opener = opener
        session.beginOpen = { [weak opener] in opener?.recent.begin($0) }
        session.didChange = { [weak self] state in self?.present(state) }
        #if GLANCY_BENCH
        session.measured = { [weak self] received, start, prepared in
            guard let self else { return }
            Probe.shared?.loaded(self, received: received, start: start, prepared: prepared)
        }
        #endif
        session.canMove = { [weak self, weak opener] key in
            guard let self, let opener, opener.readers[self.registrationKey] === self else { return false }
            return opener.readers[key] == nil
        }
        session.didMove = { [weak self, weak opener] key in
            guard let self else { return }
            opener?.moved(self, to: key)
        }
        session.start(received: received)
        // Keep Markdown layout available for restoration without painting the
        // empty text view while the window is still off screen.
        let style: NSWindow.StyleMask = [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView]
        // The last window may have moved to another display since the cascade point was set.
        let screen = cascadeFrom.flatMap { point in NSScreen.screens.first { $0.frame.contains(point) } } ?? NSScreen.main
        let size = ReadingPreferences.windowFrame(ReadingPreferences.windowSize, fitting: screen?.visibleFrame.size)
        let content = DocumentWindow.contentRect(forFrameRect: NSRect(origin: .zero, size: size), styleMask: style)
        let w = DocumentWindow(contentRect: content, styleMask: style, backing: .buffered,
                               defer: markdown != nil, screen: screen)
        window = w
        w.titleVisibility = .hidden
        w.titlebarAppearsTransparent = true
        w.titlebarSeparatorStyle = .none
        w.collectionBehavior.insert(.fullScreenPrimary)
        w.tabbingMode = .disallowed
        w.title = url.lastPathComponent
        w.animationBehavior = .none
        w.minSize = ReadingPreferences.minimumFrame
        w.isReleasedWhenClosed = false
        w.isRestorable = false
        #if GLANCY_BENCH
        ScrollProbe.active?.configure(w)
        #endif
        w.delegate = self
        w.center()
        installControls(w)
        w.contentView?.layoutSubtreeIfNeeded()
    }

    required init?(coder: NSCoder) { nil }

    private func installControls(_ window: NSWindow) {
        guard let opener, let reader: NSView = markdown?.view ?? pdf?.view else { return }
        markdown?.changed = { [weak self] in self?.updateCount() }
        markdown?.chapterChanged = { [weak self] in self?.surface?.visibleSidebar?.scheduleUpdate() }
        if let pdf {
            pdf.view.backgroundColor = MarkdownStyle.color(0xEFF0F2, 0x202123)
            pageChanged()
            pdf.didNavigate = { [weak self] in self?.surface?.showDestination(clearance: $0) }
            pdf.changed = { [weak self] in self?.updateCount() }
            pdf.copyFailed = { [weak self] in self?.showPageHint(L10n.text("pdf.copyFailed")) }
            NotificationCenter.default.addObserver(self, selector: #selector(pdfPageChanged),
                                                   name: .PDFViewPageChanged, object: pdf.view)
            NotificationCenter.default.addObserver(self, selector: #selector(pdfScaleChanged),
                                                   name: .PDFViewScaleChanged, object: pdf.view)
        }
        textNotice.isHidden = true
        textNotice.textColor = .secondaryLabelColor
        window.contentView = ReaderSurface(opener: opener, bar: bar, reader: reader, textNotice: textNotice)
        window.initialFirstResponder = markdown?.text ?? pdf?.view
        surface?.observe(markdown?.view.contentView)
    }

    private func layoutControls() {
        surface?.needsLayout = true
        surface?.layoutSubtreeIfNeeded()
    }

    func dismissPanel(restore: Bool) {
        dismissMore(restore: restore)
        dismissLocation(restore: restore)
        dismissPreferences(restore: restore)
    }

    private func setSearching(_ visible: Bool) {
        guard bar.searching != visible else { return }
        bar.searching = visible
        if let pdf, let surface, surface.readingFocus || bar.height(for: surface.bounds.width) != bar.frame.height {
            pdf.preservePosition { layoutControls() }
        } else {
            layoutControls()
        }
    }

    func focus() {
        guard let window else { return }
        if !window.isVisible && session.revision == 0 && announcement.isEmpty {
            present(.loading)
        }
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
    }

    func windowDidResize(_ notification: Notification) { surface?.alignWindowButtons() }

    func windowWillStartLiveResize(_ notification: Notification) {
        // AppKit also brackets animated system zoom with live-resize notifications.
        guard let window, !window.styleMask.contains(.fullScreen), NSEvent.pressedMouseButtons & 1 != 0 else {
            liveResizeStart = nil
            return
        }
        liveResizeStart = window.frame.size
    }

    func windowDidEndLiveResize(_ notification: Notification) {
        defer { liveResizeStart = nil }
        guard let window, let start = liveResizeStart, !window.styleMask.contains(.fullScreen),
              window.frame.size != start else { return }
        ReadingPreferences.rememberWindowSize(window.frame.size)
    }

    func windowWillEnterFullScreen(_ notification: Notification) {
        liveResizeStart = nil
        markdown?.beginFullScreenTransition()
    }
    func windowWillExitFullScreen(_ notification: Notification) { markdown?.beginFullScreenTransition() }
    func windowDidEnterFullScreen(_ notification: Notification) {
        #if GLANCY_BENCH
        probeFullScreen = true
        #endif
        markdown?.finishFullScreenTransition()
    }

    func windowDidExitFullScreen(_ notification: Notification) {
        #if GLANCY_BENCH
        probeFullScreen = false
        #endif
        surface?.alignWindowButtons()
        markdown?.finishFullScreenTransition()
    }

    func windowDidBecomeKey(_ notification: Notification) {
        surface?.alignWindowButtons()
        #if GLANCY_BENCH
        if ScrollProbe.active?.live != nil { ScrollProbe.active?.note("focus") }
        #endif
        surface?.visibleSidebar?.scheduleHover()
        markdown?.text.schedulePointerUpdate()
        bar.updateFocus()
        preferencesPanel?.controls.updateFocus()
        session.monitor?.recheck()
        refreshExternalButton()
    }

    func windowDidResignKey(_ notification: Notification) {
        #if GLANCY_BENCH
        if ScrollProbe.active?.live != nil { ScrollProbe.active?.note("resign") }
        #endif
        surface?.visibleSidebar?.clearHover()
        dismissMore(restore: true)
        dismissLocation(restore: true)
        bar.updateFocus()
        preferencesPanel?.controls.updateFocus()
    }

    @objc private func cancelReading() {
        guard session.state == .loading else { return }
        if session.revision == 0 { window?.close() }
        else { session.cancelRefresh() }
    }

    @objc func retryReading() {
        if session.state != .loading { session.retryRead() }
    }

    @objc func foldNotice() {
        guard let banner = surface?.banner else { return }
        layoutFeedback { banner.toggle() }
    }

    @objc func locateOriginal() {
        guard let window, window.attachedSheet == nil else { return }
        let panel = NSOpenPanel()
        panel.message = L10n.text("locate.prompt")
        panel.prompt = L10n.text("locate.confirm")
        panel.allowedContentTypes = pdf != nil ? [.pdf] : ["md", "markdown"].compactMap { UTType(filenameExtension: $0) }
        panel.beginSheetModal(for: window) { [weak self, revision = session.revision] result in
            guard result == .OK, let target = panel.url, let self, self.opener != nil,
                  self.session.revision == revision else { return }
            self.session.relocate(to: target)
        }
    }

    @objc private func selectAgain() {
        guard let window, window.attachedSheet == nil else { return }
        let panel = NSOpenPanel()
        panel.message = L10n.text("open.choosePrompt")
        panel.beginSheetModal(for: window) { [weak self, revision = session.revision] result in
            guard result == .OK, let target = panel.url, let self, let opener = self.opener,
                  self.session.revision == revision else { return }
            if target.readerKey == self.registrationKey { self.session.retryRead() }
            else if opener.openDocuments([target]), revision == 0 { self.window?.close() }
        }
    }

    private func openingNotice(_ state: ReaderSession.State) -> OpeningNotice? {
        func button(_ title: String, _ action: Selector) -> NSButton {
            NSButton(title: title, target: self, action: action)
        }
        switch state {
        case .empty:
            announcement = L10n.text("open.empty")
            return OpeningNotice(announcement, symbol: "doc", buttons: [button(L10n.text("open.other"), #selector(selectAgain))])
        case .loading:
            announcement = L10n.text("open.loading")
            return OpeningNotice(announcement, symbol: "hourglass", buttons: [button(L10n.text("common.cancel"), #selector(cancelReading))])
        case .failed(let reason):
            let info = reason.explanation
            announcement = L10n.format("open.announcement", info.title, info.detail)
            let retry = button(L10n.text("common.retry"), #selector(retryReading))
            let choose = button(L10n.text("open.chooseAgain"), #selector(selectAgain))
            let external = button(L10n.text("menu.openWith"), #selector(chooseApplication))
            let buttons: [NSButton]
            switch reason {
            case .permission: buttons = [choose, retry]
            case .missing, .unreadable: buttons = [retry, choose]
            case .unknownPDF: buttons = [retry, choose, external]
            default: buttons = [external, choose, retry]
            }
            return OpeningNotice(info.title, detail: info.detail, symbol: info.symbol, buttons: buttons)
        default: return nil
        }
    }

    private func updateWarning(_ state: ReaderSession.State, in root: ReaderSurface) {
        var title = L10n.text("common.retry")
        var selector = #selector(retryReading)
        let message: String
        switch state {
        case .loading:
            message = session.writing ? L10n.text("refresh.writing") : L10n.text("refresh.updating")
            title = L10n.text("common.cancel")
            selector = #selector(cancelReading)
        case .emptyUpdate:
            message = L10n.text("refresh.empty")
            title = L10n.text("refresh.showEmpty")
        case .cancelled(false): message = L10n.text("refresh.cancelled")
        case .failed(.missing), .failed(.relocation), .cancelled(true):
            switch state {
            case .cancelled: message = L10n.text("refresh.locateCancelled")
            case .failed(.missing): message = L10n.text("refresh.missing")
            case .failed(let problem): message = L10n.format("refresh.locateFailed", problem.explanation.detail)
            default: return
            }
            title = L10n.text("locate.action")
            selector = #selector(locateOriginal)
        case .failed(.permission): message = L10n.text("refresh.permission")
        case .failed(.encoding): message = L10n.text("refresh.encoding")
        case .failed: message = L10n.text("refresh.failed")
        case .ready, .empty: return
        }
        announcement = message
        let banner = root.banner ?? UpdateBanner(owner: self)
        banner.update(message, title: title, selector: selector)
        root.banner = banner
    }

    private func layoutFeedback(_ change: () -> Void) {
        func layout() {
            change()
            layoutControls()
        }
        if let markdown { markdown.preservePosition(during: layout) }
        else if let pdf { pdf.preservePosition(during: layout) }
        else { layout() }
    }

    // Keep the reader, its editors, and the current session in place. Only
    // refresh existing feedback, without replaying document presentation.
    func refreshLanguage() {
        guard let root = surface else { return }
        bar.refreshLanguage(for: url)
        if !outlineButton.isEnabled {
            outlineButton.toolTip = pdf == nil ? L10n.text("sidebar.noHeadings") : L10n.text("sidebar.noBookmarks")
        }
        outlineButton.setAccessibilityHelp(outlineButton.toolTip)
        root.sidebar?.refreshLanguage()
        root.divider?.refreshLanguage()
        preferencesPanel?.refreshLanguage()
        root.focusExit?.refreshLanguage()
        locationPanel?.refreshLanguage()
        morePanel?.rebuild()
        markdown?.refreshLanguage(images: session.images)
        pageHint?.removeFromSuperview()
        if root.opening != nil || root.banner != nil {
            let focus = feedbackButtons.firstIndex { $0 === window?.firstResponder }
            layoutFeedback {
                if root.opening != nil { root.opening = openingNotice(session.state) }
                else { updateWarning(session.state, in: root) }
            }
            if let focus, feedbackButtons.indices.contains(focus) { window?.makeFirstResponder(feedbackButtons[focus]) }
        }
        updateCount()
        bar.needsLayout = true
    }

    private func present(_ state: ReaderSession.State) {
        guard let root = surface else { return }
        let previous = announcement
        if state != .ready || !previous.isEmpty {
            let focused = feedbackButtons.contains { $0 === window?.firstResponder }
            layoutFeedback {
                if state == .ready || state == .empty || session.revision == 0 {
                    announcement = ""
                    root.banner = nil
                    root.opening = openingNotice(state)
                } else {
                    updateWarning(state, in: root)
                }
            }
            if focused || (!presented && root.opening != nil) {
                window?.makeFirstResponder(feedbackButtons.first ?? markdown?.text ?? pdf?.view)
            }
        }
        if state == .ready || state == .empty {
            field.isEnabled = pdf?.view.document?.allowsCopying != false
            bar.search.isEnabled = field.isEnabled
            bar.preferences.isEnabled = true
            if !field.isEnabled && bar.searching { exitSearch() }
            if let markdown {
                outlineButton.isEnabled = markdown.text.model?.blocks.contains {
                    if case .heading = $0.kind { return true }
                    return false
                } == true
                outlineButton.toolTip = outlineButton.isEnabled ? L10n.text("sidebar.outline") : L10n.text("sidebar.noHeadings")
            }
        }
        if state == .ready, let markdown {
            switch markdown.restoration {
            case .section: showPageHint(L10n.text("restore.section"))
            case .fraction: showPageHint(L10n.text("restore.fraction"))
            default: showPageHint("")
            }
        }
        if state == .ready, let pdf {
            pageChanged()
            updateCount()
            surface?.observe(pdf.view.documentView?.enclosingScrollView?.contentView)
            outlineButton.isEnabled = pdf.hasBookmarks
            outlineButton.toolTip = outlineButton.isEnabled ? L10n.text("sidebar.bookmarkList") : L10n.text("sidebar.noBookmarks")
            switch pdf.restoration {
            case .invalidPage: showPageHint(L10n.format("link.pageRange", pdf.pageCount))
            case .lastPage: showPageHint(L10n.text("restore.lastPage"))
            case .approximate: showPageHint(L10n.text("restore.approximate"))
            case .exact: showPageHint("")
            }
        }
        if state == .ready || state == .empty {
            outlineButton.setAccessibilityHelp(outlineButton.toolTip)
            surface?.documentChanged()
        }
        if !presented {
            presented = true
            opener?.present(self)
            if window?.isKeyWindow != true { refreshExternalButton() }
        }
        if previous != announcement { announce(announcement) }
        if state != .loading, let pendingHeading { navigateToHeading(pendingHeading, pending: true) }
        #if GLANCY_BENCH
        switch state {
        case .empty: Probe.shared?.emptyDocument(self)
        case .failed, .emptyUpdate: Probe.shared?.error(self)
        default: break
        }
        #endif
    }

    private func announce(_ text: String) {
        guard !text.isEmpty, let window, window.isKeyWindow else { return }
        NSAccessibility.post(element: window, notification: .announcementRequested,
                             userInfo: [.announcement: text, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
    }

    func windowWillClose(_ notification: Notification) {
        #if GLANCY_BENCH
        ScrollProbe.active?.live?.detach()
        #endif
        applicationMenu?.cancelTracking()
        preferencesPanel?.controls.cancelEditing()
        dismissPanel(restore: false)
        if let pdf {
            NotificationCenter.default.removeObserver(self, name: .PDFViewPageChanged, object: pdf.view)
            NotificationCenter.default.removeObserver(self, name: .PDFViewScaleChanged, object: pdf.view)
        }
        opener = nil
        if let window, let sheet = window.attachedSheet { window.endSheet(sheet, returnCode: .cancel) }
        surface?.focusExit?.detach()
        surface?.observe(nil)
        session.close()
        field.delegate = nil
        page.delegate = nil
        window?.delegate = nil
        window?.initialFirstResponder = nil
        window?.makeFirstResponder(nil)
        window?.contentView = nil
        closed?()
        closed = nil
    }

    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        switch menuItem.action {
        case #selector(backToTop), #selector(showPreferences(_:)): return session.revision > 0
        case #selector(toggleReadingFocus):
            if surface?.readingFocus == true {
                menuItem.title = L10n.text("focus.exit")
                return true
            }
            menuItem.title = L10n.text("focus.enter")
            return session.revision > 0 && !bar.searching
        case #selector(chooseImage): return session.canChooseImage
        case #selector(showOutline(_:)):
            let hidden = surface?.visibleSidebar == nil
            if pdf == nil {
                menuItem.title = hidden ? L10n.text("menu.showOutline") : L10n.text("menu.hideOutline")
            } else {
                menuItem.title = hidden ? L10n.text("menu.showBookmarks") : L10n.text("menu.hideBookmarks")
            }
            return outlineButton.isEnabled
        case #selector(focusSearch): return field.isEnabled && !searchEditor.hasMarkedText()
        case #selector(focusPage): return pdf != nil && page.isEnabled
        case #selector(nextMatch), #selector(previous): return bar.nextHit.isEnabled && !searchEditor.hasMarkedText()
        case #selector(enlarge): return canZoom(inward: true)
        case #selector(shrink): return canZoom(inward: false)
        case #selector(resetZoom):
            menuItem.title = pdf == nil ? L10n.text("menu.resetSize") : L10n.text("pdf.fitWidth")
            return session.revision > 0
        default: return true
        }
    }

    @objc func chooseImage() {
        guard let window else { return }
        session.chooseImage { complete in
            let panel = NSOpenPanel()
            panel.message = L10n.text("open.chooseImage")
            panel.allowedContentTypes = [.png, .jpeg, .webP, .gif]
            panel.canChooseDirectories = false
            panel.allowsMultipleSelection = false
            panel.resolvesAliases = false
            panel.beginSheetModal(for: window) { response in
                complete(response == .OK ? panel.url : nil)
            }
        } mismatch: { [weak window] in
            guard let window else { return }
            let alert = NSAlert()
            alert.messageText = ImageFailure.mismatch.message
            alert.beginSheetModal(for: window)
        }
    }

    @objc private func pdfPageChanged() {
        pdf?.pageDidChange()
        pageChanged()
    }

    func pageChanged() {
        guard let pdf else { return }
        preferencesPanel?.controls.refresh()
        surface?.visibleSidebar?.scheduleUpdate()
        let number = pdf.pageNumber
        if page.currentEditor() == nil { page.stringValue = number > 0 ? String(number) : "" }
        let total = pdf.pageCount > 0 ? "/ \(pdf.pageCount)" : ""
        if bar.pages.stringValue != total {
            bar.pages.stringValue = total
            bar.needsLayout = true
            surface?.needsLayout = true
        }
        page.isEnabled = pdf.pageCount > 0
        bar.previousPage.isEnabled = number > 1
        bar.nextPage.isEnabled = number > 0 && number < pdf.pageCount
    }

    // Keep transient feedback out of the layout, including when a failed
    // refresh already has a persistent warning and a retry button.
    func showPageHint(_ message: String, invalidPage: Bool = false) {
        pageHint?.removeFromSuperview()
        guard !message.isEmpty, let root = surface else { return }
        let hint = PageErrorHint(labelWithString: message)
        if invalidPage {
            hint.font = .systemFont(ofSize: 12)
            hint.wantsLayer = true
            let shadow = NSShadow()
            shadow.shadowColor = NSColor.black.withAlphaComponent(0.20)
            shadow.shadowOffset = NSSize(width: 0, height: -3)
            shadow.shadowBlurRadius = 8
            hint.shadow = shadow
            root.showPageError(hint)
        } else {
            hint.translatesAutoresizingMaskIntoConstraints = false
            root.addSubview(hint)
            hint.font = .systemFont(ofSize: 13)
            hint.alignment = .center
            let target: NSView = markdown?.view ?? pdf?.view ?? root
            hint.centerXAnchor.constraint(equalTo: target.centerXAnchor).isActive = true
            hint.bottomAnchor.constraint(equalTo: root.bottomAnchor, constant: -18).isActive = true
            announce(message)
        }
        pageHint = hint
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak hint] in hint?.removeFromSuperview() }
    }

    @objc func turnPageButton(_ sender: NSButton) {
        guard let pdf else { return }
        window?.makeFirstResponder(pdf.view)
        if pdf.jump(pdf.pageNumber + (sender === bar.nextPage ? 1 : -1)) {
            session.history.userAction()
            showPageHint("")
        }
        pageChanged()
    }

    @objc func jump() {
        guard let pdf else { return }
        let jumped = pdf.jump(input: page.currentEditor()?.string ?? page.stringValue)
        if jumped { session.history.userAction() }
        showPageHint(jumped ? "" : L10n.format("pdf.pageRange", pdf.pageCount), invalidPage: !jumped)
        if !jumped, let editor = page.currentEditor() {
            editor.selectAll(nil)
            return
        }
        finishPage()
    }

    @objc func focusPage() {
        guard pdf != nil, page.isEnabled else { return }
        dismissPanel(restore: false)
        surface?.dismissOverlay()
        showFocusPager(true)
        page.selectText(nil)
    }

    private func showFocusPager(_ visible: Bool) {
        guard let surface, surface.readingFocus, surface.pageEntry != visible, let pdf else { return }
        surface.pageEntry = visible
        pdf.preservePosition { layoutControls() }
    }

    private func finishPage() {
        window?.makeFirstResponder(bar.searching && field.isEnabled ? field : pdf?.view)
        showFocusPager(false)
        pageChanged()
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        // AppKit still owns the field editor during this notification.
        guard obj.object as? NSTextField === page else { return }
        DispatchQueue.main.async { [weak self] in
            guard let self, self.page.currentEditor() == nil else { return }
            self.showFocusPager(false)
            self.pageChanged()
        }
    }

    @objc private func pdfScaleChanged() {
        _ = pdf?.scaleDidChange()
        preferencesPanel?.controls.refresh()
    }

    func selectZoom(_ mode: PDFReader.ZoomMode) {
        session.history.userAction()
        pdf?.setZoomMode(mode)
        preferencesPanel?.controls.refresh()
    }

    func canZoom(inward: Bool) -> Bool {
        guard session.revision > 0 else { return false }
        if let md = markdown { return ReadingPreferences.Layout.sizes.contains(md.settings.size + (inward ? 1 : -1)) }
        guard let pdf else { return false }
        return inward ? pdf.view.canZoomIn : pdf.view.canZoomOut
    }

    private func zoom(_ step: Int?) {
        guard session.revision > 0 else { return }
        if let step, !canZoom(inward: step > 0) { return }
        if let markdown {
            markdown.adjustSize(by: step)
            preferencesPanel?.controls.refresh()
        } else if let pdf {
            guard let step else { return selectZoom(.width) }
            session.history.userAction()
            pdf.zoom(inward: step > 0)
            preferencesPanel?.controls.refresh()
        }
    }

    @objc func enlarge() { zoom(1) }
    @objc func shrink() { zoom(-1) }
    @objc func resetZoom() { zoom(nil) }

    func windowWillReturnFieldEditor(_ sender: NSWindow, to client: Any?) -> Any? {
        guard let editor = client as? NSTextField else { return nil }
        if editor === page { return pageEditor }
        return editor === field ? searchEditor : nil
    }

    @objc func focusSearch() {
        guard field.isEnabled, !searchEditor.hasMarkedText() else { return }
        markdown?.cancelHeading()
        dismissPanel(restore: false)
        surface?.dismissOverlay()
        setSearching(true)
        if field.stringValue.isEmpty && !lastQuery.isEmpty {
            field.stringValue = lastQuery
            find(lastQuery)
        }
        field.selectText(nil)
        pageChanged()
    }

    @objc func nextMatch() { step(1) }
    @objc func previous() { step(-1) }

    func controlTextDidChange(_ obj: Notification) {
        guard obj.object as? NSTextField === field, !searchEditor.hasMarkedText() else { return }
        lastQuery = field.stringValue
        find(field.stringValue)
    }

    @objc func clearSearch() {
        field.stringValue = ""
        lastQuery = ""
        find("")
        field.selectText(nil)
    }

    @objc func exitSearch() {
        dismissPanel(restore: false)
        lastQuery = field.stringValue
        field.stringValue = ""
        find("")
        window?.makeFirstResponder(markdown?.text ?? pdf?.view)
        setSearching(false)
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        guard !textView.hasMarkedText() else { return false }
        switch commandSelector {
        case #selector(NSResponder.cancelOperation(_:)):
            if control === page { finishPage() } else { exitSearch() }
        case #selector(NSResponder.insertNewline(_:)), #selector(NSResponder.insertLineBreak(_:)):
            if control === page { jump() }
            else { step(NSApp.currentEvent?.modifierFlags.contains(.shift) == true ? -1 : 1) }
        case #selector(NSResponder.insertTab(_:)) where control === page:
            if field.isEnabled { focusSearch() } else { finishPage() }
        default: return false
        }
        return true
    }

    func find(_ query: String) {
        if !query.isEmpty { setSearching(true) }
        session.find(query)
        bar.layoutSearch()
    }

    private func step(_ delta: Int) {
        guard bar.nextHit.isEnabled, !searchEditor.hasMarkedText() else { return }
        session.step(delta)
        updateCount()
        if window?.firstResponder === bar.previousHit || window?.firstResponder === bar.nextHit {
            window?.makeFirstResponder(field)
        }
    }

    private func updateCount() {
        if surface?.banner != nil { surface?.needsLayout = true }
        if let md = markdown {
            bar.setResults(md.hits.count, current: md.current, searching: md.searching,
                           empty: md.query.isEmpty ? "" : L10n.text("find.none"))
        } else if let pdf {
            var message = ""
            if pdf.view.document?.allowsCopying == false {
                message = L10n.text("pdf.copyRestricted")
            } else if !pdf.query.isEmpty, !pdf.searching, pdf.hits.isEmpty {
                if pdf.textLayer == .empty { message = L10n.text("pdf.noText") }
                else if pdf.textLayer == .failed { message = L10n.text("pdf.extractionFailed") }
            }
            bar.setResults(pdf.hits.count, current: pdf.current, searching: pdf.searching,
                           empty: pdf.query.isEmpty || !message.isEmpty ? "" : L10n.text("find.none"))
            if textNotice.stringValue != message {
                textNotice.stringValue = message
                textNotice.isHidden = message.isEmpty
                pdf.preservePosition { layoutControls() }
            }
        }
    }
}

extension ReaderWindow {
    // Scope shortcuts to the document. Sheets, menu tracking and marked
    // text keep their native focus and command handling.
    func handleKey(_ event: NSEvent) -> Bool {
        guard let window, window.attachedSheet == nil,
              let body: NSView = markdown?.text ?? pdf?.view,
              event.modifierFlags.intersection([.command, .control, .option]).isEmpty,
              (window.firstResponder as? NSTextView)?.hasMarkedText() != true else { return false }
        if let preferencesPanel { return preferencesPanel.controls.handleKey(event) }
        if let locationPanel { return locationPanel.handleKey(event) }
        if let morePanel { return morePanel.handleKey(event) }
        let focus = window.firstResponder
        let shift = event.modifierFlags.contains(.shift)
        if let button = focus as? DisclosureButton, [36, 49, 76].contains(event.keyCode) {
            button.toggle()
            return true
        }
        if focus === body, markdown?.text.handleFormulaKey(event.keyCode, shift: shift) == true { return true }
        if let panel = surface?.visibleSidebar {
            if event.keyCode == 53, panel.floating || focus === panel.outline || focus === panel.locate || focus === surface?.divider {
                surface?.dismissOverlay()
                window.makeFirstResponder(bar.searching ? field : body)
                return true
            }
            if focus === panel.outline, panel.handleKey(event.keyCode) { return true }
            if let handle = surface?.divider, focus === handle, handle.handleKey(event.keyCode, shift: shift) { return true }
        }
        if [36, 76].contains(event.keyCode), field.currentEditor() != nil {
            step(shift ? -1 : 1)
            return true
        }
        if event.keyCode == 53 {
            if let banner = surface?.banner, !banner.collapsed, feedbackButtons.contains(where: { $0 === focus }) {
                foldNotice()
                window.makeFirstResponder(banner.fold)
            } else if page.currentEditor() != nil { finishPage() }
            else if bar.searching { exitSearch() }
            else if surface?.readingFocus == true { toggleReadingFocus() }
            else if focus !== body { window.makeFirstResponder(body) }
            else { return false }
            return true
        }
        if event.keyCode == 48 {
            if !shift, page.currentEditor() != nil, field.isEnabled {
                focusSearch()
                return true
            }
            let navigation = surface?.navigationOrder ?? []
            var toolbar = bar.tabOrder
            if bar.isHidden, let exit = surface?.focusExit {
                exit.reveal(for: 2.5)
                toolbar = [exit.button]
            }
            var order = surface?.visibleSidebar?.floating == true ? navigation : toolbar + navigation + feedbackButtons + [body] + (markdown?.text.blockControls ?? [])
            order.removeAll { $0.isHiddenOrHasHiddenAncestor || ($0 as? NSControl)?.isEnabled == false }
            guard !order.isEmpty else { return false }
            let index = order.firstIndex { $0 === focus || ($0 as? NSTextField)?.currentEditor() === focus }
                ?? (order.count - 1)
            let target = order[(index + (shift ? -1 : 1) + order.count) % order.count]
            if let panel = surface?.visibleSidebar, target === panel.outline { panel.focus() }
            else if target === page { focusPage() }
            else if target === field { field.selectText(nil) }
            else { window.makeFirstResponder(target) }
            return true
        }
        if [36, 76].contains(event.keyCode), let button = focus as? NSButton {
            button.performClick(nil)
            return true
        }
        guard !shift, focus === body, let scroll = markdown?.view ?? pdf?.view.documentView?.enclosingScrollView,
              [125, 126, 116, 121].contains(event.keyCode) else { return false }
        let clip = scroll.contentView
        let up = event.keyCode == 126 || event.keyCode == 116
        let distance = event.keyCode == 125 || event.keyCode == 126
            ? markdown?.settings.lineHeight ?? scroll.verticalLineScroll
            : max(1, clip.bounds.height - scroll.verticalPageScroll)
        var rect = clip.bounds
        rect.origin.y += (up == clip.isFlipped ? -1 : 1) * distance
        pdf?.userMoved()
        session.history.userAction()
        clip.scroll(to: clip.constrainBoundsRect(rect).origin)
        scroll.reflectScrolledClipView(clip)
        return true
    }
}
