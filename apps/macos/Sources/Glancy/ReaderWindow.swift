import AppKit
import PDFKit
import UniformTypeIdentifiers

// Only direct input may start recording again after a clear. Bounds and
// page notifications alone also fire during refresh and automatic layout.
private final class DocumentWindow: NSWindow {
    override func makeFirstResponder(_ responder: NSResponder?) -> Bool {
        let result = super.makeFirstResponder(responder)
        (contentView as? ReaderSurface)?.updateFocus()
        return result
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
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
        if let reader = windowController as? ReaderWindow,
           let body: NSView = reader.markdown?.view ?? reader.pdf?.view {
            if let preferences = reader.preferencesPanel {
                let point = event.locationInWindow
                let inside = preferences.bounds.contains(preferences.convert(point, from: nil))
                if [.leftMouseDown, .rightMouseDown, .otherMouseDown].contains(event.type) {
                    if inside {
                        if !preferences.controls.handleMouseDown(event) { super.sendEvent(event) }
                        return
                    }
                    let bar = reader.bar
                    let onButton = !bar.preferences.isHiddenOrHasHiddenAncestor &&
                        bar.preferences.bounds.contains(bar.preferences.convert(point, from: nil))
                    reader.dismissPreferences(restore: true)
                    if onButton || !bar.bounds.contains(bar.convert(point, from: nil)) { return }
                } else if inside && (event.type == .scrollWheel || event.type == .magnify) {
                    if event.type == .scrollWheel { preferences.scrollContent(event) }
                    return
                }
            }
            let panel = reader.surface?.visibleSidebar
            let insidePanel = panel.map { $0.bounds.contains($0.convert(event.locationInWindow, from: nil)) } ?? false
            if panel?.floating == true, !insidePanel,
               [.leftMouseDown, .rightMouseDown, .otherMouseDown].contains(event.type) {
                reader.surface?.dismissOverlay()
                return
            }
            switch event.type {
            case .scrollWheel, .magnify:
                if !insidePanel, body.bounds.contains(body.convert(event.locationInWindow, from: nil)),
                   event.type != .scrollWheel || event.momentumPhase.isEmpty {
                    if event.type == .magnify, let md = reader.markdown {
                        md.magnify(by: event.magnification, phase: event.phase)
                        reader.preferencesPanel?.controls.refresh()
                        return
                    }
                    reader.pdf?.userMoved()
                    reader.session.history.userAction()
                }
            case .keyDown:
                if reader.handleKey(event) { return }
                // Space, Home/End, Page Up/Down and the four arrows in the body.
                if let view = firstResponder as? NSView, view === body || view.isDescendant(of: body),
                   [49, 115, 116, 119, 121, 123, 124, 125, 126].contains(event.keyCode) {
                    reader.session.history.userAction()
                }
            case .leftMouseDown:
                if !insidePanel, body.bounds.contains(body.convert(event.locationInWindow, from: nil)) { reader.pdf?.userMoved() }
                if !insidePanel, contentView?.hitTest(event.locationInWindow) is NSScroller { reader.session.history.userAction() }
            default: break
            }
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
    var url: URL { session.url }
    var markdown: MarkdownReader? { session.markdown }
    var pdf: PDFReader? { session.pdf }
    private(set) lazy var bar = ReaderToolbar(self)
    var preferencesPanel: ReadingPanel?
    var field: NSTextField { bar.field }
    private var page: NSTextField { bar.page }
    var outlineButton: NSButton { bar.outline }
    var surface: ReaderSurface? { window?.contentView as? ReaderSurface }
    let status = NSTextField(labelWithString: "")
    private let notice = NSStackView()
    private let action = NSButton(title: "重试", target: nil, action: nil)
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
    private lazy var textNotice = NSTextField(labelWithString: "")
    private(set) weak var opener: AppDelegate?
    private var presented = false
    var pendingHeading: String?
    var closed: (() -> Void)?
    #if GLANCY_BENCH
    var version: Int { session.revision }
    var countLabel: String { bar.count.stringValue }
    var positionHint: String { pageHint?.stringValue ?? "" }
    var pdfTextNotice: String { pdf == nil || textNotice.isHidden ? "" : textNotice.stringValue }
    var noticeButton: String { notice.isHidden || action.isHidden ? "" : action.title }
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
        ["input": page.stringValue, "total": bar.pages.stringValue, "hint": pageHint?.stringValue ?? "",
         "previous": bar.previousPage.isEnabled, "next": bar.nextPage.isEnabled,
         "outline": outlineButton.isEnabled, "tooltip": outlineButton.toolTip ?? ""]
    }
    func clickNotice() { action.performClick(nil) }
    #endif

    init(url: URL, fromLink: Bool) {
        session = ReaderSession(url: url, fromLink: fromLink)
        super.init(window: nil)
    }

    func start(opener: AppDelegate, received: UInt64?) {
        self.opener = opener
        session.didChange = { [weak self] state in self?.present(state) }
        #if GLANCY_BENCH
        session.measured = { [weak self] received, start, prepared in
            guard let self else { return }
            Probe.shared?.loaded(self, received: received, start: start, prepared: prepared)
        }
        #endif
        session.start(received: received)
        let w = DocumentWindow(contentRect: NSRect(x: 0, y: 0, width: 860, height: 710),
                         styleMask: [.titled, .closable, .resizable, .miniaturizable, .fullSizeContentView],
                         backing: .buffered, defer: false)
        window = w
        w.titleVisibility = .hidden
        w.titlebarAppearsTransparent = true
        w.titlebarSeparatorStyle = .none
        w.collectionBehavior.insert(.fullScreenPrimary)
        w.tabbingMode = .disallowed
        w.title = url.lastPathComponent
        w.animationBehavior = .none
        w.minSize = NSSize(width: 360, height: 320)
        w.isReleasedWhenClosed = false
        w.isRestorable = false
        w.delegate = self
        w.center()
        installControls(w)
        w.contentView?.layoutSubtreeIfNeeded()
    }

    required init?(coder: NSCoder) { nil }

    private func installControls(_ window: NSWindow) {
        guard let opener, let reader: NSView = markdown?.view ?? pdf?.view else { return }
        markdown?.changed = { [weak self] in self?.updateCount() }
        if let pdf {
            pdf.view.backgroundColor = MarkdownStyle.color(0xEFF0F2, 0x202123)
            pageChanged()
            pdf.didNavigate = { [weak self] in self?.surface?.showDestination(clearance: $0) }
            pdf.changed = { [weak self] in self?.updateCount() }
            pdf.copyFailed = { [weak self] in self?.showPageHint("无法复制所选文本") }
            NotificationCenter.default.addObserver(self, selector: #selector(pdfPageChanged),
                                                   name: .PDFViewPageChanged, object: pdf.view)
            NotificationCenter.default.addObserver(self, selector: #selector(pdfScaleChanged),
                                                   name: .PDFViewScaleChanged, object: pdf.view)
        }
        status.lineBreakMode = .byTruncatingMiddle
        status.isHidden = true
        status.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        action.target = self
        notice.addArrangedSubview(status)
        notice.addArrangedSubview(action)
        notice.isHidden = true
        textNotice.isHidden = true
        textNotice.textColor = .secondaryLabelColor
        let banner = NSStackView(views: [notice, textNotice])
        banner.orientation = .vertical
        banner.alignment = .leading
        banner.spacing = 6
        banner.isHidden = true
        window.contentView = ReaderSurface(opener: opener, bar: bar, reader: reader, banner: banner)
        window.initialFirstResponder = markdown?.text ?? pdf?.view
        surface?.observe(markdown?.view.contentView)
    }

    private func layoutControls() {
        surface?.updateBanner()
        surface?.layoutSubtreeIfNeeded()
    }

    private func setSearching(_ visible: Bool) {
        guard bar.searching != visible else { return }
        bar.searching = visible
        if let pdf, let surface, bar.height(for: surface.bounds.width) != bar.frame.height {
            pdf.preservePosition { layoutControls() }
        } else {
            layoutControls()
        }
    }

    func focus() {
        guard let window else { return }
        if !window.isVisible && session.revision == 0 && status.isHidden {
            present(.loading)
        }
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
    }

    func windowDidResize(_ notification: Notification) { surface?.alignWindowButtons() }

    func windowDidExitFullScreen(_ notification: Notification) { surface?.alignWindowButtons() }

    func windowDidBecomeKey(_ notification: Notification) {
        surface?.alignWindowButtons()
        bar.updateFocus()
        preferencesPanel?.controls.updateFocus()
        session.monitor?.recheck()
    }

    func windowDidResignKey(_ notification: Notification) {
        bar.updateFocus()
        preferencesPanel?.controls.updateFocus()
    }

    @objc private func cancelReading() {
        guard session.state == .loading else { return }
        if session.revision == 0 { window?.close() }
        else { session.cancelRefresh() }
    }

    @objc private func retryReading() {
        if session.state != .loading { session.retryRead() }
    }

    private func present(_ state: ReaderSession.State) {
        let message: String
        let title: String
        switch state {
        case .loading:
            message = session.revision == 0 ? "正在加载…" : "正在更新，当前显示上次读取的内容"
            title = "取消"
        case .ready:
            message = ""
            title = ""
        case .empty:
            message = "此文件暂无内容，等待外部写入"
            title = ""
        case .emptyUpdate:
            message = "文件现在为空，当前显示上次读取的内容"
            title = "查看空版本"
        case .cancelled:
            message = "已取消更新，当前显示上次读取的内容"
            title = "重试"
        case .failed(let reason):
            if session.revision > 0 {
                message = "文件更新失败，当前显示上次读取的内容。" + reason
            } else {
                message = pdf == nil ? reason : reason + " 可从「文件」菜单用其他应用打开。"
            }
            title = "重试"
        }
        let hidden = message.isEmpty
        func layout() {
            status.stringValue = message
            status.toolTip = message
            action.action = state == .loading ? #selector(cancelReading) : #selector(retryReading)
            action.title = title
            action.isHidden = title.isEmpty
            status.isHidden = hidden
            notice.isHidden = hidden
            layoutControls()
        }
        if !hidden || !notice.isHidden {
            if let markdown { markdown.preservePosition(during: layout) }
            else if let pdf { pdf.preservePosition(during: layout) }
            else { layout() }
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
                outlineButton.toolTip = outlineButton.isEnabled ? "目录" : "此文档没有标题"
            }
        }
        if state == .ready, let markdown {
            switch markdown.restoration {
            case .section: showPageHint("原段落已变更，已定位到所在章节")
            case .fraction: showPageHint("未找到原位置，已按阅读比例定位")
            default: showPageHint("")
            }
        }
        if state == .ready, let pdf {
            pageChanged()
            updateCount()
            surface?.observe(pdf.view.documentView?.enclosingScrollView?.contentView)
            outlineButton.isEnabled = pdf.hasBookmarks
            outlineButton.toolTip = outlineButton.isEnabled ? "书签目录" : "此 PDF 没有内嵌书签"
            switch pdf.restoration {
            case .lastPage: showPageHint("页数已减少，已转到最后一页")
            case .approximate: showPageHint("无法精确恢复，已定位到原页附近")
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
        }
        if state != .loading, let pendingHeading { navigateToHeading(pendingHeading, pending: true) }
        #if GLANCY_BENCH
        switch state {
        case .empty: Probe.shared?.emptyDocument(self)
        case .failed, .emptyUpdate: Probe.shared?.error(self)
        default: break
        }
        #endif
    }

    func windowWillClose(_ notification: Notification) {
        preferencesPanel?.controls.cancelEditing()
        dismissPreferences(restore: false)
        if let pdf {
            NotificationCenter.default.removeObserver(self, name: .PDFViewPageChanged, object: pdf.view)
            NotificationCenter.default.removeObserver(self, name: .PDFViewScaleChanged, object: pdf.view)
        }
        opener = nil
        if let window, let sheet = window.attachedSheet { window.endSheet(sheet, returnCode: .cancel) }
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
        case #selector(chooseImage): return session.canChooseImage
        case #selector(showOutline(_:)):
            menuItem.title = (surface?.visibleSidebar == nil ? "显示" : "隐藏") + (pdf == nil ? "目录" : "书签")
            return outlineButton.isEnabled
        case #selector(focusSearch): return field.isEnabled && !searchEditor.hasMarkedText()
        case #selector(focusPage): return pdf != nil && page.isEnabled
        case #selector(nextMatch), #selector(previous): return bar.nextHit.isEnabled && !searchEditor.hasMarkedText()
        case #selector(enlarge): return canZoom(inward: true)
        case #selector(shrink): return canZoom(inward: false)
        case #selector(resetZoom):
            menuItem.title = pdf == nil ? "还原字号" : "适合宽度"
            return session.revision > 0
        default: return true
        }
    }

