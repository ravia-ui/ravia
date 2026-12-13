import AVFoundation
import Foundation

/// One `AVAudioEngine` with a fixed pool of player → varispeed voices. Clips are decoded once into the engine format.
/// Mirrors `SfxEngineIdlePolicy` (C#): the engine starts lazily on the first play, a one-shot `DispatchWorkItem` stops it
/// `idleTimeout` after the last voice finishes (no polling), and a configuration change restarts it only if it was running.
final class RaviaSoundEffectsEngine {
    private var engine = AVAudioEngine()
    private var players: [AVAudioPlayerNode] = []
    private var varispeeds: [AVAudioUnitVarispeed] = []
    private var busy: [Bool]
    private var starts: [UInt64]
    private var generations: [UInt64]
    private var sequence: UInt64 = 0
    private var clips: [Int32: AVAudioPCMBuffer] = [:]
    private var nextClip: Int32 = 0
    private var running = false
    private var idleWork: DispatchWorkItem?
    private var configObserver: NSObjectProtocol?
    private var resetObserver: NSObjectProtocol?
    private let format: AVAudioFormat
    private let voiceCount: Int
    private let idleTimeout: TimeInterval
    private let lock = NSLock()

    init(maxVoices: Int, idleTimeoutMs: Int) {
        voiceCount = max(1, min(maxVoices, 32))
        idleTimeout = TimeInterval(max(100, idleTimeoutMs)) / 1000.0
        let hwRate = engine.mainMixerNode.outputFormat(forBus: 0).sampleRate
        format = AVAudioFormat(standardFormatWithSampleRate: hwRate > 0 ? hwRate : 48_000, channels: 2)!
        busy = Array(repeating: false, count: voiceCount)
        starts = Array(repeating: 0, count: voiceCount)
        generations = Array(repeating: 0, count: voiceCount)
        buildGraph()
        #if os(iOS)
        resetObserver = NotificationCenter.default.addObserver(
            forName: AVAudioSession.mediaServicesWereResetNotification, object: nil, queue: .main
        ) { [weak self] _ in self?.rebuildAfterMediaReset() }
        #endif
    }

    private func buildGraph() {
        players.removeAll()
        varispeeds.removeAll()
        for _ in 0..<voiceCount {
            let player = AVAudioPlayerNode()
            let varispeed = AVAudioUnitVarispeed()
            engine.attach(player)
            engine.attach(varispeed)
            engine.connect(player, to: varispeed, format: format)
            engine.connect(varispeed, to: engine.mainMixerNode, format: format)
            players.append(player)
            varispeeds.append(varispeed)
        }

        engine.prepare()
        if let observer = configObserver { NotificationCenter.default.removeObserver(observer) }
        configObserver = NotificationCenter.default.addObserver(
            forName: .AVAudioEngineConfigurationChange, object: engine, queue: .main
        ) { [weak self] _ in self?.onConfigurationChange() }
    }

