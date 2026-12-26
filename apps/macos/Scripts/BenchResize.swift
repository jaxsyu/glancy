// Only the explicit live-resize check drives the system pointer. Never request access.
import AppKit

let args = CommandLine.arguments
let boundary = args.count == 6 && args[3] == "boundary"
let reading = args.count == 6 && ["narrow", "restore", "roundtrip", "boundary"].contains(args[3])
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
      wide > (reading ? 459 : 900), narrow >= 360,
      NSEvent.pressedMouseButtons == 0 else { exit(2) }

_ = NSApplication.shared
let screen = CGDisplayBounds(CGMainDisplayID())
let left = args[3] == "left"
let start = CGPoint(x: left ? frame.minX + 1 : frame.maxX - 2, y: frame.midY)
let stops = reading ? (boundary || args[3] == "roundtrip" ? [narrow, wide] : [args[3] == "restore" ? wide : narrow])
    : [wide, narrow, left ? 1000 : 920]
let path = stops.map {
    start.x + (CGFloat($0) - frame.width) * (left ? -1 : 1)
}
guard ([start.x] + path).allSatisfy({ screen.insetBy(dx: 8, dy: 8).contains(CGPoint(x: $0, y: start.y)) }),
      let original = CGEvent(source: nil)?.location else { exit(3) }

func send(_ type: CGEventType, _ point: CGPoint) {
    CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: point,
            mouseButton: .left)?.post(tap: .cghidEventTap)
}

func drag() -> Bool {
    guard owner.isActive else { return false }
    send(.mouseMoved, start)
    defer { if owner.isActive { send(.mouseMoved, original) } }
    usleep(70000)
    let point = NSPoint(x: start.x, y: screen.height - start.y)
    guard owner.isActive, NSEvent.pressedMouseButtons == 0,
          NSWindow.windowNumber(at: point, belowWindowWithWindowNumber: 0) == Int(id) else { return false }
    var current = start
    send(.leftMouseDown, start)
    defer { send(.leftMouseUp, current) }
    usleep(50000)
    for target in path {
        let from = current.x
        let stride: CGFloat = boundary ? 2 : (reading ? 6 : 12)
        let steps = max(1, Int(ceil(abs(target - from) / stride)))
        for i in 1...steps {
            guard owner.isActive else { return false }
            current.x = (from + (target - from) * CGFloat(i) / CGFloat(steps)).rounded()
            send(.leftMouseDragged, current)
            usleep(18000)
        }
        // Also sample a stationary edge with the mouse still down.
        if !reading { usleep(160000) }
    }
    return owner.isActive
}
guard drag() else { exit(4) }
if reading { print(DispatchTime.now().uptimeNanoseconds) }
