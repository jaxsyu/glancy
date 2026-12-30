import AppKit

// The document owns its viewport. Only this non-interactive edge fades over it.
private final class ReadingEdge: NSView {
    var paper = NSColor.white
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override func draw(_ dirtyRect: NSRect) {
        NSGradient(starting: paper.withAlphaComponent(0), ending: paper)?.draw(in: bounds, angle: 90)
    }
}

final class ReaderSurface: FileDropView {
    private let bar: ReaderToolbar
    private let reader: NSView
    private let textNotice: NSTextField
    var opening: OpeningNotice? {
        didSet {
            oldValue?.removeFromSuperview()
            if let opening { addSubview(opening, positioned: .below, relativeTo: bar) }
        }
    }
    private var reservesBanner = false
    var banner: UpdateBanner? {
        didSet {
            guard oldValue !== banner else { return }
            oldValue?.removeFromSuperview()
            reservesBanner = false
            if let banner {
                #if GLANCY_BENCH
                bannerCount += 1
                #endif
                banner.paper = paper
                addSubview(banner, positioned: .below, relativeTo: bar)
            }
        }
    }
    private let edge = ReadingEdge()
    private weak var pageError: NSTextField?
    #if GLANCY_BENCH
    // A transient banner can be gone by the time the driver polls the next frame.
    private(set) var bannerCount = 0
    private(set) var maxBannerInset: CGFloat = 0
    var pageErrorFrame: [CGFloat]? {
        guard let hint = pageError, hint.superview === self else { return nil }
        return [hint.frame.minX, bounds.height - hint.frame.maxY, hint.frame.width, hint.frame.height]
    }
    var showsFade: Bool { !edge.isHidden }
    #endif
    private weak var clip: NSClipView?
    private let paper: NSColor

    init(opener: AppDelegate, bar: ReaderToolbar, reader: NSView, textNotice: NSTextField) {
        self.bar = bar
        self.reader = reader
        self.textNotice = textNotice
        paper = (reader as? PassiveView)?.backgroundColor ?? MarkdownStyle.paper
        super.init(opener: opener)
        edge.paper = paper
        edge.isHidden = true
        addSubview(reader)
        addSubview(edge)
        addSubview(textNotice)
        addSubview(bar)
    }

    required init?(coder: NSCoder) { nil }

    // A solid layer color avoids rasterizing a window-sized backing store for the paper.
    override var wantsUpdateLayer: Bool { true }

    override func updateLayer() {
        layer?.backgroundColor = paper.cgColor
        if waitingForDisplay {
            DispatchQueue.main.async { [weak self] in
                guard let self, self.waitingForDisplay else { return }
                self.waitingForDisplay = false
                self.needsLayout = true
            }
        }
    }

    private var wantsDock = ReadingPreferences.sidebarOpen
    private var overlay = false
    private var preferredWidth: CGFloat = 222
    private(set) var sidebar: ReaderSidebar?
    private(set) var divider: SidebarDivider?
    private var readout: NSTextField?
    private var hideReadout: DispatchWorkItem?
    private var waitingForDisplay = false
    private(set) var focusExit: FocusExit?
    private var previousOverlay = false
    var pageEntry = false
    var readingFocus: Bool { focusExit != nil }
    private var narrow: Bool { readingFocus || bounds.width < 680 }

    // While focused, even a wide window uses a temporary outline.
    // Never toggle the saved sidebar preference during this transition.
    func toggleReadingFocus(reader: ReaderWindow) {
        if let exit = focusExit {
            exit.detach()
            focusExit = nil
            overlay = previousOverlay && narrow && bar.outline.isEnabled
            pageEntry = false
        } else {
            previousOverlay = overlay
            overlay = false
            let exit = FocusExit(reader: reader)
            focusExit = exit
            addSubview(exit)
            exit.reveal(for: 2.5)
        }
        needsLayout = true
    }

    var sidebarWidth: CGFloat { min(preferredWidth, min(320, bounds.width - 486)) }
    var visibleSidebar: ReaderSidebar? { sidebar?.isHidden == false ? sidebar : nil }
    var navigationOrder: [NSView] {
        guard let panel = visibleSidebar else { return [] }
        return [panel.outline, panel.locate] + (divider.map { [$0] } ?? [])
    }

    func updateFocus() {
        bar.updateFocus()
        (window?.windowController as? ReaderWindow)?.preferencesPanel?.controls.updateFocus()
        divider?.needsDisplay = true
        visibleSidebar?.outline.needsDisplay = true
    }