    @objc func chooseImage() {
        guard let window else { return }
        session.chooseImage { complete in
            let panel = NSOpenPanel()
            panel.message = "选择文中引用的原图，仅在当前阅读窗口中授权。"
            panel.allowedContentTypes = [.png, .jpeg, .webP]
            panel.canChooseDirectories = false
            panel.allowsMultipleSelection = false
            panel.resolvesAliases = false
            panel.beginSheetModal(for: window) { response in
                complete(response == .OK ? panel.url : nil)
            }
        } mismatch: { [weak window] in
            guard let window else { return }
            let alert = NSAlert()
            alert.messageText = ImageFailure.mismatch.rawValue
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
        let total = "/ \(pdf.pageCount)"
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
        let hint = invalidPage ? PageErrorHint(labelWithString: message) : NSTextField(labelWithString: message)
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
            hint.drawsBackground = true
            hint.backgroundColor = .windowBackgroundColor
            hint.leadingAnchor.constraint(equalTo: root.leadingAnchor, constant: 14).isActive = true
            if let pdf {
                hint.topAnchor.constraint(equalTo: pdf.view.topAnchor).isActive = true
            } else {
                hint.bottomAnchor.constraint(equalTo: root.bottomAnchor).isActive = true
            }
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
        showPageHint(jumped ? "" : "请输入 1 到 \(pdf.pageCount) 之间的整数页码", invalidPage: !jumped)
        if !jumped, let editor = page.currentEditor() {
            editor.selectAll(nil)
            return
        }
        finishPage()
    }

    @objc func focusPage() {
        guard pdf != nil, page.isEnabled else { return }
        dismissPreferences(restore: false)
        surface?.dismissOverlay()
        page.selectText(nil)
    }

    private func finishPage() {
        window?.makeFirstResponder(bar.searching && field.isEnabled ? field : pdf?.view)
        pageChanged()
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        // AppKit still owns the field editor during this notification.
        guard obj.object as? NSTextField === page else { return }
        DispatchQueue.main.async { [weak self] in self?.pageChanged() }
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
        dismissPreferences(restore: false)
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
        dismissPreferences(restore: false)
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
        if let md = markdown {
            bar.setResults(md.hits.count, current: md.current, searching: md.searching,
                           empty: md.query.isEmpty ? "" : "无匹配")
        } else if let pdf {
            var message = ""
            if pdf.view.document?.allowsCopying == false {
                message = "此 PDF 限制复制，无法查找或复制文本。"
            } else if !pdf.query.isEmpty, !pdf.searching, pdf.hits.isEmpty {
                if pdf.textLayer == .empty { message = "此文档没有可搜索的文本" }
                else if pdf.textLayer == .failed { message = "文本提取失败，可继续阅读页面。" }
            }
            bar.setResults(pdf.hits.count, current: pdf.current, searching: pdf.searching,
                           empty: pdf.query.isEmpty || !message.isEmpty ? "" : "无匹配")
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
        let focus = window.firstResponder
        let shift = event.modifierFlags.contains(.shift)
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
            if page.currentEditor() != nil { finishPage() }
            else if bar.searching { exitSearch() }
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
            var order = surface?.visibleSidebar?.floating == true ? navigation : bar.tabOrder + navigation + [action, body]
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
