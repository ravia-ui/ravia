# Ravia.Camera.Android calls these @JvmStatic entry points through JNI (names pinned by AndroidCameraJni.cs).
-keep class dev.raviaui.camera.RaviaCameraFacade { public static *; }
-keep class dev.raviaui.camera.RaviaCameraCapture { public static *; }
-keep class dev.raviaui.camera.RaviaCameraDevices { public static *; }
