import Foundation

public typealias RaviaBillingCallback = @convention(c) (Int64, Int32, UnsafePointer<UInt8>?, Int32, Int64) -> Void

internal enum BillingBridgeStatus: Int32 {
    case ok = 0
    case cancelled = 1
    case pending = 2
    case alreadyOwned = 3
    case notOwned = 4
    case productNotFound = 5
    case networkError = 6
    case notAllowed = 7
    case verificationFailed = 8
    case invalidRequest = 9
    case invalidState = 10
    case busy = 11
    case unsupported = 12
    case serviceUnavailable = 13
    case failed = 14

    var wireName: String {
        switch self {
        case .ok: return "Ok"
        case .cancelled: return "Cancelled"
        case .pending: return "Pending"
        case .alreadyOwned: return "AlreadyOwned"
        case .notOwned: return "NotOwned"
        case .productNotFound: return "ProductNotFound"
        case .networkError: return "NetworkError"
        case .notAllowed: return "NotAllowed"
        case .verificationFailed: return "VerificationFailed"
        case .invalidRequest: return "InvalidRequest"
        case .invalidState: return "InvalidState"
        case .busy: return "Busy"
        case .unsupported: return "Unsupported"
        case .serviceUnavailable: return "ServiceUnavailable"
        case .failed: return "Failed"
        }
    }
}

internal enum BillingBridgeCommon {
    static let maxPayloadBytes = 256 * 1024

    static func decodeUtf8(_ ptr: UnsafePointer<UInt8>?, _ len: Int32) -> String? {
        guard let ptr, len > 0 else { return nil }
        let buf = UnsafeBufferPointer(start: ptr, count: Int(len))
        return String(decoding: buf, as: UTF8.self)
    }

    static func serializeJson(_ object: [String: Any]) -> Data? {
        guard JSONSerialization.isValidJSONObject(object) else { return nil }
        guard let data = try? JSONSerialization.data(withJSONObject: object, options: []) else { return nil }
        guard data.count <= maxPayloadBytes else { return nil }
        return data
    }

    static func invokeCallback(
        _ cb: RaviaBillingCallback?,
        requestId: Int64,
        status: BillingBridgeStatus,
        payload: [String: Any],
        serviceId: Int64
    ) {
        guard let cb else { return }
        if let data = serializeJson(payload) {
            data.withUnsafeBytes { raw in
                let ptr = raw.bindMemory(to: UInt8.self).baseAddress
                cb(requestId, status.rawValue, ptr, Int32(data.count), serviceId)
            }
        } else {
            let fallback = "{\"status\":\"Failed\",\"errorMessage\":\"Payload exceeded 256 KiB or failed serialization.\"}"
            let bytes = Array(fallback.utf8)
            bytes.withUnsafeBufferPointer { buf in
                cb(requestId, BillingBridgeStatus.failed.rawValue, buf.baseAddress, Int32(buf.count), serviceId)
            }
        }
    }
}

internal final class BillingSessionHandle {
    let lock = NSLock()
    var destroyed: Bool = false
    var purchaseInFlight: Bool = false
    let updatesCallback: RaviaBillingCallback?
    let serviceId: Int64
    var updatesTask: Task<Void, Never>?

    init(updatesCallback: RaviaBillingCallback?, serviceId: Int64) {
        self.updatesCallback = updatesCallback
        self.serviceId = serviceId
    }

    func emitUpdate(status: BillingBridgeStatus, payload: [String: Any]) {
        lock.lock()
        let isDead = destroyed
        let cb = updatesCallback
        let sid = serviceId
        lock.unlock()
        if !isDead {
            BillingBridgeCommon.invokeCallback(cb, requestId: 0, status: status, payload: payload, serviceId: sid)
        }
    }

    func emitReply(
        _ cb: RaviaBillingCallback?,
        requestId: Int64,
        status: BillingBridgeStatus,
        payload: [String: Any],
        serviceId: Int64
    ) {
        lock.lock()
        let isDead = destroyed
        lock.unlock()
        if !isDead {
            BillingBridgeCommon.invokeCallback(cb, requestId: requestId, status: status, payload: payload, serviceId: serviceId)
        }
    }

    func tryBeginPurchase() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if destroyed || purchaseInFlight {
            return false
        }
        purchaseInFlight = true
        return true
    }

    func endPurchase() {
        lock.lock()
        purchaseInFlight = false
        lock.unlock()
    }
}

internal final class BillingHandleRegistry {
    static let shared = BillingHandleRegistry()

    private let lock = NSLock()
    private var nextId: UInt64 = 1
    private var handles: [UInt64: BillingSessionHandle] = [:]

    func insert(_ session: BillingSessionHandle) -> UInt64 {
        lock.lock()
        defer { lock.unlock() }
        let id = nextId
        nextId &+= 1
        if nextId == 0 { nextId = 1 }
        handles[id] = session
        return id
    }

    func get(_ id: UInt64) -> BillingSessionHandle? {
        lock.lock()
        defer { lock.unlock() }
        return handles[id]
    }

    func remove(_ id: UInt64) -> BillingSessionHandle? {
        lock.lock()
        defer { lock.unlock() }
        return handles.removeValue(forKey: id)
    }
}
