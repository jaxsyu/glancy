import Foundation
import JavaScriptCore

// A wall clock deadline also interrupts layout loops inside JSCore. Cover VM
// startup, and leave the timer armed until the entire response is flushed.
signal(SIGALRM, SIG_DFL)
var signals = sigset_t()
sigaddset(&signals, SIGALRM)
guard pthread_sigmask(SIG_UNBLOCK, &signals, nil) == 0 else { exit(1) }

func deadline(_ milliseconds: Int32) {
    var timer = itimerval()
    timer.it_value.tv_sec = Int(milliseconds / 1000)
    timer.it_value.tv_usec = milliseconds % 1000 * 1000
    if setitimer(ITIMER_REAL, &timer, nil) != 0 { exit(1) }
}

deadline(2000)
// Mermaid schedules civil days through JavaScript Date. Keep their widths
// independent of DST and the reader's time zone inside this process only.
guard setenv("TZ", "UTC", 1) == 0 else { exit(1) }
tzset()
guard let context = JSContext() else { exit(1) }
context.evaluateScript(mermaidSource)
guard context.exception == nil, let render = context.objectForKeyedSubscript("renderDiagram"),
      render.isObject else { exit(1) }
deadline(0)
while let line = readLine() {
    autoreleasepool {
        deadline(600)
        var result = "limit"
        if let source = try? JSONDecoder().decode(String.self, from: Data(line.utf8)),
           source.utf8.count <= 16384 {
            result = "failed"
            if let value = render.call(withArguments: [source]), context.exception == nil,
               value.isString, let string = value.toString() {
                result = string.utf8.count <= 262144 ? string : "limit"
            }
            context.exception = nil
        }
        guard var data = try? JSONEncoder().encode(result) else { exit(1) }
        data.append(10)
        do { try FileHandle.standardOutput.write(contentsOf: data) } catch { exit(1) }
        deadline(0)
    }
}
