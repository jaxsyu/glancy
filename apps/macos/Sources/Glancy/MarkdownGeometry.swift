import AppKit

// TextKit may defer updating the scroll range until halfway through the
// document. Prepare just the geometry, in document order after the first
// paint. The view still owns attachment mounting and all resource requests.
final class MarkdownGeometry {
    private var next = 0
    private var spent: TimeInterval = 0
    private var scheduled = false

    func schedule(in reader: MarkdownReader) {
        guard !scheduled else { return }
        scheduled = true
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(3)) { [weak self, weak reader] in
            guard let self, let reader, reader.geometry === self else { return }
            self.scheduled = false
            if self.advance(in: reader) { self.schedule(in: reader) }
            else { reader.geometry = nil }
        }
    }

    // Revisit a changed image or diagram without resetting the work budget.
    func invalidate(_ index: Int) {
        #if GLANCY_BENCH
        ScrollProbe.active?.note("invalidate", nil, Double(index))
        #endif
        next = min(next, index)
    }

    private func advance(in reader: MarkdownReader) -> Bool {
        let text = reader.text
        guard !text.inLiveResize, let window = text.window, window.isVisible, !window.isMiniaturized,
              let blocks = text.model?.blocks, let layout = text.textLayoutManager,
              let manager = layout.textContentManager, next < blocks.count else { return false }
        let document = manager.documentRange
        // A jump past the prepared prefix takes priority. Laying out the gap
        // above the reader now would change the active paragraph's position.
        if let top = layout.textViewportLayoutController.viewportRange?.location,
           manager.offset(from: document.location, to: top) > blocks[next].range.location {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("overtaken", nil, Double(next))
            #endif
            return false
        }
        let start = ProcessInfo.processInfo.systemUptime
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("prepare", timing, Double(next)) }
        #endif
        while next < blocks.count {
            let block = blocks[next]
            // A single paragraph or table is indivisible in TextKit.
            guard block.text.utf8.count <= 4096,
                  let from = manager.location(document.location, offsetBy: block.range.location) else { return false }
            next += 1
            let to = next == blocks.count ? document.endLocation
                : manager.location(document.location, offsetBy: blocks[next].range.location)
            guard let to, let span = NSTextRange(location: from, end: to) else { return false }
            layout.ensureLayout(for: span)
            let elapsed = ProcessInfo.processInfo.systemUptime - start
            if elapsed >= 0.002 && next < blocks.count {
                spent += elapsed
                #if GLANCY_BENCH
                if spent >= 0.060 { ScrollProbe.active?.note("budget") }
                #endif
                return spent < 0.060
            }
        }
        // During live scrolling NSTextView can keep an obsolete estimate
        // even after the last paragraph has a measured height.
        let height = layout.usageBoundsForTextContainer.height + 2 * text.textContainerInset.height
        let scale = window.backingScaleFactor
        let measured = max(reader.view.contentSize.height, ceil(height * scale) / scale)
        #if GLANCY_BENCH
        ScrollProbe.active?.note("measured", nil, measured)
        #endif
        if measured.isFinite, measured != text.frame.height {
            text.setFrameSize(NSSize(width: text.frame.width, height: measured))
        }
        return false
    }
}
