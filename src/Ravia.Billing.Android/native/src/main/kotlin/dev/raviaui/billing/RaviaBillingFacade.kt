package dev.raviaui.billing

import android.app.Activity
import android.content.Context
import android.os.Handler
import android.os.Message
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong

/**
 * Bare-Activity JNI entry point for Google Play Billing v7.
 * Deliberately references ZERO `com.android.billingclient.*` types in its signatures or bytecode so
 * `JNIEnv.FindClass` succeeds cleanly even when the consumer app has not bundled Play Billing yet.
 */
object RaviaBillingFacade {
    const val MSG_QUERY_PRODUCTS_RESULT = 1
    const val MSG_PURCHASE_RESULT = 2
    const val MSG_QUERY_PURCHASES_RESULT = 3
    const val MSG_FINISH_RESULT = 4
    const val MSG_TRANSACTION_UPDATE = 5

    internal interface BillingClientBridge {
        fun destroy()
        fun queryProducts(requestId: Long, inAppIdsCsv: String, subsIdsCsv: String): Boolean
        fun launchPurchase(
            requestId: Long,
            activity: Activity,
            productId: String,
            isSubscription: Boolean,
            offerToken: String?,
            obfuscatedAccountId: String?,
            obfuscatedProfileId: String?,
        ): Boolean
        fun queryPurchases(requestId: Long, includePending: Boolean): Boolean
        fun finishPurchase(requestId: Long, purchaseToken: String, consume: Boolean): Boolean
    }

    private val nextHandle = AtomicLong(1L)
    private val clients = ConcurrentHashMap<Long, BillingClientBridge>()

    @JvmStatic
    fun isAvailable(): Boolean = try {
        Class.forName("com.android.billingclient.api.BillingClient")
        true
    } catch (_: Throwable) {
        false
    }

    @JvmStatic
    fun create(context: Context, callback: Handler.Callback): Long {
        if (!isAvailable()) {
            return 0L
        }

        return try {
            val bridge: BillingClientBridge = RaviaPlayBillingClient(context.applicationContext, callback)
            val id = nextHandle.getAndIncrement()
            clients[id] = bridge
            id
        } catch (_: Throwable) {
            0L
        }
    }

    @JvmStatic
    fun destroy(handle: Long) {
        val client = clients.remove(handle) ?: return
        try {
            client.destroy()
        } catch (_: Throwable) {
        }
    }

    @JvmStatic
    fun queryProducts(handle: Long, requestId: Long, inAppIdsCsv: String, subsIdsCsv: String): Boolean {
        val client = clients[handle] ?: return false
        return try {
            client.queryProducts(requestId, inAppIdsCsv, subsIdsCsv)
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun launchPurchase(
        handle: Long,
        requestId: Long,
        activity: Activity,
        productId: String,
        isSubscription: Boolean,
        offerToken: String?,
        obfuscatedAccountId: String?,
        obfuscatedProfileId: String?,
    ): Boolean {
        val client = clients[handle] ?: return false
        return try {
            client.launchPurchase(
                requestId,
                activity,
                productId,
                isSubscription,
                offerToken,
                obfuscatedAccountId,
                obfuscatedProfileId,
            )
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun queryPurchases(handle: Long, requestId: Long, includePending: Boolean): Boolean {
        val client = clients[handle] ?: return false
        return try {
            client.queryPurchases(requestId, includePending)
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun finishPurchase(handle: Long, requestId: Long, purchaseToken: String, consume: Boolean): Boolean {
        val client = clients[handle] ?: return false
        return try {
            client.finishPurchase(requestId, purchaseToken, consume)
        } catch (_: Throwable) {
            false
        }
    }

    internal fun dispatchCallback(
        callback: Handler.Callback,
        what: Int,
        responseCode: Int,
        requestId: Long,
        jsonPayload: String,
    ) {
        val body = if (what == MSG_TRANSACTION_UPDATE) jsonPayload else "$requestId\n$jsonPayload"
        val msg = Message.obtain(null, what, responseCode, requestId.toInt(), body)
        try {
            callback.handleMessage(msg)
        } catch (_: Throwable) {
        } finally {
            msg.recycle()
        }
    }
}
