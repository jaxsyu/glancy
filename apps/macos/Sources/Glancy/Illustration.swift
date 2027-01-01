import AppKit
import ReaderCore

// Each state occupies one UTF-16 unit. The complete alternative text stays
// available to copy and in the tooltip, even when the card truncates its title.
final class Illustration {
    enum Access: Equatable { case denied, retry(String) }

    let attachment: NSTextAttachment
    let options: ImageOptions
    let alt: String
    let failure: ImageFailure?
    let loading: Bool
    let standalone: Bool
    private(set) var label: String
    #if GLANCY_PREVIEW
    private(set) var pixels: CGImage?

    func reserve(_ size: CGSize) {
        guard loading, let picture = attachment as? PictureAttachment else { return }
        let reserved = PictureAttachment.displaySize(size, options, inTable: false)
        guard reserved.width > 0, reserved.height > 0, reserved.height <= 4096 else { return }
        picture.reservation = reserved
    }
    #endif

    init(_ result: Result<DecodedPicture, ImageFailure>?, alt: String, options: ImageOptions,
         inTable: Bool = false, standalone: Bool = false, access: Access? = nil) {
        self.alt = alt
        self.standalone = standalone
        self.options = options
        loading = result == nil
        let title = alt.isEmpty ? L10n.text("image.title") : alt
        switch result {
        case let .success(decoded):
            #if GLANCY_PREVIEW
            pixels = decoded.pixels
            #endif
            failure = nil
            label = options.title ?? title
            attachment = PictureAttachment(decoded: decoded, title: title, options: options, inTable: inTable)
        case .failure, .none:
            if case let .failure(reason) = result { failure = reason } else { failure = nil }
            label = failure.map { L10n.format("image.failureLabel", $0.message, title) }
                ?? L10n.format("image.loadingLabel", title)
            let card = ImageNotice(title: title, reason: failure, access: access, reservation: standalone ? options : nil)
            attachment = PictureAttachment(card: card, inTable: inTable)
        }
    }

    // Regenerate only Glancy's status card. A decoded picture keeps its pixels.
    func localized(inTable: Bool = false) -> Illustration? {
        if let card = (attachment as? PictureAttachment)?.card {
            return Illustration(failure.map { .failure($0) }, alt: alt, options: options,
                                inTable: inTable, standalone: standalone, access: card.access)
        }
        guard alt.isEmpty else { return nil }
        let title = L10n.text("image.title")
        attachment.image?.accessibilityDescription = title
        label = options.title ?? title
        return self
    }

    func displayImage(for size: NSSize) -> NSImage? {
        if let card = (attachment as? PictureAttachment)?.card, size != attachment.bounds.size {
            return card.image(size: size)
        }
        return attachment.image
    }

    func tableSize(width: CGFloat) -> CGSize {
        let intrinsic = attachment.bounds.size
        guard intrinsic.width > width else { return intrinsic }
        return (attachment as? PictureAttachment)?.card?.size(width: width)
            ?? CGSize(width: width, height: intrinsic.height * width / intrinsic.width)
    }

    // TextKit can retain old viewport fragments after a refresh or close.
    deinit { attachment.image = nil }
}

private final class PictureAttachment: NSTextAttachment {
    let card: ImageNotice?
    #if GLANCY_BENCH
    private var rasterID: Double?
    #endif
    private let inTable: Bool
    private static let cellLimit: CGFloat = 288
    #if GLANCY_PREVIEW
    var reservation: CGSize?
    #endif

    static func displaySize(_ size: CGSize, _ options: ImageOptions, inTable: Bool) -> CGSize {
        let maxWidth = inTable ? cellLimit : CGFloat(ReadingPreferences.Layout.widths.upperBound)
        let width = options.width.map { CGFloat($0) / size.width }
        let height = options.height.map { CGFloat($0) / size.height }
        let scale = min(maxWidth / size.width, width ?? height ?? 1, height ?? width ?? 1)
        return NSSize(width: size.width * scale, height: size.height * scale)
    }

