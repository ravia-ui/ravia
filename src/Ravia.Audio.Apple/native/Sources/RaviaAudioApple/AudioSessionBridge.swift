import AVFoundation
import Foundation

/// `sessionCb(userData, kind, a, b, c)` — main queue.
/// kind 0 interruption (`a`: 0 began / 1 ended, `b`: shouldResume, `c`: wasSuspended);
/// kind 1 route change (`a`: `AudioRouteChangeReason`, `b`: `AudioOutputPort`); kind 2 media services reset.
public typealias RaviaAudioSessionCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32, Int32, Int32, Int32) -> Void

/// Single process-wide observer of `AVAudioSession` notifications (iOS). macOS has no audio session: activation is a no-op.
enum RaviaAudioSessionBridge {
    private static let lock = NSLock()
    private static var callback: RaviaAudioSessionCallback?
    private static var userData: UnsafeMutableRawPointer?
    private static var observers: [NSObjectProtocol] = []

    static func setObserver(_ cb: RaviaAudioSessionCallback?, _ data: UnsafeMutableRawPointer?) {
        lock.lock()
        defer { lock.unlock() }
        for observer in observers { NotificationCenter.default.removeObserver(observer) }
        observers.removeAll()
        callback = cb
        userData = data
        guard cb != nil else { return }
        #if os(iOS)
        let center = NotificationCenter.default
        let session = AVAudioSession.sharedInstance()
        observers.append(center.addObserver(forName: AVAudioSession.interruptionNotification, object: session, queue: .main) { note in
            onInterruption(note)
        })
        observers.append(center.addObserver(forName: AVAudioSession.routeChangeNotification, object: session, queue: .main) { note in
            onRouteChange(note)
        })
        observers.append(center.addObserver(forName: AVAudioSession.mediaServicesWereResetNotification, object: session, queue: .main) { _ in
            emit(2, 0, 0, 0)
        })
        #endif
    }

    static func emit(_ kind: Int32, _ a: Int32, _ b: Int32, _ c: Int32) {
        lock.lock()
        let cb = callback
        let data = userData
        lock.unlock()
        cb?(data, kind, a, b, c)
    }

    #if os(iOS)
    private static func onInterruption(_ note: Notification) {
        guard let raw = note.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt,
              let type = AVAudioSession.InterruptionType(rawValue: raw) else { return }
        switch type {
        case .began:
            // Raw reason 1 = the deprecated `.appWasSuspended` (older OS versions): not a real interruption.
            let suspended = (note.userInfo?[AVAudioSessionInterruptionReasonKey] as? UInt) == 1
            emit(0, 0, 0, suspended ? 1 : 0)
        case .ended:
            let optionsRaw = note.userInfo?[AVAudioSessionInterruptionOptionKey] as? UInt ?? 0
            let resume = AVAudioSession.InterruptionOptions(rawValue: optionsRaw).contains(.shouldResume)
            emit(0, 1, resume ? 1 : 0, 0)
        @unknown default:
            break
        }
    }

    private static func onRouteChange(_ note: Notification) {
        guard let raw = note.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt,
              let reason = AVAudioSession.RouteChangeReason(rawValue: raw) else { return }
        let code: Int32
        switch reason {
        case .newDeviceAvailable: code = 1
        case .oldDeviceUnavailable: code = 2
        case .categoryChange: code = 3
        case .override: code = 4
        case .routeConfigurationChange: code = 5
        default: code = 0
        }
        emit(1, code, raviaCurrentOutputPort().rawValue, 0)
    }

    static func category(from code: Int32) -> AVAudioSession.Category {
        switch code {
        case 0: return .ambient
        case 2: return .playback
        case 3: return .record
        case 4: return .playAndRecord
        default: return .soloAmbient
        }
    }

    static func code(from category: AVAudioSession.Category) -> Int32 {
        switch category {
        case .ambient: return 0
        case .playback: return 2
        case .record: return 3
        case .playAndRecord: return 4
        default: return 1
        }
    }

    static func options(from bits: Int32, category: AVAudioSession.Category) -> AVAudioSession.CategoryOptions {
        var options: AVAudioSession.CategoryOptions = []
        if bits & 1 != 0 { options.insert(.mixWithOthers) }
        if bits & 2 != 0 { options.insert(.duckOthers) }
        let records = category == .playAndRecord || category == .record
        if bits & 4 != 0 && records { options.insert(.allowBluetoothHFP) }
        if bits & 8 != 0 && category == .playAndRecord { options.insert(.defaultToSpeaker) }
        return options
    }
    #endif
}

@_cdecl("ravia_audio_apple_session_activate")
public func ravia_audio_apple_session_activate(_ category: Int32, _ options: Int32) -> Int32 {
    #if os(iOS)
    let session = AVAudioSession.sharedInstance()
    let target = RaviaAudioSessionBridge.category(from: category)
    do {
        try session.setCategory(target, mode: .default, options: RaviaAudioSessionBridge.options(from: options, category: target))
        try session.setActive(true)
        return 1
    } catch {
        return 0
    }
    #else
    return 1
    #endif
}

@_cdecl("ravia_audio_apple_session_deactivate")
public func ravia_audio_apple_session_deactivate() -> Int32 {
    #if os(iOS)
    do {
        try AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        return 1
    } catch {
        return 0
    }
    #else
    return 1
    #endif
}

@_cdecl("ravia_audio_apple_session_category")
public func ravia_audio_apple_session_category() -> Int32 {
    #if os(iOS)
    return RaviaAudioSessionBridge.code(from: AVAudioSession.sharedInstance().category)
    #else
    return 1
    #endif
}

@_cdecl("ravia_audio_apple_session_current_output")
public func ravia_audio_apple_session_current_output() -> Int32 {
    raviaCurrentOutputPort().rawValue
}

@_cdecl("ravia_audio_apple_session_set_observer")
public func ravia_audio_apple_session_set_observer(_ callback: RaviaAudioSessionCallback?, _ userData: UnsafeMutableRawPointer?) {
    RaviaAudioSessionBridge.setObserver(callback, userData)
}
