import AppKit
import QuickLookUI

@objc(GlancyPreviewController)
final class PreviewController: NSViewController, QLPreviewingController {
    private let queue: OperationQueue = {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 1
        queue.qualityOfService = .userInitiated
        return queue
    }()
    private let text = NSTextView()
    private var pending: (task: BlockOperation, completion: (Error?) -> Void)?

    override func loadView() {
        let size = NSSize(width: 780, height: 720)
        let scroll = NSScrollView(frame: NSRect(origin: .zero, size: size))
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.backgroundColor = MarkdownBase.paper
        text.backgroundColor = MarkdownBase.paper
        text.isEditable = false
        text.isSelectable = true
        text.isAutomaticLinkDetectionEnabled = false
        text.isAutomaticDataDetectionEnabled = false
        text.importsGraphics = false
        text.isHorizontallyResizable = false
        text.isVerticallyResizable = true
        text.autoresizingMask = [.width]
        text.frame = NSRect(origin: .zero, size: scroll.contentSize)
        text.minSize = NSSize(width: 0, height: scroll.contentSize.height)
        text.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        _ = text.layoutManager // TextKit 1 supports native text tables and paragraph blocks.
        text.textContainer?.widthTracksTextView = true
        text.textContainer?.lineFragmentPadding = 1
        text.textContainerInset = NSSize(width: 27, height: 24)
        scroll.documentView = text
        view = scroll
        preferredContentSize = size
    }

    override func viewDidLayout() {
        super.viewDidLayout()
        guard let scroll = view as? NSScrollView else { return }
        let width = scroll.contentSize.width
        let margin = max(width < 460 ? 21 : 27, floor((width - 750) / 2))
        if text.textContainerInset.width != margin {
            text.textContainerInset = NSSize(width: margin, height: 24)
        }
    }

    func preparePreviewOfFile(at url: URL, completionHandler: @escaping (Error?) -> Void) {
        cancelPreview()
        _ = view
        text.string = ""
        let task = BlockOperation()
        pending = (task, completionHandler)
        task.addExecutionBlock { [weak self, weak task] in
            guard let task, !task.isCancelled else { return }
            let result = Result { try MarkdownPreview.read(url, task: task) }
            DispatchQueue.main.async { [weak self] in
                guard let self, let request = self.pending, request.task === task, !task.isCancelled else { return }
                self.pending = nil
                switch result {
                case .success(let content):
                    self.text.textStorage?.setAttributedString(content)
                    self.text.setSelectedRange(NSRange(location: 0, length: 0))
                    self.text.scrollToBeginningOfDocument(nil)
                    request.completion(nil)
                case .failure:
                    request.completion(CocoaError(.fileReadUnknown))
                }
            }
        }
        queue.addOperation(task)
    }

    private func cancelPreview() {
        guard let request = pending else { return }
        pending = nil
        request.task.cancel()
        request.completion(CocoaError(.userCancelled))
    }

    override func viewDidDisappear() {
        super.viewDidDisappear()
        cancelPreview()
    }

    deinit {
        pending?.task.cancel()
        pending?.completion(CocoaError(.userCancelled))
    }
}
