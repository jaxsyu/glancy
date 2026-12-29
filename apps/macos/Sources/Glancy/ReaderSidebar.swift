import AppKit

private final class ChapterRow: NSTableRowView {
    static let accent = MarkdownStyle.color(0x075FB5, 0xA3CCFF)
    var current = false
    var ancestor = false
    var hover = false { didSet { if hover != oldValue { needsDisplay = true } } }

    override func prepareForReuse() {
        super.prepareForReuse()
        hover = false
    }

    override func drawSelection(in dirtyRect: NSRect) {}

    override func drawBackground(in dirtyRect: NSRect) {
        let rect = bounds.insetBy(dx: 1, dy: 1)
        let path = NSBezierPath(roundedRect: rect, xRadius: 9, yRadius: 9)
        if current {
            let dark = effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            (dark ? MarkdownStyle.rgb(0x3699FF).withAlphaComponent(0.21)
                  : MarkdownStyle.rgb(0x0075EB).withAlphaComponent(0.11)).setFill()
            path.fill()
        } else if hover && window?.isKeyWindow == true {
            NSColor.labelColor.withAlphaComponent(0.06).setFill()
            path.fill()
        }
        if ancestor {
            Self.accent.setFill()
            NSBezierPath(ovalIn: NSRect(x: rect.maxX - 12, y: rect.midY - 2.5, width: 5, height: 5)).fill()
        }
        let focus = isSelected && window?.firstResponder is NSOutlineView && window?.isKeyWindow == true
        if focus || (current && NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast) {
            (focus ? NSColor.keyboardFocusIndicatorColor : Self.accent).setStroke()
            path.lineWidth = focus ? 2 : 1
            path.stroke()
        }
    }
}

private final class ChapterCell: NSTableCellView {
    let title = NSTextField(wrappingLabelWithString: "")

    override init(frame: NSRect) {
        super.init(frame: frame)
        title.maximumNumberOfLines = 2
        title.lineBreakMode = .byWordWrapping
        title.cell?.truncatesLastVisibleLine = true
        title.isSelectable = false
        addSubview(title)
        textField = title
    }

    required init?(coder: NSCoder) { nil }

    override func layout() {
        super.layout()
        let height: CGFloat = bounds.height > 36 ? 36 : 18
        title.frame = NSRect(x: 1, y: floor((bounds.height - height) / 2),
                             width: max(0, bounds.width - 15), height: height)
    }
}

final class ReaderSidebar: NSView, NSOutlineViewDataSource, NSOutlineViewDelegate {
    typealias Item = NavigationTree.Item
    private weak var reader: ReaderWindow?
    private(set) var tree: NavigationTree
    let outline = NSOutlineView()
    let locate = ToolbarButton()
    private let scroll = NSScrollView()
    private let heading = NSTextField(labelWithString: "")
    private(set) var current: Item?
    private(set) var marked: Item?
    private var browsing = false
    private var rebuilding = false
    private var pending = false
    private weak var hovered: ChapterRow?
    private var pendingHover = false
    private var titleWidths: [ObjectIdentifier: CGFloat] = [:]
    private static let dock = MarkdownStyle.color(0xF1F3F6, 0x2A2C30)
    private static let popover = MarkdownStyle.color(0xF8F8FA, 0x303135)
    private static let secondaryTitle = MarkdownStyle.color(0x40444B, 0xD9DBE1)
    var floating = false {
        didSet {
            guard oldValue != floating else { return }
            let shade = NSShadow()
            shade.shadowColor = NSColor.black.withAlphaComponent(0.23)
            shade.shadowBlurRadius = 17
            shade.shadowOffset = NSSize(width: 0, height: -6)
            shadow = floating ? shade : nil
            needsDisplay = true
        }
    }

