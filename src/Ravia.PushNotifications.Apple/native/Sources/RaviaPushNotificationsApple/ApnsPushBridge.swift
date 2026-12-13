import Foundation
import UserNotifications
#if os(iOS)
import UIKit
#elseif os(macOS)
import AppKit
#endif

private func mapAuthorizationStatus(_ status: UNAuthorizationStatus) -> PushPermissionCode {
    switch status {
    case .notDetermined:
        return .notDetermined
    case .authorized:
        return .authorized
    case .provisional:
        return .provisional
    case .denied:
        return .denied
    #if os(iOS)
    case .ephemeral:
        return .authorized
    #endif
    @unknown default:
        return .unavailable
    }
}

private func mapPresentationMask(_ mask: Int32) -> UNNotificationPresentationOptions {
    var opts: UNNotificationPresentationOptions = []
    if (mask & 1) != 0 { opts.insert(.banner) }
    if (mask & 2) != 0 { opts.insert(.list) }
    if (mask & 4) != 0 { opts.insert(.sound) }
    if (mask & 8) != 0 { opts.insert(.badge) }
    return opts
}

private func mapAuthorizationOptionsMask(_ mask: Int32) -> UNAuthorizationOptions {
    var opts: UNAuthorizationOptions = []
    if (mask & 1) != 0 { opts.insert(.alert) }
    if (mask & 2) != 0 { opts.insert(.sound) }
    if (mask & 4) != 0 { opts.insert(.badge) }
    if (mask & 8) != 0 { opts.insert(.provisional) }
    return opts
}

private final class RaviaPushSession: NSObject, UNUserNotificationCenterDelegate {
    let lock = NSLock()
    var destroyed: Bool = false
    var foregroundPresentationMask: Int32
    let foregroundCallback: RaviaPushPayloadCallback?
    let tapCallback: RaviaPushPayloadCallback?
    let serviceId: Int64
    weak var previousDelegate: UNUserNotificationCenterDelegate?

    init(
        foregroundPresentationMask: Int32,
        foregroundCallback: RaviaPushPayloadCallback?,
        tapCallback: RaviaPushPayloadCallback?,
        serviceId: Int64
    ) {
        self.foregroundPresentationMask = foregroundPresentationMask
        self.foregroundCallback = foregroundCallback
        self.tapCallback = tapCallback
        self.serviceId = serviceId
        super.init()
    }

    func emitStatus(_ cb: RaviaPushStatusCallback?, requestId: Int64, code: Int32, serviceId: Int64) {
        lock.lock()
        let dead = destroyed
        lock.unlock()
        if !dead {
            cb?(requestId, code, serviceId)
        }
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        willPresent notification: UNNotification,
        withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void
    ) {
        // Coexistence with local INotifications (D5): only intercept remote pushes triggered by UNPushNotificationTrigger.
        guard notification.request.trigger is UNPushNotificationTrigger else {
            if let prev = previousDelegate,
               prev.responds(to: #selector(UNUserNotificationCenterDelegate.userNotificationCenter(_:willPresent:withCompletionHandler:))) {
                prev.userNotificationCenter?(center, willPresent: notification, withCompletionHandler: completionHandler)
            } else {
                completionHandler([.banner, .list, .sound])
            }
            return
        }

        lock.lock()
        let dead = destroyed
        let mask = foregroundPresentationMask
        let cb = foregroundCallback
        let sid = serviceId
        lock.unlock()

        if !dead, let data = PushBridgeCommon.serializeEnvelope(
            identifier: notification.request.identifier,
            actionIdentifier: nil,
            userInfo: notification.request.content.userInfo
        ) {
            PushBridgeCommon.invokePayload(cb, data: data, serviceId: sid)
        }

        completionHandler(mapPresentationMask(mask))
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        didReceive response: UNNotificationResponse,
        withCompletionHandler completionHandler: @escaping () -> Void
    ) {
        guard response.notification.request.trigger is UNPushNotificationTrigger else {
            if let prev = previousDelegate,
               prev.responds(to: #selector(UNUserNotificationCenterDelegate.userNotificationCenter(_:didReceive:withCompletionHandler:))) {
                prev.userNotificationCenter?(center, didReceive: response, withCompletionHandler: completionHandler)
            } else {
                completionHandler()
            }
            return
        }

        lock.lock()
        let dead = destroyed
        let cb = tapCallback
        let sid = serviceId
        lock.unlock()

        if !dead, let data = PushBridgeCommon.serializeEnvelope(
            identifier: response.notification.request.identifier,
            actionIdentifier: response.actionIdentifier,
            userInfo: response.notification.request.content.userInfo
        ) {
            PushBridgeCommon.invokePayload(cb, data: data, serviceId: sid)
        }

        completionHandler()
    }
}

private final class PushHandleRegistry {
    static let shared = PushHandleRegistry()

    private let lock = NSLock()
    private var nextId: UInt64 = 1
    private var sessions: [UInt64: RaviaPushSession] = [:]

    func insert(_ session: RaviaPushSession) -> UInt64 {
        lock.lock()
        defer { lock.unlock() }
        let id = nextId
        nextId &+= 1
        if nextId == 0 { nextId = 1 }
        sessions[id] = session
        return id
    }

