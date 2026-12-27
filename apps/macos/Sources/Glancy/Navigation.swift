import AppKit
import PDFKit
import ReaderCore
import UniformTypeIdentifiers

extension ReaderWindow {
    @objc func showOutline(_ sender: Any?) {
        guard outlineButton.isEnabled else { return }
        dismissPanel(restore: true)
        surface?.toggleSidebar()
    }

    func navigate(_ item: NavigationTree.Item) {
        guard opener != nil, session.revision == item.revision else { return }
        if let bookmark = item.bookmark, let pdf {
            guard pdf.jump(bookmark: bookmark) else {
                surface?.dismissOverlay()
                showPageHint(L10n.text("link.noDestination"))
                return
            }
            showPageHint("")
            pageChanged()
        } else if let entry = item.heading, let markdown {
            session.cancelLink()
            markdown.navigate(to: entry)
        } else { return }
        session.history.userAction()
        surface?.dismissOverlay()
        window?.makeFirstResponder(markdown?.text ?? pdf?.view)
    }

    func navigateToHeading(_ heading: String?, pending: Bool = false) {
        pendingHeading = nil
        guard let heading else { return }
        if !pending { session.history.userAction() }
        if session.revision == 0 && session.state == .loading {
            pendingHeading = heading
            return
        }
        guard session.revision > 0 else { return }
        guard let entry = markdown?.outline?.heading(for: heading) else {
            showMessage(L10n.text("link.noHeading"))
            return
        }
        markdown?.navigate(to: entry)
    }

    func follow(_ link: MarkdownLink) {
        guard opener != nil, window?.attachedSheet == nil else { return }
        session.cancelLink()
        switch link {
        case .heading(let heading):
            navigateToHeading(heading)
        case .document(let relative, let heading):
            guard URL.supportsDocumentExtension((relative as NSString).pathExtension) else {
                showMessage(L10n.text("link.unsupportedFile"))
                return
            }
            openLinkedDocument(relative, heading: heading, generation: opener?.recent.currentGeneration)
        case .web(let url):
            confirmWebsite(url)
        case .unsupported:
            showMessage(L10n.text("link.invalid"))
        }
    }

    private func openLinkedDocument(_ path: String, heading: String?, generation: Int?, selected: URL? = nil) {
        guard let opener else { return }
        let open = opener.readers.compactMapValues { $0.session.displayedStamp }
        session.resolveLink(path, open: open, selected: selected) { [weak self] result in
            guard let self, let opener = self.opener, let window = self.window, window.attachedSheet == nil else { return }
            switch result {
            case .success(let target):
                opener.openDocuments([target], fromLink: true, heading: heading,
                                     recordRecent: generation != nil && generation == opener.recent.currentGeneration)
            case .failure(ImageFailure.missing):
                self.showMessage(L10n.text("link.missing"))
            case .failure(ImageFailure.unauthorized):
                let alert = NSAlert()
                alert.messageText = L10n.text("error.permission")
                let prompt = L10n.format("link.chooseTarget", path)
                alert.informativeText = prompt
                alert.addButton(withTitle: L10n.text("common.cancel"))
                alert.addButton(withTitle: L10n.text("link.choose"))
                alert.beginSheetModal(for: window) { [weak self, revision = self.session.revision] response in
                    guard response == .alertSecondButtonReturn, let self, self.opener != nil,
                          self.session.revision == revision, let window = self.window else { return }
                    #if GLANCY_BENCH
                    if let probe = Probe.shared {
                        if let selected = probe.linkSelection {
                            self.openLinkedDocument(path, heading: heading, generation: generation, selected: selected)
                        }
                        return
                    }
                    #endif
                    let panel = NSOpenPanel()
                    panel.message = prompt
                    panel.allowedContentTypes = ["md", "markdown", "pdf"].compactMap { UTType(filenameExtension: $0) }
                    panel.resolvesAliases = false
                    panel.beginSheetModal(for: window) { [weak self] choice in
                        guard choice == .OK, let file = panel.url, let self, self.session.revision == revision else { return }
                        self.openLinkedDocument(path, heading: heading, generation: generation, selected: file)
                    }
                }
            case .failure(ImageFailure.mismatch):
                self.showMessage(L10n.text("link.mismatch"))
            case .failure(ImageFailure.unsupported):
                self.showMessage(L10n.text("link.unsupportedFile"))
            case .failure(ImageFailure.unsafe), .failure(ImageFailure.loop):
                self.showMessage(L10n.text("link.unsafe"), detail: L10n.text("link.checkLocation"))
            case .failure(ImageFailure.offline):
                self.showMessage(L10n.text("link.offline"))
            case .failure:
                self.showMessage(L10n.text("link.unreadable"))
            }
        }
    }