    /// Decodes `path` into the engine format. Returns a positive clip id or a negative `SoundEffectLoadStatus`.
    func load(path: String) -> Int32 {
        guard FileManager.default.fileExists(atPath: path) else { return -1 }
        let file: AVAudioFile
        do { file = try AVAudioFile(forReading: URL(fileURLWithPath: path)) } catch { return -2 }
        let frames = AVAudioFrameCount(file.length)
        guard frames > 0, let source = AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: frames) else { return -2 }
        do { try file.read(into: source) } catch { return -4 }
        guard let decoded = convertToEngineFormat(source) else { return -2 }
        lock.lock()
        defer { lock.unlock() }
        nextClip &+= 1
        if nextClip <= 0 { nextClip = 1 }
        clips[nextClip] = decoded
        return nextClip
    }

    private func convertToEngineFormat(_ source: AVAudioPCMBuffer) -> AVAudioPCMBuffer? {
        let channels: AVAudioChannelCount = source.format.channelCount >= 2 ? 2 : 1
        guard let mid = AVAudioFormat(standardFormatWithSampleRate: format.sampleRate, channels: channels) else { return nil }
        var converted = source
        if source.format != mid {
            guard let converter = AVAudioConverter(from: source.format, to: mid) else { return nil }
            converter.downmix = true
            let ratio = mid.sampleRate / source.format.sampleRate
            let capacity = AVAudioFrameCount(Double(source.frameLength) * ratio) + 1024
            guard let out = AVAudioPCMBuffer(pcmFormat: mid, frameCapacity: capacity) else { return nil }
            var fed = false
            var error: NSError?
            let status = converter.convert(to: out, error: &error) { _, outStatus in
                if fed {
                    outStatus.pointee = .endOfStream
                    return nil
                }

                fed = true
                outStatus.pointee = .haveData
                return source
            }
            if status == .error || out.frameLength == 0 { return nil }
            converted = out
        }

        if channels == 2 { return converted }
        guard let stereo = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: converted.frameLength),
              let src = converted.floatChannelData, let dst = stereo.floatChannelData else { return nil }
        stereo.frameLength = converted.frameLength
        let count = Int(converted.frameLength)
        dst[0].update(from: src[0], count: count)
        dst[1].update(from: src[0], count: count)
        return stereo
    }

    /// Plays a clip on a free voice (or the oldest one when `steal`). Returns 1 when playing, 0 when refused.
    func play(clip: Int32, volume: Float, rate: Float, steal: Bool) -> Int32 {
        lock.lock()
        defer { lock.unlock() }
        guard let buffer = clips[clip] else { return 0 }
        var voice = busy.firstIndex(of: false) ?? -1
        if voice < 0 {
            guard steal else { return 0 }
            voice = 0
            for i in 1..<voiceCount where starts[i] < starts[voice] { voice = i }
            generations[voice] &+= 1
            busy[voice] = false
            players[voice].stop()
        }

        // SfxEngineIdlePolicy.OnPlay: cancel the armed stop; start lazily.
        idleWork?.cancel()
        idleWork = nil
        if !running || !engine.isRunning {
            do {
                try engine.start()
                running = true
            } catch {
                return 0
            }
        }

        sequence &+= 1
        generations[voice] &+= 1
        busy[voice] = true
        starts[voice] = sequence
        let generation = generations[voice]
        let player = players[voice]
        player.volume = max(0, min(volume, 1))
        varispeeds[voice].rate = max(0.25, min(rate, 4))
        let index = voice
        player.scheduleBuffer(buffer, at: nil, options: [], completionCallbackType: .dataPlayedBack) { [weak self] _ in
            DispatchQueue.main.async { self?.voiceFinished(index, generation) }
        }
        player.play()
        return 1
    }

    private func voiceFinished(_ voice: Int, _ generation: UInt64) {
        lock.lock()
        defer { lock.unlock() }
        if generations[voice] == generation { busy[voice] = false }
        armIdleStopLocked()
    }

    /// SfxEngineIdlePolicy.OnVoiceFinished: arm a one-shot stop when the last voice finished.
    private func armIdleStopLocked() {
        guard running, !busy.contains(true), idleWork == nil else { return }
        let work = DispatchWorkItem { [weak self] in self?.idleDeadline() }
        idleWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + idleTimeout, execute: work)
    }

    /// SfxEngineIdlePolicy.OnIdleDeadline: stop the engine (releases the audio hardware → 0% idle CPU).
    private func idleDeadline() {
        lock.lock()
        defer { lock.unlock() }
        idleWork = nil
        guard running, !busy.contains(true) else { return }
        engine.stop()
        running = false
        engine.prepare()
    }

    /// SfxEngineIdlePolicy.OnConfigurationChange: the OS stopped the engine; restart only if it was running.
    private func onConfigurationChange() {
        lock.lock()
        defer { lock.unlock() }
        for i in 0..<voiceCount {
            generations[i] &+= 1
            busy[i] = false
        }

        guard running else { return }
        do {
            try engine.start()
        } catch {
            running = false
            return
        }

        armIdleStopLocked()
    }

    private func rebuildAfterMediaReset() {
        lock.lock()
        defer { lock.unlock() }
        idleWork?.cancel()
        idleWork = nil
        running = false
        for i in 0..<voiceCount {
            generations[i] &+= 1
            busy[i] = false
        }

        engine = AVAudioEngine()
        buildGraph()
    }

    func activeVoices() -> Int32 {
        lock.lock()
        defer { lock.unlock() }
        return Int32(busy.filter { $0 }.count)
    }

    func isEngineRunning() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return running && engine.isRunning
    }

    func stopAll() {
        lock.lock()
        defer { lock.unlock() }
        for i in 0..<voiceCount where busy[i] {
            generations[i] &+= 1
            busy[i] = false
            players[i].stop()
        }

        armIdleStopLocked()
    }

    func unload(_ clip: Int32) {
        lock.lock()
        defer { lock.unlock() }
        clips.removeValue(forKey: clip)
    }

    func destroy() {
        lock.lock()
        defer { lock.unlock() }
        idleWork?.cancel()
        idleWork = nil
        if let observer = configObserver { NotificationCenter.default.removeObserver(observer) }
        if let observer = resetObserver { NotificationCenter.default.removeObserver(observer) }
        configObserver = nil
        resetObserver = nil
        for player in players { player.stop() }
        engine.stop()
        running = false
        clips.removeAll()
    }
}

