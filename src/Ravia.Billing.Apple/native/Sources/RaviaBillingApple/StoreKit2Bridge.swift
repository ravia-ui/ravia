import Foundation
import StoreKit
#if os(iOS)
import UIKit
#endif

// ---- Helpers ----

private func mapProductKind(_ type: Product.ProductType) -> String {
    switch type {
    case .consumable:
        return "Consumable"
    case .autoRenewable:
        return "AutoRenewableSubscription"
    case .nonRenewable:
        return "NonRenewableSubscription"
    default:
        return "NonConsumable"
    }
}

private func mapPeriodUnit(_ unit: Product.SubscriptionPeriod.Unit) -> String {
    switch unit {
    case .day: return "Day"
    case .week: return "Week"
    case .month: return "Month"
    case .year: return "Year"
    @unknown default: return "Month"
    }
}

private func encodePeriod(_ period: Product.SubscriptionPeriod) -> [String: Any] {
    return [
        "value": period.value,
        "unit": mapPeriodUnit(period.unit),
    ]
}

private func decimalToMicros(_ price: Decimal) -> Int64 {
    let scaled = price * Decimal(1_000_000)
    return NSDecimalNumber(decimal: scaled).int64Value
}

private func encodeProduct(_ product: Product) -> [String: Any] {
    var dict: [String: Any] = [
        "productId": product.id,
        "kind": mapProductKind(product.type),
        "title": product.displayName,
        "description": product.description,
        "formattedPrice": product.displayPrice,
        "currencyCode": product.priceFormatStyle.currencyCode,
        "priceAmountMicros": decimalToMicros(product.price),
    ]
    if let sub = product.subscription {
        dict["subscriptionPeriod"] = encodePeriod(sub.subscriptionPeriod)
        var offers: [[String: Any]] = []
        if let intro = sub.introductoryOffer {
            var phases: [[String: Any]] = [[
                "formattedPrice": intro.displayPrice,
                "priceAmountMicros": decimalToMicros(intro.price),
                "currencyCode": product.priceFormatStyle.currencyCode,
                "billingPeriod": encodePeriod(intro.period),
                "recurrence": "FiniteRecurring",
                "billingCycleCount": intro.periodCount,
            ]]
            phases.append([
                "formattedPrice": product.displayPrice,
                "priceAmountMicros": decimalToMicros(product.price),
                "currencyCode": product.priceFormatStyle.currencyCode,
                "billingPeriod": encodePeriod(sub.subscriptionPeriod),
                "recurrence": "InfiniteRecurring",
                "billingCycleCount": 0,
            ])
            offers.append([
                "offerId": intro.id ?? "introductory",
                "basePlanId": sub.subscriptionGroupID,
                "pricingPhases": phases,
            ])
        } else {
            offers.append([
                "basePlanId": sub.subscriptionGroupID,
                "pricingPhases": [[
                    "formattedPrice": product.displayPrice,
                    "priceAmountMicros": decimalToMicros(product.price),
                    "currencyCode": product.priceFormatStyle.currencyCode,
                    "billingPeriod": encodePeriod(sub.subscriptionPeriod),
                    "recurrence": "InfiniteRecurring",
                    "billingCycleCount": 0,
                ]],
            ])
        }
        dict["subscriptionOffers"] = offers
    }
    return dict
}

private func encodeVerifiedTransaction(_ result: VerificationResult<Transaction>) -> [String: Any]? {
    guard case .verified(let tx) = result else {
        return nil
    }

    let now = Date()
    let state: String
    if tx.revocationDate != nil {
        state = "Revoked"
    } else if let exp = tx.expirationDate, exp <= now {
        state = "Expired"
    } else {
        state = "Purchased"
    }

    var dict: [String: Any] = [
        "transactionId": String(tx.id),
        "originalTransactionId": String(tx.originalID),
        "productId": tx.productID,
        "kind": mapProductKind(tx.productType),
        "state": state,
        "purchaseDateUnixMs": Int64(tx.purchaseDate.timeIntervalSince1970 * 1000.0),
        "quantity": tx.purchasedQuantity,
        "verificationPayload": result.jwsRepresentation,
        "isAcknowledged": false,
        "isSandbox": tx.environment == .sandbox,
    ]
    if let exp = tx.expirationDate {
        dict["expirationDateUnixMs"] = Int64(exp.timeIntervalSince1970 * 1000.0)
    }
    if let rev = tx.revocationDate {
        dict["revocationDateUnixMs"] = Int64(rev.timeIntervalSince1970 * 1000.0)
    }
    return dict
}