    init(reader: ReaderWindow, tree: NavigationTree) {
        self.reader = reader
        self.tree = tree
        super.init(frame: NSRect(x: 0, y: 0, width: 222, height: 500))
        wantsLayer = true
        heading.font = .systemFont(ofSize: 12, weight: .medium)
        heading.textColor = .secondaryLabelColor
        addSubview(heading)
        locate.image = NSImage(systemSymbolName: "scope", accessibilityDescription: nil)
        locate.contentTintColor = .secondaryLabelColor
        locate.imagePosition = .imageOnly
        locate.isBordered = false
        locate.target = self
        locate.action = #selector(reveal)
        addSubview(locate)
        let column = NSTableColumn(identifier: .init("title"))
        column.minWidth = 1
        column.width = bounds.width - 14
        column.resizingMask = []
        outline.addTableColumn(column)
        outline.outlineTableColumn = column
        outline.style = .plain
        outline.headerView = nil
        outline.backgroundColor = .clear
        outline.intercellSpacing = NSSize(width: 0, height: 1)
        outline.indentationPerLevel = 12
        outline.autoresizingMask = [.width]
        outline.columnAutoresizingStyle = .noColumnAutoresizing
        outline.focusRingType = .none
        updateLabels()
        outline.target = self
        outline.action = #selector(activate)
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.frame = bounds.insetBy(dx: 7, dy: 26)
        scroll.documentView = outline
        outline.addTrackingArea(NSTrackingArea(rect: .zero, options: [.activeInKeyWindow, .inVisibleRect,
            .mouseEnteredAndExited, .mouseMoved], owner: self, userInfo: nil))
        scroll.contentView.postsBoundsChangedNotifications = true
        NotificationCenter.default.addObserver(self, selector: #selector(scheduleHover),
            name: NSView.boundsDidChangeNotification, object: scroll.contentView)
        addSubview(scroll)
        outline.delegate = self
        outline.dataSource = self
        NotificationCenter.default.addObserver(self, selector: #selector(browse),
                                               name: NSScrollView.willStartLiveScrollNotification, object: scroll)
        reload(tree)
    }

    required init?(coder: NSCoder) { nil }

