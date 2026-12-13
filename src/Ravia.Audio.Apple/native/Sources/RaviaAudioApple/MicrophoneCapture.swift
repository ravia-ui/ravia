import AVFoundation
import Foundation

/// `pcmCb(userData, data, frames, channels, sampleRate, format, hostTimeNs)` — on the engine tap thread; `data` is only valid
/// during the call (a pooled, interleaved buffer).
public typealias RaviaAudioPcmCallback =
    @convention(c) (UnsafeMutableRawPointer?, UnsafeRawPointer?, Int32, Int32, Int32, Int32, Int64) -> Void
/// `stateCb(userData, state, code)` — any thread; `state` mirrors `AudioCaptureState` (2 streaming, 3 failed).
public typealias RaviaAudioCaptureStateCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32, Int32) -> Void
/// `permissionCb(userData, granted)` — main queue.
public typealias RaviaAudioPermissionCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32) -> Void

/// Dedicated capture `AVAudioEngine` (separate from sound effects, so SFX never triggers the microphone prompt):
/// `inputNode.installTap` → `AVAudioConverter` (rate / channels / interleaved Int16 or Float32) → pooled buffer → C callback.
final class RaviaMicrophoneCapture {
    private let engine = AVAudioEngine()
    private let pcmCallback: RaviaAudioPcmCallback
    private let stateCallback: RaviaAudioCaptureStateCallback?
    private let userData: UnsafeMutableRawPointer?
    private let outputFormat: AVAudioFormat
    private let bufferFrames: AVAudioFrameCount
    private let formatCode: Int32
    private var converter: AVAudioConverter?
    private var outBuffer: AVAudioPCMBuffer?
    private var configObserver: NSObjectProtocol?
    private var running = false
    #if os(iOS)
    private var savedCategory: AVAudioSession.Category?
    private var savedMode: AVAudioSession.Mode = .default
    private var savedOptions: AVAudioSession.CategoryOptions = []
    #endif

    init?(sampleRate: Double, channels: AVAudioChannelCount, float32: Bool, bufferFrames: Int,
          pcm: @escaping RaviaAudioPcmCallback, state: RaviaAudioCaptureStateCallback?, userData: UnsafeMutableRawPointer?) {
        guard let format = AVAudioFormat(commonFormat: float32 ? .pcmFormatFloat32 : .pcmFormatInt16,
                                         sampleRate: sampleRate, channels: channels, interleaved: true) else { return nil }
        outputFormat = format
        formatCode = float32 ? 1 : 0
        self.bufferFrames = AVAudioFrameCount(max(128, bufferFrames))
        pcmCallback = pcm
        stateCallback = state
        self.userData = userData
    }

    var actualSampleRate: Int32 { Int32(outputFormat.sampleRate) }

    /// 0 = streaming; -2 = no input device; -4 = engine failure.
    func start() -> Int32 {
        #if os(iOS)
        // D26: Ravia.Audio owns the category; switch to a record-capable one only when needed and restore it on stop.
        let session = AVAudioSession.sharedInstance()
        if session.category != .playAndRecord && session.category != .record {
            savedCategory = session.category
            savedMode = session.mode
            savedOptions = session.categoryOptions
            try? session.setCategory(.playAndRecord, mode: .default, options: [.defaultToSpeaker, .allowBluetoothHFP])
        }
        try? session.setActive(true)
        #endif
        guard installTap() else {
            restoreSession()
            return -2
        }

        engine.prepare()
        do {
            try engine.start()
        } catch {
            engine.inputNode.removeTap(onBus: 0)
            restoreSession()
            return -4
        }

        running = true
        configObserver = NotificationCenter.default.addObserver(
            forName: .AVAudioEngineConfigurationChange, object: engine, queue: .main
        ) { [weak self] _ in self?.onConfigurationChange() }
        return 0
    }

    private func installTap() -> Bool {
        let input = engine.inputNode
        let inputFormat = input.inputFormat(forBus: 0)
        guard inputFormat.channelCount > 0, inputFormat.sampleRate > 0,
              let conv = AVAudioConverter(from: inputFormat, to: outputFormat) else { return false }
        conv.downmix = true
        converter = conv
        let ratio = outputFormat.sampleRate / inputFormat.sampleRate
        let capacity = AVAudioFrameCount(Double(max(bufferFrames, 4_096) * 2) * ratio) + 256
        outBuffer = AVAudioPCMBuffer(pcmFormat: outputFormat, frameCapacity: capacity)
        input.installTap(onBus: 0, bufferSize: bufferFrames, format: inputFormat) { [weak self] buffer, time in
            self?.process(buffer, time)
        }
        return outBuffer != nil
    }

