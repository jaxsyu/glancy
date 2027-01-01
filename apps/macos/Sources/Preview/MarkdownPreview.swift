import AppKit
import ReaderCore

/// A request owns all its work, including decoded images. Whole-block parsing
/// is independent of viewport layout and expensive rendering starts later.
final class MarkdownPreview {
    static let byteLimit = 2 * 1024 * 1024
    static let lineLimit = 32768
    let model: ReadingDocument
    let style = MarkdownStyle(ReadingPreferences.Layout())
    let source: NSMutableAttributedString
    let resources: PreviewResources
    let web: PreviewWebLoader?
    let hasLines: Bool
    let hasBackgrounds: Bool
    var pictures: [Int: Illustration]
    let pictureOffsets: IndexSet
    var formulas: [Int: InlineMath] = [:]
    let work: [PreviewJob]
    var finished = IndexSet()

    // TextKit may keep laid-out fragments after the controller disappears.
    // Detach their heavy contents, including blocks currently folded away.
    func releaseAttachments() {
        for block in model.blocks where block.embedded {
            guard let item = self.block(at: block.range.location) else { continue }
            item.images.removeAll()
            item.diagram = nil
            item.formula = nil
            item.syntax.removeAll()
            if item.metrics.table != nil { item.metrics = BlockLayout(block, size: item.metrics.bodySize) }
        }
        for item in formulas.values { item.releaseDrawing() }
    }

    static func read(_ url: URL, task: Operation) throws -> MarkdownPreview {
        guard !task.isCancelled else { throw CancellationError() }
        guard url.isFileURL, url.host == nil || url.host == "" || url.host == "localhost",
              ["md", "markdown"].contains(url.pathExtension.lowercased()),
              LocalMounts()?.allows(url.path) == true else { throw CocoaError(.fileReadUnsupportedScheme) }
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        let (info, file) = try LocalFile.readOnly(url.path)
        defer { try? file.close() }
        let bytes = try file.read(upToCount: byteLimit + 1) ?? Data()
        guard !bytes.contains(0), bytes.count == min(info.st_size, off_t(byteLimit + 1)),
              PreviewImages.unchanged(url.path, info) else { throw CocoaError(.fileReadCorruptFile) }
        var lines = 0, end = min(bytes.count, byteLimit)
        for i in 0..<end where bytes[i] == 10 || (bytes[i] == 13 && (i + 1 == end || bytes[i + 1] != 10)) {
            lines += 1
            if lines > lineLimit { end = i; break }
        }
        while true {
            guard !task.isCancelled else { throw CancellationError() }
            let partial = end < bytes.count
            if partial {
                let minimum = max(0, end - 3)
                while end > minimum, bytes[end] & 0xc0 == 0x80 { end -= 1 }
            }
            guard let text = String(data: bytes.prefix(end), encoding: .utf8) else { throw CocoaError(.fileReadCorruptFile) }
            let model = ReadingDocument(markdown: text, defaultSummary: L10n.text("preview.detail"), incompleteTail: partial)
            if fits(model) { return try MarkdownPreview(url, model: model, partial: partial, text: text, task: task) }
            // A small file can still contain thousands of tiny image names or
            // very dense grids. Reparse a shorter, whole-subtree prefix *before*
            // allocating attachment objects or laying out the table.
            end /= 2
        }
    }

    private static func fits(_ model: ReadingDocument) -> Bool {
        var attachments = 0, cells = 0
        for block in model.blocks {
            attachments += (block.embedded ? 1 : 0) + block.inlineMath.count
            for (_, style) in block.spans {
                if case .image = style { attachments += 1 }
            }
            if block.kind == .table {
                cells += block.text.utf8.reduce(1) { $1 == 9 || $1 == 10 ? $0 + 1 : $0 }
            }
            if attachments > 2048 || cells > 16384 { return false }
        }
        return true
    }