private func mapStoreKitError(_ error: Error) -> (BillingBridgeStatus, String) {
    if let skError = error as? StoreKitError {
        switch skError {
        case .userCancelled:
            return (.cancelled, "Purchase cancelled by user.")
        case .networkError:
            return (.networkError, skError.localizedDescription)
        case .notAvailableInStorefront:
            return (.productNotFound, skError.localizedDescription)
        case .notEntitled:
            return (.notAllowed, skError.localizedDescription)
        default:
            return (.failed, skError.localizedDescription)
        }
    }
    if let purchaseError = error as? Product.PurchaseError {
        switch purchaseError {
        case .productUnavailable:
            return (.productNotFound, purchaseError.localizedDescription)
        case .purchaseNotAllowed:
            return (.notAllowed, purchaseError.localizedDescription)
        case .invalidQuantity:
            return (.invalidRequest, purchaseError.localizedDescription)
        default:
            return (.failed, purchaseError.localizedDescription)
        }
    }
    return (.failed, error.localizedDescription)
}

@MainActor
private func performAnchoredPurchase(
    product: Product,
    options: Set<Product.PurchaseOption>,
    windowHandle: Int,
    viewControllerHandle: Int
) async throws -> Product.PurchaseResult {
    #if os(iOS)
    if #available(iOS 18.2, *) {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        var resolvedScene: UIWindowScene?

        // Match raw pointers strictly by opaque-pointer equality against live UIKit objects (never Unmanaged.fromOpaque after await).
        if windowHandle != 0, let rawWinPtr = UnsafeRawPointer(bitPattern: windowHandle) {
            outerWin: for scene in scenes {
                for win in scene.windows {
                    if Unmanaged.passUnretained(win).toOpaque() == rawWinPtr {
                        resolvedScene = scene
                        break outerWin
                    }
                }
            }
        }

        if resolvedScene == nil, viewControllerHandle != 0, let rawVcPtr = UnsafeRawPointer(bitPattern: viewControllerHandle) {
            outerVc: for scene in scenes {
                for win in scene.windows {
                    var current = win.rootViewController
                    while let vc = current {
                        if Unmanaged.passUnretained(vc).toOpaque() == rawVcPtr {
                            resolvedScene = scene
                            break outerVc
                        }
                        current = vc.presentedViewController
                    }
                }
            }
        }

        if resolvedScene == nil {
            resolvedScene = scenes.first { $0.activationState == .foregroundActive } ?? scenes.first
        }

        if let scene = resolvedScene {
            return try await product.purchase(confirmIn: scene, options: options)
        }
    }
    #endif
    return try await product.purchase(options: options)
}

// ---- @_cdecl ABI ----

@_cdecl("ravia_billing_apple_create")
public func ravia_billing_apple_create(
    _ updatesCb: RaviaBillingCallback?,
    _ userData: Int64
) -> UInt64 {
    let session = BillingSessionHandle(updatesCallback: updatesCb, serviceId: userData)
    let handle = BillingHandleRegistry.shared.insert(session)

    session.updatesTask = Task.detached(priority: .utility) {
        for await verification in Transaction.updates {
            if Task.isCancelled { break }
            if let txDict = encodeVerifiedTransaction(verification) {
                let stateStr = txDict["state"] as? String ?? "Purchased"
                let reason: String
                if stateStr == "Revoked" {
                    reason = "Revoked"
                } else if stateStr == "Expired" {
                    reason = "Expired"
                } else {
                    reason = "External"
                }
                session.emitUpdate(status: .ok, payload: [
                    "reason": reason,
                    "transaction": txDict,
                ])
            }
        }
    }

    return handle
}

@_cdecl("ravia_billing_apple_destroy")
public func ravia_billing_apple_destroy(_ handle: UInt64) {
    guard let session = BillingHandleRegistry.shared.remove(handle) else { return }
    session.lock.lock()
    session.destroyed = true
    let task = session.updatesTask
    session.updatesTask = nil
    session.lock.unlock()
    task?.cancel()
}

@_cdecl("ravia_billing_apple_can_make_payments")
public func ravia_billing_apple_can_make_payments() -> Int32 {
    return AppStore.canMakePayments ? 1 : 0
}

