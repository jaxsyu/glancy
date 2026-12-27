#if GLANCY_BENCH
import AppKit

extension MarkdownReader {
    func diagramInspection(_ argument: String, pasteboard: NSPasteboard) -> [String: Any] {
        let parts = argument.components(separatedBy: ":")
        let action = parts.last ?? ""
        let index = Int(parts.first ?? "") ?? 0
        let diagrams = text.model?.blocks.filter { $0.isMermaid } ?? []
        let detached = parts.first == "window"
        let viewer = diagramWindows.first(where: { $0.isKeyWindow }) ?? diagramWindows.last
        let item = diagrams.indices.contains(index) ? attachment(diagrams[index]) : nil
        let panel = detached ? viewer?.panel : item?.diagramView
        let start = DispatchTime.now().uptimeNanoseconds
        var result: [String: Any] = [:]
        if action == "safety" {
            let start = #"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 80"><rect width="80" height="50"/>"#
            let attacks = ["<script/>", "<foreignObject/>", "<animate/>", "<image href='file:///local'/>",
                           "<g onload='run()'/>", "<path fill='url(https://example.invalid)'/>",
                           "<style/>", "<a href='external'/>", "<path clip-path='url(../x)'/>",
                           "<set/>", "<use href='#ok'/>", "<g onclick='x'/>", "<path fill='var(--x)'/>",
                           "<path marker-end='url(file:///tmp/marker)'/>", "<rect width='-1'/>",
                           "<path d='M0,0L2,99999'/>", "<path d='M0,0A1,1 0 2,0 3,4'/>",
                           "<g transform='scale(99999,99999)'/>", "<circle r='NaN'/>",
                           "<text dominant-baseline='url(x)'/>", "<text x='1..2'/>"]
            result["safe"] = attacks.allSatisfy { DiagramSVG(start + $0 + "</svg>") == nil }
                && DiagramSVG("<!DOCTYPE svg>" + start + "</svg>") == nil
                && DiagramSVG("<?x y?>" + start + "</svg>") == nil
                && DiagramSVG("<!DOCTYPE svg [<!ENTITY x SYSTEM 'file:///never'>]>" + start + "&x;</svg>") == nil
                && DiagramSVG(start + "<path clip-path='url(#ok)'/></svg>") != nil
        }
        if let panel {
            let canvas = panel.canvas
            switch action {
            case "source", "chart":
                panel.mode.selectedSegment = action == "source" ? 1 : 0
                panel.mode.sendAction(panel.mode.action, to: panel.mode.target)
            case "+", "-", "reset", "open":
                let button = action == "+" ? panel.plus : action == "-" ? panel.minus :
                    action == "reset" ? panel.percent : panel.expand
                if !button.isHiddenOrHasHiddenAncestor, button.isEnabled {
                    button.sendAction(button.action, to: button.target)
                }
            case "copy":
                panel.copySource(to: pasteboard)
                result["copy"] = pasteboard.string(forType: .string)
                result["feedback"] = panel.copyButton.accessibilityLabel()
            case "pan": canvas.move(dx: 43, dy: -61)
            case "pinch": canvas.scale(canvas.percent * 1.5, around: NSPoint(x: 60, y: 60))
            case "contrast", "normal": canvas.strong = action == "contrast"
            case "fullscreen": panel.window?.toggleFullScreen(nil)
            case "close": panel.window?.performClose(nil)
            case "burst":
                var times: [Double] = []
                for _ in 0..<5 {
                    for step in [1, 1, 1, 1, 1, 1, 1, 0] {
                        let time = DispatchTime.now().uptimeNanoseconds
                        canvas.step(step)
                        canvas.displayIfNeeded()
                        times.append(Double(DispatchTime.now().uptimeNanoseconds - time) / 1e6)
                    }
                }
                result["times"] = times
            default: break
            }
            result["elapsed"] = Double(DispatchTime.now().uptimeNanoseconds - start) / 1e6
            result["scale"] = canvas.percent
            if let window = panel.window, !canvas.isHidden {
                let point = canvas.convert(NSPoint(x: canvas.bounds.midX, y: canvas.bounds.midY), to: nil)
                result["canvasHit"] = window.contentView?.hitTest(point) === canvas
            }
            result["label"] = panel.percent.title
            result["modes"] = (0..<panel.mode.segmentCount).compactMap { panel.mode.label(forSegment: $0) }
            result["pan"] = [canvas.zoom.pan.x, canvas.zoom.pan.y]
            result["enabled"] = [panel.minus.isEnabled, panel.plus.isEnabled]
            result["source"] = panel.mode.selectedSegment == 1
            result["error"] = panel.hint.stringValue
            result["chart"] = canvas.drawing != nil && !canvas.isHidden
            result["painted"] = canvas.painted
            result["requested"] = canvas.drawing?.requested
            result["returned"] = canvas.drawing?.returned
            result["decoded"] = canvas.drawing?.decoded
            result["firstDraw"] = canvas.firstDraw
            result["size"] = [panel.bounds.width, panel.bounds.height]
            if let drawing = canvas.drawing, let window = panel.window, !canvas.isHidden {
                // Top-left coordinates in the nominal WindowServer capture.
                let center = canvas.convert(NSPoint(x: canvas.bounds.midX + canvas.zoom.pan.x,
                                                    y: canvas.bounds.midY + canvas.zoom.pan.y), to: nil)
                let width = drawing.size.width * canvas.percent / 100
                let height = drawing.size.height * canvas.percent / 100
                result["plot"] = [center.x - width / 2, window.frame.height - center.y - height / 2, width, height]
            }
            result["scaleFactor"] = panel.window?.backingScaleFactor
            result["visible"] = !panel.visibleRect.isEmpty
            result["full"] = panel.window?.styleMask.contains(.fullScreen)
            result["zoomHidden"] = panel.percent.isHiddenOrHasHiddenAncestor
            let controls = panel.tabOrder.filter { !$0.isHiddenOrHasHiddenAncestor }
            let frames = controls.map { panel.convert($0.bounds, from: $0) }
            result["fits"] = frames.enumerated().allSatisfy { i, rect in
                panel.bounds.contains(rect) && !frames.prefix(i).contains { $0.intersects(rect) }
                    && (canvas.isHidden || !canvas.frame.intersects(rect))
            }
            if !detached, let item {
                result["modeY"] = panel.mode.convert(panel.mode.bounds, to: text).minY - text.visibleRect.minY
                result["intact"] = item.content?.string.utf8.elementsEqual(item.block.text.utf8) == true
                result["sourceWidth"] = item.content?.frame.width
                result["reason"] = item.diagram?.error?.rawValue ?? ""
                result["prism"] = item.syntaxInspection?["eligible"]
            }
        }
        result["title"] = diagramWindows.last?.title
        result["viewer"] = diagramWindows.last?.windowNumber
        result["count"] = diagramWindows.count
        result["started"] = DiagramRenderer.shared.started
        result["jobs"] = DiagramRenderer.shared.jobs
        result["cache"] = diagramCache.bytes
        result["body"] = settings.size
        result["offset"] = text.visibleRect.minY
        result["mounted"] = text.mountedProviders.count
        return result
    }
}
#endif