    override func draw(_ dirtyRect: NSRect) {
        let shape = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 18, yRadius: 18)
        (floating ? Self.popover : Self.dock).setFill()
        shape.fill()
        let strong = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        (strong ? NSColor.secondaryLabelColor : NSColor.labelColor.withAlphaComponent(0.12)).setStroke()
        shape.lineWidth = strong ? 1 : 0.75
        shape.stroke()
    }

    // One owner for the list. Scrolling can recycle a row without sending it
    // an exit event, and AppKit may deliver enter and exit out of order.
    override func mouseEntered(with event: NSEvent) { refreshHover() }
    override func mouseMoved(with event: NSEvent) { refreshHover() }
    override func mouseExited(with event: NSEvent) { refreshHover() }
    override func viewDidHide() { super.viewDidHide(); clearHover() }

    func clearHover() {
        hovered?.hover = false
        hovered = nil
    }

    private func refreshHover() {
        guard let window, window.isKeyWindow, !isHiddenOrHasHiddenAncestor else { clearHover(); return }
        let point = window.mouseLocationOutsideOfEventStream
        let local = outline.convert(point, from: nil)
        guard outline.visibleRect.contains(local), let hit = window.contentView?.hitTest(point),
              hit === outline || hit.isDescendant(of: outline) else { clearHover(); return }
        let index = outline.row(at: local)
        guard index >= 0, let row = outline.rowView(atRow: index, makeIfNecessary: false) as? ChapterRow
        else { clearHover(); return }
        if hovered !== row { clearHover(); hovered = row }
        row.hover = true
    }

    @objc func scheduleHover() {
        guard !pendingHover else { return }
        pendingHover = true
        DispatchQueue.main.async { [weak self] in
            self?.pendingHover = false
            self?.refreshHover()
        }
    }

    func outlineView(_ outlineView: NSOutlineView, didAdd rowView: NSTableRowView, forRow row: Int) {
        scheduleHover()
    }

    var naturalHeight: CGFloat {
        let last = outline.numberOfRows - 1
        return 52 + (last >= 0 ? outline.rect(ofRow: last).maxY : 0)
    }

    override func layout() {
        super.layout()
        scheduleHover()
        heading.frame = NSRect(x: 17, y: bounds.height - 32, width: bounds.width - 65, height: 19)
        locate.frame = NSRect(x: bounds.width - 37, y: bounds.height - 35, width: 27, height: 27)
        let width = bounds.width - 14
        let changed = scroll.frame.width != width
        scroll.frame = NSRect(x: 7, y: 11, width: width, height: max(0, bounds.height - 52))
        if changed {
            outline.indentationPerLevel = bounds.width < 210 ? 10 : 12
            scroll.layoutSubtreeIfNeeded()
            let contentWidth = scroll.contentSize.width
            outline.outlineTableColumn?.width = contentWidth
            outline.setFrameSize(NSSize(width: contentWidth, height: outline.frame.height))
            outline.noteHeightOfRows(withIndexesChanged: IndexSet(integersIn: 0..<outline.numberOfRows))
        }
    }

    func reload(_ newTree: NavigationTree) {
        rebuilding = true
        tree = newTree
        titleWidths.removeAll()
        marked = nil
        current = nil
        browsing = false
        outline.reloadData()
        // Keep very large or deeply nested trees interactive. Reveal expands just the active path.
        if tree.items.count <= 500 && tree.items.allSatisfy({ $0.level < 32 }) {
            outline.expandItem(nil, expandChildren: true)
        }
        rebuilding = false
        updateCurrent(force: true)
        if window?.firstResponder === outline { focus() }
    }

    @objc private func browse() { browsing = true }

    #if GLANCY_BENCH
    func highlighted(_ item: Item) -> Bool {
        let row = outline.row(forItem: item)
        guard row >= 0, outline.visibleRect.intersects(outline.rect(ofRow: row)),
              let view = outline.rowView(atRow: row, makeIfNecessary: false) as? ChapterRow else { return false }
        return view.current
    }
    #endif

    func scheduleUpdate() {
        guard !pending, !isHidden else { return }
        pending = true
        DispatchQueue.main.async { [weak self] in
            self?.pending = false
            self?.updateCurrent()
        }
    }

    func updateCurrent(force: Bool = false) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("sidebar", timing) }
        #endif
        guard let reader, !rebuilding, tree.revision == reader.session.revision else { return }
        let item = tree.current(in: reader)
        guard force || current !== item else { return }
        current = item
        var visible = item
        while let node = visible, outline.row(forItem: node) < 0 { visible = node.parent }
        let previous = marked
        marked = visible
        locate.isEnabled = item != nil
        for node in [previous, visible].compactMap({ $0 }) {
            let row = outline.row(forItem: node)
            guard row >= 0 else { continue }
            if let view = outline.rowView(atRow: row, makeIfNecessary: false) as? ChapterRow {
                style(view, node)
            }
            if let cell = outline.view(atColumn: 0, row: row, makeIfNecessary: false) as? ChapterCell {
                style(cell.title, node)
            }
        }
        if !browsing, let visible { outline.scrollRowToVisible(outline.row(forItem: visible)) }
    }

    @objc func reveal() {
        guard let current else { return }
        rebuilding = true
        var parent = current.parent
        var path: [Item] = []
        while let node = parent { path.append(node); parent = node.parent }
        for node in path.reversed() { outline.expandItem(node) }
        rebuilding = false
        if floating { superview?.needsLayout = true }
        browsing = false
        updateCurrent(force: true)
        focus()
    }

    func focus() {
        guard outline.numberOfRows > 0 else { return }
        let row = marked.map { outline.row(forItem: $0) } ?? 0
        window?.makeFirstResponder(outline)
        select(max(0, row))
    }

    private func select(_ row: Int) {
        guard (0..<outline.numberOfRows).contains(row) else { return }
        outline.selectRowIndexes(IndexSet(integer: row), byExtendingSelection: false)
        outline.scrollRowToVisible(row)
    }

    @objc private func activate() {
        guard outline.clickedRow >= 0, let item = outline.item(atRow: outline.clickedRow) as? Item else { return }
        browsing = false
        reader?.navigate(item)
    }

    func handleKey(_ key: UInt16) -> Bool {
        let row = outline.selectedRow
        guard row >= 0, let item = outline.item(atRow: row) as? Item else { return false }
        switch key {
        case 125, 126:
            browsing = true
            select(row + (key == 125 ? 1 : -1))
        case 123:
            browsing = true
            if outline.isItemExpanded(item) { outline.collapseItem(item) }
            else if let parent = item.parent { select(outline.row(forItem: parent)) }
        case 124:
            browsing = true
            if !outline.isItemExpanded(item) { outline.expandItem(item) }
            else if !item.children.isEmpty { select(row + 1) }
        case 36, 76:
            browsing = false
            reader?.navigate(item)
        default: return false
        }
        return true
    }

    private func children(_ item: Any?) -> [Item] { (item as? Item)?.children ?? tree.roots }
    func outlineView(_ outlineView: NSOutlineView, numberOfChildrenOfItem item: Any?) -> Int { children(item).count }
    func outlineView(_ outlineView: NSOutlineView, child index: Int, ofItem item: Any?) -> Any { children(item)[index] }
    func outlineView(_ outlineView: NSOutlineView, isItemExpandable item: Any) -> Bool { !children(item).isEmpty }

    func outlineViewItemDidCollapse(_ notification: Notification) { folded() }
    func outlineViewItemDidExpand(_ notification: Notification) { folded() }
    private func folded() {
        guard !rebuilding else { return }
        scheduleHover()
        browsing = true
        updateCurrent(force: true)
        if floating { superview?.needsLayout = true }
    }

    private func style(_ row: ChapterRow, _ item: Item) {
        row.current = item === current
        row.ancestor = item === marked && !row.current
        row.needsDisplay = true
    }

    func outlineView(_ outlineView: NSOutlineView, rowViewForItem item: Any) -> NSTableRowView? {
        let id = NSUserInterfaceItemIdentifier("chapterRow")
        let row = outline.makeView(withIdentifier: id, owner: self) as? ChapterRow ?? ChapterRow()
        row.identifier = id
        style(row, item as! Item)
        return row
    }

    private func updateLabels() {
        heading.stringValue = reader?.pdf == nil ? L10n.text("sidebar.outline") : L10n.text("sidebar.bookmarks")
        outline.setAccessibilityLabel(heading.stringValue)
        locate.toolTip = L10n.text("sidebar.reveal")
        locate.setAccessibilityLabel(locate.toolTip)
    }

    func refreshLanguage() {
        updateLabels()
        titleWidths.removeAll()
        // Leave disclosure state, keyboard selection and scroll offset alone.
        outline.enumerateAvailableRowViews { [self] row, index in
            guard let node = outline.item(atRow: index) as? Item,
                  let cell = row.view(atColumn: 0) as? ChapterCell else { return }
            configure(cell, for: node)
        }
    }

    private func font(_ item: Item) -> NSFont {
        let weight: NSFont.Weight = item === current || item.level == 1 ? .semibold : item.level == 2 ? .medium : .regular
        return .systemFont(ofSize: item.level > 3 ? 12.5 : 13, weight: weight)
    }

    private func style(_ label: NSTextField, _ item: Item) {
        label.font = font(item)
        let secondary = item.level > 2 && !NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        label.textColor = item === marked ? ChapterRow.accent : secondary ? Self.secondaryTitle : .labelColor
        let name = item.page.map { L10n.format("sidebar.page", item.title, $0) } ?? item.title
        if item === current { label.setAccessibilityLabel(L10n.format("sidebar.current", name)) }
        else if item === marked { label.setAccessibilityLabel(L10n.format("sidebar.ancestor", name)) }
        else { label.setAccessibilityLabel(name) }
    }

    func outlineView(_ outlineView: NSOutlineView, heightOfRowByItem item: Any) -> CGFloat {
        let node = item as! Item
        let available = bounds.width - 52 - CGFloat(node.depth) * outline.indentationPerLevel
        guard node.title.utf8.count * 14 > Int(available) else { return 31 }
        // A drag changes available width on every frame, not the title metrics.
        let key = ObjectIdentifier(node)
        if let width = titleWidths[key] { return width > available ? 46 : 31 }
        let size: CGFloat = node.level > 3 ? 12.5 : 13
        let face = NSFont.systemFont(ofSize: size, weight: .semibold)
        let width = (node.title as NSString).size(withAttributes: [.font: face]).width
        titleWidths[key] = width
        return width > available ? 46 : 31
    }

    func outlineView(_ outlineView: NSOutlineView, viewFor tableColumn: NSTableColumn?, item: Any) -> NSView? {
        let node = item as! Item
        let id = NSUserInterfaceItemIdentifier("chapter")
        let cell = outline.makeView(withIdentifier: id, owner: self) as? ChapterCell ?? ChapterCell(frame: .zero)
        cell.identifier = id
        configure(cell, for: node)
        return cell
    }

    private func configure(_ cell: ChapterCell, for node: Item) {
        cell.title.stringValue = node.title
        cell.toolTip = node.page.map { L10n.format("sidebar.pageTip", node.title, $0) } ?? node.title
        style(cell.title, node)
    }
}

