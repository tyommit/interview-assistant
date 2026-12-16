import AppKit
import AVFoundation
import ScreenCaptureKit

private let zoomBundle = "us.zoom.xos"

func zoomOnly<T>(_ apps: [T], identifier: (T) -> String) throws -> [T] {
    let matches = apps.filter { identifier($0) == zoomBundle }
    // An empty inclusion list must never reach the capture API.
    guard !matches.isEmpty else { throw Failure.noZoom }
    return matches
}

final class ZoomCapture: NSObject, SCStreamDelegate, SCStreamOutput {
    private let queue = DispatchQueue(label: "ia.zoom")
    private let encoder = PCMEncoder()
    private var stream: SCStream?
    private var observers: [DispatchSourceProcess] = []

    func start() async throws {
        let running = NSRunningApplication.runningApplications(withBundleIdentifier: zoomBundle)
        guard !running.isEmpty else { throw Failure.noZoom }
        let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: false)
        let selected = try zoomOnly(content.applications, identifier: { $0.bundleIdentifier })
        guard let display = content.displays.first else { throw Failure.unavailable }
        for app in selected {
            guard let target = running.first(where: { $0.processIdentifier == app.processID })
            else { throw Failure.noZoom }
            let observer = DispatchSource.makeProcessSource(identifier: app.processID, eventMask: .exit,
                                                             queue: .global())
            observer.setEventHandler { _exit(Failure.noZoom.rawValue) }
            observers.append(observer)
            observer.resume()
            guard !target.isTerminated else { throw Failure.noZoom }
        }

        // ScreenCaptureKit requires a display for an application filter. Only
        // register an audio output. There is no screen or microphone consumer.
        let filter = SCContentFilter(display: display, including: selected, exceptingWindows: [])
        let config = SCStreamConfiguration()
        config.capturesAudio = true
        config.excludesCurrentProcessAudio = true
        config.channelCount = 1
        config.sampleRate = 24_000
        config.showsCursor = false
        let capture = SCStream(filter: filter, configuration: config, delegate: self)
        try capture.addStreamOutput(self, type: .audio, sampleHandlerQueue: queue)
        stream = capture
        try await capture.startCapture()
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        _exit(exitCode(error))
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer,
                of type: SCStreamOutputType) {
        guard type == .audio else { return }
        do { sendPCM(try encoder.convert(sample)) }
        catch { _exit(exitCode(error)) }
    }
}

final class Microphone: NSObject, AVCaptureAudioDataOutputSampleBufferDelegate {
    private let session = AVCaptureSession()
    private let queue = DispatchQueue(label: "ia.mic")
    private let encoder = PCMEncoder()

    func start() async throws {
        guard await AVCaptureDevice.requestAccess(for: .audio) else { throw Failure.denied }
        guard let device = AVCaptureDevice.default(for: .audio) else { throw Failure.unavailable }
        let input = try AVCaptureDeviceInput(device: device)
        let output = AVCaptureAudioDataOutput()
        output.setSampleBufferDelegate(self, queue: queue)
        guard session.canAddInput(input) else { throw Failure.unavailable }
        session.addInput(input)
        guard session.canAddOutput(output) else { throw Failure.unavailable }
        session.addOutput(output)
        for name in [AVCaptureSession.runtimeErrorNotification, AVCaptureSession.didStopRunningNotification] {
            NotificationCenter.default.addObserver(self, selector: #selector(failed(_:)), name: name, object: session)
        }
        session.startRunning()
        guard session.isRunning else { throw Failure.unavailable }
    }

    @objc private func failed(_ notification: Notification) {
        _exit(Failure.other.rawValue)
    }

    func captureOutput(_ output: AVCaptureOutput, didOutput sample: CMSampleBuffer,
                       from connection: AVCaptureConnection) {
        do { sendPCM(try encoder.convert(sample)) }
        catch { _exit(exitCode(error)) }
    }
}

final class TestSpeech {
    private let synthesizer = AVSpeechSynthesizer()
    private let encoder = PCMEncoder()
    private var data = Data()

    func start(_ language: Language) {
        DispatchQueue.global().asyncAfter(deadline: .now() + 20) { _exit(Failure.unavailable.rawValue) }
        let locale = language == .ru ? "ru-RU" : "en-US"
        guard let voice = AVSpeechSynthesisVoice(language: locale),
              voice.language.lowercased().hasPrefix(language.rawValue + "-")
        else { _exit(Failure.unavailable.rawValue) }
        let utterance = AVSpeechUtterance(string: language.question)
        utterance.voice = voice
        synthesizer.write(utterance, toBufferCallback: { [self] buffer in
            guard let pcm = buffer as? AVAudioPCMBuffer else { _exit(Failure.unavailable.rawValue) }
            do {
                if pcm.frameLength == 0 {
                    data.append(try encoder.finish())
                    guard !data.isEmpty else { _exit(Failure.unavailable.rawValue) }
                    sendPCM(data)
                    _exit(0)
                }
                data.append(try encoder.convert(pcm))
                guard data.count <= 20 * 48_000 else { _exit(Failure.unavailable.rawValue) }
            } catch { _exit(exitCode(error)) }
        })
    }
}
