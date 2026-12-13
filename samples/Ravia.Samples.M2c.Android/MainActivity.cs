using Android.Content.PM;
using Ravia.Audio.Android;
using Ravia.Billing.Android;
using Ravia.Bridge;
using Ravia.Bridge.MauiEssentials;
using Ravia.Camera.Android;
using Ravia.Host;
using Ravia.Host.Android;
using Ravia.PushNotifications.Android;
using Ravia.Samples.M2c.Shared;
using Ravia.WebView.Android;

namespace Ravia.Samples.M2c.Android;

/// <summary>Bare net11.0-android activity booting the shared M2c showcase.</summary>
[Activity(
    Label = "Ravia M2c",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation |
                           ConfigChanges.ScreenSize |
                           ConfigChanges.KeyboardHidden |
                           ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize |
                           ConfigChanges.Density)]
public sealed class MainActivity : AndroidRaviaActivity
{
    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        MauiEssentialsBridge.Init(this, savedInstanceState);
        base.OnCreate(savedInstanceState);
    }

    /// <inheritdoc />
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        MauiEssentialsBridge.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<App>(new App());

    /// <inheritdoc />
    protected override Func<IBridgeHostContext, IRaviaBridge> BridgeFactory => static context =>
    {
        IRaviaBridge bridge = MauiEssentialsBridge.CreateDefault(context);
        if (bridge is RaviaBridgeServices services)
        {
            _ = services.RegisterAndroidWebView(context);
            _ = services.RegisterAndroidCamera(context);
            _ = services.RegisterAndroidAudio(context);
            _ = services.RegisterAndroidBilling(context);
            _ = services.RegisterAndroidPushNotifications(context);
        }

        return bridge;
    };
}
