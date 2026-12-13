package dev.raviaui.push

import android.content.Context
import android.os.Handler
import com.google.firebase.FirebaseApp
import com.google.firebase.messaging.FirebaseMessaging

/**
 * Isolated Firebase Cloud Messaging helper loaded lazily by [RaviaPushFacade] only after
 * `Class.forName` confirms `FirebaseApp` and `FirebaseMessaging` are present on the classpath.
 */
internal object RaviaFcmClient {
    fun isConfigured(context: Context): Boolean = try {
        FirebaseApp.getApps(context).isNotEmpty()
    } catch (_: Throwable) {
        false
    }

    fun getToken(requestId: Long, callback: Handler.Callback) {
        FirebaseMessaging.getInstance().token.addOnCompleteListener { task ->
            if (task.isSuccessful) {
                val token = task.result ?: ""
                RaviaPushFacade.dispatchIfAttached(callback, RaviaPushFacade.MSG_TOKEN_RESULT, 1, requestId, token)
            } else {
                val err = task.exception?.localizedMessage ?: "Failed to retrieve FCM token."
                RaviaPushFacade.dispatchIfAttached(callback, RaviaPushFacade.MSG_TOKEN_RESULT, 0, requestId, err)
            }
        }
    }

    fun deleteToken(requestId: Long, callback: Handler.Callback) {
        FirebaseMessaging.getInstance().deleteToken().addOnCompleteListener { task ->
            val ok = if (task.isSuccessful) 1 else 0
            val err = task.exception?.localizedMessage ?: ""
            RaviaPushFacade.dispatchIfAttached(callback, RaviaPushFacade.MSG_OP_RESULT, ok, requestId, err)
        }
    }

    fun subscribeToTopic(topic: String, requestId: Long, callback: Handler.Callback) {
        FirebaseMessaging.getInstance().subscribeToTopic(topic).addOnCompleteListener { task ->
            val ok = if (task.isSuccessful) 1 else 0
            val err = task.exception?.localizedMessage ?: ""
            RaviaPushFacade.dispatchIfAttached(callback, RaviaPushFacade.MSG_OP_RESULT, ok, requestId, err)
        }
    }

    fun unsubscribeFromTopic(topic: String, requestId: Long, callback: Handler.Callback) {
        FirebaseMessaging.getInstance().unsubscribeFromTopic(topic).addOnCompleteListener { task ->
            val ok = if (task.isSuccessful) 1 else 0
            val err = task.exception?.localizedMessage ?: ""
            RaviaPushFacade.dispatchIfAttached(callback, RaviaPushFacade.MSG_OP_RESULT, ok, requestId, err)
        }
    }
}
