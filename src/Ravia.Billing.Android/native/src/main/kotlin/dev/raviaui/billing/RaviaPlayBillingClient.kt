package dev.raviaui.billing

import android.app.Activity
import android.content.Context
import android.os.Handler
import android.os.Looper
import com.android.billingclient.api.AcknowledgePurchaseParams
import com.android.billingclient.api.BillingClient
import com.android.billingclient.api.BillingClientStateListener
import com.android.billingclient.api.BillingFlowParams
import com.android.billingclient.api.BillingResult
import com.android.billingclient.api.ConsumeParams
import com.android.billingclient.api.PendingPurchasesParams
import com.android.billingclient.api.ProductDetails
import com.android.billingclient.api.Purchase
import com.android.billingclient.api.PurchasesUpdatedListener
import com.android.billingclient.api.QueryProductDetailsParams
import com.android.billingclient.api.QueryPurchasesParams
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong

/**
 * Isolated Google Play Billing v7 pure-callback helper. Loaded lazily by [RaviaBillingFacade] only
 * after `Class.forName("com.android.billingclient.api.BillingClient")` succeeds.
 */
internal class RaviaPlayBillingClient(
    context: Context,
    callback: Handler.Callback,
) : RaviaBillingFacade.BillingClientBridge, PurchasesUpdatedListener {
    private val mainHandler = Handler(Looper.getMainLooper())
    private val stateLock = Any()
    private val callbackLock = Any()
    private val pendingConnectActions = ArrayList<Pair<() -> Unit, (BillingResult) -> Unit>>()
    private val productCache = ConcurrentHashMap<String, ProductDetails>()
    private val pendingTokens = ConcurrentHashMap.newKeySet<String>()
    private val inFlightPurchaseRequestId = AtomicLong(0L)
    private val destroyed = AtomicBoolean(false)

    @Volatile
    private var callback: Handler.Callback? = callback

    @Volatile
    private var inFlightPurchaseIsSubscription: Boolean = false

    @Volatile
    private var isConnecting: Boolean = false

    private val billingClient: BillingClient = BillingClient.newBuilder(context)
        .setListener(this)
        .enablePendingPurchases(
            PendingPurchasesParams.newBuilder()
                .enableOneTimeProducts()
                .build(),
        )
        .build()

    private fun dispatch(what: Int, responseCode: Int, requestId: Long, jsonPayload: String) {
        if (destroyed.get()) return
        synchronized(callbackLock) {
            if (destroyed.get()) return
            val cb = callback ?: return
            RaviaBillingFacade.dispatchCallback(cb, what, responseCode, requestId, jsonPayload)
        }
    }

    override fun destroy() {
        if (!destroyed.compareAndSet(false, true)) {
            return
        }
        synchronized(callbackLock) {
            callback = null
        }
        synchronized(stateLock) {
            pendingConnectActions.clear()
            isConnecting = false
        }
        inFlightPurchaseRequestId.set(0L)
        productCache.clear()
        pendingTokens.clear()
        try {
            billingClient.endConnection()
        } catch (_: Throwable) {
        }
    }

    override fun queryProducts(requestId: Long, inAppIdsCsv: String, subsIdsCsv: String): Boolean {
        if (destroyed.get()) return false
        val inAppIds = parseCsv(inAppIdsCsv)
        val subsIds = parseCsv(subsIdsCsv)
        if (inAppIds.isEmpty() && subsIds.isEmpty()) return false

        withConnectedClient(
            onReady = {
                val collected = ArrayList<ProductDetails>()
                queryPartition(inAppIds, BillingClient.ProductType.INAPP, collected) { inAppRes ->
                    if (inAppRes != null && inAppRes.responseCode != BillingClient.BillingResponseCode.OK) {
                        dispatch(
                            RaviaBillingFacade.MSG_QUERY_PRODUCTS_RESULT,
                            inAppRes.responseCode,
                            requestId,
                            RaviaBillingJson.encodeProductsResult(inAppRes.responseCode, emptyList(), inAppRes.debugMessage),
                        )
                        return@queryPartition
                    }
                    queryPartition(subsIds, BillingClient.ProductType.SUBS, collected) { subsRes ->
                        val code = subsRes?.responseCode ?: BillingClient.BillingResponseCode.OK
                        val msg = subsRes?.debugMessage
                        dispatch(
                            RaviaBillingFacade.MSG_QUERY_PRODUCTS_RESULT,
                            code,
                            requestId,
                            RaviaBillingJson.encodeProductsResult(code, collected, msg),
                        )
                    }
                }
            },
            onError = { err ->
                dispatch(
                    RaviaBillingFacade.MSG_QUERY_PRODUCTS_RESULT,
                    err.responseCode,
                    requestId,
                    RaviaBillingJson.encodeProductsResult(err.responseCode, emptyList(), err.debugMessage),
                )
            },
        )
        return true
    }

    override fun launchPurchase(
        requestId: Long,
        activity: Activity,
        productId: String,
        isSubscription: Boolean,
        offerToken: String?,
        obfuscatedAccountId: String?,
        obfuscatedProfileId: String?,
    ): Boolean {
        if (destroyed.get()) return false
        if (!inFlightPurchaseRequestId.compareAndSet(0L, requestId)) {
            dispatch(
                RaviaBillingFacade.MSG_PURCHASE_RESULT,
                -100,
                requestId,
                RaviaBillingJson.encodePurchaseResult("Busy", -100, null, isSubscription, "Another Play Billing purchase is already in flight."),
            )
            return true
        }
        inFlightPurchaseIsSubscription = isSubscription

        withConnectedClient(
            onReady = {
                val expectedProductType = if (isSubscription) BillingClient.ProductType.SUBS else BillingClient.ProductType.INAPP
                val cached = productCache[productId]
                if (cached != null && cached.productType == expectedProductType) {
                    launchWithDetails(requestId, activity, cached, isSubscription, offerToken, obfuscatedAccountId, obfuscatedProfileId)
                } else {
                    val list = ArrayList<ProductDetails>(1)
                    queryPartition(listOf(productId), expectedProductType, list) { res ->
                        val details = list.firstOrNull()
                        if (res == null || res.responseCode != BillingClient.BillingResponseCode.OK || details == null) {
                            inFlightPurchaseRequestId.compareAndSet(requestId, 0L)
                            val code = res?.responseCode ?: BillingClient.BillingResponseCode.ITEM_UNAVAILABLE
                            dispatch(
                                RaviaBillingFacade.MSG_PURCHASE_RESULT,
                                code,
                                requestId,
                                RaviaBillingJson.encodePurchaseResult(
                                    RaviaBillingJson.mapPlayStatusName(code),
                                    code,
                                    null,
                                    isSubscription,
                                    res?.debugMessage ?: "Product '$productId' not found.",
                                ),
                            )
                            return@queryPartition
                        }
                        launchWithDetails(requestId, activity, details, isSubscription, offerToken, obfuscatedAccountId, obfuscatedProfileId)
                    }
                }
            },
            onError = { err ->
                inFlightPurchaseRequestId.compareAndSet(requestId, 0L)
                dispatch(
                    RaviaBillingFacade.MSG_PURCHASE_RESULT,
                    err.responseCode,
                    requestId,
                    RaviaBillingJson.encodePurchaseResult(
                        RaviaBillingJson.mapPlayStatusName(err.responseCode),
                        err.responseCode,
                        null,
                        isSubscription,
                        err.debugMessage,
                    ),
                )
            },
        )
        return true
    }

    override fun queryPurchases(requestId: Long, includePending: Boolean): Boolean {
        if (destroyed.get()) return false
        withConnectedClient(
            onReady = {
                val entries = ArrayList<Pair<Purchase, Boolean>>()
                val inAppParams = QueryPurchasesParams.newBuilder()
                    .setProductType(BillingClient.ProductType.INAPP)
                    .build()
                billingClient.queryPurchasesAsync(inAppParams) { inAppResult, inAppPurchases ->
                    if (inAppResult.responseCode != BillingClient.BillingResponseCode.OK) {
                        dispatch(
                            RaviaBillingFacade.MSG_QUERY_PURCHASES_RESULT,
                            inAppResult.responseCode,
                            requestId,
                            RaviaBillingJson.encodeTransactionsResult(inAppResult.responseCode, emptyList(), inAppResult.debugMessage),
                        )
                        return@queryPurchasesAsync
                    }
                    collectPurchases(inAppPurchases, isSubs = false, includePending = includePending, out = entries)
                    val subsParams = QueryPurchasesParams.newBuilder()
                        .setProductType(BillingClient.ProductType.SUBS)
                        .build()
                    billingClient.queryPurchasesAsync(subsParams) { subsResult, subsPurchases ->
                        if (subsResult.responseCode != BillingClient.BillingResponseCode.OK) {
                            dispatch(
                                RaviaBillingFacade.MSG_QUERY_PURCHASES_RESULT,
                                subsResult.responseCode,
                                requestId,
                                RaviaBillingJson.encodeTransactionsResult(subsResult.responseCode, emptyList(), subsResult.debugMessage),
                            )
                            return@queryPurchasesAsync
                        }
                        collectPurchases(subsPurchases, isSubs = true, includePending = includePending, out = entries)
                        dispatch(
                            RaviaBillingFacade.MSG_QUERY_PURCHASES_RESULT,
                            BillingClient.BillingResponseCode.OK,
                            requestId,
                            RaviaBillingJson.encodeTransactionsResult(BillingClient.BillingResponseCode.OK, entries),
                        )
                    }
                }
            },
            onError = { err ->
                dispatch(
                    RaviaBillingFacade.MSG_QUERY_PURCHASES_RESULT,
                    err.responseCode,
                    requestId,
                    RaviaBillingJson.encodeTransactionsResult(err.responseCode, emptyList(), err.debugMessage),
                )
            },
        )
        return true
    }

    override fun finishPurchase(requestId: Long, purchaseToken: String, consume: Boolean): Boolean {
        if (destroyed.get()) return false
        if (pendingTokens.contains(purchaseToken)) {
            dispatch(
                RaviaBillingFacade.MSG_FINISH_RESULT,
                -102,
                requestId,
                RaviaBillingJson.encodeFinishError("InvalidState", -102, "Cannot finish or acknowledge a pending Google Play purchase."),
            )
            return true
        }

        withConnectedClient(
            onReady = {
                if (consume) {
                    val params = ConsumeParams.newBuilder().setPurchaseToken(purchaseToken).build()
                    billingClient.consumeAsync(params) { billingResult, _ ->
                        dispatch(
                            RaviaBillingFacade.MSG_FINISH_RESULT,
                            billingResult.responseCode,
                            requestId,
                            RaviaBillingJson.encodeFinishResult(billingResult),
                        )
                    }
                } else {
                    val params = AcknowledgePurchaseParams.newBuilder().setPurchaseToken(purchaseToken).build()
                    billingClient.acknowledgePurchase(params) { billingResult ->
                        dispatch(
                            RaviaBillingFacade.MSG_FINISH_RESULT,
                            billingResult.responseCode,
                            requestId,
                            RaviaBillingJson.encodeFinishResult(billingResult),
                        )
                    }
                }
            },
            onError = { err ->
                dispatch(
                    RaviaBillingFacade.MSG_FINISH_RESULT,
                    err.responseCode,
                    requestId,
                    RaviaBillingJson.encodeFinishResult(err),
                )
            },
        )
        return true
    }

    override fun onPurchasesUpdated(billingResult: BillingResult, purchases: MutableList<Purchase>?) {
        if (destroyed.get()) return
        val reqId = inFlightPurchaseRequestId.getAndSet(0L)
        val isSubs = inFlightPurchaseIsSubscription
        val code = billingResult.responseCode

        if (reqId != 0L) {
            if (code == BillingClient.BillingResponseCode.OK && !purchases.isNullOrEmpty()) {
                val first = purchases[0]
                trackPendingToken(first)
                val isPending = first.purchaseState == Purchase.PurchaseState.PENDING
                val statusName = if (isPending) "Pending" else "Ok"
                val replyCode = if (isPending) -101 else BillingClient.BillingResponseCode.OK
                dispatch(
                    RaviaBillingFacade.MSG_PURCHASE_RESULT,
                    replyCode,
                    reqId,
                    RaviaBillingJson.encodePurchaseResult(statusName, replyCode, first, isSubs),
                )
                for (i in 1 until purchases.size) {
                    emitUpdate(purchases[i], fallbackIsSubs = false)
                }
            } else {
                dispatch(
                    RaviaBillingFacade.MSG_PURCHASE_RESULT,
                    code,
                    reqId,
                    RaviaBillingJson.encodePurchaseResult(
                        RaviaBillingJson.mapPlayStatusName(code),
                        code,
                        null,
                        isSubs,
                        billingResult.debugMessage,
                    ),
                )
            }
            return
        }

        if (code == BillingClient.BillingResponseCode.OK && !purchases.isNullOrEmpty()) {
            for (p in purchases) {
                emitUpdate(p, fallbackIsSubs = false)
            }
        }
    }

    private fun launchWithDetails(
        requestId: Long,
        activity: Activity,
        details: ProductDetails,
        isSubscription: Boolean,
        offerToken: String?,
        obfuscatedAccountId: String?,
        obfuscatedProfileId: String?,
    ) {
        val flowParams = try {
            val productBuilder = BillingFlowParams.ProductDetailsParams.newBuilder()
                .setProductDetails(details)
            if (isSubscription && !offerToken.isNullOrEmpty()) {
                productBuilder.setOfferToken(offerToken)
            }
            val flowBuilder = BillingFlowParams.newBuilder()
                .setProductDetailsParamsList(listOf(productBuilder.build()))
            if (!obfuscatedAccountId.isNullOrEmpty()) {
                flowBuilder.setObfuscatedAccountId(obfuscatedAccountId)
            }
            if (!obfuscatedProfileId.isNullOrEmpty()) {
                flowBuilder.setObfuscatedProfileId(obfuscatedProfileId)
            }
            flowBuilder.build()
        } catch (t: Throwable) {
            inFlightPurchaseRequestId.compareAndSet(requestId, 0L)
            dispatch(
                RaviaBillingFacade.MSG_PURCHASE_RESULT,
                BillingClient.BillingResponseCode.DEVELOPER_ERROR,
                requestId,
                RaviaBillingJson.encodePurchaseResult(
                    "Failed",
                    BillingClient.BillingResponseCode.DEVELOPER_ERROR,
                    null,
                    isSubscription,
                    t.localizedMessage ?: "Failed to build BillingFlowParams.",
                ),
            )
            return
        }

        mainHandler.post {
            if (destroyed.get() || activity.isFinishing || activity.isDestroyed) {
                inFlightPurchaseRequestId.compareAndSet(requestId, 0L)
                dispatch(
                    RaviaBillingFacade.MSG_PURCHASE_RESULT,
                    BillingClient.BillingResponseCode.SERVICE_UNAVAILABLE,
                    requestId,
                    RaviaBillingJson.encodePurchaseResult(
                        "ServiceUnavailable",
                        BillingClient.BillingResponseCode.SERVICE_UNAVAILABLE,
                        null,
                        isSubscription,
                        "Foreground Activity is finishing or destroyed.",
                    ),
                )
                return@post
            }

            try {
                val launchResult = billingClient.launchBillingFlow(activity, flowParams)
                if (launchResult.responseCode != BillingClient.BillingResponseCode.OK) {
                    inFlightPurchaseRequestId.compareAndSet(requestId, 0L)
                    dispatch(
                        RaviaBillingFacade.MSG_PURCHASE_RESULT,
                        launchResult.responseCode,
                        requestId,
                        RaviaBillingJson.encodePurchaseResult(
                            RaviaBillingJson.mapPlayStatusName(launchResult.responseCode),
                            launchResult.responseCode,
                            null,
                            isSubscription,
                            launchResult.debugMessage,
                        ),
                    )
                }
            } catch (t: Throwable) {
                inFlightPurchaseRequestId.compareAndSet(requestId, 0L)
                dispatch(
                    RaviaBillingFacade.MSG_PURCHASE_RESULT,
                    BillingClient.BillingResponseCode.ERROR,
                    requestId,
                    RaviaBillingJson.encodePurchaseResult(
                        "Failed",
                        BillingClient.BillingResponseCode.ERROR,
                        null,
                        isSubscription,
                        t.localizedMessage ?: "launchBillingFlow threw an unexpected exception.",
                    ),
                )
            }
        }
    }

    private fun queryPartition(
        ids: List<String>,
        productType: String,
        out: MutableList<ProductDetails>,
        done: (BillingResult?) -> Unit,
    ) {
        if (ids.isEmpty()) {
            done(null)
            return
        }
        val products = ids.map { id ->
            QueryProductDetailsParams.Product.newBuilder()
                .setProductId(id)
                .setProductType(productType)
                .build()
        }
        val params = QueryProductDetailsParams.newBuilder()
            .setProductList(products)
            .build()
        billingClient.queryProductDetailsAsync(params) { billingResult, detailsList ->
            if (billingResult.responseCode == BillingClient.BillingResponseCode.OK) {
                for (d in detailsList) {
                    productCache[d.productId] = d
                    out.add(d)
                }
            }
            done(billingResult)
        }
    }

    private fun collectPurchases(
        purchases: List<Purchase>,
        isSubs: Boolean,
        includePending: Boolean,
        out: MutableList<Pair<Purchase, Boolean>>,
    ) {
        for (p in purchases) {
            trackPendingToken(p)
            if (includePending) {
                if (!p.isAcknowledged || p.purchaseState == Purchase.PurchaseState.PENDING) {
                    out.add(Pair(p, isSubs))
                }
            } else if (p.purchaseState == Purchase.PurchaseState.PURCHASED) {
                out.add(Pair(p, isSubs))
            }
        }
    }

    private fun trackPendingToken(purchase: Purchase) {
        if (purchase.purchaseState == Purchase.PurchaseState.PENDING) {
            pendingTokens.add(purchase.purchaseToken)
        } else {
            pendingTokens.remove(purchase.purchaseToken)
        }
    }

    private fun emitUpdate(purchase: Purchase, fallbackIsSubs: Boolean) {
        val wasPending = pendingTokens.remove(purchase.purchaseToken)
        if (purchase.purchaseState == Purchase.PurchaseState.PENDING) {
            pendingTokens.add(purchase.purchaseToken)
        }
        val reason = if (wasPending && purchase.purchaseState == Purchase.PurchaseState.PURCHASED) {
            "PendingApproved"
        } else {
            "External"
        }
        val productId = purchase.products.firstOrNull() ?: ""
        val isSubs = productCache[productId]?.let { it.productType == BillingClient.ProductType.SUBS } ?: fallbackIsSubs
        dispatch(
            RaviaBillingFacade.MSG_TRANSACTION_UPDATE,
            BillingClient.BillingResponseCode.OK,
            0L,
            RaviaBillingJson.encodeTransactionUpdate(purchase, isSubs, reason),
        )
    }

    private fun withConnectedClient(onReady: () -> Unit, onError: (BillingResult) -> Unit) {
        if (destroyed.get()) return
        if (billingClient.isReady) {
            onReady()
            return
        }

        var alreadyReady = false
        var shouldStart = false
        synchronized(stateLock) {
            if (destroyed.get()) return
            if (billingClient.isReady) {
                alreadyReady = true
            } else {
                pendingConnectActions.add(Pair(onReady, onError))
                shouldStart = !isConnecting
                if (shouldStart) {
                    isConnecting = true
                }
            }
        }

        if (alreadyReady) {
            if (destroyed.get()) return
            onReady()
            return
        }

        if (!shouldStart || destroyed.get()) return

        try {
            billingClient.startConnection(object : BillingClientStateListener {
                override fun onBillingSetupFinished(billingResult: BillingResult) {
                    val actions: List<Pair<() -> Unit, (BillingResult) -> Unit>>
                    synchronized(stateLock) {
                        isConnecting = false
                        actions = ArrayList(pendingConnectActions)
                        pendingConnectActions.clear()
                    }
                    if (destroyed.get()) {
                        try {
                            billingClient.endConnection()
                        } catch (_: Throwable) {
                        }
                        return
                    }
                    if (billingResult.responseCode == BillingClient.BillingResponseCode.OK) {
                        for ((ready, _) in actions) {
                            ready()
                        }
                    } else {
                        for ((_, err) in actions) {
                            err(billingResult)
                        }
                    }
                }

                override fun onBillingServiceDisconnected() {
                    val actions: List<Pair<() -> Unit, (BillingResult) -> Unit>>
                    synchronized(stateLock) {
                        isConnecting = false
                        actions = ArrayList(pendingConnectActions)
                        pendingConnectActions.clear()
                    }
                    if (destroyed.get() || actions.isEmpty()) return
                    val disconnected = BillingResult.newBuilder()
                        .setResponseCode(BillingClient.BillingResponseCode.SERVICE_DISCONNECTED)
                        .setDebugMessage("Google Play Billing service disconnected before setup completed.")
                        .build()
                    for ((_, err) in actions) {
                        err(disconnected)
                    }
                }
            })
        } catch (t: Throwable) {
            val actions: List<Pair<() -> Unit, (BillingResult) -> Unit>>
            synchronized(stateLock) {
                isConnecting = false
                actions = ArrayList(pendingConnectActions)
                pendingConnectActions.clear()
            }
            if (destroyed.get()) return
            val failed = BillingResult.newBuilder()
                .setResponseCode(BillingClient.BillingResponseCode.SERVICE_UNAVAILABLE)
                .setDebugMessage(t.localizedMessage ?: "startConnection threw an exception.")
                .build()
            for ((_, err) in actions) {
                err(failed)
            }
        }
    }

    private fun parseCsv(csv: String): List<String> =
        if (csv.isEmpty()) emptyList() else csv.split(',').map { it.trim() }.filter { it.isNotEmpty() }
}