final class SidebarDivider: NSView {
    func refreshLanguage() {
        setAccessibilityLabel(L10n.text("sidebar.resize"))
        toolTip = L10n.text("sidebar.resizeTip")
        setAccessibilityHelp(L10n.text("sidebar.resizeHelp"))
    }

    private var start: (x: CGFloat, width: CGFloat)?
    private var hover = false
    private var tracking: NSTrackingArea?
    override var acceptsFirstResponder: Bool { true }

    override func resetCursorRects() { addCursorRect(bounds, cursor: .resizeLeftRight) }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.activeInKeyWindow, .inVisibleRect, .mouseEnteredAndExited],
                                  owner: self, userInfo: nil)
        addTrackingArea(area)
        tracking = area
    }
    override func mouseEntered(with event: NSEvent) { hover = true; needsDisplay = true }
    override func mouseExited(with event: NSEvent) { hover = false; needsDisplay = true }
    override func draw(_ dirtyRect: NSRect) {
        guard hover || start != nil || window?.firstResponder === self else { return }
        (start != nil || window?.firstResponder === self ? NSColor.controlAccentColor : .tertiaryLabelColor).setFill()
        NSBezierPath(roundedRect: NSRect(x: 5, y: bounds.midY - 21, width: 3, height: 42), xRadius: 2, yRadius: 2).fill()
    }

    override func mouseDown(with event: NSEvent) {
        guard let surface = superview as? ReaderSurface else { return }
        if event.clickCount == 2 { surface.resizeSidebar(222); return }
        (window?.windowController as? ReaderWindow)?.markdown?.text.beginResize()
        start = (event.locationInWindow.x, surface.sidebarWidth)
        needsDisplay = true
    }
    override func mouseDragged(with event: NSEvent) {
        guard let start else { return }
        (superview as? ReaderSurface)?.resizeSidebar(start.width + event.locationInWindow.x - start.x)
    }
    override func mouseUp(with event: NSEvent) {
        guard start != nil else { return }
        start = nil
        (window?.windowController as? ReaderWindow)?.markdown?.text.endResize()
        needsDisplay = true
    }

    func handleKey(_ key: UInt16, shift: Bool) -> Bool {
        guard let surface = superview as? ReaderSurface else { return false }
        let step: CGFloat = shift ? 10 : 1
        switch key {
        case 123: surface.resizeSidebar(surface.sidebarWidth - step)
        case 124: surface.resizeSidebar(surface.sidebarWidth + step)
        case 115: surface.resizeSidebar(180)
        case 119: surface.resizeSidebar(320)
        case 36, 76: surface.resizeSidebar(222)
        default: return false
        }
        return true
    }
}
