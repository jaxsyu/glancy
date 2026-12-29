import AppKit
import ReaderCore

extension Block {
    var isMermaid: Bool {
        guard let label = language, label.utf8.count == 7 else { return false }
        return label.lowercased() == "mermaid"
    }
}

// Lightweight state belongs to the attachment, not the temporary provider.
// Only a mounted canvas (or a separate window) holds a decoded drawing.
final class DiagramBlock {
    let zoom = DiagramZoom()
    private weak var owner: BlockAttachment?
    private weak var reader: MarkdownReader?
    private weak var drawing: DiagramSVG?
    private weak var panel: DiagramView?
    private var ticket: DiagramRenderer.Ticket?
    private var height: CGFloat = 212
    private(set) var measured = false
    private var source = false
    private var temporary = false
    private(set) var error: DiagramFailure?
    var showingSource: Bool { source || temporary || error != nil }
    var chartHeight: CGFloat { height }
    var followingHit: Bool { temporary }

    func restoreView(from other: DiagramBlock) {
        source = other.source
        height = other.height
        measured = other.measured
        zoom.percent = other.zoom.percent
        zoom.pan = other.zoom.pan
    }

    func mount(_ owner: BlockAttachment, reader: MarkdownReader, panel: DiagramView) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("chartBind", timing) }
        panel.canvas.traceOffset = owner.block.range.location
        ScrollProbe.active?.stages?.record("chartHeight", owner.block.range.location, height)
        #endif
        self.owner = owner
        self.reader = reader
        self.panel = panel
        panel.onCopy = { [weak owner] board in owner?.copyCode(to: board) == true }
        panel.onMode = { [weak self] source in self?.choose(source) }
        panel.onOpen = { [weak self, weak owner, weak reader] in
            guard let drawing = self?.drawing, let owner else { return }
            reader?.openDiagram(owner.block, drawing: drawing)
        }
        panel.canvas.failed = { [weak self] in self?.finish(.failure(.failed)) }
        let previous = height
        if !showingSource { request() }
        update()
        if previous != height {
            // Never edit storage inside TextKit's provider layout callback.
            DispatchQueue.main.async { [weak owner, weak reader] in
                if let owner { reader?.reflowBlock(owner) }
            }
        }
    }

    func unmount() {
        ticket?.receive = nil
        ticket = nil
        panel = nil
    }

    private func request() {
        guard ticket == nil, let owner, let reader, panel != nil else { return }
        if let hit = drawing ?? reader.diagramCache.drawing(owner.block.text) {
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("chartHit", owner.block.range.location)
            #endif
            reserve(hit)
            panel?.canvas.drawing = hit
            return
        }
        #if GLANCY_BENCH
        ScrollProbe.active?.note("request")
        ScrollProbe.active?.stages?.record("chartRequest", owner.block.range.location, Double(DiagramRenderer.shared.jobs))
        #endif
        ticket = DiagramRenderer.shared.submit(owner.block.text) { [weak self] result in
            self?.finish(result)
        }
    }

    private static func height(for drawing: DiagramSVG) -> CGFloat {
        min(620, max(152, ceil(drawing.size.height) + 66))
    }

    func reserve(_ svg: DiagramSVG) {
        measured = true
        drawing = svg
        height = Self.height(for: svg)
        #if GLANCY_BENCH
        if let owner { ScrollProbe.active?.stages?.record("chartSize", owner.block.range.location, height) }
        #endif
    }

    private func finish(_ result: DiagramRenderer.Output) {
        let oldHeight = height
        #if GLANCY_BENCH
        defer { ScrollProbe.active?.note("diagram", nil, height - oldHeight) }
        #endif
        ticket = nil
        guard let reader, let owner, panel != nil else { return }
        let previousHeight = owner.blockHeight
        let needsReflow: Bool
        switch result {
        case .success(let svg):
            // A remounted chart can outlive its cached SVG. Restoring the
            // drawing at its measured height must keep prior column measurements.
            let wasMeasured = measured
            reader.diagramCache.insert(svg, for: owner.block.text)
            reserve(svg)
            needsReflow = !wasMeasured || height != oldHeight
        case .failure(let reason):
            error = reason
            needsReflow = true
        }
        update()
        if needsReflow { reader.reflowBlock(owner, previousHeight: previousHeight) }
    }

    func choose(_ showSource: Bool) {
        temporary = false
        source = showSource
        if !showSource {
            error = nil
            request()
            if let content = owner?.content, content.window?.firstResponder === content {
                content.window?.makeFirstResponder(reader?.text)
            }
        }
        update()
        if let owner { reader?.reflowBlock(owner, manualSwitch: true) }
    }

    func revealSource(_ reveal: Bool, in reader: MarkdownReader, item: BlockAttachment) {
        guard temporary != reveal, !source, error == nil else { return }
        self.reader = reader
        owner = item
        temporary = reveal
        if !reveal { request() }
        update()
        reader.reflowBlock(item)
    }

    func refreshLanguage() {
        panel?.refreshLanguage()
        update()
    }

    private func update() {
        guard let panel else { return }
        let message = error?.message ?? (drawing == nil && !showingSource ? L10n.text("diagram.drawing") : "")
        panel.present(drawing, source: showingSource, message: message)
        owner?.updateDiagram()
    }
}
