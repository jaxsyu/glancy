#if GLANCY_BENCH
import AppKit
import ReaderCore

extension MarkdownReader {
    func htmlInspection(_ argument: String, pasteboard: NSPasteboard) -> [String: Any] {
        guard let model = text.model, let storage = text.textStorage, let window = text.window else { return [:] }
        let parts = argument.split(separator: ":", maxSplits: 1).map(String.init)
        let action = parts.first ?? ""
        let value = parts.count > 1 ? parts[1] : ""
        let i = Int(value) ?? 0
        var result: [String: Any] = [:]
        let group = model.disclosures.indices.contains(i) ? model.disclosures[i] : nil
        func event(_ type: NSEvent.EventType, in target: NSView, at point: CGPoint) -> NSEvent {
            NSEvent.mouseEvent(with: type, location: target.convert(point, to: nil), modifierFlags: [],
                timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber, context: nil,
                eventNumber: 1, clickCount: 1, pressure: 1)!
        }
        func arrow() -> DisclosureButton? { group.flatMap { disclosures?.buttons[$0.summary] } }
        switch action {
        case "body":
            window.makeFirstResponder(text)
            text.setSelectedRange(.init(location: 0, length: 0))
        case "focus": window.makeFirstResponder(arrow())
        case "click":
            if let button = arrow() {
                text.mouseDown(with: event(.leftMouseDown, in: text, at: CGPoint(x: button.frame.maxX + 25, y: button.frame.midY)))
            }
        case "toggle":
            let start = DispatchTime.now().uptimeNanoseconds
            if let index = group?.summary { toggleDisclosure(index) }
            window.displayIfNeeded()
            result["ms"] = Double(DispatchTime.now().uptimeNanoseconds - start) / 1e6
        case "close": text.htmlPopover?.close()
        case "menu", "show", "select", "style", "imageLink":
            for block in model.blocks {
                var local = (block.text as NSString).range(of: action == "imageLink" ? "\u{fffc}" : value)
                if value == "x2", local.location != NSNotFound { local = NSRange(location: local.location + 1, length: 1) }
                guard local.location != NSNotFound, !text.mathMap.isHidden(block.range.location),
                      let target = block.embedded ? attachment(block)?.content : text,
                      let content = target.textStorage else { continue }
                let range = block.embedded ? local : text.mathMap.display(NSRange(location: block.range.location + local.location,
                                                                                  length: local.length))
                guard range.length > 0, NSMaxRange(range) <= content.length else { continue }
                let attrs = content.attributes(at: range.location, effectiveRange: nil)
                if action == "imageLink" {
                    guard attrs[.link] != nil else { continue }
                    let rect = window.convertFromScreen(target.firstRect(forCharacterRange: range, actualRange: nil))
                    let point = target.convert(CGPoint(x: rect.midX, y: rect.midY), from: nil)
                    result["imageFrame"] = [rect.minX, window.frame.height - rect.maxY, rect.width, rect.height]
                    let next = (block.text as NSString).range(of: "\u{fffc}", options: .backwards)
                    if next.location > local.location {
                        let sibling = NSRange(location: range.location + next.location - local.location, length: 1)
                        let box = window.convertFromScreen(target.firstRect(forCharacterRange: sibling, actualRange: nil))
                        result["sibling"] = target.handleImageChoice(at: target.convert(CGPoint(x: box.midX, y: box.midY), from: nil))
                    }
                    result["activated"] = target.handleImageChoice(at: point)
                } else if action == "style" {
                    let font = attrs[.font] as? NSFont
                    let style = attrs[.paragraphStyle] as? NSParagraphStyle
                    result["size"] = font?.pointSize
                    result["shift"] = attrs[.baselineOffset] as? NSNumber ?? 0
                    result["indent"] = style?.headIndent
                    result["center"] = style?.alignment == .center
                    result["bold"] = font?.fontDescriptor.symbolicTraits.contains(.bold)
                    result["underline"] = (attrs[.underlineStyle] as? NSNumber)?.intValue ?? 0
                    target.effectiveAppearance.performAsCurrentDrawingAppearance {
                        if let color = (attrs[.foregroundColor] as? NSColor)?.usingColorSpace(.sRGB) {
                            result["ink"] = [color.redComponent, color.greenComponent, color.blueComponent]
                                .map { Int(($0 * 255).rounded()) }
                        }
                    }
                    result["italic"] = attrs[.obliqueness] != nil || font?.fontDescriptor.symbolicTraits.contains(.italic) == true
                        || (font.map { CTFontGetMatrix($0).c != 0 } ?? false)
                    result["mono"] = font?.isFixedPitch
                    result["table"] = target !== text
                    result["mounted"] = target.window != nil
                    result["mark"] = target.currentMark == range
                } else if action == "select" {
                    target.setSelectedRange(range)
                    pasteboard.clearContents()
                    if target === text { text.writePlainText(to: pasteboard) }
                    else { attachment(block)?.inspectSelection(value, to: pasteboard) }
                    result["copy"] = pasteboard.string(forType: .string)
                } else {
                    let screen = target.firstRect(forCharacterRange: range, actualRange: nil)
                    let frame = target.convert(window.convertFromScreen(screen), from: nil)
                    let point = CGPoint(x: frame.minX + 2, y: frame.midY)
                    let menu = target.menu(for: event(.rightMouseDown, in: target, at: point))
                    result["menu"] = menu?.items.map(\.title)
                    if let menu, let item = menu.items.first(where: { $0.action == #selector(LinkedText.copyHTML(_:)) }) {
                        pasteboard.clearContents()
                        menu.performActionForItem(at: menu.index(of: item))
                        result["copy"] = pasteboard.string(forType: .string)
                    }
                    if action == "show", let menu,
                       let item = menu.items.first(where: { $0.action == #selector(LinkedText.showHTML(_:)) }) {
                        menu.performActionForItem(at: menu.index(of: item))
                        result["popover"] = target.htmlPopover?.isShown
                    }
                }
                break
            }
        default: break
        }
        if let button = arrow() {
            result["label"] = button.accessibilityLabel()
            result["expanded"] = button.isAccessibilityExpanded()
            result["focus"] = window.firstResponder === button
            result["y"] = button.frame.minY - text.visibleRect.minY
        }
        result["opened"] = model.disclosures.map { disclosures?.expanded($0.summary) == true }
        result["buttons"] = disclosures?.buttons.count
        result["math"] = text.mathMap.items.count
        result["length"] = storage.length
        result["map"] = model.blocks.allSatisfy { block in
            let offset = block.range.location
            let display = text.mathMap.display(offset)
            return text.mathMap.isHidden(offset) || (display < storage.length && text.mathMap.source(display) == offset)
        }
        return result
    }
}
#endif
