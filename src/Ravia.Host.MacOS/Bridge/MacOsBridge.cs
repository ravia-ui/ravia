using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Host.MacOS;
using Ravia.Host.MacOS.Bridge;

namespace Ravia.Host;

/// <summary>
/// Configuration options for <see cref="MacOsBridge.Create(IBridgeHostContext, MacOsBridgeOptions)"/>.
/// </summary>
/// <param name="SecureStoreServiceName">
/// Optional default macOS Keychain <c>kSecAttrService</c> fallback when callers pass an empty service name
/// or when running unbundled (defaults to <c>CFBundleIdentifier</c> or process name).
/// </param>
public readonly record struct MacOsBridgeOptions(string? SecureStoreServiceName = null);

/// <summary>
/// Opt-in factory creating NativeAOT-safe macOS Cocoa <see cref="IRaviaBridge"/> implementations
/// with strictly lazy optional framework loading (<c>Security</c>, <c>UserNotifications</c>,
/// <c>UniformTypeIdentifiers</c>, <c>AuthenticationServices</c>, <c>PDFKit</c>, <c>NSStatusItem</c>)
/// so unused capabilities add zero RAM overhead.
/// </summary>
public static class MacOsBridge
{
    /// <summary>
    /// Creates a lazy macOS <see cref="IRaviaBridge"/> configured with default options,
    /// suitable for passing directly to <see cref="WindowOptions.BridgeFactory"/>.
    /// </summary>
    public static IRaviaBridge CreateDefault(IBridgeHostContext context) =>
        Create(context, default);

    /// <summary>
    /// Creates a lazy macOS <see cref="IRaviaBridge"/> configured with explicit <paramref name="options"/>.
    /// Returns a lightweight clipboard-only bridge when called on non-macOS platforms.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public static IRaviaBridge Create(IBridgeHostContext context, MacOsBridgeOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        var services = new RaviaBridgeServices();
        ConfigureDefaults(services, context, options);
        return services;
    }

    /// <summary>
    /// Registers strictly lazy macOS bridge defaults onto <paramref name="services"/> without
    /// clobbering any explicit <c>ReplaceBridgeService&lt;T&gt;</c> overrides.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public static void ConfigureDefaults(
        RaviaBridgeServices services,
        IBridgeHostContext context,
        MacOsBridgeOptions options = default,
        RestorationOptions? restorationOptions = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(context);

        if (!OperatingSystem.IsMacOS())
        {
            services.RegisterOrUpdateDefault<IClipboard>(static () => new InMemoryClipboard());
            return;
        }

        services.RegisterOrUpdateDefault<IClipboard>(static () => new MacOsClipboard());
        services.RegisterOrUpdateDefault<IFileDialog>(() => new MacOsFileDialog(context));
        services.RegisterOrUpdateDefault<ISecureStore>(() => new MacOsSecureStore(options.SecureStoreServiceName));
        services.RegisterOrUpdateDefault<IShare>(() => new MacOsShare(context));
        services.RegisterOrUpdateDefault<INotifications>(static () => new MacOsNotifications());
        services.RegisterOrUpdateDefault<IHaptics>(() => new MacOsHaptics(context));
        services.RegisterOrUpdateDefault<IMenuBar>(() => new MacOsMenuBar(context));
        services.RegisterOrUpdateDefault<ITrayIcon>(() => new MacOsTrayIcon(context));
        services.RegisterOrUpdateDefault<IAppDirectories>(() => new MacOsAppDirectories(context));
        services.RegisterOrUpdateDefault<IWebAuthenticator>(() => new MacOsWebAuthenticator(context));
        services.RegisterOrUpdateDefault<IMediaPicker>(() => new MacOsMediaPicker(context));
        services.RegisterOrUpdateDefault<IPrintService>(() => new MacOsPrintService(context));
        services.RegisterOrUpdateDefault<ILauncher>(() => new MacOsLauncher(context));
        services.RegisterOrUpdateDefault<IPreferences>(static () => new MacOsPreferences());
        services.RegisterOrUpdateDefault<IConnectivity>(static () => new MacOsConnectivity());
        services.RegisterOrUpdateDefault<IAppInfo>(() => new MacOsAppInfo(context));
        services.RegisterOrUpdateDefault<IDeviceInfo>(static () => new MacOsDeviceInfo());
        services.RegisterOrUpdateDefault<IPermissions>(() => new MacOsPermissions(context));
        services.RegisterOrUpdateDefault<IGeolocation>(() => new MacOsGeolocation(context));
        services.RegisterOrUpdateDefault<ISensors>(static () => new MacOsSensors());
        services.RegisterOrUpdateDefault<IWakelock>(static () => new MacOsWakelock());
        services.RegisterOrUpdateDefault<IBiometrics>(() => new MacOsBiometrics(context));
        services.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new MacOsAccessibilityAnnouncer(context));
        services.RegisterOrUpdateDefault<IBackgroundTasks>(static () => MacOsBackgroundTasks.Instance, ownsLifetime: false);
        services.RegisterOrUpdateDefault<IRestorationState>(() =>
        {
            if (context.TryGetHostExtension<IRestorationHostSource>(out IRestorationHostSource? hostSource))
            {
                RestorationOptions effective = (restorationOptions ?? hostSource.Options).Normalize();
                return new HostRestorationState(hostSource, effective);
            }

            RestorationOptions fallbackOptions = (restorationOptions ?? default(RestorationOptions)).Normalize();
            return new HostRestorationState(
                new MacOsRestorationHostSource(context.ApplicationTitle, fallbackOptions),
                fallbackOptions);
        });
        if (context.TryGetHostExtension<IDeepLinkHostSource>(out IDeepLinkHostSource? deepLinkSource))
        {
            services.RegisterOrUpdateDefault<IDeepLinkService>(() => new HostDeepLinkService(context, deepLinkSource));
        }
    }
}
