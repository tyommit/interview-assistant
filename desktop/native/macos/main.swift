import AVFoundation
import Darwin
import ScreenCaptureKit

enum Language: String {
    case en, ru

    var question: String {
        self == .ru ? "В чём разница между HDD и SSD?" : "What is the difference between an HDD and an SSD?"
    }
}

enum Command: Equatable {
    case zoom, mic, test(Language), selfTest

    init?(_ args: [String]) {
        switch args {
        case ["zoom"]: self = .zoom
        case ["mic"]: self = .mic
        case ["self-test"]: self = .selfTest
        default:
            guard args.count == 2, args[0] == "test", let language = Language(rawValue: args[1])
            else { return nil }
            self = .test(language)
        }
    }
}

enum Failure: Int32, Error {
    case noZoom = 2, denied = 3, unavailable = 4, other = 5
}

func exitCode(_ error: Error) -> Int32 {
    if let failure = error as? Failure { return failure.rawValue }
    let detail = error as NSError
    if detail.domain == SCStreamError.errorDomain,
       let code = SCStreamError.Code(rawValue: detail.code),
       [SCStreamError.Code.userDeclined, .missingEntitlements, .userStopped].contains(code) {
        return Failure.denied.rawValue
    }
    return Failure.other.rawValue
}

func pipeClosed(_ fd: Int32) -> Bool {
    var descriptor = pollfd(fd: fd, events: Int16(POLLOUT), revents: 0)
    return poll(&descriptor, 1, 0) > 0 &&
        descriptor.revents & Int16(POLLERR | POLLHUP | POLLNVAL) != 0
}

func reportReady() {
    guard fputs("IA_READY\n", stderr) >= 0, fflush(stderr) == 0 else { _exit(Failure.other.rawValue) }
}

// Use a synchronous write on the sample queue. Never queue an unbounded
// history in the helper. Do not include errors, buffers or device IDs in logs.
func sendPCM(_ data: Data) {
    data.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) in
        guard let start = bytes.baseAddress else { return }
        var sent = 0
        while sent < bytes.count {
            let n = Darwin.write(STDOUT_FILENO, start.advanced(by: sent), bytes.count - sent)
            if n < 0 && errno == EINTR { continue }
            if n <= 0 { _exit(errno == EPIPE ? 0 : Failure.other.rawValue) }
            sent += n
        }
    }
}

guard let command = Command(Array(CommandLine.arguments.dropFirst())) else {
    exit(Failure.unavailable.rawValue)
}
// Also stop during silence, permission dialogs and blocked writes.
signal(SIGPIPE, SIG_IGN)
let parent = getppid()
let watchdog = DispatchSource.makeTimerSource(queue: .global())
watchdog.schedule(deadline: .now(), repeating: .milliseconds(200))
watchdog.setEventHandler {
    if command != .selfTest && (parent <= 1 || getppid() != parent || pipeClosed(STDOUT_FILENO)) {
        _exit(0)
    }
}
watchdog.resume()

// Retain the selected source and its delegates for the lifetime of the process.
let source: AnyObject
switch command {
case .zoom:
    let zoom = ZoomCapture()
    source = zoom
    Task {
        do {
            try await zoom.start()
            reportReady()
        } catch { _exit(exitCode(error)) }
    }
case .mic:
    let mic = Microphone()
    source = mic
    Task {
        do {
            try await mic.start()
            reportReady()
        } catch { _exit(exitCode(error)) }
    }
case .test(let language):
    let speech = TestSpeech()
    source = speech
    speech.start(language)
case .selfTest:
    do {
        try selfTest()
        exit(0)
    } catch { exit(exitCode(error)) }
}
withExtendedLifetime(source) { CFRunLoopRun() }
exit(Failure.other.rawValue)
