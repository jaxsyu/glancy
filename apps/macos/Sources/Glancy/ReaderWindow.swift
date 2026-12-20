import AppKit
import PDFKit
import UniformTypeIdentifiers

// Only direct input may start recording again after a clear. Bounds and
// page notifications alone also fire during refresh and automatic layout.
private final class DocumentWindow: NSWindow {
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
            switch event.type {
            case .scrollWheel, .magnify:
                if body.bounds.contains(body.convert(event.locationInWindow, from: nil)),
                   event.type != .scrollWheel || event.momentumPhase.isEmpty {
                    if event.type == .magnify, let md = reader.markdown {
                        md.magnify(by: event.magnification, phase: event.phase)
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
                if body.bounds.contains(body.convert(event.locationInWindow, from: nil)) { reader.pdf?.userMoved() }
                if contentView?.hitTest(event.locationInWindow) is NSScroller { reader.session.history.userAction() }
            default: break
            }
        }
        super.sendEvent(event)
    }
}

final class ReaderWindow: NSWindowController, NSWindowDelegate, NSSearchFieldDelegate, NSMenuItemValidation {
    let session: ReaderSession
    var url: URL { session.url }
    var markdown: MarkdownReader? { session.markdown }
    var pdf: PDFReader? { session.pdf }
    let field = NSSearchField()
    let status = NSTextField(labelWithString: "")
    private let notice = NSStackView()
    private let action = NSButton(title: "重试", target: nil, action: nil)
    private let page = NSTextField()
    private let pages = NSTextField(labelWithString: "")
    lazy var outlineButton = button("list.bullet", "目录", #selector(showOutline(_:)))
    private lazy var previousPage = button("chevron.left", "上一页", #selector(turnPageButton(_:)))
    private lazy var nextPage = button("chevron.right", "下一页", #selector(turnPageButton(_:)))
    private lazy var zoomMenu = NSPopUpButton(frame: .zero, pullsDown: false)
    private weak var pageHint: NSTextField?
    private lazy var previousHit = button("chevron.up", "上一个", #selector(previous))
    private lazy var nextHit = button("chevron.down", "下一个", #selector(nextMatch))
    private lazy var smaller = button("minus.magnifyingglass", "缩小", #selector(shrink))
    private lazy var larger = button("plus.magnifyingglass", "放大", #selector(enlarge))
    private lazy var searchEditor: SearchEditor = {
        let editor = SearchEditor()
        editor.isFieldEditor = true
        return editor
    }()
    private var lastQuery = ""
    private var returnToSearch = false
    private let count = NSTextField(labelWithString: "")
    private lazy var textNotice = NSTextField(labelWithString: "")
    private(set) weak var opener: AppDelegate?
    private var presented = false
    var pendingHeading: String?
    var closed: (() -> Void)?
    #if GLANCY_BENCH
    var version: Int { session.revision }
    var countLabel: String { count.stringValue }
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
    func turnPage(_ forward: Bool) { (forward ? nextPage : previousPage).performClick(nil) }
    func selectZoom(_ mode: PDFReader.ZoomMode) {
        zoomMenu.selectItem(at: mode.rawValue)
        zoomMenu.sendAction(zoomMenu.action, to: zoomMenu.target)
    }
    var pageControls: [String: Any] {
        ["input": page.stringValue, "total": pages.stringValue, "hint": pageHint?.stringValue ?? "",
         "previous": previousPage.isEnabled, "next": nextPage.isEnabled,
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
                         styleMask: [.titled, .closable, .resizable, .miniaturizable],
                         backing: .buffered, defer: false)
        window = w
        w.contentView = FileDropView(opener: opener)
        w.tabbingMode = .disallowed
        w.title = url.lastPathComponent
        w.animationBehavior = .none
        w.minSize = NSSize(width: 540, height: 320)
        w.isReleasedWhenClosed = false
        w.isRestorable = false
        w.delegate = self
        w.center()
        installControls(w)
        w.contentView?.layoutSubtreeIfNeeded()
    }

    required init?(coder: NSCoder) { nil }

    private func button(_ symbol: String, _ title: String, _ action: Selector) -> NSButton {
        let b = NSButton(image: NSImage(systemSymbolName: symbol, accessibilityDescription: title)!,
                         target: self, action: action)
        b.bezelStyle = .texturedRounded
        b.toolTip = title
        return b
    }

    private func installControls(_ window: NSWindow) {
        guard let root = window.contentView, let reader: NSView = markdown?.view ?? pdf?.view else { return }
        let bar = NSStackView()
        bar.spacing = pdf == nil ? 6 : 4
        bar.orientation = .horizontal
        markdown?.changed = { [weak self] in self?.updateCount() }
        outlineButton.isEnabled = false
        bar.addArrangedSubview(outlineButton)
        if let pdf {
            bar.addArrangedSubview(previousPage)
            page.target = self
            page.action = #selector(jump)
            page.delegate = self
            page.alignment = .center
            page.setAccessibilityLabel("当前页")
            page.widthAnchor.constraint(equalToConstant: 46).isActive = true
            page.toolTip = "输入页码并回车"
            bar.addArrangedSubview(page)
            bar.addArrangedSubview(pages)
            bar.addArrangedSubview(nextPage)
            bar.addArrangedSubview(smaller)
            zoomMenu.addItems(withTitles: ["适合宽度", "适合页面", "手动"])
            zoomMenu.target = self
            zoomMenu.action = #selector(selectZoomMode)
            zoomMenu.toolTip = "PDF 缩放模式"
            zoomMenu.setAccessibilityLabel("PDF 缩放模式")
            zoomMenu.controlSize = .small
            zoomMenu.widthAnchor.constraint(equalToConstant: 90).isActive = true
            zoomMenu.isEnabled = false
            bar.addArrangedSubview(zoomMenu)
            bar.addArrangedSubview(larger)
            smaller.isEnabled = false
            larger.isEnabled = false
            pageChanged()
            pdf.changed = { [weak self] in self?.updateCount() }
            pdf.copyFailed = { [weak self] in self?.showPageHint("无法复制所选文本") }
            NotificationCenter.default.addObserver(self, selector: #selector(pdfPageChanged),
                                                   name: .PDFViewPageChanged, object: pdf.view)
            NotificationCenter.default.addObserver(self, selector: #selector(pdfScaleChanged),
                                                   name: .PDFViewScaleChanged, object: pdf.view)
        }
        let spacer = NSView()
        bar.addArrangedSubview(spacer)
        count.textColor = .secondaryLabelColor
        count.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        bar.addArrangedSubview(count)
        field.placeholderString = "查找"
        field.delegate = self
        field.setAccessibilityLabel("在文档中查找")
        field.isEnabled = false
        previousHit.isEnabled = false
        nextHit.isEnabled = false
        let searchWidth = field.widthAnchor.constraint(equalToConstant: 174)
        if pdf != nil {
            field.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            searchWidth.priority = .init(500)
        } else {
            searchWidth.priority = .defaultHigh
        }
        searchWidth.isActive = true
        field.widthAnchor.constraint(greaterThanOrEqualToConstant: 80).isActive = true
        bar.addArrangedSubview(field)
        bar.addArrangedSubview(previousHit)
        bar.addArrangedSubview(nextHit)
        status.lineBreakMode = .byTruncatingMiddle
        status.isHidden = true
        status.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        action.target = self
        notice.addArrangedSubview(status)
        notice.addArrangedSubview(action)
        notice.isHidden = true
        let top = NSStackView(views: [bar, notice])
        if pdf != nil {
            textNotice.isHidden = true
            textNotice.textColor = .secondaryLabelColor
            top.addArrangedSubview(textNotice)
        }
        top.orientation = .vertical
        top.alignment = .leading
        top.spacing = 6
        for item in [top, reader] {
            item.translatesAutoresizingMaskIntoConstraints = false
            root.addSubview(item)
        }
        NSLayoutConstraint.activate([
            top.topAnchor.constraint(equalTo: root.topAnchor, constant: 8),
            top.leadingAnchor.constraint(equalTo: root.leadingAnchor, constant: 14),
            top.trailingAnchor.constraint(equalTo: root.trailingAnchor, constant: -14),
            bar.widthAnchor.constraint(equalTo: top.widthAnchor),
            notice.widthAnchor.constraint(lessThanOrEqualTo: top.widthAnchor),
            reader.topAnchor.constraint(equalTo: top.bottomAnchor, constant: 8),
            reader.bottomAnchor.constraint(equalTo: root.bottomAnchor),
            reader.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            reader.trailingAnchor.constraint(equalTo: root.trailingAnchor)
        ])
        window.initialFirstResponder = markdown?.text ?? pdf?.view
        if pdf != nil { window.recalculateKeyViewLoop() }
    }

    func focus() {
        guard let window else { return }
        if !window.isVisible && session.revision == 0 && status.isHidden {
            present(.loading)
        }
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
    }

    func windowDidBecomeKey(_ notification: Notification) {
        session.monitor?.recheck()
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
            window?.contentView?.layoutSubtreeIfNeeded()
        }
        if !hidden || !notice.isHidden {
            if let markdown { markdown.preservePosition(during: layout) }
            else if let pdf { pdf.preservePosition(during: layout) }
            else { layout() }
        }
        if state == .ready || state == .empty {
            field.isEnabled = pdf?.view.document?.allowsCopying != false
            if !field.isEnabled && field.currentEditor() != nil { window?.makeFirstResponder(pdf?.view) }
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
            zoomMenu.isEnabled = true
            updateZoom()
            outlineButton.isEnabled = pdf.hasBookmarks
            outlineButton.toolTip = outlineButton.isEnabled ? "书签目录" : "此 PDF 没有内嵌书签"
            switch pdf.restoration {
            case .lastPage: showPageHint("页数已减少，已转到最后一页")
            case .approximate: showPageHint("无法精确恢复，已定位到原页附近")
            case .exact: showPageHint("")
            }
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
        if let pdf {
            NotificationCenter.default.removeObserver(self, name: .PDFViewPageChanged, object: pdf.view)
            NotificationCenter.default.removeObserver(self, name: .PDFViewScaleChanged, object: pdf.view)
        }
        opener = nil
        if let window, let sheet = window.attachedSheet { window.endSheet(sheet, returnCode: .cancel) }
        session.close()
        field.delegate = nil
        window?.delegate = nil
        window?.initialFirstResponder = nil
        window?.makeFirstResponder(nil)
        window?.contentView = nil
        closed?()
        closed = nil
    }

    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        switch menuItem.action {
        case #selector(chooseImage): return session.canChooseImage
        case #selector(showOutline(_:)):
            menuItem.title = pdf == nil ? "显示目录" : "显示书签"
            return outlineButton.isEnabled
        case #selector(focusSearch): return field.isEnabled && !searchEditor.hasMarkedText()
        case #selector(focusPage): return pdf != nil && page.isEnabled
        case #selector(nextMatch), #selector(previous): return nextHit.isEnabled && !searchEditor.hasMarkedText()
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
        let number = pdf.pageNumber
        if page.currentEditor() == nil { page.stringValue = number > 0 ? String(number) : "" }
        pages.stringValue = "/ \(pdf.pageCount)"
        page.isEnabled = pdf.pageCount > 0
        previousPage.isEnabled = number > 1
        nextPage.isEnabled = number > 0 && number < pdf.pageCount
    }

    // Keep transient feedback out of the layout, including when a failed
    // refresh already has a persistent warning and a retry button.
    func showPageHint(_ message: String) {
        pageHint?.removeFromSuperview()
        guard !message.isEmpty, let root = window?.contentView else { return }
        let hint = NSTextField(labelWithString: message)
        hint.drawsBackground = true
        hint.backgroundColor = .windowBackgroundColor
        hint.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(hint)
        hint.leadingAnchor.constraint(equalTo: root.leadingAnchor, constant: 14).isActive = true
        if let pdf {
            hint.topAnchor.constraint(equalTo: pdf.view.topAnchor).isActive = true
        } else {
            hint.bottomAnchor.constraint(equalTo: root.bottomAnchor).isActive = true
        }
        pageHint = hint
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak hint] in hint?.removeFromSuperview() }
    }

    @objc private func turnPageButton(_ sender: NSButton) {
        guard let pdf else { return }
        window?.makeFirstResponder(pdf.view)
        if pdf.jump(pdf.pageNumber + (sender === nextPage ? 1 : -1)) {
            session.history.userAction()
            showPageHint("")
        }
        pageChanged()
    }

    @objc func jump() {
        guard let pdf else { return }
        let jumped = pdf.jump(input: page.currentEditor()?.string ?? page.stringValue)
        if jumped { session.history.userAction() }
        showPageHint(jumped ? "" : "请输入 1 到 \(pdf.pageCount) 之间的整数页码")
        if !jumped, let editor = page.currentEditor() {
            editor.selectAll(nil)
            return
        }
        finishPage()
    }

    @objc func focusPage() {
        guard pdf != nil, page.isEnabled else { return }
        returnToSearch = field.currentEditor() != nil
        page.selectText(nil)
    }

    private func finishPage() {
        let searching = returnToSearch || !field.stringValue.isEmpty
        window?.makeFirstResponder(searching && field.isEnabled ? field : pdf?.view)
        returnToSearch = false
        pageChanged()
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        // AppKit still owns the field editor during this notification.
        guard obj.object as? NSTextField === page else { return }
        returnToSearch = false
        DispatchQueue.main.async { [weak self] in self?.pageChanged() }
    }

    private func updateZoom() {
        guard let pdf else { return }
        smaller.isEnabled = canZoom(inward: false)
        larger.isEnabled = canZoom(inward: true)
        zoomMenu.selectItem(at: pdf.zoomMode.rawValue)
        if pdf.zoomMode == .manual {
            zoomMenu.selectedItem?.title = String(format: "手动 %.0f%%", pdf.view.scaleFactor * 100)
        } else {
            zoomMenu.item(at: PDFReader.ZoomMode.manual.rawValue)?.title = "手动"
        }
    }
    @objc private func pdfScaleChanged() {
        if pdf?.scaleDidChange() == true { updateZoom() }
    }
    @objc private func selectZoomMode() {
        guard let mode = PDFReader.ZoomMode(rawValue: zoomMenu.indexOfSelectedItem) else { return }
        session.history.userAction()
        pdf?.setZoomMode(mode)
        updateZoom()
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
        } else if let pdf {
            session.history.userAction()
            if let step { pdf.zoom(inward: step > 0) } else { pdf.setZoomMode(.width) }
            updateZoom()
        }
    }

    @objc func enlarge() { zoom(1) }
    @objc func shrink() { zoom(-1) }
    @objc func resetZoom() { zoom(nil) }

    func windowWillReturnFieldEditor(_ sender: NSWindow, to client: Any?) -> Any? {
        (client as? NSSearchField) === field ? searchEditor : nil
    }

    @objc func focusSearch() {
        guard field.isEnabled, !searchEditor.hasMarkedText() else { return }
        if field.stringValue.isEmpty && !lastQuery.isEmpty {
            field.stringValue = lastQuery
            find(lastQuery)
        }
        field.selectText(nil)
    }

    @objc func nextMatch() { step(1) }
    @objc func previous() { step(-1) }

    func controlTextDidChange(_ obj: Notification) {
        guard obj.object as? NSTextField === field, !searchEditor.hasMarkedText() else { return }
        lastQuery = field.stringValue
        find(field.stringValue)
    }

    private func exitSearch() {
        lastQuery = field.stringValue
        field.stringValue = ""
        find("")
        window?.makeFirstResponder(markdown?.text ?? pdf?.view)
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
            window?.makeFirstResponder(field.isEnabled ? field : pdf?.view)
        default: return false
        }
        return true
    }

    func find(_ query: String) {
        session.find(query)
    }

    private func step(_ delta: Int) {
        guard nextHit.isEnabled, !searchEditor.hasMarkedText() else { return }
        session.step(delta)
        updateCount()
    }

    private func updateCount() {
        let available = (markdown?.hits.count ?? pdf?.hits.count ?? 0) > 0
        previousHit.isEnabled = available
        nextHit.isEnabled = available
        if let md = markdown {
            let total = md.hits.count
            if md.query.isEmpty { count.stringValue = "" }
            else if md.searching { count.stringValue = "查找中…" }
            else if total == 0 { count.stringValue = "无匹配" }
            else if md.current < 0 { count.stringValue = "共 \(total) 处" }
            else { count.stringValue = "\(md.current + 1) / \(total)" }
        } else if let pdf {
            var message = ""
            var value = ""
            if pdf.view.document?.allowsCopying == false {
                message = "此 PDF 限制复制，无法查找或复制文本。"
            } else if !pdf.query.isEmpty, pdf.view.document != nil {
                if pdf.searching && pdf.hits.isEmpty { value = "查找中…" }
                else if !pdf.hits.isEmpty {
                    value = pdf.current < 0 ? "共 \(pdf.hits.count) 处" : "\(pdf.current + 1) / \(pdf.hits.count)"
                } else if pdf.textLayer == .empty { message = "此文档没有可搜索的文本" }
                else if pdf.textLayer == .failed { message = "文本提取失败，可继续阅读页面。" }
                else { value = "无匹配" }
            }
            count.stringValue = value
            if textNotice.stringValue != message {
                textNotice.stringValue = message
                textNotice.isHidden = message.isEmpty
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
        let focus = window.firstResponder
        let shift = event.modifierFlags.contains(.shift)
        if [36, 76].contains(event.keyCode), field.currentEditor() != nil {
            step(shift ? -1 : 1)
            return true
        }
        if event.keyCode == 53 {
            if page.currentEditor() != nil { finishPage() }
            else if field.currentEditor() != nil || !field.stringValue.isEmpty { exitSearch() }
            else if focus !== body { window.makeFirstResponder(body) }
            else { return false }
            return true
        }
        if event.keyCode == 48 {
            // The page editor and search editor are adjacent in both directions.
            var order: [NSView] = [outlineButton]
            if pdf != nil { order += [previousPage, nextPage, smaller, zoomMenu, larger, page] }
            order += [field, previousHit, nextHit, action, body]
            order.removeAll { $0.isHiddenOrHasHiddenAncestor || ($0 as? NSControl)?.isEnabled == false }
            guard !order.isEmpty else { return false }
            let index = order.firstIndex { $0 === focus || ($0 as? NSTextField)?.currentEditor() === focus }
                ?? (order.count - 1)
            let target = order[(index + (shift ? -1 : 1) + order.count) % order.count]
            if target === page { focusPage() }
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
