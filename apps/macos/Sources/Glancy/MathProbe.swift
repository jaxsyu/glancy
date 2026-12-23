#if GLANCY_BENCH
import AppKit

extension MarkdownReader {
    func mathInspection(_ argument: String, pasteboard: NSPasteboard) -> [String: Any] {
        let parts = argument.components(separatedBy: ":")
        let index = Int(parts.first ?? "") ?? 0
        let action = parts.last ?? ""
        let blocks = text.model?.blocks.filter { $0.displayMath != nil } ?? []
        let item = blocks.indices.contains(index) ? attachment(blocks[index]) : nil
        let controls = item?.mathControls
        var result: [String: Any] = [:]
        let inline = text.mathMap.items.filter { text.formulaFrame($0) != nil }
        switch action {
        case "hover", "leave": controls?.hover(action == "hover")
        case "toggle": controls?.toggle.performClick(nil)
        case "focus": text.window?.makeFirstResponder(controls?.toggle)
        case "body":
            text.window?.makeFirstResponder(text)
            text.setSelectedRange(NSRange(location: 0, length: 0))
        case "contrast": text.window?.appearance = NSAppearance(named: .accessibilityHighContrastAqua)
        case "normal": text.window?.appearance = nil
        case "copy":
            if let item { result["copied"] = item.copyCode(to: pasteboard) }
            result["copy"] = pasteboard.string(forType: .string)
            result["feedback"] = controls?.copyButton.title
        case "pan":
            if let scroll = item?.content?.enclosingScrollView {
                scroll.contentView.scroll(to: NSPoint(x: 130, y: 0))
                scroll.reflectScrolledClipView(scroll.contentView)
            }
        case "menu", "partial", "inline":
            if inline.indices.contains(index), let frame = text.formulaFrame(inline[index]) {
                let formula = inline[index]
                result["menu"] = text.formulaMenu(at: NSPoint(x: frame.midX, y: frame.midY))?.items.map(\.title)
                if action == "partial" {
                    text.setSelectedRange(NSRange(location: formula.offset, length: 1))
                    text.writePlainText(to: pasteboard)
                } else if action == "inline" { text.showSource(formula, copyTo: pasteboard) }
                result["copy"] = pasteboard.string(forType: .string)
            }
        case "close": text.mathPopover?.close()
        default: break
        }
        result["popover"] = text.mathPopover?.isShown ?? false
        result["key"] = text.focusedFormula != nil
        result["visible"] = controls?.alphaValue == 1
        result["focus"] = controls.map { text.window?.firstResponder === $0.toggle } ?? false
        result["mode"] = controls?.toggle.title
        result["source"] = item?.math?.showingSource
        result["drawn"] = item?.math?.drawing?.painted ?? 0
        result["intact"] = item?.block.text == item?.content?.string
        result["width"] = item?.content?.frame.width
        result["pan"] = item?.content?.enclosingScrollView?.contentView.bounds.minX
        result["y"] = controls.map { $0.convert($0.bounds, to: nil).minY }
        result["scroll"] = text.visibleRect.minY
        result["inline"] = inline.count
        result["offsets"] = inline.map(\.offset)
        result["painted"] = inline.map(\.drawing.painted)
        result["sizes"] = inline.map { [$0.bounds.width, $0.bounds.height, $0.bounds.minY] }
        result["cache"] = math?.bytes ?? 0
        result["started"] = math?.started ?? 0
        result["reused"] = math?.reused ?? 0
        result["request"] = math?.firstRequest ?? 0
        result["reply"] = math?.firstReply ?? 0
        result["busy"] = math?.busy ?? false
        result["map"] = text.mathMap.items.allSatisfy {
            text.mathMap.source(NSRange(location: $0.offset, length: 1)) == $0.run.range
        }
        return result
    }
}
#endif
