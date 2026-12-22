// Test-only Launch Services sender. Never add the app or fixtures to Recent Items.
import AppKit

let args = CommandLine.arguments
let app = URL(fileURLWithPath: args[1], isDirectory: true)
guard Bundle(url: app)?.bundleIdentifier == "org.glancy.reader.bench" else { exit(2) }
let options = NSWorkspace.OpenConfiguration()
options.addsToRecentItems = false
options.promptsUserIfNeeded = false
options.allowsRunningApplicationSubstitution = false
options.createsNewApplicationInstance = args[2] == "cold"
options.activates = args[3] == "front"
options.environment = ProcessInfo.processInfo.environment.filter { $0.key.hasPrefix("GLANCY_") }
let done: (NSRunningApplication?, Error?) -> Void = { running, error in
    exit(error == nil && running?.bundleIdentifier == "org.glancy.reader.bench" ? 0 : 1)
}
if args.count == 5 {
    NSWorkspace.shared.open([URL(fileURLWithPath: args[4])], withApplicationAt: app,
                            configuration: options, completionHandler: done)
} else {
    NSWorkspace.shared.openApplication(at: app, configuration: options, completionHandler: done)
}
dispatchMain()
