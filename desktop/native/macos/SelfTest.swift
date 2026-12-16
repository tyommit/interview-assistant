import AVFoundation
import Darwin
import ScreenCaptureKit

// No permission prompts, device discovery, voice synthesis or content enumeration.
func selfTest() throws {
    func check(_ condition: Bool, line: Int = #line) throws {
        if !condition {
            fputs("ia-audio self-test failed at line \(line)\n", stderr)
            throw Failure.other
        }
    }

    try check(Command(["zoom"]) == .zoom)
    try check(Command(["mic"]) == .mic)
    try check(Command(["test", "en"]) == .test(.en))
    try check(Command(["test", "ru"]) == .test(.ru))
    try check(Command(["self-test"]) == .selfTest)
    for args in [[], ["system"], ["test"], ["test", "de"], ["zoom", "mic"], ["mic", "auto"]] {
        try check(Command(args) == nil)
    }
    try check(Language.ru.question == "В чём разница между HDD и SSD?")
    try check(Language.en.question == "What is the difference between an HDD and an SSD?")

    let apps = ["us.zoom.xos.helper", "Zoom", "us.zoom.xos", "com.apple.Safari"]
    try check(try zoomOnly(apps, identifier: { $0 }) == ["us.zoom.xos"])
    do {
        _ = try zoomOnly(["Zoom", "us.zoom.xos.fake"], identifier: { $0 })
        throw Failure.other
    } catch Failure.noZoom {}
    let denied = NSError(domain: SCStreamError.errorDomain, code: SCStreamError.Code.userDeclined.rawValue)
    try check(exitCode(denied) == 3)
    try check(exitCode(Failure.noZoom) == 2)
    try check(exitCode(Failure.unavailable) == 4)
    try check(exitCode(NSError(domain: "unrelated", code: denied.code)) == 5)

    var fds: [Int32] = [-1, -1]
    try check(pipe(&fds) == 0)
    defer { close(fds[1]) }
    try check(!pipeClosed(fds[1]))
    close(fds[0])
    try check(pipeClosed(fds[1]))

    // Check signed 16-bit little-endian samples without depending on rounding
    // or dithering in a particular version of Core Audio.
    let native = try synthetic(rate: 24_000, channels: 1)
    let encoder = PCMEncoder()
    var bytes = try encoder.convert(native)
    bytes.append(try encoder.finish())
    try check(bytes.count == 4_800)
    try check((0x1f...0x21).contains(bytes[201]))
    try check((0xdf...0xe1).contains(bytes[4_201]))

    // Continuous conversion from two capture formats and a common voice rate.
    for rate in [48_000.0, 44_100.0, 22_050.0] {
        let source = try synthetic(rate: rate, channels: 2)
        let stream = PCMEncoder()
        var pcm = Data()
        for _ in 0..<10 { pcm.append(try stream.convert(source)) }
        pcm.append(try stream.finish())
        try check(pcm.count.isMultiple(of: 2) && abs(pcm.count - 48_000) < 480)
        // Mixing gains may vary by channel layout.
        try check((0x08...0x7f).contains(pcm[801]))
        try check((0x80...0xf8).contains(pcm[4_001]))
    }
}

private func synthetic(rate: Double, channels: AVAudioChannelCount) throws -> AVAudioPCMBuffer {
    let frames = AVAudioFrameCount(rate / 10)
    guard let format = AVAudioFormat(standardFormatWithSampleRate: rate, channels: channels),
          let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames),
          let samples = buffer.floatChannelData else { throw Failure.other }
    buffer.frameLength = frames
    for channel in 0..<Int(channels) {
        for i in 0..<Int(frames) {
            samples[channel][i] = i < Int(frames) / 2 ? 0.25 : -0.25
        }
    }
    return buffer
}
