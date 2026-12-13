# Ravia.PushNotifications.Android calls these @JvmStatic entry points through JNI (names pinned by AndroidPushJni.cs).
-keep class dev.raviaui.push.RaviaPushFacade { public static *; }
-keep class dev.raviaui.push.RaviaFirebaseMessagingService { *; }
-dontwarn com.google.firebase.**
-dontwarn com.google.android.gms.**