    init(decoded: DecodedPicture, title: String, options: ImageOptions, inTable: Bool) {
        self.inTable = inTable
        card = nil
        super.init(data: nil, ofType: nil)
        allowsTextAttachmentView = false
        let bitmap = decoded.original
        let size = Self.displaySize(bitmap.size, options, inTable: inTable)
        // Cells draw the full, square-cornered bitmap. A drawing-handler
        // image would make AppKit snapshot it again for each clipped row.
        #if GLANCY_PREVIEW
        let raster: CGImage? = decoded.pixels
        #else
        let raster = inTable ? bitmap.cgImage(forProposedRect: nil, context: nil, hints: nil)
                             : (size == bitmap.size ? decoded.rounded : nil)
        #endif
        if let raster {
            #if GLANCY_BENCH
            rasterID = ScrollProbe.active?.live?.identifier()
            if let rasterID { ScrollProbe.active?.note("nativePicture", nil, rasterID) }
            #endif
            let picture = NSImage(cgImage: raster, size: size)
            picture.accessibilityDescription = title
            image = picture
            bounds = NSRect(origin: .zero, size: size)
            return
        }
        #if GLANCY_BENCH
        let pictureID = ScrollProbe.active?.live?.identifier() ?? 0
        #endif
        let picture = NSImage(size: size, flipped: false) { rect in
            NSGraphicsContext.saveGraphicsState()
            defer { NSGraphicsContext.restoreGraphicsState() }
            if !inTable && min(rect.width, rect.height) >= 32 {
                NSBezierPath(roundedRect: rect, xRadius: 8, yRadius: 8).addClip()
            }
            #if GLANCY_BENCH
            let live = ScrollProbe.active?.live, began = live?.start()
            defer { live?.finish("pictureDraw", began, pictureID) }
            #endif
            bitmap.draw(in: rect, from: .zero, operation: .sourceOver, fraction: 1)
            return true
        }
        picture.cacheMode = .never
        picture.accessibilityDescription = title
        image = picture
        bounds = NSRect(origin: .zero, size: size)
    }

    init(card: ImageNotice, inTable: Bool) {
        self.inTable = inTable
        self.card = card
        super.init(data: nil, ofType: nil)
        allowsTextAttachmentView = false
        let width = inTable ? Self.cellLimit : CGFloat(ReadingPreferences.Layout.widths.upperBound)
        let size = card.size(width: width)
        image = card.image(size: size)
        bounds = NSRect(origin: .zero, size: size)
    }

    required init?(coder: NSCoder) { nil }

    // Table layout already includes the cell's intrinsic size. The main text
    // container can narrow on resize without reloading or decoding any pixels.
    override func attachmentBounds(for attributes: [NSAttributedString.Key: Any],
                                   location: NSTextLocation, textContainer: NSTextContainer?,
                                   proposedLineFragment line: CGRect, position: CGPoint) -> CGRect {
        #if GLANCY_PREVIEW
        if let size = reservation {
            let width = min(size.width, line.width > 0 ? line.width : size.width)
            return CGRect(x: 0, y: 0, width: width, height: size.height * width / size.width)
        }
        #endif
        guard !inTable, line.width > 0, line.width < bounds.width else { return bounds }
        let size = card?.size(width: line.width)
            ?? NSSize(width: line.width, height: bounds.height * line.width / bounds.width)
        return NSRect(origin: .zero, size: size)
    }

    override func image(for bounds: CGRect, attributes: [NSAttributedString.Key: Any],
                        location: NSTextLocation, textContainer: NSTextContainer?) -> NSImage? {
        #if GLANCY_PREVIEW
        // ReadingText mounts the visible image directly on a layer.
        if !inTable { return nil }
        #endif
        #if GLANCY_BENCH
        if let rasterID { ScrollProbe.active?.note("pictureRequested", nil, rasterID) }
        #endif
        guard let card, bounds.size != self.bounds.size, !bounds.isEmpty else { return image }
        return card.image(size: bounds.size)
    }
}

