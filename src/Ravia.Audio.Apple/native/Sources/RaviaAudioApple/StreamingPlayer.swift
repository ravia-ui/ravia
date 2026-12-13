import AVFoundation
import Foundation

/// `eventCb(userData, kind, a, b, code, utf8, len)` — always on the main queue.
/// kinds: 0 state (`code` = `AudioPlayerState`), 1 position (`a` = seconds, `b` = duration), 2 duration (`a`), 3 error (`code`, message).
public typealias RaviaAudioPlayerEventCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32, Double, Double, Int32, UnsafePointer<UInt8>?, Int32) -> Void

/// Player states mirrored by `AudioPlayerState` in C#.
enum RaviaAudioPlayerState: Int32 {
    case idle = 0
    case opening = 1
    case ready = 2
    case playing = 3
    case buffering = 4
    case paused = 5
    case ended = 6
    case failed = 7
}

/// `AVPlayer` wrapper: KVO on `AVPlayerItem.status` and `timeControlStatus` (Buffering = `.waitingToPlayAtSpecifiedRate`),
/// `AVPlayerItemDidPlayToEndTime` → Ended (or seek-to-zero when looping). The periodic time observer exists only while
/// C# asks for ticks (`PlaybackTickGate`: only while playing).
final class RaviaStreamingPlayer: NSObject {
    private let player = AVPlayer()
    private let callback: RaviaAudioPlayerEventCallback
    private let userData: UnsafeMutableRawPointer?
    private var item: AVPlayerItem?
    private var statusObservation: NSKeyValueObservation?
    private var timeControlObservation: NSKeyValueObservation?
    private var endObserver: NSObjectProtocol?
    private var failObserver: NSObjectProtocol?
    private var timeObserver: Any?
    private var state: RaviaAudioPlayerState = .idle
    private var wantsPlay = false
    private var rate: Float = 1
    var loop = false

    init(callback: @escaping RaviaAudioPlayerEventCallback, userData: UnsafeMutableRawPointer?) {
        self.callback = callback
        self.userData = userData
        super.init()
        player.automaticallyWaitsToMinimizeStalling = true
        timeControlObservation = player.observe(\.timeControlStatus, options: [.new]) { [weak self] _, _ in
            raviaAudioOnMain { self?.onTimeControlChanged() }
        }
    }

    func open(url: URL) {
        teardownItem()
        wantsPlay = false
        let newItem = AVPlayerItem(url: url)
        statusObservation = newItem.observe(\.status, options: [.new]) { [weak self] observed, _ in
            raviaAudioOnMain { self?.onItemStatus(observed) }
        }
        endObserver = NotificationCenter.default.addObserver(
            forName: .AVPlayerItemDidPlayToEndTime, object: newItem, queue: .main
        ) { [weak self] _ in self?.onEnded() }
        failObserver = NotificationCenter.default.addObserver(
            forName: .AVPlayerItemFailedToPlayToEndTime, object: newItem, queue: .main
        ) { [weak self] note in
            let error = note.userInfo?[AVPlayerItemFailedToPlayToEndTimeErrorKey] as? NSError
            self?.fail(code: Int32(error?.code ?? -1), message: error?.localizedDescription ?? "playback failed")
        }
        item = newItem
        setState(.opening)
        player.replaceCurrentItem(with: newItem)
    }

    func play() {
        guard state != .idle, state != .opening, state != .failed else { return }
        if state == .ended { player.seek(to: .zero) }
        wantsPlay = true
        player.defaultRate = rate
        player.play()
    }

    func pause() {
        wantsPlay = false
        player.pause()
        if state == .playing || state == .buffering { setState(.paused) }
    }

    func stop() {
        guard state != .idle, state != .opening, state != .failed else { return }
        wantsPlay = false
        player.pause()
        player.seek(to: .zero)
        setState(.ready)
    }

    func seek(_ seconds: Double) {
        guard item != nil else { return }
        let target = CMTime(seconds: max(0, seconds), preferredTimescale: 600)
        player.seek(to: target, toleranceBefore: .zero, toleranceAfter: .zero) { [weak self] _ in
            raviaAudioOnMain { self?.emitPosition() }
        }
    }

    func setVolume(_ volume: Float) { player.volume = max(0, min(volume, 1)) }

    func setRate(_ newRate: Float) {
        rate = max(0.5, min(newRate, 2))
        player.defaultRate = rate
        if player.rate != 0 { player.rate = rate }
    }

    func setTickInterval(milliseconds: Int32) {
        if let observer = timeObserver {
            player.removeTimeObserver(observer)
            timeObserver = nil
        }

        guard milliseconds > 0 else { return }
        let interval = CMTime(value: CMTimeValue(milliseconds), timescale: 1000)
        timeObserver = player.addPeriodicTimeObserver(forInterval: interval, queue: .main) { [weak self] _ in
            self?.emitPosition()
        }
    }

    func destroy() {
        setTickInterval(milliseconds: 0)
        timeControlObservation?.invalidate()
        timeControlObservation = nil
        player.pause()
        teardownItem()
        player.replaceCurrentItem(with: nil)
    }

