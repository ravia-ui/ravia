plugins {
    id("com.android.library") version "8.7.3"
    id("org.jetbrains.kotlin.android") version "2.1.0"
}

android {
    namespace = "dev.raviaui.camera"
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
    // Strictly bare-Activity Android SDK Camera2 (zero CameraX / zero AndroidX LifecycleOwner).
    // Optional MLKit barcode scanning is provided at app packaging time via <AndroidMavenLibrary>.
    compileOnly("com.google.mlkit:barcode-scanning:17.3.0")
}
