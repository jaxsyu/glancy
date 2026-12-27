// Only the explicit live-resize check drives the system pointer. Never request access.
import AppKit

// Delays follow each event. Use one main-run-loop turn per step so AppKit
// can update activation state even during a long continuous drag.
typealias DragStep = (type: CGEventType, point: CGPoint, delay: TimeInterval)

final class Drag {
    private var steps: ArraySlice<DragStep>
    private var held: CGPoint?
    private let post: (CGEventType, CGPoint) -> Void
    private let allowed: (CGEventType) -> Bool
    private let pointer: () -> CGPoint?
    private var completed: Bool?

    init(_ steps: [DragStep], allowed: @escaping (CGEventType) -> Bool,
         pointer: @escaping () -> CGPoint?, post: @escaping (CGEventType, CGPoint) -> Void) {
        self.steps = steps[...]
        self.allowed = allowed
        self.pointer = pointer
        self.post = post
    }

    func cancel() {
        guard completed == nil else { return }
        completed = false
        if let held { post(.leftMouseUp, pointer() ?? held) }
        CFRunLoopStop(CFRunLoopGetMain())
    }

    private func advance() {
        guard completed == nil, let step = steps.popFirst() else { return }
        guard allowed(step.type) else {
            cancel()
            return
        }
        switch step.type {
        case .leftMouseDown, .leftMouseDragged: held = step.point
        case .leftMouseUp: held = nil
        default: break
        }
        post(step.type, step.point)
        if steps.isEmpty {
            completed = true
            CFRunLoopStop(CFRunLoopGetMain())
        } else {
            Timer.scheduledTimer(withTimeInterval: step.delay, repeats: false) { [weak self] _ in
                self?.advance()
            }
        }
    }

    func run() -> Bool {
        advance()
        while completed == nil { CFRunLoopRun() }
        return completed == true
    }
}

#if !BENCH_RESIZE_TEST
let args = CommandLine.arguments
let boundary = args.count == 6 && args[3] == "boundary"
let bottom = args.count == 6 && args[3] == "bottom"
let reading = bottom || (args.count == 6 && ["narrow", "restore", "roundtrip", "boundary"].contains(args[3]))
guard ProcessInfo.processInfo.environment["GLANCY_BENCH_DRAG"] == "1",
      CGPreflightPostEventAccess(), args.count == 6,
      let pid = Int32(args[1]), let id = UInt32(args[2]),
      let owner = NSRunningApplication(processIdentifier: pid), owner.isActive,
      owner.bundleIdentifier == "org.glancy.reader.bench",
      let info = (CGWindowListCopyWindowInfo(.optionIncludingWindow, id) as? [[String: Any]])?.first,
      info[kCGWindowOwnerPID as String] as? Int32 == pid,
      info[kCGWindowIsOnscreen as String] as? Bool == true,
      let bounds = info[kCGWindowBounds as String] as? NSDictionary,
      let frame = CGRect(dictionaryRepresentation: bounds),
      let wide = Int(args[4]), let narrow = Int(args[5]), wide > narrow, wide <= 1600,
      bottom ? (frame.height.rounded() == CGFloat(wide) && narrow >= 320)
             : (wide > (reading ? 459 : 900) && narrow >= 360),
      NSEvent.pressedMouseButtons == 0 else { exit(2) }

_ = NSApplication.shared
let screen = CGDisplayBounds(CGMainDisplayID())
let left = args[3] == "left"
let origin = bottom ? frame.maxY - 2 : (left ? frame.minX + 1 : frame.maxX - 2)
func edge(_ coordinate: CGFloat) -> CGPoint {
    bottom ? CGPoint(x: frame.midX, y: coordinate) : CGPoint(x: coordinate, y: frame.midY)
}
let start = edge(origin)
let stops = reading ? (boundary || args[3] == "roundtrip" ? [narrow, wide] : [args[3] == "restore" ? wide : narrow])
    : [wide, narrow, left ? 1000 : 920]
let path = stops.map {
    origin + (CGFloat($0) - (bottom ? frame.height : frame.width)) * (left ? -1 : 1)
}
guard ([origin] + path).allSatisfy({ screen.insetBy(dx: 8, dy: 8).contains(edge($0)) }),
      let original = CGEvent(source: nil)?.location else { exit(3) }

func send(_ type: CGEventType, _ point: CGPoint) {
    CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: point,
            mouseButton: .left)?.post(tap: .cghidEventTap)
}

let point = NSPoint(x: start.x, y: screen.height - start.y)
var steps: [DragStep] = [(.mouseMoved, start, 0.070), (.leftMouseDown, start, 0.050)]
var current = origin
for target in path {
    let from = current
    let stride: CGFloat = boundary ? 2 : (reading ? 6 : 12)
    let count = max(1, Int(ceil(abs(target - from) / stride)))
    for i in 1...count {
        current = (from + (target - from) * CGFloat(i) / CGFloat(count)).rounded()
        // Also sample a stationary edge with the mouse still down.
        let hold = !reading && i == count
        steps.append((.leftMouseDragged, edge(current), hold ? 0.178 : 0.018))
    }
}
steps.append((.leftMouseUp, edge(current), 0))
steps.append((.mouseMoved, original, 0))

let workspace = NSWorkspace.shared
let drag = Drag(steps, allowed: { type in
    guard owner.isActive, workspace.frontmostApplication?.processIdentifier == pid else { return false }
    return type != .leftMouseDown || (NSEvent.pressedMouseButtons == 0 &&
        NSWindow.windowNumber(at: point, belowWindowWithWindowNumber: 0) == Int(id))
}, pointer: { CGEvent(source: nil)?.location }, post: send)
// Latch even a brief switch away and back between two scheduled steps.
let observation = workspace.notificationCenter.addObserver(
    forName: NSWorkspace.didDeactivateApplicationNotification, object: nil, queue: .main
) { note in
    if let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication,
       app.processIdentifier == pid {
        drag.cancel()
    }
}
guard drag.run() else { exit(4) }
if reading { print(DispatchTime.now().uptimeNanoseconds) }
#endif
