// Test-only Launch Services sender. Never add the app or fixtures to Recent Items.
import AppKit

let args = CommandLine.arguments
guard (4...5).contains(args.count),
      let path = ProcessInfo.processInfo.environment["GLANCY_BENCH_DIR"] else { exit(2) }
let root = URL(fileURLWithPath: path, isDirectory: true).resolvingSymlinksInPath()
let app = URL(fileURLWithPath: args[1], isDirectory: true).resolvingSymlinksInPath()
let bundleName = root.lastPathComponent.hasPrefix("glancy-bench-异地 ") ? "改名 阅读器.app" : "GlancyBench.app"
guard root.lastPathComponent.hasPrefix("glancy-bench-"),
      root.deletingLastPathComponent().path == FileManager.default.temporaryDirectory.resolvingSymlinksInPath().path,
      app.path == root.appendingPathComponent(bundleName).path,
      Bundle(url: app)?.bundleIdentifier == "org.glancy.reader.bench" else { exit(2) }
let options = NSWorkspace.OpenConfiguration()
options.addsToRecentItems = false
options.promptsUserIfNeeded = false
options.allowsRunningApplicationSubstitution = false
options.createsNewApplicationInstance = args[2] == "cold"
if options.createsNewApplicationInstance {
    // Historical assertions and the override round trip both start with Simplified Chinese.
    options.arguments = ["-AppleLanguages", "(\"zh-Hans\", en)"]
}
options.activates = args[3] == "front"
options.environment = ProcessInfo.processInfo.environment.filter { $0.key.hasPrefix("GLANCY_") }
let workspace = NSWorkspace.shared
var request: UInt64 = 0
let done: (NSRunningApplication?, Error?) -> Void = { running, error in
    guard error == nil, let running, running.bundleIdentifier == "org.glancy.reader.bench",
          running.bundleURL?.resolvingSymlinksInPath().path == app.path,
          running.processIdentifier > 0 else { exit(1) }
    // One reply on this invocation's private pipe, only after PID validation.
    print(running.processIdentifier, request)
    exit(0)
}
if args.count == 5 {
    let document = URL(fileURLWithPath: args[4])
    guard document.resolvingSymlinksInPath().pathComponents.starts(with: root.pathComponents) else { exit(2) }
    let documents = [document]
    request = DispatchTime.now().uptimeNanoseconds
    workspace.open(documents, withApplicationAt: app, configuration: options, completionHandler: done)
} else {
    request = DispatchTime.now().uptimeNanoseconds
    workspace.openApplication(at: app, configuration: options, completionHandler: done)
}
dispatchMain()