    func resizeSidebar(_ width: CGFloat) {
        guard !narrow, let divider, !divider.isHidden else { return }
        preferredWidth = max(180, min(width.rounded(), min(320, bounds.width - 486)))
        needsLayout = true
        layoutSubtreeIfNeeded()
        if readout == nil {
            let label = NSTextField(labelWithString: "")
            label.alignment = .center
            label.font = .monospacedDigitSystemFont(ofSize: 12, weight: .medium)
            label.drawsBackground = true
            label.backgroundColor = .windowBackgroundColor
            label.wantsLayer = true
            label.layer?.cornerRadius = 10
            label.layer?.masksToBounds = true
            addSubview(label)
            readout = label
        }
        readout?.stringValue = "\(Int(sidebarWidth)) pt"
        readout?.frame = NSRect(x: divider.frame.maxX + 8, y: bounds.midY, width: 66, height: 20)
        readout?.isHidden = false
        hideReadout?.cancel()
        let hide = DispatchWorkItem { [weak self] in self?.readout?.isHidden = true }
        hideReadout = hide
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.1, execute: hide)
    }

    func toggleSidebar() {
        #if GLANCY_BENCH
        let probe = ScrollProbe.active
        let started = probe?.start()
        defer {
            if let live = probe?.live {
                probe?.note("toggle", started, visibleSidebar == nil ? 0 : 1)
                live.snapshot((window?.windowController as? ReaderWindow)?.markdown)
            }
        }
        #endif
        waitingForDisplay = false
        if narrow { overlay.toggle() }
        else {
            wantsDock.toggle()
            ReadingPreferences.sidebarOpen = wantsDock
        }
        needsLayout = true
        layoutSubtreeIfNeeded()
        if let panel = visibleSidebar {
            panel.focus()
            if !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
                let fade = CABasicAnimation(keyPath: "opacity")
                fade.fromValue = 0
                fade.toValue = 1
                fade.duration = 0.145
                fade.timingFunction = CAMediaTimingFunction(name: .easeOut)
                panel.layer?.add(fade, forKey: "reveal")
            }
        }
    }

    func dismissOverlay() {
        guard overlay else { return }
        overlay = false
        needsLayout = true
        layoutSubtreeIfNeeded()
    }

    func documentChanged() {
        if !bar.outline.isEnabled { overlay = false }
        guard sidebar != nil || wantsDock else { return }
        // Reserve the remembered width now. Populate the tree after the first display.
        if sidebar == nil && !narrow && bar.outline.isEnabled {
            waitingForDisplay = true
            needsDisplay = true
        }
        needsLayout = true
    }

    private func layoutSidebar(height: CGFloat) -> CGFloat {
        if !narrow { overlay = false }
        else { readout?.isHidden = true }
        let show = bar.outline.isEnabled && (narrow ? overlay : wantsDock)
        guard show || sidebar != nil, let owner = window?.windowController as? ReaderWindow else { return 0 }
        if !show {
            if let panel = visibleSidebar {
                if let focus = window?.firstResponder as? NSView, focus.isDescendant(of: panel) || focus === divider {
                    window?.makeFirstResponder(owner.markdown?.text ?? owner.pdf?.view)
                }
                panel.isHidden = true
                divider?.isHidden = true
                readout?.isHidden = true
                bar.outline.contentTintColor = .labelColor
            }
            if sidebar?.tree.revision != owner.session.revision {
                sidebar?.removeFromSuperview()
                sidebar = nil
                divider?.removeFromSuperview()
                divider = nil
            }
            return 0
        }
        if waitingForDisplay { return narrow ? 0 : sidebarWidth + 12 }
        if sidebar == nil {
            let panel = ReaderSidebar(reader: owner, tree: NavigationTree(owner))
            let handle = SidebarDivider()
            handle.setAccessibilityElement(true)
            handle.setAccessibilityRole(.splitter)
            handle.refreshLanguage()
            addSubview(panel)
            addSubview(handle)
            sidebar = panel
            divider = handle
        }
        guard let panel = sidebar, let handle = divider else { return 0 }
        if panel.tree.revision != owner.session.revision { panel.reload(NavigationTree(owner)) }
        if panel.isHidden { panel.isHidden = false; panel.updateCurrent(force: true) }
        panel.floating = narrow
        bar.outline.contentTintColor = .controlAccentColor
        handle.isHidden = narrow
        let width = narrow ? min(259, bounds.width - 50) : sidebarWidth
        if narrow && panel.frame.width != width {
            panel.setFrameSize(NSSize(width: width, height: panel.frame.height))
            panel.layoutSubtreeIfNeeded()
        }
        let h = max(0, narrow ? min(height - 12, panel.naturalHeight) : height - 12)
        panel.frame = NSRect(x: 12, y: height - h, width: width, height: h)
        handle.frame = NSRect(x: width + 7, y: 21, width: 13, height: height - 30)
        handle.setAccessibilityValue("\(Int(width)) pt")
        return narrow ? 0 : width + 12
    }

    func showPageError(_ hint: NSTextField) {
        pageError = hint
        addSubview(hint)
        needsLayout = true
    }

    func showDestination(clearance: CGFloat) {
        if clearance < edge.frame.height { edge.isHidden = true }
        else { scrolled() }
    }

    func observe(_ view: NSClipView?) {
        guard view !== clip else { return }
        if let clip { NotificationCenter.default.removeObserver(self, name: NSView.boundsDidChangeNotification, object: clip) }
        clip = view
        if let view {
            view.postsBoundsChangedNotifications = true
            NotificationCenter.default.addObserver(self, selector: #selector(scrolled),
                                                   name: NSView.boundsDidChangeNotification, object: view)
        }
        scrolled()
    }

    @objc private func scrolled() {
        guard let clip else { return }
        visibleSidebar?.scheduleUpdate()
        let hidden = clip.atDocumentStart
        if edge.isHidden != hidden { edge.isHidden = hidden }
        if banner != nil, !reservesBanner { needsLayout = true }
    }

    override func layout() {
        super.layout()
        alignWindowButtons()
        let width = bounds.width
        let compact = readingFocus && !bar.searching && !pageEntry
        let full = window?.styleMask.contains(.fullScreen) == true
        let height = compact ? (full ? 0 : CGFloat(44)) : bar.height(for: width)
        let top = bounds.height - height
        bar.isHidden = compact
        bar.frame = NSRect(x: 0, y: top, width: width, height: height)
        focusExit?.position(in: self, hidden: !compact, fullScreen: full)
        bar.needsLayout = true
        let left = layoutSidebar(height: top)
        let space = banner?.place(left: left, right: width, top: top) ?? 0
        let noticeWidth = max(1, width - left - 28)
        let local = textNotice.isHidden ? 0 : ceil(textNotice.cell!.cellSize(forBounds:
            NSRect(x: 0, y: 0, width: noticeWidth, height: .greatestFiniteMagnitude)).height) + 10
        // In mid-document the strip masks the scrolled edge, leaving the
        // window coordinates of the paper and its scroll clips untouched.
        // Reserve room at the beginning or if a visible hit needs protection.
        if let banner, !reservesBanner {
            let owner = window?.windowController as? ReaderWindow
            reservesBanner = clip?.atDocumentStart != false || local > 0
                || owner?.matchFrame(in: self)?.intersects(banner.frame) == true
        }
        let h = max(0, top - (reservesBanner ? space : 0) - local)
        textNotice.frame = NSRect(x: left + 14, y: h + 5, width: noticeWidth, height: max(0, local - 10))
        opening?.frame = NSRect(x: left, y: 0, width: width - left, height: h)
        reader.frame = NSRect(x: left, y: 0, width: width - left, height: h)
        #if GLANCY_BENCH
        if banner != nil { maxBannerInset = max(maxBannerInset, top - local - reader.frame.maxY) }
        #endif
        edge.frame = NSRect(x: left, y: top - space - local - 17, width: width - left, height: 17)
        if let panel = (window?.windowController as? ReaderWindow)?.preferencesPanel {
            bar.layoutSubtreeIfNeeded()
            panel.position(in: self, top: top - space - local + 3)
        }
        if let panel = (window?.windowController as? ReaderWindow)?.morePanel {
            bar.layoutSubtreeIfNeeded()
            panel.position(in: self, bar: bar)
        }
        if let panel = (window?.windowController as? ReaderWindow)?.locationPanel {
            bar.layoutSubtreeIfNeeded()
            panel.position(in: self, bar: bar)
        }
        if let hint = pageError, hint.superview === self {
            bar.layoutSubtreeIfNeeded()
            let size = hint.intrinsicContentSize
            let center = bar.page.convert(bar.page.bounds, to: self).midX
            let x = max(10, min(width - size.width - 10, center - size.width / 2))
            hint.frame = NSRect(x: x.rounded(), y: top - space - local - 4 - size.height, width: size.width, height: size.height)
        }
        if let button = window?.firstResponder as? NSButton, button.isDescendant(of: bar) {
            bar.layoutSubtreeIfNeeded()
            if button.isHiddenOrHasHiddenAncestor {
                window?.makeFirstResponder(bar.searching ? bar.field : (reader as? NSScrollView)?.documentView ?? reader)
            }
        }
    }
}

extension NSView {
    // Keep AppKit's top border on the window edge. The standard buttons
    // are bottom-aligned in the compact title bar.
    func alignWindowButtons() {
        guard let window, !window.styleMask.contains(.fullScreen),
              let close = window.standardWindowButton(.closeButton),
              let titleBar = close.siblingContainer(of: self),
              titleBar.frame.height <= 32, titleBar.frame.width == bounds.width else { return }
        let center = close.convert(close.bounds, to: self).midY
        let delta = isFlipped ? center - 29 : bounds.maxY - 29 - center
        if delta < -0.5 {
            var frame = titleBar.frame
            frame.origin.y += delta
            frame.size.height -= delta
            titleBar.frame = frame
        }
    }

    func siblingContainer(of content: NSView) -> NSView? {
        var view: NSView? = self
        while let current = view, current.superview !== content.superview { view = current.superview }
        return view === content ? nil : view
    }
}