private struct ImageNotice {
    let access: Illustration.Access?
    var choose: Bool { access != nil }
    private let loading: Bool
    private let reservation: ImageOptions?
    private let title: NSAttributedString
    private let reason: NSAttributedString
    private let action: NSAttributedString?
    private let description: String

    init(title: String, reason: ImageFailure?, access: Illustration.Access?, reservation: ImageOptions?) {
        self.reservation = reservation
        self.access = access
        loading = reason == nil
        let message: String
        switch reason {
        case nil: message = L10n.text("image.loading")
        case .unauthorized: message = L10n.text("image.noPermission")
        case .missing: message = L10n.text("image.notFound")
        case .decode: message = L10n.text("image.damaged")
        case let .some(reason): message = L10n.format("image.failureSentence", reason.message)
        }
        description = L10n.format("image.description", title, message)
        action = access.map { access in
            let caption = access == .denied ? L10n.text("image.chooseOriginal") : L10n.text("common.retry")
            return NSAttributedString(string: caption, attributes: [
                .font: NSFont.systemFont(ofSize: 12.5), .foregroundColor: MarkdownStyle.link
            ])
        }
        let size = CGFloat(14)
        self.title = NSAttributedString(string: title, attributes: [
            .font: NSFont.systemFont(ofSize: size, weight: .medium), .foregroundColor: MarkdownStyle.ink
        ])
        self.reason = NSAttributedString(string: message, attributes: [
            .font: NSFont.systemFont(ofSize: 12.5), .foregroundColor: MarkdownStyle.secondary
        ])
    }

    private func stacked(_ width: CGFloat) -> Bool { choose && width < 380 }

    func buttonFrame(in rect: CGRect) -> CGRect {
        let below = stacked(rect.width)
        return CGRect(x: below ? rect.minX + 54 : rect.maxX - 110,
                      y: below ? rect.maxY - 42 : rect.midY - 13.5, width: 94, height: 27)
    }

    private func textSize(width: CGFloat) -> NSSize {
        let available = max(1, width - 54 - 16 - (choose && !stacked(width) ? 106 : 0))
        let limit = NSSize(width: available, height: 3 * ReadingPreferences.Layout().lineHeight)
        let height = title.boundingRect(with: limit, options: [.usesLineFragmentOrigin]).height
        return NSSize(width: available, height: max(21, ceil(min(height, limit.height))) + 4 + 19)
    }

    func size(width: CGFloat) -> NSSize {
        if loading {
            guard let reservation else { return NSSize(width: min(width, 220), height: 42) }
            // Reserve a bounded display area only for a standalone image.
            // Use the requested aspect when known, otherwise a landscape
            // slot capped like a pending diagram. Inline labels stay compact.
            let requested = CGFloat(reservation.width ?? Int(width))
            let w = min(width, requested)
            let h = reservation.height.map { CGFloat($0) * w / max(1, requested) } ?? min(w / 2, 212)
            return NSSize(width: max(min(width, 220), w), height: max(42, min(width, h)))
        }
        let height = textSize(width: width).height + 30 + (stacked(width) ? 36 : 0)
        return NSSize(width: width, height: max(84, height))
    }

