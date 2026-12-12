namespace Ravia.Bridge.MauiEssentials;

/// <summary>
/// Zero-reflection factory creating a lazy <see cref="IRaviaBridge"/> backed by standalone
/// <c>&lt;UseMauiEssentials&gt;true&lt;/UseMauiEssentials&gt;</c> plus thin native iOS/Android
/// haptics and notifications adapters (strictly zero <c>Microsoft.Maui.Controls</c>).
/// </summary>
public static class MauiEssentialsBridge
{
#if ANDROID
    private static WeakReference<global::Android.App.Activity>? s_initializedActivity;
#endif

    /// <summary>
    /// Creates the default lazy mobile <see cref="IRaviaBridge"/> container for bare <c>net11.0-ios</c>
    /// and <c>net11.0-android</c> hosts.
    /// </summary>
    public static IRaviaBridge CreateDefault(IBridgeHostContext hostContext)
    {
        ArgumentNullException.ThrowIfNull(hostContext);
        var services = new RaviaBridgeServices();
        ConfigureDefaults(services, hostContext);
        return services;
    }

    /// <summary>
    /// Registers strictly lazy standalone <c>Microsoft.Maui.Essentials</c> defaults onto
    /// <paramref name="services"/> without clobbering any explicit <c>ReplaceBridgeService&lt;T&gt;</c> overrides.
    /// </summary>
    public static void ConfigureDefaults(RaviaBridgeServices services, IBridgeHostContext hostContext)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(hostContext);

        services.RegisterOrUpdateDefault<IClipboard>(static () => new MauiEssentialsClipboard());
        services.RegisterOrUpdateDefault<IFileDialog>(static () => new MauiEssentialsFileDialog());
        services.RegisterOrUpdateDefault<ISecureStore>(static () => new MauiEssentialsSecureStore());
        services.RegisterOrUpdateDefault<IShare>(static () => new MauiEssentialsShare());
        services.RegisterOrUpdateDefault<INotifications>(() => new MobilePlatformNotifications(hostContext));
        services.RegisterOrUpdateDefault<IHaptics>(() => new MauiEssentialsHaptics(hostContext));
        services.RegisterOrUpdateDefault<IAppDirectories>(static () => new MauiEssentialsAppDirectories());
        services.RegisterOrUpdateDefault<IWebAuthenticator>(static () => new MauiEssentialsWebAuthenticator());
        services.RegisterOrUpdateDefault<IMediaPicker>(static () => new MauiEssentialsMediaPicker());
        if (hostContext.TryGetHostExtension<IDeepLinkHostSource>(out IDeepLinkHostSource? deepLinkSource))
        {
            services.RegisterOrUpdateDefault<IDeepLinkService>(() => new HostDeepLinkService(hostContext, deepLinkSource));
        }

        services.RegisterOrUpdateDefault<ILauncher>(static () => new MauiEssentialsLauncher());
        services.RegisterOrUpdateDefault<IPreferences>(static () => new MauiEssentialsPreferences());
        services.RegisterOrUpdateDefault<IConnectivity>(static () => new MauiEssentialsConnectivity());
        services.RegisterOrUpdateDefault<IAppInfo>(static () => new MauiEssentialsAppInfo());
        services.RegisterOrUpdateDefault<IDeviceInfo>(static () => new MauiEssentialsDeviceInfo());
        services.RegisterOrUpdateDefault<IPermissions>(static () => new MauiEssentialsPermissions());
        services.RegisterOrUpdateDefault<IGeolocation>(static () => new MauiEssentialsGeolocation());
        services.RegisterOrUpdateDefault<ISensors>(static () => new MauiEssentialsSensors());
        services.RegisterOrUpdateDefault<IWakelock>(() => new MauiEssentialsWakelock(hostContext));
        services.RegisterOrUpdateDefault<IBiometrics>(() => CreatePlatformBiometrics(hostContext));
    }

    internal static IBiometrics CreatePlatformBiometrics(IBridgeHostContext hostContext)
    {
#if IOS
        return new Ravia.Host.IosBiometrics(hostContext);
#elif ANDROID
        return new AndroidBiometrics(
            hostContext,
            static () => Microsoft.Maui.ApplicationModel.Platform.CurrentActivity);
#else
        _ = hostContext;
        return UnsupportedBiometrics.Instance;
#endif
    }
#if ANDROID

    /// <summary>
    /// Idempotently initializes standalone <c>Microsoft.Maui.Essentials</c> platform state for a bare Android
    /// <see cref="global::Android.App.Activity"/> (called automatically by <c>UseMauiEssentialsBridge()</c>
    /// or manually from legacy <c>Activity.OnCreate</c> overrides).
    /// </summary>
    public static void Init(global::Android.App.Activity activity, global::Android.OS.Bundle? savedInstanceState)
    {
        ArgumentNullException.ThrowIfNull(activity);
        if (s_initializedActivity is not null &&
            s_initializedActivity.TryGetTarget(out global::Android.App.Activity? previous) &&
            ReferenceEquals(previous, activity))
        {
            return;
        }

        Microsoft.Maui.ApplicationModel.Platform.Init(activity, savedInstanceState);
        s_initializedActivity = new WeakReference<global::Android.App.Activity>(activity);
    }

    /// <summary>Forwards Android runtime permission results into standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static void OnRequestPermissionsResult(
        int requestCode,
        string[] permissions,
        global::Android.Content.PM.Permission[] grantResults) =>
        Microsoft.Maui.ApplicationModel.Platform.OnRequestPermissionsResult(requestCode, permissions, grantResults);
#endif
}
