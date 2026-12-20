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
        menu.addItem(withTitle: "目录或书签", action: #selector(ReaderWindow.showOutline(_:)), keyEquivalent: "O")
        menu.addItem(withTitle: "前往页码…", action: #selector(ReaderWindow.focusPage), keyEquivalent: "l")
        menu.addItem(withTitle: "阅读偏好…", action: #selector(ReaderWindow.showPreferences), keyEquivalent: "")
        menu.addItem(withTitle: "回到文档开头", action: #selector(ReaderWindow.backToTop), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: "放大", action: #selector(ReaderWindow.enlarge), keyEquivalent: "+")
        menu.addItem(withTitle: "缩小", action: #selector(ReaderWindow.shrink), keyEquivalent: "-")
        menu.addItem(withTitle: "还原字号", action: #selector(ReaderWindow.resetZoom), keyEquivalent: "0")
    }
}

extension ReaderWindow {
    func popUp(_ menu: NSMenu, from button: NSButton) {
        let anchor: NSView = button.isHiddenOrHasHiddenAncestor ? bar : button
        let point = NSPoint(x: anchor === bar ? 14 : 0, y: anchor.isFlipped ? anchor.bounds.maxY : 0)
        menu.popUp(positioning: nil, at: point, in: anchor)
    }

    func zoomModes() -> NSMenu {
        let menu = NSMenu()
        guard let pdf else { return menu }
        let manual = String(format: "手动 %.0f%%", pdf.view.scaleFactor * 100)
        for (tag, title) in ["适合宽度", "适合页面", manual].enumerated() {
            let item = menu.addItem(withTitle: title, action: #selector(selectZoomMode(_:)), keyEquivalent: "")
            item.target = self
            item.tag = tag
            item.state = pdf.zoomMode.rawValue == tag ? .on : .off
        }
        return menu
    }

    @objc func showPreferences() {
        let menu = zoomModes()
        if pdf == nil { opener?.makeReadingMenu(menu) }
        popUp(menu, from: bar.preferences)
    }

    @objc func backToTop() {
        session.history.userAction()
        markdown?.backToTop()
        pdf?.jump(1)
        window?.makeFirstResponder(markdown?.text ?? pdf?.view)
    }

    @objc func showMore() {
        let menu = NSMenu()
        func add(_ title: String, _ action: Selector, _ key: String = "") {
            menu.addItem(withTitle: title, action: action, keyEquivalent: key).target = self
        }
        if bar.filename.isHidden { add("显示完整路径", #selector(showPath)) }
        if bar.external.isHiddenOrHasHiddenAncestor {
            add("用其他应用打开…", #selector(openExternally))
            add("另选应用…", #selector(chooseApplication))
        }
        if bar.preferences.isHidden { add("阅读偏好…", #selector(showPreferences)) }
        if !menu.items.isEmpty { menu.addItem(.separator()) }
        add("放大", #selector(enlarge), "+")
        add("缩小", #selector(shrink), "-")
        add(pdf == nil ? "还原字号" : "适合宽度", #selector(resetZoom), "0")
        menu.addItem(.separator())
        add("回到文档开头", #selector(backToTop))
        popUp(menu, from: bar.more)
    }
}
