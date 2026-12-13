package dev.raviaui.push

import android.content.Context
import android.content.Intent
import android.os.Handler
import android.os.Message
import org.json.JSONObject

/**
 * Bare-Activity JNI entry point for Android Firebase Cloud Messaging (FCM).
 * Deliberately references ZERO `com.google.firebase.*` or `com.google.android.gms.*` types in its
 * signatures or body so `JNIEnv.FindClass` succeeds cleanly even when Firebase is not bundled.
 */
object RaviaPushFacade {
    const val MSG_TOKEN_RESULT = 1
    const val MSG_OP_RESULT = 2
    const val MSG_TOKEN_REFRESHED = 3
    const val MSG_MESSAGE_RECEIVED = 4

    private const val MAX_BUFFERED_MESSAGES = 8
    private const val MAX_CONSUMED_INTENT_IDS = 64

    private val lock = Any()
    private var activeCallback: Handler.Callback? = null
    private var bufferedToken: String? = null
    private val bufferedMessages = ArrayDeque<String>(MAX_BUFFERED_MESSAGES)
    private val consumedIntentIds = LinkedHashSet<String>()
    private val consumedIntentOrder = ArrayDeque<String>(MAX_CONSUMED_INTENT_IDS)

    private fun isFcmSdkPresent(): Boolean = try {
        Class.forName("com.google.firebase.FirebaseApp")
        Class.forName("com.google.firebase.messaging.FirebaseMessaging")
        true
    } catch (_: Throwable) {
        false
    }

    @JvmStatic
    fun isFirebaseConfigured(context: Context): Boolean {
        if (!isFcmSdkPresent()) {
            return false
        }

        return try {
            RaviaFcmClient.isConfigured(context.applicationContext)
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun attachCallback(callback: Handler.Callback?) {
        var tokenToFlush: String? = null
        var messagesToFlush: List<String> = emptyList()
        synchronized(lock) {
            activeCallback = callback
            if (callback != null) {
                tokenToFlush = bufferedToken
                bufferedToken = null
                if (bufferedMessages.isNotEmpty()) {
                    messagesToFlush = ArrayList(bufferedMessages)
                    bufferedMessages.clear()
                }
            }
        }

        if (callback != null) {
            tokenToFlush?.let { tok ->
                dispatchIfAttached(callback, MSG_TOKEN_REFRESHED, 1, 0L, tok)
            }
            for (json in messagesToFlush) {
                dispatchIfAttached(callback, MSG_MESSAGE_RECEIVED, 1, 0L, json)
            }
        }
    }

    @JvmStatic
    fun getToken(context: Context, requestId: Long, callback: Handler.Callback): Boolean {
        if (!isFirebaseConfigured(context)) {
            return false
        }

        return try {
            RaviaFcmClient.getToken(requestId, callback)
            true
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun deleteToken(context: Context, requestId: Long, callback: Handler.Callback): Boolean {
        if (!isFirebaseConfigured(context)) {
            return false
        }

        return try {
            RaviaFcmClient.deleteToken(requestId, callback)
            true
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun subscribeToTopic(topic: String, requestId: Long, callback: Handler.Callback): Boolean {
        if (!isFcmSdkPresent()) {
            return false
        }

        return try {
            RaviaFcmClient.subscribeToTopic(topic, requestId, callback)
            true
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun unsubscribeFromTopic(topic: String, requestId: Long, callback: Handler.Callback): Boolean {
        if (!isFcmSdkPresent()) {
            return false
        }

        return try {
            RaviaFcmClient.unsubscribeFromTopic(topic, requestId, callback)
            true
        } catch (_: Throwable) {
            false
        }
    }

    @JvmStatic
    fun extractLaunchPayloadJson(intent: Intent?): String? {
        val extras = intent?.extras ?: return null
        val messageId = extras.getString("google.message_id")
            ?: extras.getString("gcm.message_id")
            ?: extras.getString("ravia_push_message_id")
            ?: return null

        if (messageId.isEmpty()) {
            return null
        }

        synchronized(lock) {
            if (!consumedIntentIds.add(messageId)) {
                return null
            }
            consumedIntentOrder.addLast(messageId)
            while (consumedIntentOrder.size > MAX_CONSUMED_INTENT_IDS) {
                val oldest = consumedIntentOrder.removeFirst()
                consumedIntentIds.remove(oldest)
            }
        }

        val root = JSONObject()
        root.put("messageId", messageId)
        val dataObj = JSONObject()
        for (key in extras.keySet()) {
            @Suppress("DEPRECATION")
            val rawValue = extras.get(key) ?: continue
            val valueStr = rawValue.toString()
            when (key) {
                "title", "gcm.notification.title" -> if (!root.has("title")) root.put("title", valueStr)
                "body", "gcm.notification.body" -> if (!root.has("body")) root.put("body", valueStr)
                else -> dataObj.put(key, valueStr)
            }
        }
        root.put("data", dataObj)
        return root.toString()
    }

    internal fun onBackgroundToken(token: String) {
        if (token.isEmpty()) return
        synchronized(lock) {
            val cb = activeCallback
            if (cb == null) {
                bufferedToken = token
                return
            }
            dispatchMessage(cb, MSG_TOKEN_REFRESHED, 1, 0L, token)
        }
    }

    internal fun onBackgroundMessage(payloadJson: String) {
        if (payloadJson.isEmpty()) return
        synchronized(lock) {
            val cb = activeCallback
            if (cb == null) {
                while (bufferedMessages.size >= MAX_BUFFERED_MESSAGES) {
                    bufferedMessages.removeFirst()
                }
                bufferedMessages.addLast(payloadJson)
                return
            }
            dispatchMessage(cb, MSG_MESSAGE_RECEIVED, 1, 0L, payloadJson)
        }
    }

    internal fun dispatchIfAttached(
        callback: Handler.Callback,
        what: Int,
        okFlag: Int,
        requestId: Long,
        payload: String,
    ) {
        synchronized(lock) {
            if (activeCallback !== callback) {
                return
            }
            dispatchMessage(callback, what, okFlag, requestId, payload)
        }
    }

    internal fun dispatchMessage(
        callback: Handler.Callback,
        what: Int,
        okFlag: Int,
        requestId: Long,
        payload: String,
    ) {
        val body = if (what == MSG_TOKEN_RESULT || what == MSG_OP_RESULT) {
            "$requestId\n$payload"
        } else {
            payload
        }
        val msg = Message.obtain(null, what, okFlag, requestId.toInt(), body)
        try {
            callback.handleMessage(msg)
        } catch (_: Throwable) {
        } finally {
            msg.recycle()
        }
    }
}