@_cdecl("ravia_billing_apple_query_products")
public func ravia_billing_apple_query_products(
    _ handle: UInt64,
    _ requestId: Int64,
    _ idsUtf8: UnsafePointer<UInt8>?,
    _ idsLen: Int32,
    _ cb: RaviaBillingCallback?,
    _ userData: Int64
) -> Int32 {
    guard let session = BillingHandleRegistry.shared.get(handle) else {
        return BillingBridgeStatus.invalidState.rawValue
    }
    guard let rawIds = BillingBridgeCommon.decodeUtf8(idsUtf8, idsLen) else {
        return BillingBridgeStatus.invalidRequest.rawValue
    }
    let ids = rawIds.split(separator: "\n").map { String($0).trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
    guard !ids.isEmpty else {
        return BillingBridgeStatus.invalidRequest.rawValue
    }

    Task.detached(priority: .userInitiated) {
        do {
            let products = try await Product.products(for: ids)
            let encoded = products.map(encodeProduct)
            session.emitReply(cb, requestId: requestId, status: .ok, payload: [
                "status": BillingBridgeStatus.ok.wireName,
                "products": encoded,
            ], serviceId: userData)
        } catch {
            let (status, message) = mapStoreKitError(error)
            session.emitReply(cb, requestId: requestId, status: status, payload: [
                "status": status.wireName,
                "products": [],
                "errorMessage": message,
            ], serviceId: userData)
        }
    }
    return BillingBridgeStatus.ok.rawValue
}

@_cdecl("ravia_billing_apple_purchase")
public func ravia_billing_apple_purchase(
    _ handle: UInt64,
    _ requestId: Int64,
    _ productIdUtf8: UnsafePointer<UInt8>?,
    _ productIdLen: Int32,
    _ quantity: Int32,
    _ appAccountTokenUtf8: UnsafePointer<UInt8>?,
    _ appAccountTokenLen: Int32,
    _ windowHandle: Int,
    _ viewControllerHandle: Int,
    _ cb: RaviaBillingCallback?,
    _ userData: Int64
) -> Int32 {
    guard let session = BillingHandleRegistry.shared.get(handle) else {
        return BillingBridgeStatus.invalidState.rawValue
    }
    guard let productId = BillingBridgeCommon.decodeUtf8(productIdUtf8, productIdLen), !productId.isEmpty else {
        return BillingBridgeStatus.invalidRequest.rawValue
    }
    if quantity < 1 {
        return BillingBridgeStatus.invalidRequest.rawValue
    }
    var accountUuid: UUID?
    if let tokenStr = BillingBridgeCommon.decodeUtf8(appAccountTokenUtf8, appAccountTokenLen), !tokenStr.isEmpty {
        guard let parsed = UUID(uuidString: tokenStr) else {
            return BillingBridgeStatus.invalidRequest.rawValue
        }
        accountUuid = parsed
    }

    guard session.tryBeginPurchase() else {
        return BillingBridgeStatus.busy.rawValue
    }

    Task.detached(priority: .userInitiated) {
        defer { session.endPurchase() }
        do {
            let products = try await Product.products(for: [productId])
            guard let product = products.first else {
                session.emitReply(cb, requestId: requestId, status: .productNotFound, payload: [
                    "status": BillingBridgeStatus.productNotFound.wireName,
                    "errorMessage": "Product '\(productId)' not found in App Store catalog.",
                ], serviceId: userData)
                return
            }

            var options: Set<Product.PurchaseOption> = []
            if quantity > 1 {
                options.insert(.quantity(Int(quantity)))
            }
            if let uuid = accountUuid {
                options.insert(.appAccountToken(uuid))
            }

            let purchaseResult = try await performAnchoredPurchase(
                product: product,
                options: options,
                windowHandle: windowHandle,
                viewControllerHandle: viewControllerHandle
            )

            switch purchaseResult {
            case .success(let verification):
                if let txDict = encodeVerifiedTransaction(verification) {
                    session.emitReply(cb, requestId: requestId, status: .ok, payload: [
                        "status": BillingBridgeStatus.ok.wireName,
                        "transaction": txDict,
                    ], serviceId: userData)
                } else {
                    session.emitReply(cb, requestId: requestId, status: .verificationFailed, payload: [
                        "status": BillingBridgeStatus.verificationFailed.wireName,
                        "errorMessage": "StoreKit 2 transaction verification failed.",
                    ], serviceId: userData)
                }
            case .userCancelled:
                session.emitReply(cb, requestId: requestId, status: .cancelled, payload: [
                    "status": BillingBridgeStatus.cancelled.wireName,
                ], serviceId: userData)
            case .pending:
                let pendingTx: [String: Any] = [
                    "transactionId": "pending_\(productId)_\(requestId)",
                    "productId": productId,
                    "kind": mapProductKind(product.type),
                    "state": "Pending",
                    "purchaseDateUnixMs": Int64(Date().timeIntervalSince1970 * 1000.0),
                    "quantity": Int(quantity),
                    "isAcknowledged": false,
                ]
                session.emitReply(cb, requestId: requestId, status: .pending, payload: [
                    "status": BillingBridgeStatus.pending.wireName,
                    "transaction": pendingTx,
                ], serviceId: userData)
            @unknown default:
                session.emitReply(cb, requestId: requestId, status: .failed, payload: [
                    "status": BillingBridgeStatus.failed.wireName,
                    "errorMessage": "Unknown StoreKit 2 purchase result.",
                ], serviceId: userData)
            }
        } catch {
            let (status, message) = mapStoreKitError(error)
            session.emitReply(cb, requestId: requestId, status: status, payload: [
                "status": status.wireName,
                "errorMessage": message,
            ], serviceId: userData)
        }
    }
    return BillingBridgeStatus.ok.rawValue
}

@_cdecl("ravia_billing_apple_current_entitlements")
public func ravia_billing_apple_current_entitlements(
    _ handle: UInt64,
    _ requestId: Int64,
    _ cb: RaviaBillingCallback?,
    _ userData: Int64
) -> Int32 {
    guard let session = BillingHandleRegistry.shared.get(handle) else {
        return BillingBridgeStatus.invalidState.rawValue
    }

    Task.detached(priority: .userInitiated) {
        var list: [[String: Any]] = []
        for await verification in Transaction.currentEntitlements {
            if let txDict = encodeVerifiedTransaction(verification) {
                list.append(txDict)
            }
        }
        session.emitReply(cb, requestId: requestId, status: .ok, payload: [
            "status": BillingBridgeStatus.ok.wireName,
            "transactions": list,
        ], serviceId: userData)
    }
    return BillingBridgeStatus.ok.rawValue
}

@_cdecl("ravia_billing_apple_unfinished_transactions")
public func ravia_billing_apple_unfinished_transactions(
    _ handle: UInt64,
    _ requestId: Int64,
    _ cb: RaviaBillingCallback?,
    _ userData: Int64
) -> Int32 {
    guard let session = BillingHandleRegistry.shared.get(handle) else {
        return BillingBridgeStatus.invalidState.rawValue
    }

    Task.detached(priority: .userInitiated) {
        var list: [[String: Any]] = []
        for await verification in Transaction.unfinished {
            if let txDict = encodeVerifiedTransaction(verification) {
                list.append(txDict)
            }
        }
        session.emitReply(cb, requestId: requestId, status: .ok, payload: [
            "status": BillingBridgeStatus.ok.wireName,
            "transactions": list,
        ], serviceId: userData)
    }
    return BillingBridgeStatus.ok.rawValue
}

@_cdecl("ravia_billing_apple_restore")
public func ravia_billing_apple_restore(
    _ handle: UInt64,
    _ requestId: Int64,
    _ cb: RaviaBillingCallback?,
    _ userData: Int64
) -> Int32 {
    guard let session = BillingHandleRegistry.shared.get(handle) else {
        return BillingBridgeStatus.invalidState.rawValue
    }

    Task.detached(priority: .userInitiated) {
        do {
            try await AppStore.sync()
            var list: [[String: Any]] = []
            for await verification in Transaction.currentEntitlements {
                if let txDict = encodeVerifiedTransaction(verification) {
                    list.append(txDict)
                }
            }
            session.emitReply(cb, requestId: requestId, status: .ok, payload: [
                "status": BillingBridgeStatus.ok.wireName,
                "transactions": list,
            ], serviceId: userData)
        } catch {
            let (status, message) = mapStoreKitError(error)
            session.emitReply(cb, requestId: requestId, status: status, payload: [
                "status": status.wireName,
                "transactions": [],
                "errorMessage": message,
            ], serviceId: userData)
        }
    }
    return BillingBridgeStatus.ok.rawValue
}

@_cdecl("ravia_billing_apple_finish")
public func ravia_billing_apple_finish(
    _ handle: UInt64,
    _ requestId: Int64,
    _ txIdUtf8: UnsafePointer<UInt8>?,
    _ txIdLen: Int32,
    _ cb: RaviaBillingCallback?,
    _ userData: Int64
) -> Int32 {
    guard let session = BillingHandleRegistry.shared.get(handle) else {
        return BillingBridgeStatus.invalidState.rawValue
    }
    guard let txIdStr = BillingBridgeCommon.decodeUtf8(txIdUtf8, txIdLen), !txIdStr.isEmpty else {
        return BillingBridgeStatus.invalidRequest.rawValue
    }
    if txIdStr.hasPrefix("pending_") {
        return BillingBridgeStatus.invalidState.rawValue
    }
    guard let targetId = UInt64(txIdStr) else {
        return BillingBridgeStatus.invalidRequest.rawValue
    }

    Task.detached(priority: .userInitiated) {
        for await verification in Transaction.unfinished {
            if case .verified(let tx) = verification, tx.id == targetId {
                await tx.finish()
                session.emitReply(cb, requestId: requestId, status: .ok, payload: [
                    "status": BillingBridgeStatus.ok.wireName,
                ], serviceId: userData)
                return
            }
        }
        session.emitReply(cb, requestId: requestId, status: .notOwned, payload: [
            "status": BillingBridgeStatus.notOwned.wireName,
            "errorMessage": "Unfinished StoreKit 2 transaction '\(txIdStr)' was not found.",
        ], serviceId: userData)
    }
    return BillingBridgeStatus.ok.rawValue
}
