import AppKit

extension NSButton {
    func setActionLabel(_ label: String) {
        toolTip = label
        setAccessibilityLabel(label)
    }
}

final class ToolbarButton: NSButton {
    private var tracking: NSTrackingArea?
    var expanded = false { didSet { setAccessibilityExpanded(expanded); needsDisplay = true } }
    private var hovering = false { didSet { needsDisplay = true } }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.inVisibleRect, .activeInKeyWindow, .mouseEnteredAndExited],
                                  owner: self, userInfo: nil)
        addTrackingArea(area)
        tracking = area
    }

    override func mouseEntered(with event: NSEvent) { hovering = true }
    override func mouseExited(with event: NSEvent) { hovering = false }
    func resetHover() { hovering = false }

    static func highlight(in appearance: NSAppearance, pressed: Bool) -> NSColor {
        let dark = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        return NSColor.labelColor.withAlphaComponent(pressed ? (dark ? 0.14 : 0.10) : (dark ? 0.08 : 0.05))
    }

    override func draw(_ dirtyRect: NSRect) {
        if isEnabled, expanded || isHighlighted || (hovering && window?.isKeyWindow == true) {
            Self.highlight(in: effectiveAppearance, pressed: isHighlighted).setFill()
            drawFocusRingMask()
        }
        super.draw(dirtyRect)
    }

    override var focusRingMaskBounds: NSRect { bounds }
    override func drawFocusRingMask() {
        NSBezierPath(roundedRect: bounds, xRadius: 15, yRadius: 15).fill()
    }
}

class ReaderMaterial: NSView {
    var radius: CGFloat { 17.5 }
    // Both the grouped controls and their overflow menu use this finish.
    // Native glass provides its own lighting on systems that support it.
    var toolbarFinish = false
    private static let sheen = NSGradient(starting: .white.withAlphaComponent(0.035),
                                          ending: .black.withAlphaComponent(0.055))
    var background: NSColor { Self.fill }
    private static let fill = MarkdownStyle.color(0xFBFBFC, 0x37383B)
    private static let edge = MarkdownStyle.color(0xDDDFE3, 0x515256)
    private var glass: NSView?
    var focused = false {
        didSet {
            guard focused != oldValue else { return }
            needsDisplay = true
            needsLayout = true
        }
    }

    override func layout() {
        super.layout()
        let inset: CGFloat = focused ? 2.5 : 0
        glass?.frame = bounds.insetBy(dx: inset, dy: inset)
    }

    private(set) var contrast = false
    var solid: Bool { glass?.isHidden != false }

    func updateMaterial(reduceTransparency: Bool, increaseContrast: Bool) {
        contrast = increaseContrast
        let fallback = reduceTransparency || increaseContrast
        // Resolve the public AppKit class at runtime for builds with the macOS 13 SDK.
        if #available(macOS 26, *), !fallback, glass == nil,
           let type = NSClassFromString("NSGlassEffectView") as? NSView.Type {
            let effect = type.init()
            effect.frame = bounds
            effect.autoresizingMask = [.width, .height]
            effect.setValue(radius, forKey: "cornerRadius")
            addSubview(effect, positioned: .below, relativeTo: nil)
            glass = effect
        }
        glass?.isHidden = fallback
        needsLayout = true
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        let stroke: CGFloat = focused ? 2.5 : (contrast ? 1.5 : 0.75)
        let shape = NSBezierPath(roundedRect: bounds.insetBy(dx: stroke / 2, dy: stroke / 2),
                                 xRadius: radius, yRadius: radius)
        if solid {
            background.setFill()
            shape.fill()
            if toolbarFinish && !contrast {
                Self.sheen?.draw(in: shape, angle: -90)
                let inset = bounds.insetBy(dx: 1, dy: 1)
                let rim = NSBezierPath(roundedRect: inset, xRadius: radius - 1, yRadius: radius - 1)
                NSColor.white.withAlphaComponent(0.065).setStroke()
                rim.lineWidth = 0.5
                rim.stroke()
            }
        }
        if focused || solid {
            (focused ? NSColor.keyboardFocusIndicatorColor : (contrast ? .secondaryLabelColor : Self.edge)).setStroke()
            shape.lineWidth = stroke
            shape.stroke()
        }
    }
}

