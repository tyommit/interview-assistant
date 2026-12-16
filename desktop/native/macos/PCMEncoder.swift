import AVFoundation

// One encoder per stream. Keep the sample rate converter's history across
// callbacks and let Core Audio downmix before producing native (LE) PCM16.
final class PCMEncoder {
    private var converter: AVAudioConverter?

    func convert(_ sample: CMSampleBuffer) throws -> Data {
        guard sample.isValid, CMSampleBufferDataIsReady(sample),
              let description = sample.formatDescription,
              let asbd = CMAudioFormatDescriptionGetStreamBasicDescription(description),
              asbd.pointee.mFormatID == kAudioFormatLinearPCM,
              let format = AVAudioFormat(streamDescription: asbd),
              let frames = AVAudioFrameCount(exactly: sample.numSamples), frames > 0,
              let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames)
        else { throw Failure.unavailable }
        buffer.frameLength = frames
        try sample.copyPCMData(fromRange: 0..<sample.numSamples, into: buffer.mutableAudioBufferList)
        return try convert(buffer)
    }

    func convert(_ input: AVAudioPCMBuffer) throws -> Data {
        if converter == nil {
            guard let output = AVAudioFormat(commonFormat: .pcmFormatInt16, sampleRate: 24_000,
                                             channels: 1, interleaved: true),
                  let instance = AVAudioConverter(from: input.format, to: output)
            else { throw Failure.unavailable }
            if input.format.channelCount > 1 { instance.downmix = true }
            converter = instance
        }
        guard let converter, converter.inputFormat == input.format else { throw Failure.unavailable }
        return try render(converter, input)
    }

    func finish() throws -> Data {
        guard let converter else { throw Failure.unavailable }
        return try render(converter, nil)
    }

    private func render(_ converter: AVAudioConverter, _ input: AVAudioPCMBuffer?) throws -> Data {
        let frames = Double(input?.frameLength ?? 0) * 24_000 / converter.inputFormat.sampleRate
        guard let capacity = AVAudioFrameCount(exactly: ceil(frames) + 512),
              let output = AVAudioPCMBuffer(pcmFormat: converter.outputFormat, frameCapacity: capacity)
        else { throw Failure.unavailable }

        // Supply each buffer only once. A short read during capture means we
        // need the next callback. End of stream is reserved for finite speech.
        var pending = input
        var data = Data()
        while true {
            output.frameLength = 0
            var error: NSError?
            let status = converter.convert(to: output, error: &error) { _, state in
                if let chunk = pending {
                    pending = nil
                    state.pointee = .haveData
                    return chunk
                }
                state.pointee = input == nil ? .endOfStream : .noDataNow
                return nil
            }
            guard error == nil, status != .error, let samples = output.int16ChannelData
            else { throw Failure.other }
            data.append(Data(bytes: samples[0], count: Int(output.frameLength) * 2))
            if status == .endOfStream || status == .inputRanDry { return data }
            guard status == .haveData, output.frameLength > 0 else { throw Failure.other }
        }
    }
}
