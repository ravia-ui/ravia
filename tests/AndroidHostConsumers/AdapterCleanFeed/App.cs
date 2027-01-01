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

namespace AdapterCleanFeed;

public static class App
{
    public static void Configure(RaviaAppBuilder builder)
    {
        builder.UseAndroidHostBridge();
#if ADAPTER_AUDIO
        builder.UseAndroidAudio();
#elif ADAPTER_BILLING
        builder.UseAndroidBilling();
#elif ADAPTER_CAMERA
        builder.UseAndroidCamera();
#elif ADAPTER_PUSHNOTIFICATIONS
        builder.UseAndroidPushNotifications();
#elif ADAPTER_WEBVIEW
        builder.UseAndroidWebView();
#endif
        builder.UseRoot<Page>();
    }
}

internal sealed class Page : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Clean feed adapter"u8);
}
