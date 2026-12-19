import AppKit
import UniformTypeIdentifiers

final class AppDelegate: NSObject, NSApplicationDelegate {
    private(set) var readers: [URL: ReaderWindow] = [:]
    private var cascadePoint = NSPoint.zero

    func applicationWillFinishLaunching(_ notification: Notification) {
        makeMenu()
        #if GLANCY_BENCH
        Probe.shared?.install(self)
        #endif
    }

    func applicationShouldOpenUntitledFile(_ sender: NSApplication) -> Bool {
        if readers.isEmpty { choose() }
        return false
    }

    func application(_ sender: NSApplication, open urls: [URL]) {
        #if GLANCY_BENCH
        let received = DispatchTime.now().uptimeNanoseconds
        #endif
        for url in urls where url.isFileURL && ["md", "markdown", "pdf"].contains(url.pathExtension.lowercased()) {
            let key = url.standardizedFileURL
            if let controller = readers[key] {
                controller.window?.makeKeyAndOrderFront(nil)
                #if GLANCY_BENCH
                Probe.shared?.focused(controller)
                #endif
                continue
            }
            #if GLANCY_BENCH
            let controller = ReaderWindow(url: key, received: received)
            #else
            let controller = ReaderWindow(url: key)
            #endif
            readers[key] = controller
            controller.closed = { [weak self] in self?.readers[key] = nil }
            if let window = controller.window {
                if readers.count > 1 { window.cascadeTopLeft(from: cascadePoint) }
                cascadePoint = NSPoint(x: window.frame.minX + 22, y: window.frame.maxY - 22)
            }
        }
    }

    @objc private func choose() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = ["md", "markdown"].compactMap { UTType(filenameExtension: $0) } + [.pdf]
        panel.allowsMultipleSelection = true
        panel.begin { [weak self] response in
            if response == .OK { self?.application(NSApp, open: panel.urls) }
        }
    }

    private func makeMenu() {
        let main = NSMenu()
        func menu(_ title: String) -> NSMenu {
            let item = main.addItem(withTitle: title, action: nil, keyEquivalent: "")
            let menu = NSMenu(title: title)
            item.submenu = menu
            return menu
        }
        menu("Glancy").addItem(withTitle: "退出 Glancy", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        let file = menu("文件")
        file.addItem(withTitle: "打开…", action: #selector(choose), keyEquivalent: "o").target = self
        file.addItem(withTitle: "选择文中图片…", action: #selector(ReaderWindow.chooseImage), keyEquivalent: "")
        file.addItem(withTitle: "关闭", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        let edit = menu("编辑")
        edit.addItem(withTitle: "复制", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "粘贴", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "全选", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        edit.addItem(.separator())
        edit.addItem(withTitle: "查找…", action: #selector(ReaderWindow.focusSearch), keyEquivalent: "f")
        edit.addItem(withTitle: "下一个", action: #selector(ReaderWindow.nextMatch), keyEquivalent: "g")
        edit.addItem(withTitle: "上一个", action: #selector(ReaderWindow.previous), keyEquivalent: "G")
        NSApp.mainMenu = main
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.regular)
app.run()
