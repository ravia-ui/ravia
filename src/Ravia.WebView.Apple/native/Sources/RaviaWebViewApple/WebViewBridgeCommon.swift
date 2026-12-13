import Foundation
import WebKit

/// `eventCb(userData, kind, utf8, len, num, requestId)` — KVO/state/script results (main thread).
public typealias RaviaWebViewEventCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32, UnsafePointer<UInt8>?, Int32, Double, Int64) -> Void
/// `navCb(userData, url, len, navType, isMainFrame, isNewWindow) -> 1 allow / 0 cancel` (synchronous, main thread).
public typealias RaviaWebViewNavigationCallback =
    @convention(c) (UnsafeMutableRawPointer?, UnsafePointer<UInt8>?, Int32, Int32, Int32, Int32) -> Int32
/// `msgCb(userData, origin, oLen, body, bLen, isMainFrame)` — `window.ravia.postMessage` (main thread).
public typealias RaviaWebViewMessageCallback =
    @convention(c) (UnsafeMutableRawPointer?, UnsafePointer<UInt8>?, Int32, UnsafePointer<UInt8>?, Int32, Int32) -> Void
/// `assetCb(userData, taskId, url, uLen, method, mLen, secFetchSite, sLen)` — synchronous `ravia-asset://` lookup (main thread).
public typealias RaviaWebViewAssetCallback =
    @convention(c) (
        UnsafeMutableRawPointer?,
        UInt64,
        UnsafePointer<UInt8>?,
        Int32,
        UnsafePointer<UInt8>?,
        Int32,
        UnsafePointer<UInt8>?,
        Int32
    ) -> Void
/// `snapshotCb(userData, requestId, rgba8, byteLen, width, height)` — 1-shot occlusion snapshot completion (main thread).
public typealias RaviaWebViewSnapshotCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int64, UnsafePointer<UInt8>?, Int32, Int32, Int32) -> Void
/// `clearDataCb(userData, requestId)` — `removeData` completion (main thread).
public typealias RaviaWebViewClearDataCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int64) -> Void

/// Event kinds mirrored by `AppleWebViewNativeMethods.EventKind` in C#.
enum RaviaWebViewEventKind: Int32 {
    case url = 0
    case title = 1
    case progress = 2
    case loading = 3
    case canGoBack = 4
    case canGoForward = 5
    case finished = 6
    case failed = 7
    case scriptResult = 8
    case scriptError = 9
}

/// Navigation types mirrored by `WebViewNavigationType` in C#.
enum RaviaWebViewNavigationKind: Int32 {
    case other = 0
    case linkActivated = 1
    case formSubmitted = 2
    case backForward = 3
    case reload = 4
    case formResubmitted = 5

    static func from(_ type: WKNavigationType) -> RaviaWebViewNavigationKind {
        switch type {
        case .linkActivated: return .linkActivated
        case .formSubmitted: return .formSubmitted
        case .backForward: return .backForward
        case .reload: return .reload
        case .formResubmitted: return .formResubmitted
        default: return .other
        }
    }
}

/// Main-thread-only handle registry (every C ABI entry point is called on the UI thread).
enum RaviaWebViewRegistry {
    private static var hosts: [UInt64: RaviaWebViewHost] = [:]
    private static var nextHandle: UInt64 = 1

    static func add(_ host: RaviaWebViewHost) -> UInt64 {
        let handle = nextHandle
        nextHandle &+= 1
        if nextHandle == 0 { nextHandle = 1 }
        hosts[handle] = host
        return handle
    }

    static func get(_ handle: UInt64) -> RaviaWebViewHost? { hosts[handle] }

    static func remove(_ handle: UInt64) -> RaviaWebViewHost? { hosts.removeValue(forKey: handle) }
}

/// Decodes a UTF-8 pointer + length pair into a Swift `String` (empty when null).
func raviaString(_ ptr: UnsafePointer<UInt8>?, _ len: Int32) -> String {
    guard let ptr = ptr, len > 0 else { return "" }
    return String(decoding: UnsafeBufferPointer(start: ptr, count: Int(len)), as: UTF8.self)
}

/// Invokes `body` with a temporary UTF-8 pointer + length for `text`.
func withRaviaUtf8<R>(_ text: String, _ body: (UnsafePointer<UInt8>?, Int32) -> R) -> R {
    var copy = text
    return copy.withUTF8 { buf in body(buf.baseAddress, Int32(buf.count)) }
}

/// `scheme://host[:port]` for a `WKSecurityOrigin`; port 0 means the scheme default and is elided.
func raviaOriginString(_ origin: WKSecurityOrigin) -> String {
    if origin.port == 0 {
        return "\(origin.protocol)://\(origin.host)"
    }

    return "\(origin.protocol)://\(origin.host):\(origin.port)"
}

/// JSON-encodes an `evaluateJavaScript` result (fragments allowed); `nil`/`undefined` become `null`.
func raviaJsonString(_ value: Any?) -> String {
    guard let value = value, !(value is NSNull) else { return "null" }
    if JSONSerialization.isValidJSONObject(value),
       let data = try? JSONSerialization.data(withJSONObject: value, options: []) {
        return String(decoding: data, as: UTF8.self)
    }

    if let data = try? JSONSerialization.data(withJSONObject: [value], options: []) {
        let wrapped = String(decoding: data, as: UTF8.self)
        if wrapped.count >= 2 {
            return String(wrapped.dropFirst().dropLast())
        }
    }

    return "null"
}
