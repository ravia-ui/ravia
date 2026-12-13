# Ravia.Billing.Android calls these @JvmStatic entry points through JNI (names pinned by AndroidBillingJni.cs).
-keep class dev.raviaui.billing.RaviaBillingFacade { public static *; }
-dontwarn com.android.billingclient.**
