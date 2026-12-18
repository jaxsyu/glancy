import AppKit
import PDFKit
import ReaderCore

private enum Snapshot {
    case markdown(ReadingDocument, NSAttributedString)
    case pdf(PDFDocument)

    static func read(_ url: URL) throws -> Snapshot {
        let data = try Data(contentsOf: url)
        guard !data.isEmpty else { throw ReadError.empty }
        if url.pathExtension.lowercased() == "pdf" { return .pdf(try PassivePDF.open(data)) }
        guard let source = String(data: data, encoding: .utf8) else { throw ReadError.invalid }
        let model = ReadingDocument(markdown: source)
        guard !model.blocks.isEmpty else { throw ReadError.empty }
        return .markdown(model, MarkdownStyle.render(model, file: url))
    }
}

final class ReaderWindow: NSWindowController, NSWindowDelegate, NSSearchFieldDelegate {
    let url: URL
    private(set) var markdown: MarkdownReader?
    private(set) var pdf: PDFReader?
    let field = NSSearchField()
    let status = NSTextField(labelWithString: "")
    private let page = NSTextField()
    private let pages = NSTextField(labelWithString: "")
    private let count = NSTextField(labelWithString: "")
    private var monitor: FileMonitor?
    private var revision = 0
    private var presented = false
    private let loader = DispatchQueue(label: "org.glancy.read", qos: .userInitiated)
    var closed: (() -> Void)?
    #if GLANCY_BENCH
    var interceptLoad: ((@escaping () -> Void) -> Void)?
    private(set) var version = 0
    var countLabel: String { count.stringValue }
    #endif

