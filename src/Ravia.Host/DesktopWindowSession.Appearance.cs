using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Public host extensions exposing a desktop window's per-window <see cref="IWindowAppearanceHandle"/>
/// without expanding <c>Ravia.Bridge.IRaviaWindow</c> (<c>M16d.1</c> / <c>D9a</c>).
/// </summary>
public static class RaviaWindowAppearanceExtensions
{
    /// <summary>
    /// Attempts to retrieve the live per-window <see cref="IWindowAppearanceHandle"/> bound to
    /// <paramref name="window"/> (0 B GC).
    /// </summary>
    public static bool TryGetAppearance(
        this IRaviaWindow window,
        [NotNullWhen(true)] out IWindowAppearanceHandle? appearance)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window is DesktopWindowSession { AppearanceHandle: { } sessionHandle })
        {
            appearance = sessionHandle;
            return true;
        }

        if (window.HostContext is not null &&
            window.HostContext.TryGetHostExtension<IWindowAppearanceHandle>(out IWindowAppearanceHandle? extHandle))
        {
            appearance = extHandle;
            return true;
        }

        appearance = null;
        return false;
    }
}

/// <summary>
/// Per-window <see cref="IRaviaBridge"/> decorator scoping <see cref="IAppearanceService"/> and
/// <see cref="IWindowAppearanceHandle"/> to a single window while explicitly forwarding all 28
/// <see cref="IRaviaBridge"/> capability properties and preserving <see cref="IRaviaBridgeOverrideProvider"/>
/// precedence (<c>ReplaceBridgeService&lt;T&gt;</c> always wins). Never disposes the shared bridge.
/// </summary>
internal sealed class WindowScopedBridge : IRaviaBridge, IRaviaBridgeOverrideProvider, IServiceProvider
{
    private readonly IRaviaBridge _shared;
    private readonly IWindowAppearanceHandle _windowAppearance;

    internal WindowScopedBridge(IRaviaBridge shared, IWindowAppearanceHandle windowAppearance)
    {
        _shared = shared;
        _windowAppearance = windowAppearance;
    }

    public IClipboard Clipboard => _shared.Clipboard;
    public IFileDialog FileDialog => _shared.FileDialog;
    public ISecureStore SecureStore => _shared.SecureStore;
    public IShare Share => _shared.Share;
    public INotifications Notifications => _shared.Notifications;
    public IMenuBar MenuBar => _shared.MenuBar;
    public ITrayIcon TrayIcon => _shared.TrayIcon;
    public IHaptics Haptics => _shared.Haptics;
    public IAppDirectories AppDirectories => _shared.AppDirectories;
    public IWebAuthenticator WebAuthenticator => _shared.WebAuthenticator;
    public IDeepLinkService DeepLinks => _shared.DeepLinks;
    public IMediaPicker MediaPicker => _shared.MediaPicker;
    public IPrintService Print => _shared.Print;
    public ILauncher Launcher => _shared.Launcher;
    public IPreferences Preferences => _shared.Preferences;
    public IConnectivity Connectivity => _shared.Connectivity;
    public IAppInfo AppInfo => _shared.AppInfo;
    public IDeviceInfo DeviceInfo => _shared.DeviceInfo;
    public IPermissions Permissions => _shared.Permissions;
    public IGeolocation Geolocation => _shared.Geolocation;
    public ISensors Sensors => _shared.Sensors;
    public IWakelock Wakelock => _shared.Wakelock;
    public IBiometrics Biometrics => _shared.Biometrics;
    public IWindowManager Windows => _shared.Windows;
    public IAccessibilityAnnouncer AccessibilityAnnouncer => _shared.AccessibilityAnnouncer;
    public IRestorationState Restoration => _shared.Restoration;
    public IBackgroundTasks BackgroundTasks => _shared.BackgroundTasks;
    public IRaviaCrashReporter CrashReporter => _shared.CrashReporter;

    public bool TryGetOverride(Type serviceType, [MaybeNullWhen(false)] out object value)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (_shared is IRaviaBridgeOverrideProvider overrideProvider)
        {
            return overrideProvider.TryGetOverride(serviceType, out value);
        }

