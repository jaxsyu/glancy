import AppKit
import PDFKit
import ReaderCore

extension ReaderWindow {
    @objc func showOutline(_ sender: Any?) {
        guard outlineButton.isEnabled else { return }
        dismissPreferences(restore: true)
        surface?.toggleSidebar()
    }

    func navigate(_ item: NavigationTree.Item) {
        guard opener != nil, session.revision == item.revision else { return }
        if let bookmark = item.bookmark, let pdf {
            guard pdf.jump(bookmark: bookmark) else {
                surface?.dismissOverlay()
                showPageHint("此书签没有可用的文档内目标")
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
            showMessage("未找到链接指向的标题")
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
                showMessage("仅支持链接到 Markdown 和 PDF 文档")
                return
            }
            session.resolveLink(relative) { [weak self] result in
                guard let self, self.window?.attachedSheet == nil else { return }
                switch result {
                case .success(let target):
                    self.opener?.openDocuments([target], fromLink: true, heading: heading)
                case .failure(ImageFailure.missing):
                    self.showMessage("找不到链接指向的文件")
                case .failure(ImageFailure.unauthorized):
                    self.showMessage("文件位于文档目录外或没有读取权限", detail: "请通过「文件 → 打开…」选择原文件。")
                case .failure(ImageFailure.unsupported):
                    self.showMessage("仅支持链接到 Markdown 和 PDF 文档")
                case .failure:
                    self.showMessage("无法读取链接指向的本地文件")
                }
            }
        case .web(let url):
            confirmWebsite(url)
        case .unsupported:
            showMessage("链接无效或不受支持")
        }
    }

    @objc func showPath() {
        showMessage(url.lastPathComponent, detail: url.path)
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
        let alert = NSAlert()
        alert.messageText = "用默认浏览器打开此网页？"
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
        alert.addButton(withTitle: "取消")
        alert.addButton(withTitle: "打开网页")
        alert.beginSheetModal(for: window) { [weak self, revision = session.revision] response in
            guard response == .alertSecondButtonReturn, let self, self.opener != nil,
                  self.session.revision == revision else { return }
            // Resolve the default handler independently of the document's host
            // so a universal link cannot select a native app instead.
            guard let browser = NSWorkspace.shared.urlForApplication(toOpen: URL(string: "https:")!) else {
                self.showMessage("未找到默认浏览器")
                return
            }
            self.handoff(target, to: browser)
        }
    }

    static func externalApplication(_ application: URL) -> Bool {
        guard application != Bundle.main.bundleURL, let id = Bundle(url: application)?.bundleIdentifier else { return false }
        return id != "org.glancy.reader" && id != "org.glancy.reader.bench"
    }

    @objc func openExternally() {
        guard let app = opener?.externalApps[pdf != nil], Self.externalApplication(app),
              NSWorkspace.shared.urlsForApplications(toOpen: url).contains(app) else {
            chooseApplication()
            return
        }
        handoff(url, to: app)
    }

    @objc func chooseApplication() {
        guard let window, window.attachedSheet == nil else { return }
        session.cancelLink()
        let applications = NSWorkspace.shared.urlsForApplications(toOpen: url).filter(Self.externalApplication)
        guard !applications.isEmpty else { showMessage("未找到能打开此文件的其他应用"); return }
        let picker = NSPopUpButton(frame: NSRect(x: 0, y: 0, width: 300, height: 26))
        for app in applications {
            let item = NSMenuItem(title: FileManager.default.displayName(atPath: app.path), action: nil, keyEquivalent: "")
            item.toolTip = app.path
            picker.menu?.addItem(item)
        }
        picker.selectItem(at: 0)
        let alert = NSAlert()
        alert.messageText = "用其他应用打开"
        alert.informativeText = url.lastPathComponent
        alert.accessoryView = picker
        alert.showsSuppressionButton = true
        let format = pdf == nil ? "Markdown" : "PDF"
        alert.suppressionButton?.title = "本次运行中用此应用打开其他 \(format) 文件"
        alert.suppressionButton?.state = opener?.externalApps[pdf != nil] == nil ? .off : .on
        alert.addButton(withTitle: "取消")
        alert.addButton(withTitle: "打开")
        alert.beginSheetModal(for: window) { [weak self, remember = alert.suppressionButton] response in
            guard response == .alertSecondButtonReturn, let self, self.opener != nil,
                  applications.indices.contains(picker.indexOfSelectedItem) else { return }
            let app = applications[picker.indexOfSelectedItem]
            self.opener?.externalApps[self.pdf != nil] = remember?.state == .on ? app : nil
            self.handoff(self.url, to: app)
        }
    }

    private func handoff(_ target: URL, to application: URL) {
        guard Self.externalApplication(application) else { showMessage("无法使用所选应用打开"); return }
        let failed = { [weak self] in self?.showMessage("无法使用所选应用打开，请重试或选择其他应用") }
        #if GLANCY_BENCH
        if let probe = Probe.shared {
            if probe.interceptHandoff(target, original: url) { failed() }
            return
        }
        #endif
        NSWorkspace.shared.open([target], withApplicationAt: application, configuration: .init()) { app, error in
            if error != nil || app == nil { DispatchQueue.main.async { failed() } }
        }
    }
}
