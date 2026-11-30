namespace Ravia.Bridge.MauiEssentials;

/// <summary>
/// Zero-reflection factory creating a lazy <see cref="IRaviaBridge"/> backed by standalone
/// <c>&lt;UseMauiEssentials&gt;true&lt;/UseMauiEssentials&gt;</c> plus thin native iOS/Android
/// haptics and notifications adapters (strictly zero <c>Microsoft.Maui.Controls</c>).
/// </summary>
public static class MauiEssentialsBridge
{
    /// <summary>
    /// Creates the default lazy mobile <see cref="IRaviaBridge"/> container for bare <c>net11.0-ios</c>
    /// and <c>net11.0-android</c> hosts.
    /// </summary>
    public static IRaviaBridge CreateDefault(IBridgeHostContext hostContext)
    {
        ArgumentNullException.ThrowIfNull(hostContext);
        return new RaviaBridgeServices(
            clipboardFactory: static () => new MauiEssentialsClipboard(),
            fileDialogFactory: static () => new MauiEssentialsFileDialog(),
            secureStoreFactory: static () => new MauiEssentialsSecureStore(),
            shareFactory: static () => new MauiEssentialsShare(),
            notificationsFactory: static () => new MobilePlatformNotifications(),
            hapticsFactory: () => new MauiEssentialsHaptics(hostContext));
    }
#if ANDROID

    /// <summary>
    /// Initializes standalone <c>Microsoft.Maui.Essentials</c> platform state for a bare Android
    /// <see cref="global::Android.App.Activity"/> (call from <c>Activity.OnCreate</c>).
    /// </summary>
    public static void Init(global::Android.App.Activity activity, global::Android.OS.Bundle? savedInstanceState)
    {
        ArgumentNullException.ThrowIfNull(activity);
        Microsoft.Maui.ApplicationModel.Platform.Init(activity, savedInstanceState);
    }

    /// <summary>Forwards Android runtime permission results into standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        global::Android.Content.PM.Permission[] grantResults) =>
        Microsoft.Maui.ApplicationModel.Platform.OnRequestPermissionsResult(requestCode, permissions, grantResults);
#endif
}
