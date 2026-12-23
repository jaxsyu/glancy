import AppKit

extension LinkedText {
    private struct Context {
        let raw: String
        let point: CGPoint
    }

    func htmlMenu(_ original: NSMenu?, raw: String, point: CGPoint) -> NSMenu {
        let menu = original ?? NSMenu()
        if !menu.items.isEmpty { menu.addItem(.separator()) }
        for (title, action) in [("查看 HTML 源码", #selector(showHTML(_:))), ("复制 HTML 源码", #selector(copyHTML(_:)))] {
            let command = menu.addItem(withTitle: title, action: action, keyEquivalent: "")
            command.target = self
            command.representedObject = Context(raw: raw, point: point)
        }
        return menu
    }

    @objc private func showHTML(_ sender: NSMenuItem) {
        guard let context = sender.representedObject as? Context, window != nil else { return }
        htmlPopover?.close()
        let panel = NSPopover()
        let width = min(500, max(220, visibleRect.width - 48))
        let source = SourcePanel(context.raw, width: width, label: "HTML 源码")
        source.onClose = { [weak panel] in panel?.performClose(nil) }
        panel.contentViewController = source
        panel.behavior = .transient
        panel.animates = false
        panel.show(relativeTo: CGRect(origin: context.point, size: CGSize(width: 1, height: 1)),
                   of: self, preferredEdge: .maxY)
        htmlPopover = panel
    }

    @objc private func copyHTML(_ sender: NSMenuItem) {
        guard let context = sender.representedObject as? Context else { return }
        #if GLANCY_BENCH
        let board = Probe.shared?.htmlPasteboard ?? NSPasteboard.general
        #else
        let board = NSPasteboard.general
        #endif
        board.clearContents()
        board.setString(context.raw, forType: .string)
    }
}
