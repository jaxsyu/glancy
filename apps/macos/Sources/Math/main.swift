import AppKit

// Command Line Tools build of SwiftMath's MathRender target. Resolve only
// the signed resources of the enclosing app, independent of cwd and input.
extension Bundle {
    static let module = Bundle(url: Bundle.main.executableURL!
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent())!
}

// Keep upstream diagnostics out of the reply channel and out of logs.
let output = FileHandle(fileDescriptor: dup(STDOUT_FILENO), closeOnDealloc: true)
guard freopen("/dev/null", "w", stdout) != nil else { exit(1) }
signal(SIGALRM, SIG_DFL)
var signals = sigset_t()
sigaddset(&signals, SIGALRM)
guard pthread_sigmask(SIG_UNBLOCK, &signals, nil) == 0 else { exit(1) }
while let line = readLine() {
    alarm(1)
    autoreleasepool {
        let input = try? JSONDecoder().decode(MathRequest.self, from: Data(line.utf8))
        let encoder = JSONEncoder()
        encoder.outputFormatting = .withoutEscapingSlashes
        guard var reply = try? encoder.encode(input.flatMap(typeset)) else { exit(1) }
        reply.append(10)
        do { try output.write(contentsOf: reply) } catch { exit(1) }
    }
    alarm(0)
}
