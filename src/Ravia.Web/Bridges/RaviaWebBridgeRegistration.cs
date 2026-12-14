using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>
/// Registers Phase-2 browser bridges into <see cref="RaviaBridgeServices"/> with zero reflection.
/// Supports both the backward-compatible full-suite <see cref="RegisterBrowserBridges"/> helper and
/// trim-safe granular <c>UseBrowser*()</c> extensions so unused bridges trim to 0 B under ILLink/NativeAOT.
/// </summary>
public static class RaviaWebBridgeRegistration
{
    /// <summary>
    /// Registers the full browser bridge suite into <paramref name="services"/> backed by <paramref name="interop"/>.
    /// Existing <c>M7d</c> bridges register as layered defaults; newly added <c>D5a</c> bridges register lazily via
    /// <see cref="RaviaBridgeServices.RegisterDefaultIfMissing{TService}(Func{TService}, bool)"/> so unused capabilities
    /// allocate 0 B at boot and pre-configured <c>UseBrowser*()</c> calls are preserved.
    /// </summary>
    public static RaviaBridgeServices RegisterBrowserBridges(
        this RaviaBridgeServices services,
        IBrowserInteropBridge interop,
        string broadcastChannelName = "ravia-sync")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(interop);

        var print = new BrowserPrintService(interop);
        var clipboard = new BrowserClipboard(interop);
        var preferences = new BrowserPreferences(interop);
        var connectivity = new BrowserConnectivity(interop);
        var launcher = new BrowserLauncher(interop);
        var share = new BrowserShare(interop);
        var fileHandles = new BrowserFileHandleStore(interop);
        var fileDialog = new BrowserFileDialog(interop, fileHandles);
        var biometrics = new BrowserWebAuthnBiometrics(interop);
        var webPush = new BrowserWebPushService(interop);
        var history = new BrowserHistoryBridge(interop);
        var broadcast = new BrowserBroadcastChannel(interop, broadcastChannelName);
        var fileDownload = new BrowserFileDownloadBridge(interop);
        var beforeUnload = new BeforeUnloadGuardBridge(interop);

        history.SetCanLeavePredicate(() => !beforeUnload.IsGuardAttached);

        services.RegisterOrUpdateDefault<IBrowserInteropBridge>(interop, ownsLifetime: false);
        if (services.TryGetService<AfterEventCallbackHolder>(out AfterEventCallbackHolder? holder) &&
            holder.Callback is not null)
        {
            interop.SetAfterEventCallback(holder.Callback);
        }
        services.RegisterOrUpdateDefault<IBrowserCoreInterop>(interop, ownsLifetime: false);
        services.RegisterOrUpdateDefault<IBrowserStorageInterop>(interop, ownsLifetime: false);
        services.RegisterOrUpdateDefault<IBrowserAuthInterop>(interop, ownsLifetime: false);
        services.RegisterOrUpdateDefault<IBrowserFileInterop>(interop, ownsLifetime: false);
        services.RegisterOrUpdateDefault<IBrowserDeviceInterop>(interop, ownsLifetime: false);
        services.RegisterOrUpdateDefault<IBrowserNavigationInterop>(interop, ownsLifetime: false);

        services.RegisterOrUpdateDefault<IPrintService>(print);
        services.RegisterOrUpdateDefault<IClipboard>(clipboard);
        services.RegisterOrUpdateDefault<IPreferences>(preferences);
        services.RegisterOrUpdateDefault<IConnectivity>(connectivity);
        services.RegisterOrUpdateDefault<ILauncher>(launcher);
        services.RegisterOrUpdateDefault<IShare>(share);
        services.RegisterOrUpdateDefault<IBrowserFileHandleStore>(fileHandles, ownsLifetime: true);
        services.RegisterOrUpdateDefault<IFileDialog>(fileDialog);
        services.RegisterOrUpdateDefault<IBiometrics>(biometrics);
        services.RegisterOrUpdateDefault<IWebPushService>(webPush);
        services.RegisterOrUpdateDefault<IBrowserHistory>(history);
        services.RegisterOrUpdateDefault(history);
        services.RegisterOrUpdateDefault<IBroadcastChannel>(broadcast);
        services.RegisterOrUpdateDefault<IBrowserFileDownload>(fileDownload);
        services.RegisterOrUpdateDefault(beforeUnload);