        value = null;
        return false;
    }

    public bool TryGetService<TService>([MaybeNullWhen(false)] out TService service)
        where TService : class
    {
        if (typeof(TService) == typeof(IAppearanceService) || typeof(TService) == typeof(IWindowAppearanceHandle))
        {
            if (TryGetOverride(typeof(TService), out object? overridden) && overridden is TService typedOverride)
            {
                service = typedOverride;
                return true;
            }

            if (_windowAppearance is TService typedWindow)
            {
                service = typedWindow;
                return true;
            }
        }

        return _shared.TryGetService(out service);
    }

    public TService? GetService<TService>()
        where TService : class =>
        TryGetService<TService>(out TService? service) ? service : null;

    public TService GetRequiredService<TService>()
        where TService : class =>
        TryGetService<TService>(out TService? service)
            ? service
            : throw new InvalidOperationException($"Bridge service '{typeof(TService).FullName}' is not registered.");

    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(IRaviaBridge))
        {
            return this;
        }

        if (serviceType == typeof(IAppearanceService) || serviceType == typeof(IWindowAppearanceHandle))
        {
            if (TryGetOverride(serviceType, out object? overridden))
            {
                return overridden;
            }

            return _windowAppearance;
        }

        return _shared is IServiceProvider sp ? sp.GetService(serviceType) : null;
    }
}

/// <summary>
/// Shared single-window appearance wiring helper used by smoke-check runners so
/// <see cref="RaviaAppBuilder.UseAppearance"/> works consistently across interactive and
/// <c>--smoke-check</c> sessions without leaking handles (<c>M16d.1</c> / <c>D9a</c>).
/// </summary>
internal sealed class AppearanceHostWiring : IDisposable
{
    private readonly HostAppearanceCoordinator _coordinator;
    private readonly WindowAppearanceHandle _handle;
    private readonly IRaviaScene _scene;
    private readonly bool _applyInitialPalette;
    private bool _disposed;

    private AppearanceHostWiring(
        HostAppearanceCoordinator coordinator,
        WindowAppearanceHandle handle,
        IRaviaScene scene,
        bool applyInitialPalette)
    {
        _coordinator = coordinator;
        _handle = handle;
        _scene = scene;
        _applyInitialPalette = applyInitialPalette;
    }

    internal HostAppearanceCoordinator Coordinator => _coordinator;
    internal IWindowAppearanceHandle Handle => _handle;

    internal static bool ShouldPreserveSceneInitialPalette(IRaviaScene scene) =>
        scene is not IExplicitPaletteScene;

    internal static bool ShouldPreservePrimaryScenePalette(RaviaAppConfiguration? configuration) =>
        configuration is not null &&
        configuration.TryGetHostExtension<IRaviaScene>(out IRaviaScene? explicitScene) &&
        explicitScene is not null &&
        ShouldPreserveSceneInitialPalette(explicitScene);

    internal static HostAppearanceCoordinator CreateCoordinatorAndRegisterBridge(
        RaviaAppConfiguration configuration,
        IRaviaBridge? bridge,
        SystemColorScheme initialOsScheme,
        Func<Action, bool>? postToUiThread,
        Func<bool>? isUiThread,
        bool registerOnBridge = true)
    {
        HostAppearanceCoordinator coordinator = HostAppearanceCoordinator.FromConfiguration(
            configuration,
            initialOsScheme: initialOsScheme,
            fallbackLightPalette: null,
            fallbackDarkPalette: null,
            postToUiThread: postToUiThread,
            isUiThread: isUiThread,
            coalesceNotifications: true);

        if (registerOnBridge && bridge is RaviaBridgeServices bridgeServices)
        {
            try
            {
                bridgeServices.RegisterOrUpdateDefault(coordinator, ownsLifetime: false);
                bridgeServices.RegisterOrUpdateDefault<IAppearanceService>(coordinator, ownsLifetime: false);
            }
            catch
            {
                try
                {
                    coordinator.Dispose();
                }
                catch
                {
                    // Best-effort cleanup; preserve original registration exception.
                }

                throw;
            }
        }

        return coordinator;
    }

