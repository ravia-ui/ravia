import AVFoundation
import Foundation

/// Thread-safe handle table mapping the `UInt64` handles seen by C# to Swift objects (0 is never issued).
final class RaviaAudioRegistry<T: AnyObject> {
    private var items: [UInt64: T] = [:]
    private var nextHandle: UInt64 = 1
    private let lock = NSLock()

    func add(_ item: T) -> UInt64 {
        lock.lock()
        defer { lock.unlock() }
        let handle = nextHandle
        nextHandle &+= 1
        if nextHandle == 0 { nextHandle = 1 }
        items[handle] = item
        return handle
    }

    func get(_ handle: UInt64) -> T? {
        lock.lock()
        defer { lock.unlock() }
        return items[handle]
    }

    func remove(_ handle: UInt64) -> T? {
        lock.lock()
        defer { lock.unlock() }
        return items.removeValue(forKey: handle)
    }
}

/// Decodes a UTF-8 pointer + length pair (nil when empty).
func raviaAudioString(_ ptr: UnsafePointer<UInt8>?, _ len: Int32) -> String? {
    guard let ptr = ptr, len > 0 else { return nil }
    return String(decoding: UnsafeBufferPointer(start: ptr, count: Int(len)), as: UTF8.self)
}

/// Runs `block` on the main queue (inline when already on the main thread).
func raviaAudioOnMain(_ block: @escaping () -> Void) {
    if Thread.isMainThread {
        block()
    } else {
        DispatchQueue.main.async(execute: block)
    }
}

/// Invokes `body` with a temporary UTF-8 pointer + length for `text`.
func withRaviaAudioUtf8<R>(_ text: String, _ body: (UnsafePointer<UInt8>?, Int32) -> R) -> R {
    var copy = text
    return copy.withUTF8 { buf in body(buf.baseAddress, Int32(buf.count)) }
}

/// Host-clock nanoseconds for an `AVAudioTime` (0 when it carries no host time).
func raviaHostTimeNanoseconds(_ time: AVAudioTime) -> Int64 {
    guard time.isHostTimeValid else { return 0 }
    return Int64(AVAudioTime.seconds(forHostTime: time.hostTime) * 1_000_000_000.0)
}

/// Output-port codes mirrored by `AudioOutputPort` in C#.
enum RaviaAudioOutputPort: Int32 {
    case unknown = 0
    case builtInSpeaker = 1
    case builtInReceiver = 2
    case headphones = 3
    case bluetooth = 4
    case airPlay = 5
    case hdmi = 6
    case usb = 7
    case carAudio = 8
}

#if os(iOS)
/// Maps the current `AVAudioSession` output route to `RaviaAudioOutputPort`.
func raviaCurrentOutputPort() -> RaviaAudioOutputPort {
    guard let port = AVAudioSession.sharedInstance().currentRoute.outputs.first?.portType else { return .unknown }
    switch port {
    case .builtInSpeaker: return .builtInSpeaker
    case .builtInReceiver: return .builtInReceiver
    case .headphones, .lineOut: return .headphones
    case .bluetoothA2DP, .bluetoothLE, .bluetoothHFP: return .bluetooth
    case .airPlay: return .airPlay
    case .HDMI: return .hdmi
    case .usbAudio: return .usb
    case .carAudio: return .carAudio
    default: return .unknown
    }
}
#else
/// macOS has no audio session route API at this level.
func raviaCurrentOutputPort() -> RaviaAudioOutputPort { .unknown }
#endif
