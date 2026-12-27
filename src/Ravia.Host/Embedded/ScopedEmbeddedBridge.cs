using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Per-view <see cref="IRaviaBridge"/> layer over a caller-supplied <see cref="RaviaViewOptions.SharedBridge"/>.
/// Per-view registrations (<see cref="IAppearanceService"/>, <see cref="IExternalTextureHost"/>,
/// configurators, and plugins) live strictly in <c>_local</c> (created via
/// <see cref="RaviaBridgeServices.CreateScoped(IRaviaBridge)"/>) so caller's shared bridge is never mutated
/// or disposed by embedded view construction, rollback, or disposal, while reads transparently fall back
/// to the shared bridge's overrides, registered services, and built-in capability properties.
/// </summary>
internal sealed class ScopedEmbeddedBridge : IRaviaBridge, IRaviaBridgeOverrideProvider, IServiceProvider, IDisposable
{
    private readonly RaviaBridgeServices _local;

    internal ScopedEmbeddedBridge(IRaviaBridge shared, RaviaBridgeServices local)
    {
        ArgumentNullException.ThrowIfNull(shared);
        ArgumentNullException.ThrowIfNull(local);
        _local = local;
    }

    public IClipboard Clipboard => _local.Clipboard;
    public IFileDialog FileDialog => _local.FileDialog;
    public ISecureStore SecureStore => _local.SecureStore;
    public IShare Share => _local.Share;
    public INotifications Notifications => _local.Notifications;
    public IMenuBar MenuBar => _local.MenuBar;
    public ITrayIcon TrayIcon => _local.TrayIcon;
    public IHaptics Haptics => _local.Haptics;
    public IAppDirectories AppDirectories => _local.AppDirectories;
    public IWebAuthenticator WebAuthenticator => _local.WebAuthenticator;
    public IDeepLinkService DeepLinks => _local.DeepLinks;
    public IMediaPicker MediaPicker => _local.MediaPicker;
    public IPrintService Print => _local.Print;
    public ILauncher Launcher => _local.Launcher;
    public IPreferences Preferences => _local.Preferences;
    public IConnectivity Connectivity => _local.Connectivity;
    public IAppInfo AppInfo => _local.AppInfo;
    public IDeviceInfo DeviceInfo => _local.DeviceInfo;
    public IPermissions Permissions => _local.Permissions;
    public IGeolocation Geolocation => _local.Geolocation;
    public ISensors Sensors => _local.Sensors;
    public IWakelock Wakelock => _local.Wakelock;
    public IBiometrics Biometrics => _local.Biometrics;
    public IWindowManager Windows => _local.Windows;
    public IAccessibilityAnnouncer AccessibilityAnnouncer => _local.AccessibilityAnnouncer;
    public IRestorationState Restoration => _local.Restoration;
    public IBackgroundTasks BackgroundTasks => _local.BackgroundTasks;
    public IRaviaCrashReporter CrashReporter => _local.CrashReporter;

    public bool TryGetOverride(Type serviceType, [MaybeNullWhen(false)] out object value) =>
        _local.TryGetOverride(serviceType, out value);

    public bool TryGetService<TService>([MaybeNullWhen(false)] out TService service)
        where TService : class =>
        _local.TryGetService(out service);

    public TService? GetService<TService>()
        where TService : class =>
        _local.GetService<TService>();

    public TService GetRequiredService<TService>()
        where TService : class =>
        _local.GetRequiredService<TService>();

    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(IRaviaBridge))
        {
            return this;
        }

        if (serviceType == typeof(IAppearanceService))
        {
            return _local.TryGetService<IAppearanceService>(out IAppearanceService? appearance) ? appearance : null;
        }

        if (serviceType == typeof(IExternalTextureHost))
        {
            return _local.TryGetService<IExternalTextureHost>(out IExternalTextureHost? externalTextures) ? externalTextures : null;
        }

        return _local.GetService(serviceType);
    }

    public void Dispose()
    {
        // Dispose ONLY the per-view local registrations; never dispose caller's SharedBridge.
        _local.Dispose();
    }
}
