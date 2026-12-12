namespace Ravia.Bridge.MauiEssentials;

/// <summary>
/// Per-capability, NativeAOT trim-safe <see cref="RaviaAppBuilder"/> extensions allowing minimal mobile apps
/// to root only the specific standalone <c>Microsoft.Maui.Essentials</c> and native biometric bridges they use
/// (every unreferenced adapter trims to 0 B). On Android, each extension idempotently attaches
/// the <c>MauiEssentialsAndroidLifecyclePlugin</c> once per builder.
/// </summary>
public static class MauiEssentialsBuilderExtensions
{
    /// <summary>Registers only <see cref="ILauncher"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsLauncher(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<ILauncher>(static () => new MauiEssentialsLauncher()));
    }

    /// <summary>Registers only <see cref="IPreferences"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsPreferences(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<IPreferences>(static () => new MauiEssentialsPreferences()));
    }

    /// <summary>Registers only <see cref="IConnectivity"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsConnectivity(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<IConnectivity>(static () => new MauiEssentialsConnectivity()));
    }

    /// <summary>Registers only <see cref="IAppInfo"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsAppInfo(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<IAppInfo>(static () => new MauiEssentialsAppInfo()));
    }

    /// <summary>Registers only <see cref="IDeviceInfo"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsDeviceInfo(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<IDeviceInfo>(static () => new MauiEssentialsDeviceInfo()));
    }

    /// <summary>Registers only <see cref="IPermissions"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsPermissions(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<IPermissions>(static () => new MauiEssentialsPermissions()));
    }

    /// <summary>Registers only <see cref="IGeolocation"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsGeolocation(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<IGeolocation>(static () => new MauiEssentialsGeolocation()));
    }

    /// <summary>Registers only <see cref="ISensors"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsSensors(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, _) =>
            services.RegisterOrUpdateDefault<ISensors>(static () => new MauiEssentialsSensors()));
    }

    /// <summary>Registers only <see cref="IWakelock"/> backed by standalone <c>Microsoft.Maui.Essentials</c>.</summary>
    public static RaviaAppBuilder UseMauiEssentialsWakelock(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
            services.RegisterOrUpdateDefault<IWakelock>(() => new MauiEssentialsWakelock(hostContext)));
    }

    /// <summary>Registers only native <see cref="IBiometrics"/> (iOS <c>LAContext</c> / Android API 28+ framework <c>BiometricPrompt</c>).</summary>
    public static RaviaAppBuilder UseMauiEssentialsBiometrics(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AttachAndroidLifecycleIfNeeded(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
            services.RegisterOrUpdateDefault<IBiometrics>(() => MauiEssentialsBridge.CreatePlatformBiometrics(hostContext)));
    }

    private static void AttachAndroidLifecycleIfNeeded(RaviaAppBuilder builder)
    {
#if ANDROID
        MauiEssentialsAppBuilderExtensions.EnsureAndroidLifecyclePlugin(builder);
#else
        _ = builder;
#endif
    }
}