    func image(size: NSSize) -> NSImage {
        let image = NSImage(size: size, flipped: true) { rect in
            if loading {
                var left: CGFloat = 4
                if reservation != nil && rect.height > 42 {
                    MarkdownStyle.surface.setFill()
                    NSBezierPath(roundedRect: rect, xRadius: 8, yRadius: 8).fill()
                    left = max(16, floor((rect.width - title.size().width - 27) / 2))
                }
                let symbol = NSImage(systemSymbolName: "photo", accessibilityDescription: nil)?
                    .withSymbolConfiguration(.init(hierarchicalColor: MarkdownStyle.secondary))
                symbol?.draw(in: NSRect(x: left, y: rect.midY - 8, width: 19, height: 16),
                             from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
                title.draw(with: NSRect(x: left + 27, y: rect.midY - 10, width: max(1, rect.width - left - 30), height: 20),
                           options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
                return true
            }
            let path = NSBezierPath(roundedRect: rect.insetBy(dx: 0.3, dy: 0.3), xRadius: 12, yRadius: 12)
            MarkdownStyle.surface.setFill()
            path.fill()
            MarkdownStyle.divider.setStroke()
            path.lineWidth = 0.6
            path.stroke()
            let center = rect.midY - (stacked(rect.width) ? 18 : 0)
            let icon = NSImage(systemSymbolName: "photo", accessibilityDescription: nil)?
                .withSymbolConfiguration(.init(hierarchicalColor: MarkdownStyle.secondary))
            icon?.draw(in: NSRect(x: 16, y: center - 11, width: 26, height: 22),
                       from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
            let text = textSize(width: rect.width)
            let top = center - text.height / 2
            title.draw(with: NSRect(x: 54, y: top, width: text.width, height: text.height - 23),
                       options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
            reason.draw(with: NSRect(x: 54, y: top + text.height - 19, width: text.width, height: 19),
                        options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
            if let action {
                let button = buttonFrame(in: rect)
                MarkdownStyle.paper.setFill()
                NSBezierPath(roundedRect: button, xRadius: 7, yRadius: 7).fill()
                action.draw(at: NSPoint(x: button.midX - action.size().width / 2,
                                        y: button.midY - action.size().height / 2))
            }
            return true
        }
        image.cacheMode = .never
        image.accessibilityDescription = description
        return image
    }
}

#if !GLANCY_PREVIEW
extension LinkedText {
    func handleImageChoice(_ event: NSEvent) -> Bool {
        handleImageChoice(at: convert(event.locationInWindow, from: nil))
    }

    enum ImageAction {
        case button(Illustration.Access?)
        case link(Any, Int)
    }

    func handleImageChoice(at point: NSPoint) -> Bool {
        guard let reader = window?.windowController as? ReaderWindow, reader.session.state != .loading,
              let action = imageAction(at: point, caret: characterIndexForInsertion(at: point)) else { return false }
        switch action {
        case .button(.retry(let name)): reader.session.images?.retry(name)
        case .button: reader.chooseImage()
        case .link(let link, let index): clicked(onLink: link, at: index)
        }
        return true
    }

    func imageAction(at point: NSPoint, caret: Int) -> ImageAction? {
        guard let layout = textLayoutManager, let manager = layout.textContentManager,
              let storage = textStorage else { return nil }
        for index in [caret, caret - 1] where index >= 0 && index < storage.length {
            guard let item = storage.attribute(.attachment, at: index, effectiveRange: nil) as? PictureAttachment,
                  item.card?.choose == true || storage.attribute(.link, at: index, effectiveRange: nil) != nil,
                  let location = manager.location(manager.documentRange.location, offsetBy: index) else { continue }
            let frame: CGRect
            if let cell = table?.imageFrames[index] {
                frame = cell
            } else {
                guard let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable,
                      let end = manager.location(location, offsetBy: 1),
                      let span = NSTextRange(location: location, end: end) else { continue }
                // TextKit can count the alignment offset twice in the attachment's x
                // coordinate. Use the glyph segment for x and the actual bitmap for y.
                let origin = textContainerOrigin
                var rect = fragment.frameForTextAttachment(at: location)
                    .offsetBy(dx: origin.x, dy: fragment.layoutFragmentFrame.minY + origin.y)
                layout.enumerateTextSegments(in: span, type: .standard, options: .rangeNotRequired) { _, glyph, _, _ in
                    rect.origin.x = origin.x + glyph.minX
                    return false
                }
                frame = rect
            }
            if let card = item.card, card.choose, card.buttonFrame(in: frame).contains(point) {
                return .button(card.access)
            }
            if frame.contains(point), let link = storage.attribute(.link, at: index, effectiveRange: nil) {
                return .link(link, index)
            }
        }
        return nil
    }
}
#endif
