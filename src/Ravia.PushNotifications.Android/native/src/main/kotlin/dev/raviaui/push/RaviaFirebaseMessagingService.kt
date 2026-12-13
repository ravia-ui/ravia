package dev.raviaui.push

import com.google.firebase.messaging.FirebaseMessagingService
import com.google.firebase.messaging.RemoteMessage
import org.json.JSONObject

/**
 * Opt-in FCM service declared in `AndroidManifest.xml` with `android:enabled="@bool/ravia_fcm_service_enabled"`
 * (default `false` so apps without Firebase never instantiate it).
 */
class RaviaFirebaseMessagingService : FirebaseMessagingService() {
    override fun onNewToken(token: String) {
        super.onNewToken(token)
        RaviaPushFacade.onBackgroundToken(token)
    }

    override fun onMessageReceived(message: RemoteMessage) {
        super.onMessageReceived(message)
        val root = JSONObject()
        message.messageId?.let { root.put("messageId", it) }

        val notification = message.notification
        if (notification != null) {
            val notifObj = JSONObject()
            notification.title?.let { notifObj.put("title", it) }
            notification.body?.let { notifObj.put("body", it) }
            notification.sound?.let { notifObj.put("sound", it) }
            root.put("notification", notifObj)
        }

        val dataObj = JSONObject()
        for ((k, v) in message.data) {
            dataObj.put(k, v)
        }
        root.put("data", dataObj)
        root.put("isSilent", notification == null)

        RaviaPushFacade.onBackgroundMessage(root.toString())
    }
}
