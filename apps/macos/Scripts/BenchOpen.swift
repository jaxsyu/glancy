// Test-only Launch Services sender. Never add the app or fixtures to Recent Items.
import AppKit
import Security

let args = CommandLine.arguments
guard (4...5).contains(args.count),
      let path = ProcessInfo.processInfo.environment["GLANCY_BENCH_DIR"] else { exit(2) }
let root = URL(fileURLWithPath: path, isDirectory: true).resolvingSymlinksInPath()
let app = URL(fileURLWithPath: args[1], isDirectory: true).resolvingSymlinksInPath()
let bundleName = root.lastPathComponent.hasPrefix("glancy-bench-异地 ") ? "改名 阅读器.app" : "GlancyBench.app"
guard root.lastPathComponent.hasPrefix("glancy-bench-"),
      root.deletingLastPathComponent().path == FileManager.default.temporaryDirectory.resolvingSymlinksInPath().path,
      app.path == root.appendingPathComponent(bundleName).path,
      let bundle = Bundle(url: app), bundle.bundleIdentifier == "org.glancy.reader.bench",
      bundle.executableURL?.resolvingSymlinksInPath().path == app.appendingPathComponent("Contents/MacOS/Glancy").path,
      ["cold", "warm"].contains(args[2]), ["front", "back"].contains(args[3]) else { exit(2) }

// A renamed Release or a stale running copy must fail before dispatch.
var code: SecStaticCode?
var requirement: SecRequirement?
let flags = SecCSFlags()
guard SecStaticCodeCreateWithPath(app as CFURL, flags, &code) == errSecSuccess, let code,
      SecRequirementCreateWithString(#"identifier "org.glancy.reader.bench""# as CFString, flags, &requirement) == errSecSuccess,
      let requirement, SecStaticCodeCheckValidity(code, SecCSFlags(rawValue: kSecCSStrictValidate), requirement) == errSecSuccess else { exit(2) }
if args[2] == "warm" {
    guard let value = ProcessInfo.processInfo.environment["GLANCY_BENCH_PID"], let pid = Int32(value), pid > 0,
          let owner = NSRunningApplication(processIdentifier: pid), !owner.isTerminated,
          owner.bundleIdentifier == bundle.bundleIdentifier,
          owner.bundleURL?.resolvingSymlinksInPath().path == app.path else { exit(2) }
}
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