    private func teardownItem() {
        statusObservation?.invalidate()
        statusObservation = nil
        if let observer = endObserver { NotificationCenter.default.removeObserver(observer) }
        if let observer = failObserver { NotificationCenter.default.removeObserver(observer) }
        endObserver = nil
        failObserver = nil
        item = nil
    }

    private var durationSeconds: Double {
        guard let duration = item?.duration, duration.isNumeric, !duration.isIndefinite else { return 0 }
        let seconds = duration.seconds
        return seconds.isFinite ? seconds : 0
    }

    private func onItemStatus(_ observed: AVPlayerItem) {
        guard observed === item else { return }
        switch observed.status {
        case .readyToPlay:
            callback(userData, 2, durationSeconds, 0, 0, nil, 0)
            if state == .opening { setState(.ready) }
        case .failed:
            let error = observed.error as NSError?
            fail(code: Int32(error?.code ?? -1), message: error?.localizedDescription ?? "failed to open media")
        default:
            break
        }
    }

    private func onTimeControlChanged() {
        switch player.timeControlStatus {
        case .playing:
            if wantsPlay { setState(.playing) }
        case .waitingToPlayAtSpecifiedRate:
            if wantsPlay { setState(.buffering) }
        case .paused:
            // Paused by the OS (interruption, route loss) while we wanted to play: report it.
            if wantsPlay && player.rate == 0 && (state == .playing || state == .buffering) {
                wantsPlay = false
                setState(.paused)
            }
        @unknown default:
            break
        }
    }

    private func onEnded() {
        if loop {
            player.seek(to: .zero)
            player.play()
            return
        }

        wantsPlay = false
        emitPosition()
        setState(.ended)
    }

    private func fail(code: Int32, message: String) {
        wantsPlay = false
        withRaviaAudioUtf8(message) { ptr, len in callback(userData, 3, 0, 0, code, ptr, len) }
        setState(.failed)
    }

    private func emitPosition() {
        let position = player.currentTime().seconds
        callback(userData, 1, position.isFinite ? position : 0, durationSeconds, 0, nil, 0)
    }

    private func setState(_ newState: RaviaAudioPlayerState) {
        guard newState != state else { return }
        state = newState
        callback(userData, 0, 0, 0, newState.rawValue, nil, 0)
    }
}

private let playerRegistry = RaviaAudioRegistry<RaviaStreamingPlayer>()

@_cdecl("ravia_audio_apple_player_create")
public func ravia_audio_apple_player_create(_ callback: RaviaAudioPlayerEventCallback?, _ userData: UnsafeMutableRawPointer?) -> UInt64 {
    guard let callback = callback else { return 0 }
    return playerRegistry.add(RaviaStreamingPlayer(callback: callback, userData: userData))
}

@_cdecl("ravia_audio_apple_player_open")
public func ravia_audio_apple_player_open(_ handle: UInt64, _ url: UnsafePointer<UInt8>?, _ length: Int32, _ isFile: Int32) -> Int32 {
    guard let player = playerRegistry.get(handle), let text = raviaAudioString(url, length) else { return 0 }
    let resolved: URL? = isFile != 0 ? URL(fileURLWithPath: text) : URL(string: text)
    guard let mediaUrl = resolved else { return 0 }
    player.open(url: mediaUrl)
    return 1
}

@_cdecl("ravia_audio_apple_player_play")
public func ravia_audio_apple_player_play(_ handle: UInt64) { playerRegistry.get(handle)?.play() }

@_cdecl("ravia_audio_apple_player_pause")
public func ravia_audio_apple_player_pause(_ handle: UInt64) { playerRegistry.get(handle)?.pause() }

@_cdecl("ravia_audio_apple_player_stop")
public func ravia_audio_apple_player_stop(_ handle: UInt64) { playerRegistry.get(handle)?.stop() }

@_cdecl("ravia_audio_apple_player_seek")
public func ravia_audio_apple_player_seek(_ handle: UInt64, _ seconds: Double) { playerRegistry.get(handle)?.seek(seconds) }

@_cdecl("ravia_audio_apple_player_set_volume")
public func ravia_audio_apple_player_set_volume(_ handle: UInt64, _ volume: Float) { playerRegistry.get(handle)?.setVolume(volume) }

@_cdecl("ravia_audio_apple_player_set_rate")
public func ravia_audio_apple_player_set_rate(_ handle: UInt64, _ rate: Float) { playerRegistry.get(handle)?.setRate(rate) }

@_cdecl("ravia_audio_apple_player_set_loop")
public func ravia_audio_apple_player_set_loop(_ handle: UInt64, _ loop: Int32) { playerRegistry.get(handle)?.loop = loop != 0 }

@_cdecl("ravia_audio_apple_player_set_tick_interval")
public func ravia_audio_apple_player_set_tick_interval(_ handle: UInt64, _ milliseconds: Int32) {
    playerRegistry.get(handle)?.setTickInterval(milliseconds: milliseconds)
}

@_cdecl("ravia_audio_apple_player_destroy")
public func ravia_audio_apple_player_destroy(_ handle: UInt64) { playerRegistry.remove(handle)?.destroy() }
