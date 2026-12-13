import Foundation

public typealias RaviaPushStatusCallback = @convention(c) (Int64, Int32, Int64) -> Void
public typealias RaviaPushPayloadCallback = @convention(c) (UnsafePointer<UInt8>?, Int32, Int64) -> Void

internal enum PushPermissionCode: Int32 {
    case notDetermined = 0
    case authorized = 1
    case provisional = 2
    case denied = 3
    case unavailable = 4
}

internal enum PushBridgeCommon {
    static let maxPayloadBytes = 64 * 1024

    static func hasBundleIdentifier() -> Bool {
        guard let bid = Bundle.main.bundleIdentifier else { return false }
        return !bid.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }

    static func sanitizeJsonValue(_ value: Any) -> Any {
        switch value {
        case let s as String:
            return s
        case let n as NSNumber:
            return n
        case let b as Bool:
            return b
        case let d as [AnyHashable: Any]:
            var out: [String: Any] = [:]
            for (k, v) in d {
                out[String(describing: k)] = sanitizeJsonValue(v)
            }
            return out
        case let a as [Any]:
            return a.map(sanitizeJsonValue)
        case let date as Date:
            return Int64(date.timeIntervalSince1970 * 1000.0)
        case let data as Data:
            return data.base64EncodedString()
        default:
            return String(describing: value)
        }
    }

    static func serializeEnvelope(
        identifier: String,
        actionIdentifier: String?,
        userInfo: [AnyHashable: Any]
    ) -> Data? {
        var root: [String: Any] = [
            "identifier": identifier,
            "userInfo": sanitizeJsonValue(userInfo),
        ]
        if let action = actionIdentifier, !action.isEmpty {
            root["actionIdentifier"] = action
        }
        guard JSONSerialization.isValidJSONObject(root) else { return nil }
        guard let data = try? JSONSerialization.data(withJSONObject: root, options: []) else { return nil }
        guard data.count <= maxPayloadBytes else { return nil }
        return data
    }

    static func invokePayload(_ cb: RaviaPushPayloadCallback?, data: Data, serviceId: Int64) {
        guard let cb else { return }
        data.withUnsafeBytes { raw in
            let ptr = raw.bindMemory(to: UInt8.self).baseAddress
            cb(ptr, Int32(data.count), serviceId)
        }
    }
}
