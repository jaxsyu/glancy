import AppKit

extension AppDelegate {
    // Global settings are independent of the active reading window.
    enum LayoutChange: Equatable {
        case font(ReadingPreferences.Typeface)
        case size(Int)
        case spacing(ReadingPreferences.Spacing)
        case width(Int)
        case step(Int)
        case reset
    }

    func changeLayout(_ change: LayoutChange) {
        var value = ReadingPreferences.layout
        var resetSize = false
        switch change {
        case .font(let font): value.font = font
        case .size(let size):
            guard ReadingPreferences.Layout.sizes.contains(size) else { return }
            value.size = size
            resetSize = true
        case .spacing(let spacing): value.spacing = spacing
        case .step(let delta): return changeLayout(.width(value.width + delta))
        case .width(let width):
            guard ReadingPreferences.Layout.widths.contains(width) else { return }
            value.width = width
        case .reset:
            value = .init()
            resetSize = true
        }
        ReadingPreferences.update(value)
        settings?.refreshReading()
        for window in readers.values {
            window.markdown?.applyPreferences(resetSize: resetSize)
            window.preferencesPanel?.controls.refresh()
        }
    }

    @objc private func chooseLayout(_ sender: NSMenuItem) {
        if let change = sender.representedObject as? LayoutChange { changeLayout(change) }
    }

    func makeReadingMenu(_ root: NSMenu) {
        func submenu(_ title: String) -> NSMenu {
            let menu = NSMenu(title: title)
            root.addItem(withTitle: title, action: nil, keyEquivalent: "").submenu = menu
            return menu
        }
        func add(_ menu: NSMenu, _ title: String, _ change: LayoutChange) {
            let item = menu.addItem(withTitle: title, action: #selector(chooseLayout(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = change
        }
        let fonts = submenu(L10n.text("reading.font"))
        for font in ReadingPreferences.Typeface.allCases { add(fonts, font.title, .font(font)) }
        let sizes = submenu(L10n.text("reading.globalSize"))
        for size in ReadingPreferences.Layout.sizes { add(sizes, "\(size) pt", .size(size)) }
        let spacing = submenu(L10n.text("reading.spacing"))
        for line in ReadingPreferences.Spacing.allCases { add(spacing, line.title, .spacing(line)) }
        let widths = submenu(L10n.text("reading.maxWidth"))
        for width in [420, 530, 630, 750, 900] { add(widths, "\(width) pt", .width(width)) }
        widths.addItem(.separator())
        add(widths, L10n.text("reading.narrow"), .step(-1))
        add(widths, L10n.text("reading.widen"), .step(1))
        root.addItem(.separator())
        add(root, L10n.text("reading.reset"), .reset)
    }
}

extension AppDelegate: NSMenuItemValidation {
    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        guard let change = menuItem.representedObject as? LayoutChange else { return true }
        let value = ReadingPreferences.layout
        if case .step(let step) = change {
            menuItem.title = step > 0 ? L10n.format("reading.widenFrom", value.width)
                                      : L10n.format("reading.narrowFrom", value.width)
            return ReadingPreferences.Layout.widths.contains(value.width + step)
        }
        let checked: [LayoutChange] = [.font(value.font), .size(value.size), .spacing(value.spacing), .width(value.width)]
        menuItem.state = checked.contains(change) ? .on : .off
        return true
    }
}