    private func showMessage(_ message: String, detail: String = "") {
        guard let window, opener != nil else { return }
        let alert = NSAlert()
        alert.messageText = message
        alert.informativeText = detail
        alert.beginSheetModal(for: window)
    }

    private func confirmWebsite(_ target: URL) {
        guard let window else { return }
        WebLink.confirm(target, in: window) { [weak self, revision = session.revision] browser in
            guard let self, self.opener != nil, self.session.revision == revision else { return }
            guard let browser else { self.showMessage(L10n.text("link.noBrowser")); return }
            self.handoff(target, to: browser) { [weak self] success in
                if !success { self?.handoffFailed() }
            }
        }
    }

    // Do not enumerate handlers in layout, drawing or the synchronous first-frame path.
    func refreshExternalButton() {
        applicationLookup += 1
        guard let id = ReadingPreferences.externalID(pdf: pdf != nil) else {
            if bar.externalID != nil { bar.showApplication(nil) }
            return
        }
        if bar.externalID != id { bar.showApplication(nil) }
        DispatchQueue.global(qos: .utility).async { [weak self, file = url, lookup = applicationLookup] in
            let match = NSWorkspace.shared.urlsForApplications(toOpen: file).lazy
                .compactMap(ExternalApplication.init).first { $0.id == id }
            DispatchQueue.main.async {
                guard let self, self.opener != nil, self.applicationLookup == lookup, self.url == file else { return }
                self.bar.showApplication(match)
            }
        }
    }

    @objc func openExternally() { openDocument(choose: false) }
    @objc func chooseApplication(_ sender: Any?) { openDocument(choose: true, source: sender as? NSButton) }