    init(url: URL, received: UInt64? = nil) {
        self.url = url
        super.init(window: nil)
        monitor = FileMonitor(url) { [weak self] in self?.reload() }
        reload(received: received)
        if url.pathExtension.lowercased() == "pdf" {
            pdf = PDFReader()
        } else {
            markdown = MarkdownReader()
        }
        let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 860, height: 710),
                         styleMask: [.titled, .closable, .resizable, .miniaturizable],
                         backing: .buffered, defer: false)
        window = w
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

    private func installControls(_ window: NSWindow) {
        guard let root = window.contentView, let reader: NSView = markdown?.view ?? pdf?.view else { return }
        let bar = NSStackView()
        bar.spacing = 6
        bar.orientation = .horizontal
        func button(_ symbol: String, _ title: String, _ action: Selector) -> NSButton {
            let b = NSButton(image: NSImage(systemSymbolName: symbol, accessibilityDescription: title)!,
                             target: self, action: action)
            b.bezelStyle = .texturedRounded
            b.toolTip = title
            return b
        }
        markdown?.changed = { [weak self] in self?.updateCount() }
        if let pdf {
            page.target = self
            page.action = #selector(jump)
            page.alignment = .center
            page.widthAnchor.constraint(equalToConstant: 46).isActive = true
            page.toolTip = "输入页码并回车"
            bar.addArrangedSubview(page)
            bar.addArrangedSubview(pages)
            bar.addArrangedSubview(button("minus.magnifyingglass", "缩小", #selector(shrink)))
            bar.addArrangedSubview(button("plus.magnifyingglass", "放大", #selector(enlarge)))
            pdf.changed = { [weak self] in self?.updateCount() }
            NotificationCenter.default.addObserver(self, selector: #selector(pageChanged),
                                                   name: .PDFViewPageChanged, object: pdf.view)
        }
        let spacer = NSView()
        bar.addArrangedSubview(spacer)
        count.textColor = .secondaryLabelColor
        count.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        bar.addArrangedSubview(count)
        field.placeholderString = "查找"
        field.delegate = self
        field.widthAnchor.constraint(equalToConstant: 174).isActive = true
        bar.addArrangedSubview(field)
        bar.addArrangedSubview(button("chevron.up", "上一个", #selector(previous)))
        bar.addArrangedSubview(button("chevron.down", "下一个", #selector(nextMatch)))
        status.textColor = .systemOrange
        status.lineBreakMode = .byTruncatingMiddle
        status.isHidden = true
        let top = NSStackView(views: [bar, status])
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
            status.widthAnchor.constraint(lessThanOrEqualTo: top.widthAnchor),
            reader.topAnchor.constraint(equalTo: top.bottomAnchor, constant: 8),
            reader.bottomAnchor.constraint(equalTo: root.bottomAnchor),
            reader.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            reader.trailingAnchor.constraint(equalTo: root.trailingAnchor)
        ])
        window.initialFirstResponder = markdown?.text ?? pdf?.view
    }

    private func reload(received: UInt64? = nil) {
        revision += 1
        let ticket = revision
        #if GLANCY_BENCH
        let start = DispatchTime.now().uptimeNanoseconds
        #endif
        loader.async { [weak self, url] in
            let result = autoreleasepool { Result { try Snapshot.read(url) } }
            #if GLANCY_BENCH
            let prepared = DispatchTime.now().uptimeNanoseconds
            #endif
            let commit = { [weak self] in
                guard let self, self.revision == ticket else { return }
                func presentOnce() {
                    if !self.presented {
                        self.presented = true
                        self.window?.makeKeyAndOrderFront(nil)
                    }
                }
                switch result {
                case .success(let snapshot):
                    self.status.isHidden = true
                    switch snapshot {
                    case let .markdown(model, content):
                        self.markdown?.display(model, content: content)
                    case let .pdf(doc):
                        self.pdf?.display(doc)
                        self.pageChanged()
                        if !self.field.stringValue.isEmpty { self.find(self.field.stringValue) }
                    }
                    presentOnce()
                    #if GLANCY_BENCH
                    self.version += 1
                    Probe.shared?.loaded(self, received: received, start: start, prepared: prepared)
                    #endif
                case .failure(let error):
                    self.status.stringValue = error.localizedDescription
                    self.status.isHidden = false
                    presentOnce()
                    #if GLANCY_BENCH
                    Probe.shared?.error(self)
                    #endif
                }
            }
            DispatchQueue.main.async { [weak self] in
                #if GLANCY_BENCH
                if let intercept = self?.interceptLoad { intercept(commit); return }
                #endif
                commit()
            }
        }
    }

    func windowWillClose(_ notification: Notification) {
        revision += 1
        monitor = nil
        markdown?.unload()
        pdf?.view.document?.cancelFindString()
        pdf?.view.document = nil
        closed?()
    }

    @objc func pageChanged() {
        guard let pdf else { return }
        if page.currentEditor() == nil { page.integerValue = pdf.pageNumber }
        pages.stringValue = "/ \(pdf.view.document?.pageCount ?? 0)"
    }

    @objc func jump() {
        window?.makeFirstResponder(pdf?.view)
        pdf?.jump(page.integerValue)
        pageChanged()
    }

    @objc func enlarge() { pdf?.view.zoomIn(nil) }
    @objc func shrink() { pdf?.view.zoomOut(nil) }
    @objc func focusSearch() { field.selectText(nil) }
    @objc func nextMatch() { step(1) }
    @objc func previous() { step(-1) }

    func controlTextDidChange(_ obj: Notification) {
        if obj.object as? NSTextField === field { find(field.stringValue) }
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        guard control === field else { return false }
        if commandSelector == #selector(NSResponder.cancelOperation(_:)), let markdown {
            field.stringValue = ""
            find("")
            window?.makeFirstResponder(markdown.text)
            return true
        }
        guard commandSelector == #selector(NSResponder.insertNewline(_:)) else { return false }
        step(NSEvent.modifierFlags.contains(.shift) ? -1 : 1)
        return true
    }

    func find(_ query: String) {
        markdown?.find(query)
        pdf?.find(query)
    }

    private func step(_ delta: Int) {
        markdown?.step(delta)
        pdf?.step(delta)
        updateCount()
    }

    private func updateCount() {
        if let md = markdown {
            let total = md.hits.count
            if md.query.isEmpty { count.stringValue = "" }
            else if md.searching { count.stringValue = "查找中…" }
            else if total == 0 { count.stringValue = "无匹配" }
            else if md.current < 0 { count.stringValue = "共 \(total) 处" }
            else { count.stringValue = "\(md.current + 1) / \(total)" }
        } else if let pdf {
            count.stringValue = field.stringValue.isEmpty ? "" : "\(pdf.current + 1) / \(pdf.hits.count)"
        }
    }
}
