import AppKit

// AppKit may send insertTab directly to the field editor (including via
// accessibility). Reveal the find field before AppKit skips hidden views.
final class PageEditor: NSTextView {
    override func insertTab(_ sender: Any?) {
        guard !hasMarkedText(), let reader = window?.windowController as? ReaderWindow,
              reader.field.isEnabled else { super.insertTab(sender); return }
        reader.focusSearch()
    }
}

// Keep AppKit's standard copy: action (including its contextual menu). Only the
// search editor with an empty selection can fall back to a live document hit.
final class SearchEditor: NSTextView {
    private var reader: ReaderWindow? { window?.windowController as? ReaderWindow }

    private var canCopyHit: Bool {
        guard !hasMarkedText(), selectedRange().length == 0, !string.isEmpty,
              let reader, reader.field.currentEditor() === self else { return false }
        if let md = reader.markdown { return md.query == string && md.hits.indices.contains(md.current) }
        guard let pdf = reader.pdf else { return false }
        return pdf.query == string && pdf.currentHit != nil
    }

    override func validateMenuItem(_ item: NSMenuItem) -> Bool {
        if item.action == #selector(copy(_:)), canCopyHit { return true }
        return super.validateMenuItem(item)
    }

    override func copy(_ sender: Any?) {
        guard canCopyHit else { super.copy(sender); return }
        #if GLANCY_BENCH
        if let board = Probe.shared?.copyDestination { copyHit(to: board); return }
        #endif
        copyHit(to: .general)
    }

    func copyHit(to board: NSPasteboard) {
        guard canCopyHit, let reader else { return }
        if let md = reader.markdown, let model = md.text.model {
            let hit = md.hits[md.current]
            let value = model.blocks[hit.block].plainText(in: hit.local)
            board.clearContents()
            board.setString(value, forType: .string)
        } else if let pdf = reader.pdf, let hit = pdf.currentHit {
            pdf.view.writePlainText(hit, to: board)
        }
    }
}

extension AppDelegate {
    func makeDisplayMenu(_ menu: NSMenu) {
        menu.addItem(withTitle: L10n.text("menu.outlineOrBookmarks"), action: #selector(ReaderWindow.showOutline(_:)), keyEquivalent: "O")
        menu.addItem(withTitle: L10n.text("menu.goToPage"), action: #selector(ReaderWindow.focusPage), keyEquivalent: "l")
        menu.addItem(withTitle: L10n.text("menu.readingPreferences"), action: #selector(ReaderWindow.showPreferences(_:)), keyEquivalent: "")
        menu.addItem(withTitle: L10n.text("focus.enter"), action: #selector(ReaderWindow.toggleReadingFocus), keyEquivalent: "")
        menu.addItem(withTitle: L10n.text("menu.backToTop"), action: #selector(ReaderWindow.backToTop), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: L10n.text("menu.zoomIn"), action: #selector(ReaderWindow.enlarge), keyEquivalent: "+")
        menu.addItem(withTitle: L10n.text("menu.zoomOut"), action: #selector(ReaderWindow.shrink), keyEquivalent: "-")
        menu.addItem(withTitle: L10n.text("menu.resetSize"), action: #selector(ReaderWindow.resetZoom), keyEquivalent: "0")
    }
}

extension ReaderWindow {
    func popUp(_ menu: NSMenu, from button: NSButton) {
        let anchor: NSView = button.isHiddenOrHasHiddenAncestor ? bar : button
        let point = NSPoint(x: anchor === bar ? 14 : 0, y: anchor.isFlipped ? anchor.bounds.maxY : 0)
        menu.popUp(positioning: nil, at: point, in: anchor)
    }

    @objc func backToTop() {
        dismissPanel(restore: false)
        session.history.userAction()
        markdown?.cancelHeading()
        markdown?.backToTop()
        pdf?.jump(1)
        window?.makeFirstResponder(markdown?.text ?? pdf?.view)
    }

    @objc func showMore() {
        guard let surface, let window, window.attachedSheet == nil, !bar.more.isHiddenOrHasHiddenAncestor else { return }
        if morePanel != nil { dismissMore(restore: true); return }
        dismissPanel(restore: true)
        surface.dismissOverlay()
        let panel = MorePanel(reader: self)
        morePanel = panel
        bar.more.expanded = true
        surface.addSubview(panel)
        surface.needsLayout = true
        surface.layoutSubtreeIfNeeded()
        panel.focusFirst(keyboard: !handlingMouseDown)
    }

    func dismissMore(restore: Bool) {
        guard let panel = morePanel, let window else { return }
        morePanel = nil
        bar.more.expanded = false
        removePanel(panel, from: window, restore: restore)
    }

    func moreMenu() -> NSMenu {
        let menu = NSMenu()
        menu.autoenablesItems = false
        func add(_ title: String, _ icon: String, _ action: Selector, _ key: String = "", app: Bool = false) {
            let item = menu.addItem(withTitle: title, action: action, keyEquivalent: key)
            if app { item.target = opener }
            else { item.target = self }
            item.isEnabled = app ? opener != nil : validateMenuItem(item)
            if !icon.isEmpty {
                item.image = NSImage(systemSymbolName: icon, accessibilityDescription: nil)?
                    .withSymbolConfiguration(.init(pointSize: 14, weight: .regular))
            }
        }
        add(L10n.text("more.open"), "folder", #selector(AppDelegate.choose), "o", app: true)
        if bar.filename.isHidden { add(L10n.text("menu.showPath"), "doc.text", #selector(showPath)) }
        if bar.external.isHiddenOrHasHiddenAncestor {
            add(L10n.text("menu.openWith"), "arrow.up.forward.square", #selector(openExternally))
            add(L10n.text("menu.chooseApp"), "square.stack", #selector(chooseApplication(_:)))
        }
        menu.addItem(.separator())
        add(L10n.text("reading.preferences"), "", #selector(showPreferences(_:)))
        if pdf != nil {
            add(L10n.text("menu.zoomIn"), "plus.magnifyingglass", #selector(enlarge), "+")
            add(L10n.text("menu.zoomOut"), "minus.magnifyingglass", #selector(shrink), "-")
        }
        add(pdf == nil ? L10n.text("menu.resetSize") : L10n.text("pdf.fitWidth"),
            pdf == nil ? "arrow.counterclockwise" : "arrow.left.and.right", #selector(resetZoom), "0")
        add(L10n.text("focus.enter"), "viewfinder", #selector(toggleReadingFocus))
        add(L10n.text("more.beginning"), "arrow.up.to.line", #selector(backToTop))
        menu.addItem(.separator())
        add(L10n.text("menu.settings"), "gearshape", #selector(AppDelegate.showSettings), ",", app: true)
        add(L10n.text("more.about"), "info.circle", #selector(AppDelegate.showAbout), app: true)
        return menu
    }
}
