import AppKit
import ReaderCore

// Owned only by the source reader. No document coordinator, represented URL,
// restoration identifier, history, or independent file monitor.
final class DiagramWindow: NSWindow, NSWindowDelegate {
    let panel = DiagramView(DiagramZoom(), standalone: true)
    private weak var reader: MarkdownReader?
    private(set) var block: Block?
    private var ticket: DiagramRenderer.Ticket?

    init(reader: MarkdownReader, block: Block, drawing: DiagramSVG) {
        self.reader = reader
        super.init(contentRect: NSRect(x: 0, y: 0, width: 920, height: 640),
                   styleMask: [.titled, .closable, .resizable, .miniaturizable], backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        isRestorable = false
        tabbingMode = .disallowed
        collectionBehavior = [.fullScreenPrimary]
        minSize = NSSize(width: 340, height: 260)
        backgroundColor = MarkdownStyle.paper
        contentView = panel
        delegate = self
        center()
        panel.onCopy = { [weak self] board in
            guard let text = self?.block?.text else { return false }
            board.clearContents()
            return board.setString(text, forType: .string)
        }
        panel.canvas.failed = { [weak self] in self?.invalidate() }
        update(block, drawing: drawing)
    }

    private func update(_ block: Block, drawing: DiagramSVG?) {
        self.block = block
        let heading = block.section.isEmpty ? reader?.text.window?.title ?? "" : block.section
        title = heading.isEmpty ? "Mermaid 图表" : heading + " — Mermaid 图表"
        ticket?.receive = nil
        ticket = nil
        if let drawing { panel.present(drawing); return }
        panel.present(nil, message: "正在更新图表…")
        ticket = DiagramRenderer.shared.submit(block.text) { [weak self] result in
            guard let self, let reader = self.reader else { return }
            self.ticket = nil
            switch result {
            case .success(let svg):
                reader.diagramCache.insert(svg, for: block.text)
                self.panel.present(svg)
            case .failure:
                self.invalidate()
            }
        }
    }

    private func invalidate() {
        ticket?.receive = nil
        ticket = nil
        block = nil
        panel.present(nil, message: "原图已失效，请从文档重新打开")
    }

    func refresh(from previous: [Block], to current: [Block]) {
        guard let block else { return }
        // A duplicate cannot be identified by its ordinal after an edit.
        func identical(_ item: Block) -> Bool {
            item.section == block.section && item.text.utf8.elementsEqual(block.text.utf8)
        }
        let exact = current.filter(identical)
        if exact.count == 1, previous.filter(identical).count == 1 {
            update(exact[0], drawing: panel.canvas.drawing)
            return
        }
        // For changed source require one diagram in the same named section,
        // the same header, and an unchanged substantive diagram statement.
        let candidates = current.filter { $0.section == block.section }
        guard !block.section.isEmpty, candidates.count == 1,
              previous.filter({ $0.section == block.section }).count == 1 else { invalidate(); return }
        func statements(_ item: Block) -> [String] {
            item.text.split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty && !$0.hasPrefix("%%") && $0 != "end" }
        }
        let before = statements(block), after = statements(candidates[0])
        guard before.first == after.first,
              !Set(before.dropFirst()).isDisjoint(with: after.dropFirst()) else { invalidate(); return }
        update(candidates[0], drawing: reader?.diagramCache.drawing(candidates[0].text))
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if event.modifierFlags.intersection([.command, .option, .control]) == .command {
            let key = event.charactersIgnoringModifiers
            if key == "w" { performClose(nil); return true }
            if panel.canvas.drawing != nil {
                switch key {
                case "+", "=": panel.canvas.step(1)
                case "-", "_": panel.canvas.step(-1)
                case "0": panel.canvas.step(0)
                case "c": panel.copySource(to: .general)
                default: return super.performKeyEquivalent(with: event)
                }
                return true
            }
        }
        return super.performKeyEquivalent(with: event)
    }

    override func cancelOperation(_ sender: Any?) {
        if styleMask.contains(.fullScreen) { toggleFullScreen(nil) }
        else { performClose(nil) }
    }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { cancelOperation(nil); return }
        if event.keyCode == 48 {
            let items = panel.tabOrder.filter { !$0.isHiddenOrHasHiddenAncestor && ($0 as? NSControl)?.isEnabled == true }
            guard !items.isEmpty else { return }
            let back = event.modifierFlags.contains(.shift)
            let i = items.firstIndex { $0 === firstResponder } ?? (back ? 0 : -1)
            makeFirstResponder(items[(i + (back ? -1 : 1) + items.count) % items.count])
            return
        }
        super.keyDown(with: event)
    }

    func windowWillClose(_ notification: Notification) {
        ticket?.receive = nil
        ticket = nil
        reader?.diagramWindows.removeAll { $0 === self }
        reader = nil
        delegate = nil
        panel.canvas.drawing = nil
        block = nil
        contentView = nil
    }
}

extension MarkdownReader {
    func openDiagram(_ block: Block, drawing: DiagramSVG) {
        let window: DiagramWindow
        if let existing = diagramWindows.first(where: { $0.block?.range == block.range }) { window = existing }
        else {
            window = DiagramWindow(reader: self, block: block, drawing: drawing)
            diagramWindows.append(window)
        }
        window.makeKeyAndOrderFront(nil)
    }

    func refreshDiagrams(_ previous: ReadingDocument?, _ current: ReadingDocument) {
        guard !diagramWindows.isEmpty, let previous else { return }
        let old = previous.blocks.filter { $0.language?.lowercased() == "mermaid" }
        let new = current.blocks.filter { $0.language?.lowercased() == "mermaid" }
        for window in diagramWindows { window.refresh(from: old, to: new) }
    }

    func closeDiagrams() {
        for window in diagramWindows { window.close() }
        diagramWindows.removeAll()
    }
}
