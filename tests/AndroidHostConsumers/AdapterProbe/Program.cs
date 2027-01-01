using System;
using System.Runtime.Versioning;
using Ravia;
using Ravia.Host.Android;
#if ADAPTER_AUDIO
using Ravia.Audio.Android;
#elif ADAPTER_BILLING
using Ravia.Billing.Android;
#elif ADAPTER_CAMERA
using Ravia.Camera.Android;
#elif ADAPTER_PUSHNOTIFICATIONS
using Ravia.PushNotifications.Android;
#elif ADAPTER_WEBVIEW
using Ravia.WebView.Android;
#endif

internal static class Program
{
    // Exercises managed adapter plugin registration and type/namespace identity on desktop CLR
    // without touching Mono.Android runtime types. Full Android API surface is checked by ApiCompat.
    [SupportedOSPlatform("android28.0")]
    private static void Main()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create();

#if ADAPTER_AUDIO
        builder.UseAndroidAudio(static opts => opts.MaxPolyphony = 12);
        RaviaAppConfiguration config = builder.BuildConfiguration();
        Require(config.Plugins.Count == 1 && config.Plugins[0] is AndroidAudioPlugin, "Unexpected Audio plugin registration.");
        Require(typeof(AndroidAudioOptions).FullName == "Ravia.Audio.Android.AndroidAudioOptions", "Unexpected Audio options type.");
        Require(typeof(AndroidAudioPluginExtensions).Namespace == "Ravia.Audio.Android", "Unexpected Audio extensions namespace.");
        Console.WriteLine("Precompiled Audio adapter consumer passed.");
#elif ADAPTER_BILLING
        builder.UseAndroidBilling();
        RaviaAppConfiguration config = builder.BuildConfiguration();
        Require(config.Plugins.Count == 1 && config.Plugins[0].GetType().Namespace == "Ravia.Billing.Android", "Unexpected Billing plugin registration.");
        Require(typeof(AndroidBillingPluginExtensions).Namespace == "Ravia.Billing.Android", "Unexpected Billing extensions namespace.");
        Console.WriteLine("Precompiled Billing adapter consumer passed.");
#elif ADAPTER_CAMERA
        builder.UseAndroidCamera();
        RaviaAppConfiguration config = builder.BuildConfiguration();
        Require(config.Plugins.Count == 1 && config.Plugins[0] is AndroidCameraPlugin, "Unexpected Camera plugin registration.");
        Require(typeof(AndroidCameraPluginExtensions).Namespace == "Ravia.Camera.Android", "Unexpected Camera extensions namespace.");
        Console.WriteLine("Precompiled Camera adapter consumer passed.");
#elif ADAPTER_PUSHNOTIFICATIONS
        builder.UseAndroidPushNotifications();
        RaviaAppConfiguration config = builder.BuildConfiguration();
        Require(config.Plugins.Count == 1 && config.Plugins[0].GetType().Namespace == "Ravia.PushNotifications.Android", "Unexpected PushNotifications plugin registration.");
        Require(typeof(AndroidPushPluginExtensions).Namespace == "Ravia.PushNotifications.Android", "Unexpected PushNotifications extensions namespace.");
        Console.WriteLine("Precompiled PushNotifications adapter consumer passed.");
#elif ADAPTER_WEBVIEW
        builder.UseAndroidWebView();
        RaviaAppConfiguration config = builder.BuildConfiguration();
        Require(config.Plugins.Count == 1 && config.Plugins[0] is AndroidWebViewPlugin, "Unexpected WebView plugin registration.");
        Require(typeof(AndroidWebViewPluginExtensions).Namespace == "Ravia.WebView.Android", "Unexpected WebView extensions namespace.");
        Console.WriteLine("Precompiled WebView adapter consumer passed.");
#else
#error Define one of ADAPTER_AUDIO, ADAPTER_BILLING, ADAPTER_CAMERA, ADAPTER_PUSHNOTIFICATIONS, or ADAPTER_WEBVIEW.
#endif

        Require(typeof(IAndroidHostHooks).Namespace == "Ravia.Host.Android", "IAndroidHostHooks namespace changed.");
        Require(Enum.GetName(AndroidNativeViewLifecycleEvent.Resumed) == "Resumed", "Core lifecycle enum changed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