    internal static AppearanceHostWiring AttachSceneToCoordinator(
        HostAppearanceCoordinator coordinator,
        RaviaAppConfiguration configuration,
        IRaviaBridge? bridge,
        IRaviaScene scene,
        bool preserveSceneInitialPalette = false)
    {
        WindowAppearanceHandle? handle = null;
        try
        {
            handle = coordinator.AttachDeferredWindow(scene.StyleInvalidationTarget, scene: scene);
            if (bridge is not null)
            {
                scene.AttachBridge(new WindowScopedBridge(bridge, handle));
            }

            scene.AttachAppearanceService(handle);
            return new AppearanceHostWiring(
                coordinator,
                handle,
                scene,
                applyInitialPalette: !preserveSceneInitialPalette && configuration.HasAppearanceConfiguration);
        }
        catch
        {
            try
            {
                scene.AttachAppearanceService(null);
            }
            catch
            {
                // Best-effort detach; never skip handle or coordinator disposal.
            }

            try
            {
                handle?.Dispose();
            }
            catch
            {
                // Best-effort handle disposal; never skip coordinator disposal.
            }

            try
            {
                coordinator.Dispose();
            }
            catch
            {
                // Best-effort coordinator disposal; preserve original exception.
            }

            throw;
        }
    }

    internal static AppearanceHostWiring AttachForSingleWindow(
        RaviaAppConfiguration configuration,
        IRaviaBridge? bridge,
        IRaviaScene scene,
        SystemColorScheme initialOsScheme,
        Func<Action, bool>? postToUiThread,
        Func<bool>? isUiThread,
        bool preserveSceneInitialPalette = false)
    {
        HostAppearanceCoordinator coordinator = CreateCoordinatorAndRegisterBridge(
            configuration,
            bridge,
            initialOsScheme,
            postToUiThread,
            isUiThread,
            registerOnBridge: true);

        return AttachSceneToCoordinator(
            coordinator,
            configuration,
            bridge,
            scene,
            preserveSceneInitialPalette);
    }

    internal void BindController(FrameLoopController controller)
    {
        if (!_disposed)
        {
            _handle.BindController(controller, applyInitialPalette: _applyInitialPalette);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _scene.AttachAppearanceService(null);
        }
        catch
        {
            // Best-effort scene detach; never skip handle or coordinator disposal.
        }

        try
        {
            _handle.Dispose();
        }
        catch
        {
            // Best-effort handle disposal; never skip coordinator disposal.
        }

        try
        {
            _coordinator.Dispose();
        }
        catch
        {
            // Best-effort coordinator disposal.
        }
    }
}

internal sealed partial class DesktopWindowSession
{
    private readonly bool _preserveSceneInitialPalette;
    private WindowAppearanceHandle? _appearanceHandle;

    internal IWindowAppearanceHandle? AppearanceHandle => _appearanceHandle;

    private IRaviaBridge InitSessionAppearance(IRaviaBridge sharedBridge)
    {
        HostAppearanceCoordinator? appearanceCoordinator = _coordinator.AppearanceCoordinator;
        if (appearanceCoordinator is null)
        {
            return sharedBridge;
        }

        _appearanceHandle = appearanceCoordinator.AttachDeferredWindow(_scene.StyleInvalidationTarget, scene: _scene);
        _scene.AttachAppearanceService(_appearanceHandle);
        return new WindowScopedBridge(sharedBridge, _appearanceHandle);
    }

    private void BindSessionAppearanceController()
    {
        _appearanceHandle?.BindController(
            _controller,
            applyInitialPalette: !_preserveSceneInitialPalette && _coordinator.HasExplicitAppearanceConfiguration);
    }

    private void DisposeSessionAppearance()
    {
        WindowAppearanceHandle? handle = _appearanceHandle;
        _appearanceHandle = null;
        if (handle is not null)
        {
            try
            {
                _scene.AttachAppearanceService(null);
            }
            catch
            {
                // Best-effort scene detach; never skip handle disposal.
            }

            try
            {
                handle.Dispose();
            }
            catch
            {
                // Best-effort handle disposal.
            }
        }
    }
}