private let sfxRegistry = RaviaAudioRegistry<RaviaSoundEffectsEngine>()

@_cdecl("ravia_audio_apple_sfx_create")
public func ravia_audio_apple_sfx_create(_ maxVoices: Int32, _ idleTimeoutMs: Int32) -> UInt64 {
    sfxRegistry.add(RaviaSoundEffectsEngine(maxVoices: Int(maxVoices), idleTimeoutMs: Int(idleTimeoutMs)))
}

@_cdecl("ravia_audio_apple_sfx_load")
public func ravia_audio_apple_sfx_load(_ handle: UInt64, _ path: UnsafePointer<UInt8>?, _ length: Int32) -> Int32 {
    guard let engine = sfxRegistry.get(handle) else { return -4 }
    guard let filePath = raviaAudioString(path, length) else { return -1 }
    return engine.load(path: filePath)
}

@_cdecl("ravia_audio_apple_sfx_play")
public func ravia_audio_apple_sfx_play(_ handle: UInt64, _ clip: Int32, _ volume: Float, _ rate: Float, _ steal: Int32) -> Int32 {
    sfxRegistry.get(handle)?.play(clip: clip, volume: volume, rate: rate, steal: steal != 0) ?? 0
}

@_cdecl("ravia_audio_apple_sfx_active_voices")
public func ravia_audio_apple_sfx_active_voices(_ handle: UInt64) -> Int32 {
    sfxRegistry.get(handle)?.activeVoices() ?? 0
}

@_cdecl("ravia_audio_apple_sfx_is_engine_running")
public func ravia_audio_apple_sfx_is_engine_running(_ handle: UInt64) -> Int32 {
    (sfxRegistry.get(handle)?.isEngineRunning() ?? false) ? 1 : 0
}

@_cdecl("ravia_audio_apple_sfx_unload")
public func ravia_audio_apple_sfx_unload(_ handle: UInt64, _ clip: Int32) {
    sfxRegistry.get(handle)?.unload(clip)
}

@_cdecl("ravia_audio_apple_sfx_stop_all")
public func ravia_audio_apple_sfx_stop_all(_ handle: UInt64) {
    sfxRegistry.get(handle)?.stopAll()
}

@_cdecl("ravia_audio_apple_sfx_destroy")
public func ravia_audio_apple_sfx_destroy(_ handle: UInt64) {
    sfxRegistry.remove(handle)?.destroy()
}
