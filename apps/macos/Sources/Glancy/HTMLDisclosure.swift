import AppKit
import ReaderCore

/// Per displayed revision. Retain the prepared attributes for folded bodies,
/// sharing attachments with the normal viewport and image pipeline.
final class DisclosureState {
    private(set) var groups: [HTMLDisclosure]
    private var content: NSAttributedString
    private(set) var closed = Set<Int>()
    private(set) var temporary = Set<Int>()
    var buttons: [Int: DisclosureButton] = [:]

    init?(_ model: ReadingDocument, content: NSAttributedString, restoring previous: DisclosureState?,
          from old: ReadingDocument?) {
        guard !model.disclosures.isEmpty else { return nil }
        groups = model.disclosures
        self.content = content
        for group in groups where !group.open { closed.insert(group.summary) }
        guard let previous, let old else { return }
        func identities(_ document: ReadingDocument) -> [String: [Int]] {
            Dictionary(grouping: document.disclosures.map(\.summary)) { index in
                document.blocks[index].html?.source ?? ""
            }
        }
        let past = identities(old)
        for (key, indices) in identities(model) where !key.isEmpty && indices.count == 1 {
            guard let matches = past[key], matches.count == 1,
                  old.blocks[matches[0]].section == model.blocks[indices[0]].section else { continue }
            if previous.closed.contains(matches[0]) { closed.insert(indices[0]) }
            else { closed.remove(indices[0]) }
            if previous.temporary.contains(matches[0]) { temporary.insert(indices[0]) }
        }
    }

    // The stored copy includes hidden ranges. Apply edits back to front to
    // keep the old source and display offsets valid until the last edit.
    func updateSummaries(from old: ReadingDocument, to model: ReadingDocument,
                         storage: NSTextStorage, map: MathProjection) {
        let all = NSMutableAttributedString(attributedString: content)
        for group in groups.reversed() {
            let block = old.blocks[group.summary]
            let title = model.blocks[group.summary].text
            guard block.text != title else { continue }
            all.replaceCharacters(in: block.range, with: title)
            if !map.isHidden(block.range.location) {
                storage.replaceCharacters(in: map.display(block.range), with: title)
            }
            buttons[group.summary]?.setAccessibilityLabel(title)
        }
        content = all
        groups = model.disclosures
    }

    func expanded(_ index: Int) -> Bool { !closed.contains(index) || temporary.contains(index) }

    func set(_ index: Int, open: Bool, searching: Bool) {
        if searching && open { temporary.insert(index); return }
        temporary.remove(index)
        if !searching {
            if open { closed.remove(index) }
            else { closed.insert(index) }
        }
    }

    var hidden: [NSRange] {
        var ranges: [NSRange] = []
        for group in groups where !expanded(group.summary) && group.range.length > 0 {
            if let last = ranges.last, NSMaxRange(last) > group.range.location { continue }
            ranges.append(group.range)
        }
        return ranges
    }

    func visiblePart(_ range: NSRange, in map: MathProjection) -> NSAttributedString {
        if map.hidden.isEmpty && range.length == content.length { return content }
        let result = NSMutableAttributedString()
        var start = range.location
        for fold in map.hidden where fold.location >= start && fold.location < NSMaxRange(range) {
            result.append(content.attributedSubstring(from: NSRange(location: start, length: fold.location - start)))
            start = NSMaxRange(fold)
        }
        if start < NSMaxRange(range) {
            result.append(content.attributedSubstring(from: NSRange(location: start, length: NSMaxRange(range) - start)))
        }
        return result
    }

    func attachment(at offset: Int) -> BlockAttachment? {
        content.attribute(.attachment, at: offset, effectiveRange: nil) as? BlockAttachment
    }

    func detach() {
        for button in buttons.values { button.removeFromSuperview() }
        buttons.removeAll()
    }
}

final class DisclosureButton: NSButton {
    let summary: Int
    var summaryFrame = CGRect.zero
    private var showingOpen: Bool?
    override var acceptsFirstResponder: Bool { true }

    init(_ index: Int, title: String) {
        summary = index
        super.init(frame: .zero)
        wantsLayer = true
        isBordered = false
        contentTintColor = MarkdownStyle.secondary
        imagePosition = .imageOnly
        focusRingType = .exterior
        target = self
        action = #selector(toggle)
        setAccessibilityRole(.disclosureTriangle)
        setAccessibilityLabel(title)
    }

    required init?(coder: NSCoder) { nil }

    func update(_ open: Bool, refreshing: Bool = false) {
        guard refreshing || showingOpen != open else { return }
        showingOpen = open
        image = NSImage(systemSymbolName: open ? "chevron.down" : "chevron.right", accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 12, weight: .semibold))
        setAccessibilityExpanded(open)
        toolTip = open ? L10n.text("html.collapse") : L10n.text("html.expand")
    }

    @objc func toggle() { (superview as? ReadingText)?.reader?.toggleDisclosure(summary) }
    override func menu(for event: NSEvent) -> NSMenu? { superview?.menu(for: event) }
}

extension ReadingText {
    func syncDisclosures() {
        guard let state = reader?.disclosures, let model, let layout = textLayoutManager,
              let manager = layout.textContentManager,
              let viewport = layout.textViewportLayoutController.viewportRange else { return }
        let origin = manager.documentRange.location
        let lower = mathMap.source(manager.offset(from: origin, to: viewport.location))
        let upper = mathMap.source(manager.offset(from: origin, to: viewport.endLocation))
        var remaining = Set(state.buttons.keys)
        if let first = model.index(at: lower) {
            for i in first..<model.blocks.count {
                let block = model.blocks[i]
                let offset = block.range.location
                if offset >= upper { break }
                guard block.html?.summary == true, !mathMap.isHidden(offset),
                      let location = manager.location(origin, offsetBy: mathMap.display(offset)),
                      let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable,
                      let line = fragment.textLineFragments.first else { continue }
                let y = textContainerOrigin.y + fragment.layoutFragmentFrame.minY + line.glyphOrigin.y
                let x = textContainerOrigin.x + CGFloat(block.html?.box?.padding ?? 0)
                let frame = NSRect(x: x, y: y - style.bodyFont.capHeight / 2 - 11, width: 20, height: 22)
                guard visibleRect.intersects(frame) else { continue }
                remaining.remove(i)
                let button = state.buttons[i] ?? DisclosureButton(i, title: block.text)
                button.update(state.expanded(i))
                button.summaryFrame = NSRect(x: x, y: textContainerOrigin.y + fragment.layoutFragmentFrame.minY,
                    width: textContainer?.containerSize.width ?? 0, height: fragment.textLineFragments.last?.typographicBounds.maxY ?? 22)
                if button.frame != frame { button.frame = frame }
                if button.superview == nil { addSubview(button); state.buttons[i] = button }
            }
        }
        for key in remaining { state.buttons.removeValue(forKey: key)?.removeFromSuperview() }
    }
}
