import Foundation
import JavaScriptCore

// Only the build-time literal is evaluated. Stdin is a sequence of JSON
// [language, source] pairs, never script, paths, command arguments or URLs.
guard let context = JSContext(), let tokenize = context.evaluateScript(prismSource),
      context.exception == nil, tokenize.isObject else { exit(1) }

// A long regex cannot be interrupted by cancelling a DispatchWorkItem.
// ITIMER_REAL kills this helper even while JavaScriptCore is busy.
signal(SIGALRM, SIG_DFL)
var signals = sigset_t()
sigaddset(&signals, SIGALRM)
guard pthread_sigmask(SIG_UNBLOCK, &signals, nil) == 0 else { exit(1) }
func deadline(_ microseconds: Int32) {
    var timer = itimerval()
    timer.it_value.tv_usec = microseconds
    if setitimer(ITIMER_REAL, &timer, nil) != 0 { exit(1) }
}

while let line = readLine() {
    autoreleasepool {
        deadline(150_000)
        var response = "[]"
        if let args = try? JSONDecoder().decode([String].self, from: Data(line.utf8)), args.count == 2,
           let value = tokenize.call(withArguments: args), context.exception == nil, value.isString {
            response = value.toString()
        }
        context.exception = nil
        deadline(0)
        print(response)
        fflush(stdout)
    }
}