    private init(_ url: URL, model: ReadingDocument, partial: Bool, text: String, task: Operation) throws {
        self.model = model
        resources = PreviewResources(url, task: task)
        guard !task.isCancelled else { throw CancellationError() }
        let content = try style.render(model, task: task)
        web = content.remoteOrder.isEmpty ? nil : PreviewWebLoader(content.remoteOrder)
        source = NSMutableAttributedString(attributedString: content.text)
        pictures = content.inlineImages
        pictureOffsets = IndexSet(content.inlineImages.keys)
        if partial, model.blocks.isEmpty {
            // One unfinished first subtree. Never pass it back to Markdown.
            source.append(Self.notice("preview.source"))
            source.append(NSAttributedString(string: text, attributes: [.font: style.inlineFont, .foregroundColor: MarkdownStyle.ink]))
        } else if partial {
            source.append(Self.notice("preview.truncated"))
        } else if source.length == 0 {
            source.append(Self.notice("preview.empty"))
        }
        var jobs: [PreviewJob] = []
        for (relative, targets) in content.targets {
            for target in targets {
                jobs.append(PreviewJob(offset: target.offset, kind: .picture(relative, target.cell)))
            }
        }
        for run in content.math { jobs.append(PreviewJob(offset: run.range.location, kind: .formula(run))) }
        var lines = false, backgrounds = false
        for block in model.blocks {
            guard !task.isCancelled else { throw CancellationError() }
            if block.kind == .quote { lines = true }
            if !backgrounds {
                backgrounds = block.html?.box != nil || (!block.embedded && block.spans.contains { _, style in
                    switch style {
                    case .mono, .mark, .key, .background: return true
                    default: return false
                    }
                })
            }
            guard block.kind == .code && block.displayMath == nil else { continue }
            if block.isMermaid {
                jobs.append(PreviewJob(offset: block.range.location, kind: .diagram(block.text)))
            } else if let input = SyntaxInput(block.language, block.text) {
                jobs.append(PreviewJob(offset: block.range.location, kind: .syntax(input)))
            }
        }
        hasLines = lines
        hasBackgrounds = backgrounds
        work = jobs.sorted { $0.offset < $1.offset }
    }

    private static func notice(_ key: String) -> NSAttributedString {
        let style = NSMutableParagraphStyle()
        style.paragraphSpacing = 14
        style.minimumLineHeight = 19
        return NSAttributedString(string: L10n.text(key) + "\n",
            attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: MarkdownBase.secondary, .paragraphStyle: style])
    }

    func next(in visible: Range<Int>, map: MathProjection, lookAhead: Bool = false) -> Int? {
        guard !visible.isEmpty, finished.count < work.count else { return nil }
        var lo = 0, hi = work.count
        while lo < hi {
            let mid = (lo + hi) / 2
            if work[mid].offset < visible.lowerBound { lo = mid + 1 } else { hi = mid }
        }
        while lo < work.count, work[lo].offset < visible.upperBound {
            if !finished.contains(lo), !map.isHidden(work[lo].offset) { return lo }
            lo += 1
        }
        // After scrolling starts, prepare a short run without asking TextKit
        // to lay out the rest of the document. Count finished jobs too, so
        // completing one never moves this window further down the file.
        guard lookAhead, lo < work.count, let last = model.index(at: visible.upperBound - 1) else { return nil }
        let end = min(visible.upperBound + 1024, NSMaxRange(model.blocks[min(last + 16, model.blocks.count - 1)].range))
        for index in lo..<min(lo + 3, work.count) {
            let job = work[index]
            if job.offset >= end { break }
            if case .picture(_, .some) = job.kind { continue }
            if !finished.contains(index), !map.isHidden(job.offset) { return index }
        }
        return nil
    }

    func block(at offset: Int) -> BlockAttachment? {
        source.attribute(.attachment, at: offset, effectiveRange: nil) as? BlockAttachment
    }
}