    func get(_ id: UInt64) -> RaviaPushSession? {
        lock.lock()
        defer { lock.unlock() }
        return sessions[id]
    }

    func remove(_ id: UInt64) -> RaviaPushSession? {
        lock.lock()
        defer { lock.unlock() }
        return sessions.removeValue(forKey: id)
    }
}

// ---- @_cdecl ABI ----

@_cdecl("ravia_push_apple_has_bundle_id")
public func ravia_push_apple_has_bundle_id() -> Int32 {
    return PushBridgeCommon.hasBundleIdentifier() ? 1 : 0
}

@_cdecl("ravia_push_apple_create")
public func ravia_push_apple_create(
    _ foregroundPresentationMask: Int32,
    _ foregroundCb: RaviaPushPayloadCallback?,
    _ tapCb: RaviaPushPayloadCallback?,
    _ serviceId: Int64
) -> UInt64 {
    guard PushBridgeCommon.hasBundleIdentifier() else {
        return 0
    }

    let session = RaviaPushSession(
        foregroundPresentationMask: foregroundPresentationMask,
        foregroundCallback: foregroundCb,
        tapCallback: tapCb,
        serviceId: serviceId
    )
    let center = UNUserNotificationCenter.current()
    if let existing = center.delegate, existing !== session {
        session.previousDelegate = existing
    }
    center.delegate = session
    return PushHandleRegistry.shared.insert(session)
}

@_cdecl("ravia_push_apple_destroy")
public func ravia_push_apple_destroy(_ handle: UInt64) {
    guard let session = PushHandleRegistry.shared.remove(handle) else { return }
    session.lock.lock()
    session.destroyed = true
    let prev = session.previousDelegate
    session.lock.unlock()

    if PushBridgeCommon.hasBundleIdentifier() {
        let center = UNUserNotificationCenter.current()
        if center.delegate === session {
            center.delegate = prev
        }
    }
}

@_cdecl("ravia_push_apple_set_foreground_presentation")
public func ravia_push_apple_set_foreground_presentation(
    _ handle: UInt64,
    _ presentationMask: Int32
) {
    guard let session = PushHandleRegistry.shared.get(handle) else { return }
    session.lock.lock()
    session.foregroundPresentationMask = presentationMask
    session.lock.unlock()
}

@_cdecl("ravia_push_apple_get_permission_status")
public func ravia_push_apple_get_permission_status(
    _ handle: UInt64,
    _ requestId: Int64,
    _ cb: RaviaPushStatusCallback?,
    _ serviceId: Int64
) -> Int32 {
    guard PushBridgeCommon.hasBundleIdentifier(),
          let session = PushHandleRegistry.shared.get(handle) else {
        return 0
    }

    UNUserNotificationCenter.current().getNotificationSettings { settings in
        let code = mapAuthorizationStatus(settings.authorizationStatus).rawValue
        session.emitStatus(cb, requestId: requestId, code: code, serviceId: serviceId)
    }
    return 1
}

@_cdecl("ravia_push_apple_request_authorization")
public func ravia_push_apple_request_authorization(
    _ handle: UInt64,
    _ requestId: Int64,
    _ optionsMask: Int32,
    _ cb: RaviaPushStatusCallback?,
    _ serviceId: Int64
) -> Int32 {
    guard PushBridgeCommon.hasBundleIdentifier(),
          let session = PushHandleRegistry.shared.get(handle) else {
        return 0
    }

    let opts = mapAuthorizationOptionsMask(optionsMask)
    UNUserNotificationCenter.current().requestAuthorization(options: opts) { granted, error in
        if error != nil {
            session.emitStatus(cb, requestId: requestId, code: PushPermissionCode.unavailable.rawValue, serviceId: serviceId)
            return
        }
        UNUserNotificationCenter.current().getNotificationSettings { settings in
            let code = mapAuthorizationStatus(settings.authorizationStatus)
            if granted && code == .notDetermined {
                session.emitStatus(cb, requestId: requestId, code: PushPermissionCode.authorized.rawValue, serviceId: serviceId)
            } else {
                session.emitStatus(cb, requestId: requestId, code: code.rawValue, serviceId: serviceId)
            }
        }
    }
    return 1
}

@_cdecl("ravia_push_apple_register_remote")
public func ravia_push_apple_register_remote(_ handle: UInt64) -> Int32 {
    guard PushBridgeCommon.hasBundleIdentifier(),
          PushHandleRegistry.shared.get(handle) != nil else {
        return 0
    }

    DispatchQueue.main.async {
        #if os(iOS)
        UIApplication.shared.registerForRemoteNotifications()
        #elseif os(macOS)
        NSApplication.shared.registerForRemoteNotifications()
        #endif
    }
    return 1
}

@_cdecl("ravia_push_apple_unregister_remote")
public func ravia_push_apple_unregister_remote(_ handle: UInt64) -> Int32 {
    guard PushBridgeCommon.hasBundleIdentifier(),
          PushHandleRegistry.shared.get(handle) != nil else {
        return 0
    }

    DispatchQueue.main.async {
        #if os(iOS)
        UIApplication.shared.unregisterForRemoteNotifications()
        #elseif os(macOS)
        NSApplication.shared.unregisterForRemoteNotifications()
        #endif
    }
    return 1
}
