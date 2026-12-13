plugins {
    id("com.android.library") version "8.7.3"
    id("org.jetbrains.kotlin.android") version "2.1.0"
}

android {
    namespace = "dev.raviaui.push"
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
    // Pure compileOnly Firebase Cloud Messaging (zero AndroidX UI, zero Microsoft.Maui.Controls).
    // Consumer apps enabling live FCM add Xamarin.Firebase.Messaging + <GoogleServicesJson> + ravia_fcm_service_enabled=true.
    compileOnly("com.google.firebase:firebase-messaging:24.1.0")
}