    private func process(_ buffer: AVAudioPCMBuffer, _ time: AVAudioTime) {
        guard let conv = converter, var out = outBuffer else { return }
        let ratio = outputFormat.sampleRate / buffer.format.sampleRate
        let needed = AVAudioFrameCount(Double(buffer.frameLength) * ratio) + 64
        if needed > out.frameCapacity {
            guard let grown = AVAudioPCMBuffer(pcmFormat: outputFormat, frameCapacity: needed) else { return }
            outBuffer = grown
            out = grown
        }

        out.frameLength = 0
        var fed = false
        var error: NSError?
        let status = conv.convert(to: out, error: &error) { _, outStatus in
            if fed {
                outStatus.pointee = .noDataNow
                return nil
            }

            fed = true
            outStatus.pointee = .haveData
            return buffer
        }
        guard status != .error, out.frameLength > 0, let data = out.audioBufferList.pointee.mBuffers.mData else { return }
        pcmCallback(userData, UnsafeRawPointer(data), Int32(out.frameLength), Int32(outputFormat.channelCount),
                    Int32(outputFormat.sampleRate), formatCode, raviaHostTimeNanoseconds(time))
    }

    private func onConfigurationChange() {
        guard running else { return }
        engine.inputNode.removeTap(onBus: 0)
        guard installTap() else {
            fail(-2)
            return
        }

        do {
            try engine.start()
        } catch {
            fail(-4)
        }
    }

    private func fail(_ code: Int32) {
        stopEngine()
        stateCallback?(userData, 3, code)
    }

    private func stopEngine() {
        guard running else { return }
        running = false
        if let observer = configObserver { NotificationCenter.default.removeObserver(observer) }
        configObserver = nil
        engine.inputNode.removeTap(onBus: 0)
        engine.stop()
        restoreSession()
    }

    func stop() { stopEngine() }

    private func restoreSession() {
        #if os(iOS)
        if let category = savedCategory {
            try? AVAudioSession.sharedInstance().setCategory(category, mode: savedMode, options: savedOptions)
            savedCategory = nil
        }
        #endif
    }
}

private let captureRegistry = RaviaAudioRegistry<RaviaMicrophoneCapture>()

@_cdecl("ravia_audio_apple_mic_permission_status")
public func ravia_audio_apple_mic_permission_status() -> Int32 {
    switch AVCaptureDevice.authorizationStatus(for: .audio) {
    case .authorized: return 2
    case .denied: return 1
    case .restricted: return 3
    default: return 0
    }
}

@_cdecl("ravia_audio_apple_mic_request_permission")
public func ravia_audio_apple_mic_request_permission(_ callback: RaviaAudioPermissionCallback?, _ userData: UnsafeMutableRawPointer?) {
    guard let callback = callback else { return }
    AVCaptureDevice.requestAccess(for: .audio) { granted in
        DispatchQueue.main.async { callback(userData, granted ? 1 : 0) }
    }
}

@_cdecl("ravia_audio_apple_capture_start_stream")
public func ravia_audio_apple_capture_start_stream(
    _ sampleRate: Int32,
    _ channels: Int32,
    _ format: Int32,
    _ bufferFrames: Int32,
    _ pcm: RaviaAudioPcmCallback?,
    _ state: RaviaAudioCaptureStateCallback?,
    _ userData: UnsafeMutableRawPointer?,
    _ actualRate: UnsafeMutablePointer<Int32>?
) -> UInt64 {
    guard let pcm = pcm,
          let capture = RaviaMicrophoneCapture(
              sampleRate: Double(max(8_000, sampleRate)), channels: channels == 2 ? 2 : 1, float32: format == 1,
              bufferFrames: Int(bufferFrames), pcm: pcm, state: state, userData: userData) else { return 0 }
    let result = capture.start()
    guard result == 0 else {
        actualRate?.pointee = result
        return 0
    }

    actualRate?.pointee = capture.actualSampleRate
    return captureRegistry.add(capture)
}

@_cdecl("ravia_audio_apple_capture_stop")
public func ravia_audio_apple_capture_stop(_ handle: UInt64) {
    captureRegistry.remove(handle)?.stop()
}