        // Newly added D5a bridges: strictly lazy RegisterDefaultIfMissing so unused services cost 0 B at boot
        // and explicit UseBrowser*(options) or ReplaceService<T> overrides are never clobbered.
        services.RegisterDefaultIfMissing<IWebAuthenticator>(() => new BrowserWebAuthenticator(interop, new BrowserWebAuthenticatorOptions(History: history)));
        services.RegisterDefaultIfMissing<ISecureStore>(() => new BrowserSecureStore(interop));
        services.RegisterDefaultIfMissing<IRestorationState>(() => new HostRestorationState(new BrowserRestorationHostSource(interop)));
        services.RegisterDefaultIfMissing<IGeolocation>(() => new BrowserGeolocation(interop));
        services.RegisterDefaultIfMissing<IWakelock>(() => new BrowserWakelock(interop));
        services.RegisterDefaultIfMissing<INotifications>(() => new BrowserNotifications(interop));
        services.RegisterDefaultIfMissing<IDeepLinkService>(() => new BrowserDeepLinkService(interop));
        services.RegisterDefaultIfMissing<IAppDirectories>(() => new BrowserAppDirectories(interop));
        services.RegisterDefaultIfMissing<IAppInfo>(() => new BrowserAppInfo(interop));
        services.RegisterDefaultIfMissing<IDeviceInfo>(() => new BrowserDeviceInfo(interop));
        services.RegisterDefaultIfMissing<IPermissions>(() => new BrowserPermissions(interop, interop));
        services.RegisterDefaultIfMissing<IHaptics>(() => new BrowserHaptics(interop));
        services.RegisterDefaultIfMissing<ISensors>(() => new BrowserSensors(interop));
        return services;
    }

    /// <summary>
    /// Trim-safe demand-frame wakeup wiring for Mode B apps using granular <c>UseBrowser*()</c> registrations
    /// without referencing <see cref="BrowserJsInteropBridge"/>. Forwards <paramref name="onAfterEvent"/> only
    /// to event-emitting interop slices actually registered in <paramref name="services"/>.
    /// </summary>
    public static RaviaBridgeServices SetBrowserAfterEventCallback(
        this RaviaBridgeServices services,
        Action? onAfterEvent)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!services.TryGetService<AfterEventCallbackHolder>(out AfterEventCallbackHolder? holder))
        {
            holder = new AfterEventCallbackHolder();
            services.RegisterOrUpdateDefault(holder, ownsLifetime: false);
        }

        holder.Callback = onAfterEvent;

        if (services.TryGetService<IBrowserInteropBridge>(out IBrowserInteropBridge? composite))
        {
            composite.SetAfterEventCallback(onAfterEvent);
        }

        if (services.TryGetService<IBrowserDeviceInterop>(out IBrowserDeviceInterop? device))
        {
            device.SetAfterEventCallback(onAfterEvent);
        }

        if (services.TryGetService<IBrowserNavigationInterop>(out IBrowserNavigationInterop? nav))
        {
            nav.SetAfterEventCallback(onAfterEvent);
        }

        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserPreferences"/> (<see cref="IPreferences"/>).</summary>
    public static RaviaBridgeServices UseBrowserPreferences(this RaviaBridgeServices services, IBrowserStorageInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserStorageInterop? resolved = ResolveStorageInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IPreferences>(new BrowserPreferences(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserSecureStore"/> (<see cref="ISecureStore"/>).</summary>
    public static RaviaBridgeServices UseBrowserSecureStore(
        this RaviaBridgeServices services,
        BrowserSecureStoreOptions options = default,
        IBrowserStorageInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserStorageInterop? resolved = ResolveStorageInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<ISecureStore>(new BrowserSecureStore(resolved, options));
        return services;
    }

    /// <summary>Registers trim-safe synchronous <see cref="BrowserRestorationHostSource"/> + <see cref="HostRestorationState"/> (<see cref="IRestorationState"/>).</summary>
    public static RaviaBridgeServices UseBrowserRestorationState(
        this RaviaBridgeServices services,
        BrowserRestorationOptions options = default,
        IBrowserStorageInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserStorageInterop? resolved = ResolveStorageInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        var source = new BrowserRestorationHostSource(resolved, options);
        services.RegisterOrUpdateDefault<IRestorationState>(new HostRestorationState(source, source.Options));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserAppDirectories"/> (<see cref="IAppDirectories"/>).</summary>
    public static RaviaBridgeServices UseBrowserAppDirectories(this RaviaBridgeServices services, IBrowserStorageInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserStorageInterop? resolved = ResolveStorageInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IAppDirectories>(new BrowserAppDirectories(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserWebAuthenticator"/> (<see cref="IWebAuthenticator"/>).</summary>
    public static RaviaBridgeServices UseBrowserWebAuthenticator(
        this RaviaBridgeServices services,
        BrowserWebAuthenticatorOptions? options = null,
        IBrowserAuthInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserAuthInterop? resolvedInterop = ResolveAuthInterop(services, interop);
        if (resolvedInterop is null)
        {
            return services;
        }

        BrowserWebAuthenticatorOptions resolved = options ?? new BrowserWebAuthenticatorOptions();
        if (resolved.History is null && services.TryGetService<IBrowserHistory>(out IBrowserHistory? history))
        {
            resolved = resolved with { History = history };
        }

        services.RegisterOrUpdateDefault<IWebAuthenticator>(new BrowserWebAuthenticator(resolvedInterop, resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserWebAuthnBiometrics"/> (<see cref="IBiometrics"/>).</summary>
    public static RaviaBridgeServices UseBrowserBiometrics(
        this RaviaBridgeServices services,
        BrowserWebAuthnOptions options = default,
        IBrowserAuthInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserAuthInterop? resolved = ResolveAuthInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IBiometrics>(new BrowserWebAuthnBiometrics(resolved, options));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserFileDialog"/> (<see cref="IFileDialog"/>) sharing a single <see cref="BrowserFileHandleStore"/> (<see cref="IBrowserFileHandleStore"/>).</summary>
    public static RaviaBridgeServices UseBrowserFileDialog(
        this RaviaBridgeServices services,
        BrowserFileDialogOptions? options = null,
        IBrowserFileInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserFileInterop? resolved = ResolveFileInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        var handleStore = new BrowserFileHandleStore(resolved);
        services.RegisterOrUpdateDefault<IBrowserFileHandleStore>(handleStore, ownsLifetime: true);
        services.RegisterOrUpdateDefault<IFileDialog>(new BrowserFileDialog(resolved, handleStore, options));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserShare"/> (<see cref="IShare"/>).</summary>
    public static RaviaBridgeServices UseBrowserShare(
        this RaviaBridgeServices services,
        BrowserShareOptions? options = null,
        IBrowserCoreInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserCoreInterop? resolved = ResolveCoreInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IShare>(new BrowserShare(resolved, options ?? new BrowserShareOptions()));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserClipboard"/> (<see cref="IClipboard"/>).</summary>
    public static RaviaBridgeServices UseBrowserClipboard(this RaviaBridgeServices services, IBrowserCoreInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserCoreInterop? resolved = ResolveCoreInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IClipboard>(new BrowserClipboard(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserPrintService"/> (<see cref="IPrintService"/>).</summary>
    public static RaviaBridgeServices UseBrowserPrint(this RaviaBridgeServices services, IBrowserCoreInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserCoreInterop? resolved = ResolveCoreInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IPrintService>(new BrowserPrintService(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserLauncher"/> (<see cref="ILauncher"/>).</summary>
    public static RaviaBridgeServices UseBrowserLauncher(this RaviaBridgeServices services, IBrowserCoreInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserCoreInterop? resolved = ResolveCoreInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<ILauncher>(new BrowserLauncher(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserFileDownloadBridge"/> (<see cref="IBrowserFileDownload"/>).</summary>
    public static RaviaBridgeServices UseBrowserFileDownload(this RaviaBridgeServices services, IBrowserCoreInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserCoreInterop? resolved = ResolveCoreInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IBrowserFileDownload>(new BrowserFileDownloadBridge(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserHaptics"/> (<see cref="IHaptics"/>).</summary>
    public static RaviaBridgeServices UseBrowserHaptics(this RaviaBridgeServices services, IBrowserCoreInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserCoreInterop? resolved = ResolveCoreInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IHaptics>(new BrowserHaptics(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserConnectivity"/> (<see cref="IConnectivity"/>).</summary>
    public static RaviaBridgeServices UseBrowserConnectivity(this RaviaBridgeServices services, IBrowserDeviceInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolved = ResolveDeviceInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IConnectivity>(new BrowserConnectivity(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserGeolocation"/> (<see cref="IGeolocation"/>).</summary>
    public static RaviaBridgeServices UseBrowserGeolocation(this RaviaBridgeServices services, IBrowserDeviceInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolved = ResolveDeviceInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IGeolocation>(new BrowserGeolocation(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserWakelock"/> (<see cref="IWakelock"/>).</summary>
    public static RaviaBridgeServices UseBrowserWakelock(this RaviaBridgeServices services, IBrowserDeviceInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolved = ResolveDeviceInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IWakelock>(new BrowserWakelock(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserNotifications"/> (<see cref="INotifications"/>).</summary>
    public static RaviaBridgeServices UseBrowserNotifications(this RaviaBridgeServices services, IBrowserDeviceInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolved = ResolveDeviceInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<INotifications>(new BrowserNotifications(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserAppInfo"/> (<see cref="IAppInfo"/>).</summary>
    public static RaviaBridgeServices UseBrowserAppInfo(
        this RaviaBridgeServices services,
        BrowserAppInfoOptions options = default,
        IBrowserDeviceInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolved = ResolveDeviceInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IAppInfo>(new BrowserAppInfo(resolved, options));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserDeviceInfo"/> (<see cref="IDeviceInfo"/>).</summary>
    public static RaviaBridgeServices UseBrowserDeviceInfo(this RaviaBridgeServices services, IBrowserDeviceInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolved = ResolveDeviceInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IDeviceInfo>(new BrowserDeviceInfo(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserPermissions"/> (<see cref="IPermissions"/>).</summary>
    public static RaviaBridgeServices UseBrowserPermissions(
        this RaviaBridgeServices services,
        IBrowserDeviceInterop? interop = null,
        IBrowserAuthInterop? authInterop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolvedDevice = ResolveDeviceInterop(services, interop);
        if (resolvedDevice is null)
        {
            return services;
        }

        IBrowserAuthInterop? resolvedAuth = ResolveAuthInterop(services, authInterop);
        services.RegisterOrUpdateDefault<IPermissions>(new BrowserPermissions(resolvedDevice, resolvedAuth));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserSensors"/> (<see cref="ISensors"/>).</summary>
    public static RaviaBridgeServices UseBrowserSensors(this RaviaBridgeServices services, IBrowserDeviceInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserDeviceInterop? resolved = ResolveDeviceInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<ISensors>(new BrowserSensors(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserHistoryBridge"/> (<see cref="IBrowserHistory"/>) and <see cref="BeforeUnloadGuardBridge"/>.</summary>
    public static RaviaBridgeServices UseBrowserHistory(this RaviaBridgeServices services, IBrowserNavigationInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserNavigationInterop? resolved = ResolveNavigationInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        var history = new BrowserHistoryBridge(resolved);
        var beforeUnload = new BeforeUnloadGuardBridge(resolved);
        history.SetCanLeavePredicate(() => !beforeUnload.IsGuardAttached);
        services.RegisterOrUpdateDefault<IBrowserHistory>(history);
        services.RegisterOrUpdateDefault(history, ownsLifetime: false);
        services.RegisterOrUpdateDefault(beforeUnload);
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserBroadcastChannel"/> (<see cref="IBroadcastChannel"/>).</summary>
    public static RaviaBridgeServices UseBrowserBroadcastChannel(
        this RaviaBridgeServices services,
        string channelName = "ravia-sync",
        IBrowserNavigationInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserNavigationInterop? resolved = ResolveNavigationInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IBroadcastChannel>(new BrowserBroadcastChannel(resolved, channelName));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserWebPushService"/> (<see cref="IWebPushService"/>).</summary>
    public static RaviaBridgeServices UseBrowserWebPush(this RaviaBridgeServices services, IBrowserNavigationInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserNavigationInterop? resolved = ResolveNavigationInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IWebPushService>(new BrowserWebPushService(resolved));
        return services;
    }

    /// <summary>Registers trim-safe <see cref="BrowserDeepLinkService"/> (<see cref="IDeepLinkService"/>).</summary>
    public static RaviaBridgeServices UseBrowserDeepLinks(
        this RaviaBridgeServices services,
        string? broadcastChannelName = "ravia-deeplink",
        IBrowserNavigationInterop? interop = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IBrowserNavigationInterop? resolved = ResolveNavigationInterop(services, interop);
        if (resolved is null)
        {
            return services;
        }

        services.RegisterOrUpdateDefault<IDeepLinkService>(new BrowserDeepLinkService(resolved, broadcastChannelName));
        return services;
    }

    private static IBrowserCoreInterop? ResolveCoreInterop(RaviaBridgeServices services, IBrowserCoreInterop? explicitInterop)
    {
        if (explicitInterop is not null)
        {
            services.RegisterDefaultIfMissing<IBrowserCoreInterop>(explicitInterop, ownsLifetime: false);
            return explicitInterop;
        }

        if (services.TryGetService<IBrowserCoreInterop>(out IBrowserCoreInterop? existing))
        {
            return existing;
        }

        if (!OperatingSystem.IsBrowser())
        {
            return null;
        }

        var created = new BrowserCoreJsInterop();
        services.RegisterOrUpdateDefault<IBrowserCoreInterop>(created, ownsLifetime: false);
        return created;
    }

    private static IBrowserStorageInterop? ResolveStorageInterop(RaviaBridgeServices services, IBrowserStorageInterop? explicitInterop)
    {
        if (explicitInterop is not null)
        {
            services.RegisterDefaultIfMissing<IBrowserStorageInterop>(explicitInterop, ownsLifetime: false);
            return explicitInterop;
        }

        if (services.TryGetService<IBrowserStorageInterop>(out IBrowserStorageInterop? existing))
        {
            return existing;
        }

        if (!OperatingSystem.IsBrowser())
        {
            return null;
        }

        var created = new BrowserStorageJsInterop();
        services.RegisterOrUpdateDefault<IBrowserStorageInterop>(created, ownsLifetime: false);
        return created;
    }

    private static IBrowserAuthInterop? ResolveAuthInterop(RaviaBridgeServices services, IBrowserAuthInterop? explicitInterop)
    {
        if (explicitInterop is not null)
        {
            services.RegisterDefaultIfMissing<IBrowserAuthInterop>(explicitInterop, ownsLifetime: false);
            return explicitInterop;
        }

        if (services.TryGetService<IBrowserAuthInterop>(out IBrowserAuthInterop? existing))
        {
            return existing;
        }

        if (!OperatingSystem.IsBrowser())
        {
            return null;
        }

        var created = new BrowserAuthJsInterop();
        services.RegisterOrUpdateDefault<IBrowserAuthInterop>(created, ownsLifetime: false);
        return created;
    }

    private static IBrowserFileInterop? ResolveFileInterop(RaviaBridgeServices services, IBrowserFileInterop? explicitInterop)
    {
        if (explicitInterop is not null)
        {
            services.RegisterDefaultIfMissing<IBrowserFileInterop>(explicitInterop, ownsLifetime: false);
            return explicitInterop;
        }

        if (services.TryGetService<IBrowserFileInterop>(out IBrowserFileInterop? existing))
        {
            return existing;
        }

        if (!OperatingSystem.IsBrowser())
        {
            return null;
        }

        var created = new BrowserFileJsInterop();
        services.RegisterOrUpdateDefault<IBrowserFileInterop>(created, ownsLifetime: false);
        return created;
    }

    private static IBrowserDeviceInterop? ResolveDeviceInterop(RaviaBridgeServices services, IBrowserDeviceInterop? explicitInterop)
    {
        if (explicitInterop is not null)
        {
            services.RegisterDefaultIfMissing<IBrowserDeviceInterop>(explicitInterop, ownsLifetime: false);
            ApplyStoredAfterEventCallback(services, explicitInterop);
            return explicitInterop;
        }

        if (services.TryGetService<IBrowserDeviceInterop>(out IBrowserDeviceInterop? existing))
        {
            return existing;
        }

        if (!OperatingSystem.IsBrowser())
        {
            return null;
        }

        var created = new BrowserDeviceJsInterop();
        services.RegisterOrUpdateDefault<IBrowserDeviceInterop>(created, ownsLifetime: false);
        ApplyStoredAfterEventCallback(services, created);
        return created;
    }

    private static IBrowserNavigationInterop? ResolveNavigationInterop(RaviaBridgeServices services, IBrowserNavigationInterop? explicitInterop)
    {
        if (explicitInterop is not null)
        {
            services.RegisterDefaultIfMissing<IBrowserNavigationInterop>(explicitInterop, ownsLifetime: false);
            ApplyStoredAfterEventCallback(services, explicitInterop);
            return explicitInterop;
        }

        if (services.TryGetService<IBrowserNavigationInterop>(out IBrowserNavigationInterop? existing))
        {
            return existing;
        }

        if (!OperatingSystem.IsBrowser())
        {
            return null;
        }

        var created = new BrowserNavigationJsInterop();
        services.RegisterOrUpdateDefault<IBrowserNavigationInterop>(created, ownsLifetime: false);
        ApplyStoredAfterEventCallback(services, created);
        return created;
    }

    private static void ApplyStoredAfterEventCallback(RaviaBridgeServices services, IBrowserDeviceInterop device)
    {
        if (services.TryGetService<AfterEventCallbackHolder>(out AfterEventCallbackHolder? holder) &&
            holder.Callback is not null)
        {
            device.SetAfterEventCallback(holder.Callback);
        }
    }

    private static void ApplyStoredAfterEventCallback(RaviaBridgeServices services, IBrowserNavigationInterop nav)
    {
        if (services.TryGetService<AfterEventCallbackHolder>(out AfterEventCallbackHolder? holder) &&
            holder.Callback is not null)
        {
            nav.SetAfterEventCallback(holder.Callback);
        }
    }

    private sealed class AfterEventCallbackHolder
    {
        public Action? Callback { get; set; }
    }
}