    private func openDocument(choose: Bool, source: NSButton? = nil) {
        guard let window, window.attachedSheet == nil, opener != nil, applicationMenu == nil else { return }
        dismissPanel(restore: true)
        surface?.dismissOverlay()
        session.cancelLink()
        let choices = applications()
        let id = ReadingPreferences.externalID(pdf: pdf != nil)
        let preferred = choices.first { $0.id == id }
        applicationLookup += 1
        bar.showApplication(preferred)
        if !choose, let preferred {
            openOriginal(with: preferred)
            return
        }
        guard !choices.isEmpty else { showMessage(L10n.text("external.noApplications")); return }

        let menu = NSMenu(title: L10n.text("external.openWith"))
        menu.autoenablesItems = false
        menu.minimumWidth = 213
        func heading(_ title: String) {
            menu.addItem(withTitle: title, action: nil, keyEquivalent: "").isEnabled = false
        }
        heading(menu.title)
        if id != nil && preferred == nil { heading(L10n.text("external.missing")) }
        for choice in choices {
            let item = menu.addItem(withTitle: choice.name, action: #selector(selectApplication(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = (url, choice)
            item.image = choice.icon(size: 19)
            item.state = choice.id == id ? .on : .off
        }
        applicationMenu = menu
        bar.choose.expanded = choose
        bar.external.expanded = !choose
        defer {
            applicationMenu = nil
            bar.choose.expanded = false
            bar.external.expanded = false
        }
        #if GLANCY_BENCH
        Probe.shared?.track(menu, in: window)
        #endif
        if let source, !source.isDescendant(of: bar) {
            popUp(menu, from: source)
        } else {
            let anchor = bar.choose.isHiddenOrHasHiddenAncestor ? bar.more : bar.choose
            let frame = anchor.convert(anchor.bounds, to: bar)
            let center = anchor.isHiddenOrHasHiddenAncestor ? bar.bounds.midX : frame.midX
            let x = max(12, min(bar.bounds.width - menu.size.width - 12, center - menu.size.width / 2))
            let y = anchor.isHiddenOrHasHiddenAncestor ? bar.bounds.maxY : frame.maxY + 11
            menu.popUp(positioning: nil, at: NSPoint(x: x, y: y), in: bar)
        }
    }

    private func applications() -> [ExternalApplication] {
        #if GLANCY_BENCH
        if Probe.shared?.noHandlers == true { return [] }
        #endif
        return ExternalApplication.choices(NSWorkspace.shared.urlsForApplications(toOpen: url))
    }

    @objc private func selectApplication(_ sender: NSMenuItem) {
        guard opener != nil, let (file, choice) = sender.representedObject as? (URL, ExternalApplication),
              url == file else { return }
        // The file or the installed app may have changed during menu tracking.
        guard let current = applications().first(where: { $0.id == choice.id }) else {
            refreshExternalButton()
            showMessage(L10n.text("external.selectedUnavailable"))
            return
        }
        openOriginal(with: current)
    }

    private func openOriginal(with application: ExternalApplication) {
        let format = pdf != nil
        let token = ReadingPreferences.beginChoice(pdf: format)
        handoff(url, to: application.url) { [weak self, file = url] success in
            guard let self, let opener = self.opener, self.url == file,
                  ReadingPreferences.isCurrent(token, pdf: format) else { return }
            guard success else { self.handoffFailed(); return }
            if ReadingPreferences.externalID(pdf: format) != application.id {
                opener.setExternalApplication(application.id, pdf: format)
                opener.settings?.refreshApplications()
            }
        }
    }

    private func handoffFailed() {
        guard window?.attachedSheet == nil else { return }
        showMessage(L10n.text("external.failed"))
    }

    private func handoff(_ target: URL, to application: URL, completion: @escaping (Bool) -> Void) {
        guard ExternalApplication(application) != nil else { completion(false); return }
        #if GLANCY_BENCH
        if let probe = Probe.shared {
            probe.simulateHandoff(target, original: url, completion: completion)
            return
        }
        #endif
        let options = NSWorkspace.OpenConfiguration()
        if target.isFileURL { options.addsToRecentItems = false }
        NSWorkspace.shared.open([target], withApplicationAt: application, configuration: options) { app, error in
            DispatchQueue.main.async { completion(error == nil && app != nil) }
        }
    }
}

enum WebLink {
    static func confirm(_ target: URL, in window: NSWindow, open: @escaping (URL?) -> Void) {
        let alert = NSAlert()
        if window.windowController is SettingsController { alert.icon = GlancyMark.image() }
        alert.messageText = L10n.text("link.confirm")
        let address = target.absoluteString
        if address.utf8.count <= 240 {
            alert.informativeText = address
        } else {
            // Keep the full URL inspectable even when it cannot fit in the sheet.
            let scroll = NSTextView.scrollableTextView()
            scroll.frame = NSRect(x: 0, y: 0, width: 380, height: 110)
            let text = scroll.documentView as? NSTextView
            text?.isEditable = false
            text?.isRichText = false
            text?.string = address
            alert.accessoryView = scroll
        }
        alert.addButton(withTitle: L10n.text("common.cancel")).keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: L10n.text("link.openPage"))
        alert.beginSheetModal(for: window) { response in
            guard response == .alertSecondButtonReturn else { return }
            // Resolve the default browser independently of the universal link's host.
            open(NSWorkspace.shared.urlForApplication(toOpen: URL(string: "https:")!))
        }
    }
}
