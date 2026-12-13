plugins {
    id("com.android.library") version "8.7.3"
    id("org.jetbrains.kotlin.android") version "2.1.0"
}

android {
    namespace = "dev.raviaui.billing"
    compileSdk = 35

    defaultConfig {
        minSdk = 28
        consumerProguardFiles("consumer-rules.pro")
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = "17"
    }
}

dependencies {
    // Pure callback Google Play Billing v7 API (zero kotlinx.coroutines, zero AndroidX UI).
    // Consumer apps enabling live Play Billing provide the runtime AAR via NuGet (Xamarin.Android.Google.BillingClient).
    compileOnly("com.android.billingclient:billing:7.1.1")
}