// A single set of controls remains attached to the window, including the two
// field editors. Width changes move frames without detaching or replacing them.
final class ReaderToolbar: NSView {
    let field = NSTextField()
    let count = NSTextField(labelWithString: "")
    let page = NSTextField()
    let pages = NSTextField(labelWithString: "")
    let outline: NSButton
    let previousPage: NSButton
    let nextPage: NSButton
    let previousHit: NSButton
    let nextHit: NSButton
    let filename: ToolbarButton
    let preferences: NSButton
    let external: ToolbarButton
    let choose: ToolbarButton
    let more: ToolbarButton
    let search: NSButton
    let done: NSButton
    private let clear: NSButton
    private let lens = NSImageView()
    private let navigation = ReaderMaterial()
    private let handoff = ReaderMaterial()
    private let neutralIcon: NSImage?
    private(set) var externalID: String?
    private var externalName: String?
    private let actions = ReaderMaterial()
    private let pager = ReaderMaterial()
    private let finder = ReaderMaterial()
    private let isPDF: Bool
    var searching = false
    override var isFlipped: Bool { true }
    override func mouseDown(with event: NSEvent) {
        if event.clickCount == 2 { window?.performZoom(nil) }
        else { window?.performDrag(with: event) }
    }

    init(_ reader: ReaderWindow) {
        func button(_ symbol: String?, _ action: Selector, size: CGFloat = 16) -> ToolbarButton {
            let b = ToolbarButton()
            b.target = reader
            b.action = action
            b.isBordered = false
            b.contentTintColor = .labelColor
            if let symbol {
                b.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)?
                    .withSymbolConfiguration(.init(pointSize: size, weight: .medium))
                b.imagePosition = .imageOnly
            }
            return b
        }
        isPDF = reader.pdf != nil
        outline = button("sidebar.left", #selector(reader.showOutline(_:)))
        previousPage = button("chevron.left", #selector(reader.turnPageButton(_:)), size: 13)
        nextPage = button("chevron.right", #selector(reader.turnPageButton(_:)), size: 13)
        previousHit = button("chevron.up", #selector(reader.previous), size: 13)
        nextHit = button("chevron.down", #selector(reader.nextMatch), size: 13)
        filename = button(nil, #selector(reader.showPath))
        external = button("arrow.up.forward.square", #selector(reader.openExternally), size: 15)
        neutralIcon = external.image
        choose = button("chevron.down", #selector(reader.chooseApplication), size: 11)
        preferences = button(nil, #selector(reader.showPreferences(_:)))
        search = button("magnifyingglass", #selector(reader.focusSearch))
        more = button("ellipsis", #selector(reader.showMore))
        done = button(nil, #selector(reader.exitSearch))
        clear = button("xmark.circle.fill", #selector(reader.clearSearch), size: 13)
        super.init(frame: .zero)
        filename.alignment = .center
        filename.expanded = false
        choose.expanded = false
        external.expanded = false
        filename.cell?.lineBreakMode = .byTruncatingMiddle
        filename.cell?.usesSingleLineMode = true
        preferences.title = "Aa"
        preferences.font = .systemFont(ofSize: 17, weight: .medium)
        done.font = .systemFont(ofSize: 13, weight: .medium)
        done.contentTintColor = .controlAccentColor
        outline.isEnabled = false
        preferences.isEnabled = false
        for editor in [field, page] {
            editor.isBordered = false
            editor.isBezeled = false
            editor.drawsBackground = false
            editor.usesSingleLineMode = true
            editor.delegate = reader
            editor.isEnabled = false
        }
        page.target = reader
        page.action = #selector(reader.jump)
        page.alignment = .center
        page.cell?.isScrollable = true
        page.font = .monospacedDigitSystemFont(ofSize: 13, weight: .medium)
        pages.font = .monospacedDigitSystemFont(ofSize: 13, weight: .regular)
        pages.textColor = .secondaryLabelColor
        let secondary = MarkdownStyle.color(0x565B64, 0xC5C9D1)
        count.textColor = secondary
        count.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        count.alignment = .center
        field.font = .systemFont(ofSize: 13.5)
        field.focusRingType = .none
        field.cell?.isScrollable = true
        lens.image = NSImage(systemSymbolName: "magnifyingglass", accessibilityDescription: nil)
        lens.contentTintColor = secondary
        clear.contentTintColor = secondary
        previousHit.isEnabled = false
        nextHit.isEnabled = false
        search.isEnabled = false
        func group(_ group: ReaderMaterial, _ views: [NSView]) {
            group.toolbarFinish = true
            addSubview(group)
            views.forEach { group.addSubview($0) }
        }
        group(navigation, [outline])
        addSubview(filename)
        if isPDF { group(pager, [previousPage, page, pages, nextPage]) }
        group(handoff, [external, choose])
        group(actions, [preferences, search, more])
        group(finder, [lens, field, clear, count, previousHit, nextHit])
        addSubview(done)
        refreshLanguage(for: reader.url)
        updateMaterial()
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(updateMaterial),
            name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
    }

    required init?(coder: NSCoder) { nil }

    @objc private func updateMaterial() {
        let workspace = NSWorkspace.shared
        applyMaterial(reduceTransparency: workspace.accessibilityDisplayShouldReduceTransparency,
                      increaseContrast: workspace.accessibilityDisplayShouldIncreaseContrast)
    }

    func applyMaterial(reduceTransparency: Bool, increaseContrast: Bool) {
        let owner = window?.windowController as? ReaderWindow
        owner?.activePanel?.updateMaterial(reduceTransparency: reduceTransparency, increaseContrast: increaseContrast)
        owner?.surface?.focusExit?.updateMaterial(reduceTransparency: reduceTransparency, increaseContrast: increaseContrast)
        for case let group as ReaderMaterial in subviews {
            group.updateMaterial(reduceTransparency: reduceTransparency, increaseContrast: increaseContrast)
        }
    }

    #if GLANCY_BENCH
    var solidGroups: Bool { subviews.compactMap { $0 as? ReaderMaterial }.allSatisfy(\.solid) }
    #endif

    func refreshLanguage(for url: URL) {
        outline.setActionLabel(isPDF ? L10n.text("sidebar.bookmarkList") : L10n.text("sidebar.outline"))
        previousPage.setActionLabel(L10n.text("pdf.previousPage"))
        nextPage.setActionLabel(L10n.text("pdf.nextPage"))
        previousHit.setActionLabel(L10n.text("find.previous"))
        nextHit.setActionLabel(L10n.text("find.next"))
        choose.setActionLabel(L10n.text("external.choose"))
        preferences.setActionLabel(L10n.text("reading.preferences"))
        search.setActionLabel(L10n.text("find.action"))
        more.setActionLabel(L10n.text("toolbar.more"))
        clear.setActionLabel(L10n.text("find.clear"))
        done.title = L10n.text("common.done")
        done.setActionLabel(done.title)
        page.setAccessibilityLabel(L10n.text("pdf.currentPage"))
        page.toolTip = L10n.text("pdf.pagePrompt")
        let placeholder = L10n.text("find.placeholder")
        field.placeholderAttributedString = NSAttributedString(string: placeholder,
            attributes: [.foregroundColor: count.textColor ?? .secondaryLabelColor])
        field.setAccessibilityLabel(placeholder)
        updateName(url)
        updateExternalLabel()
    }

    func showApplication(_ application: ExternalApplication?) {
        externalID = application?.id
        external.contentTintColor = application == nil ? .labelColor : nil
        external.image = application?.icon(size: 18) ?? neutralIcon
        externalName = application?.name
        updateExternalLabel()
    }

    private func updateExternalLabel() {
        let title = externalName.map { L10n.format("external.openIn", $0) } ?? L10n.text("external.openWith")
        external.setActionLabel(title)
    }

    func updateName(_ url: URL) {
        filename.title = url.lastPathComponent
        filename.setAccessibilityLabel(L10n.format("location.show", url.lastPathComponent))
        filename.setAccessibilityHelp(url.path)
        filename.toolTip = url.lastPathComponent
        needsLayout = true
    }

    func updateFocus() {
        finder.focused = window?.isKeyWindow == true && window?.firstResponder is SearchEditor
        alphaValue = window?.isKeyWindow == false ? 0.76 : 1
    }

    var tabOrder: [NSView] {
        var items: [NSView] = [outline, filename]
        if isPDF { items += [previousPage, nextPage] }
        items += [external, choose, preferences]
        // The page editor and the find entry are adjacent in both directions.
        if isPDF { items.append(page) }
        items += [search, more, field, clear, previousHit, nextHit, done]
        return items
    }

    func height(for width: CGFloat) -> CGFloat {
        // Leave space for two monospaced numbers on longer PDFs.
        let extra = CGFloat(min(4, max(0, pages.stringValue.count - 4))) * 18
        return isPDF && searching && width < 588 + extra ? 98 : 58
    }

    override func layout() {
        super.layout()
        let w = bounds.width
        let narrow = w < 460
        let twoRows = height(for: w) > 58
        let gap: CGFloat = narrow ? 6 : (w < 620 ? 8 : 11)
        let margin: CGFloat = narrow ? 10 : (w < 620 ? 12 : 14)
        var left: CGFloat = narrow ? 72 : 78
        var right = w - margin
        let y: CGFloat = twoRows ? 10 : 11.5
        func place(_ v: NSView, _ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat = 31) {
            v.frame = NSRect(x: x, y: y, width: max(0, width), height: height)
        }
        func trailing(_ group: NSView, _ width: CGFloat) {
            right -= width
            place(group, right, y, width, 35)
            right -= gap
        }
        navigation.isHidden = searching && narrow && !isPDF
        if !navigation.isHidden {
            place(navigation, left, y, 40, 35)
            place(outline, 2, 2, 36)
            left += 40 + gap
        }
        let digits = max(2, pages.stringValue.count - 2)
        let arrow: CGFloat = narrow ? 24 : 27
        let pageSpace = w - margin - left - 74 - gap - 6 - arrow * 2 - 8
        let maximum = narrow && !searching ? max(25, floor(pageSpace / 2)) : 64
        let input = min(maximum, CGFloat(min(6, digits)) * 9 + (narrow ? 7 : 10))
        let total = input + 8
        let pagerWidth = 6 + arrow * 2 + input + total
        pager.isHidden = !isPDF || !page.isEnabled
        finder.isHidden = !searching
        done.isHidden = !searching
        if searching {
            let start = twoRows ? margin : left
            let available = right - start
            let preferred = isPDF ? min(369, max(290, w * 0.43)) : min(390, max(310, w * 0.52))
            let full = twoRows || w < (isPDF ? 735 : 620)
            let reserved: CGFloat = (narrow ? 0 : 46 + gap) + (pager.isHidden ? 0 : pagerWidth + gap)
            let width = twoRows ? available : (full ? available - reserved : preferred)
            let x = right - width
            let row = twoRows ? 54 : y
            place(done, right - 42, row + 2, 42)
            place(finder, x, row, width - 48, 35)
            if !twoRows { right = x - gap }
            layoutSearch()
        }
        preferences.isHidden = narrow
        search.isHidden = searching
        more.isHidden = searching
        actions.isHidden = searching && narrow
        if !actions.isHidden {
            let aa: CGFloat = narrow ? 0 : 42
            trailing(actions, aa + (searching ? 4 : 74))
            place(preferences, 2, 2, aa)
            place(search, aa + 2, 2, 35)
            place(more, aa + 37, 2, 35)
        }
        handoff.isHidden = searching || w < 620
        if !handoff.isHidden {
            trailing(handoff, 61)
            place(external, 2, 2, 33)
            place(choose, 35, 2, 24)
        }
        if !pager.isHidden {
            trailing(pager, pagerWidth)
            place(previousPage, 3, 2, arrow)
            place(page, 3 + arrow, 8, input, 19)
            place(pages, 3 + arrow + input, 8, total, 19)
            place(nextPage, 3 + arrow + input + total, 2, arrow)
        }
        let hideName = searching ? !twoRows && w < (isPDF ? 735 : 620) : !pager.isHidden && w < 415
        filename.isHidden = hideName || right - left < 38
        if !filename.isHidden {
            filename.font = .systemFont(ofSize: narrow ? 12.5 : 13.5, weight: .semibold)
            place(filename, left, y + 2, min(right - left, filename.intrinsicContentSize.width + 6))
        }
    }

    func setResults(_ total: Int, current: Int, searching: Bool, empty: String) {
        previousHit.isEnabled = total > 0
        nextHit.isEnabled = total > 0
        let label: String
        let spoken: String
        if searching {
            label = L10n.text("find.searching")
            spoken = label
        } else if total == 0 {
            label = empty
            spoken = empty
        } else if current < 0 {
            label = total == 1 ? L10n.format("find.one", total) : L10n.format("find.many", total)
            spoken = label
        } else {
            label = "\(current + 1) / \(total)"
            spoken = L10n.format("find.position", current + 1, total)
        }
        guard count.stringValue != label || count.accessibilityLabel() != spoken else { return }
        count.stringValue = label
        count.setAccessibilityLabel(spoken)
        count.setAccessibilityValue(spoken)
        if self.searching { layoutSearch() }
        if self.searching, !searching, !spoken.isEmpty, let window, window.isKeyWindow,
           window.firstResponder is SearchEditor || window.firstResponder === nextHit || window.firstResponder === previousHit {
            NSAccessibility.post(element: count, notification: .announcementRequested,
                                 userInfo: [.announcement: spoken, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
        }
    }

    func layoutSearch() {
        let w = finder.bounds.width
        // Keep at least 24 pt for the query when a longer result label needs room.
        let counter = min(max(0, w - 28 - 24 - 22 - 54), ceil(count.intrinsicContentSize.width) + 5)
        let clearX = w - 54 - counter - 22
        clear.isHidden = field.stringValue.isEmpty
        lens.frame = NSRect(x: 9, y: 10, width: 15, height: 15)
        field.frame = NSRect(x: 28, y: 8, width: max(0, (clear.isHidden ? clearX + 22 : clearX) - 28), height: 19)
        clear.frame = NSRect(x: clearX, y: 3, width: 22, height: 29)
        count.frame = NSRect(x: clearX + 22, y: 9, width: counter, height: 17)
        count.toolTip = count.stringValue
        previousHit.frame = NSRect(x: w - 54, y: 2, width: 26, height: 31)
        nextHit.frame = NSRect(x: w - 28, y: 2, width: 26, height: 31)
    }
}
