import AppKit

/// Only accept file URLs. Leave text, links and file promises to their own destinations.
final class FileDropView: NSView {
    private weak var opener: AppDelegate?

    init(opener: AppDelegate) {
        self.opener = opener
        super.init(frame: .zero)
        registerForDraggedTypes([.fileURL])
    }

    required init?(coder: NSCoder) { nil }

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation {
        sender.draggingSourceOperationMask.intersection(.copy)
    }

    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        acceptFiles(from: sender.draggingPasteboard)
    }

    func acceptFiles(from pasteboard: NSPasteboard) -> Bool {
        guard let opener, let urls = pasteboard.readObjects(forClasses: [NSURL.self],
            options: [.urlReadingFileURLsOnly: true]) as? [URL], !urls.isEmpty else { return false }
        return opener.openDocuments(urls)
    }
}
