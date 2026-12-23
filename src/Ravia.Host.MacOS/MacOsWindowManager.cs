using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Host.MacOS.Bridge;

namespace Ravia.Host.MacOS;

/// <summary>
/// Thin macOS AppKit desktop host adapter pairing <see cref="IDesktopEventPump"/> (<c>NSApplication</c>
/// run-loop event routing, Apple bridges, and app-wide teardown) with shared
/// <see cref="DesktopWindowCoordinator"/> orchestration (<c>M9.1D</c>).
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class MacOsWindowManager : IWindowManager, IDesktopEventPump, IDisposable
{
    private const ulong NsEventMaskAny = ulong.MaxValue;

    private readonly WindowOptions _primaryOptions;
    private readonly RaviaAppConfiguration? _appConfig;
    private readonly DesktopWindowCoordinator _coordinator;
    private readonly int _mainThreadId;

    private MacOsWindowBackend? _appLifecycleOwner;
    private IAppleHostHooks? _appAppleHostHooks;
    private IDeepLinkHostSource? _appDeepLinkSource;
    private MacOsRestorationHostSource? _restorationHostSource;
    private int _disposedFlag;

    internal MacOsWindowManager(WindowOptions primaryOptions, RaviaAppConfiguration? appConfig)
    {
        _primaryOptions = primaryOptions;
        _appConfig = appConfig;
        _mainThreadId = Environment.CurrentManagedThreadId;

        var hooks = new DesktopCoordinatorHostHooks
        {
            EventPump = this,
            CreateBackend = static (opts, isPrimary, createGpuSurface) => new MacOsWindowBackend(
                opts,
                isPrimaryWindow: isPrimary,
                deferAppWideTeardownToManager: isPrimary,
                createMetalLayer: createGpuSurface),
            CreateStartupProbe = static (backend, opts, metrics) =>
                new MacOsRendererStartupProbe((MacOsWindowBackend)backend, opts, metrics),
            GetDefaultFailureReporter = MacOsDesktopHostProvider.Instance.GetDefaultFailureReporter,
            UsesNativeGpuContext = true,
            OnPrimaryBackendCreated = OnPrimaryBackendCreated,
            CreateAppHostContext = coord => new ManagerBridgeHostContext(this, coord),
            ConfigureDefaultBridgeServices = ConfigureDefaultMacBridgeServices,
            FlushAppRestoration = () => _restorationHostSource?.FlushSnapshot(),
            ReleaseAppWideResources = ReleaseAppWideResources,
            CreateDiagnosticsDispatcher = session =>
                new ManagerDiagnosticsDispatcher((MacOsWindowBackend)session.Backend, _coordinator!),
        };

        _coordinator = new DesktopWindowCoordinator(primaryOptions, appConfig, hooks);
    }

    public bool IsSupported => _coordinator.IsSupported;
    public WindowShutdownMode ShutdownMode => _coordinator.ShutdownMode;
    public IRaviaWindow? MainWindow => _coordinator.MainWindow;
    public IReadOnlyList<IRaviaWindow> Windows => _coordinator.Windows;
    public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;

    public event Action<IRaviaWindow>? WindowOpened
    {
        add => _coordinator.WindowOpened += value;
        remove => _coordinator.WindowOpened -= value;
    }

    public event Action<IRaviaWindow>? WindowClosed
    {
        add => _coordinator.WindowClosed += value;
        remove => _coordinator.WindowClosed -= value;
    }

    internal RaviaRendererSelectionResult PrimaryRendererSelection => _coordinator.PrimaryRendererSelection;

    internal RaviaDiagnosticsRendererStartupSummary? PrimaryRendererStartupSummary =>
        _coordinator.PrimaryRendererStartupSummary;

    public bool TryGetWindow(WindowId id, [MaybeNullWhen(false)] out IRaviaWindow window) =>
        _coordinator.TryGetWindow(id, out window);

    public ValueTask<IRaviaWindow?> OpenWindowAsync(
        WindowCreateOptions options,
        Func<object> contentFactory,
        CancellationToken cancellationToken = default) =>
        _coordinator.OpenWindowAsync(options, contentFactory, cancellationToken);

    internal int RunPrimary(IRaviaScene primaryScene) => _coordinator.RunPrimary(primaryScene);

    // Thin internal forwarding shims keeping off-limits LaneEW7bM14CloseoutTests & LaneDW7b green.
    internal static bool TryCheckPreWindowSoftwareCompiled(
        in RaviaRendererResolution preResolution,
        bool isSoftwareCompiled,
        out RaviaRendererFailureInfo failure,
        out RaviaRendererAttemptRecord attempt) =>
        DesktopRendererStartupCoordinator.TryCheckPreWindowSoftwareCompiled(
            in preResolution,
            isSoftwareCompiled,
            out failure,
            out attempt);

    internal static bool TryRunPrimaryStartupSequence<TBackend>(
        in RaviaRendererResolution preResolution,
        bool isSoftwareCompiled,
        IRendererFailureReporter failureReporter,
        Func<bool, TBackend> createBackend,
        Action<TBackend> disposeUnattachedBackend,
        Func<TBackend, IRendererStartupProbe> createProbe,
        Func<TBackend, ViewportMetrics> getMetrics,
        ulong maxImageCacheBytes,
        out TBackend? backend,
        out RaviaRendererSelectionResult selection)
        where TBackend : class =>
        DesktopRendererStartupCoordinator.TryRunPrimaryStartupSequence(
            in preResolution,
            isSoftwareCompiled,
            failureReporter,
            createBackend,
            disposeUnattachedBackend,
            createProbe,
            getMetrics,
            maxImageCacheBytes,
            out backend,
            out selection);

    internal void RecordPrimaryRendererSelection(
        in RaviaRendererSelectionResult selection,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts = default) =>
        _coordinator.RecordPrimaryRendererSelection(in selection, attempts);

    internal TBackend RunSecondaryStartupSequence<TBackend, TProbe, TSession>(
        WindowOptions winOpts,
        Func<bool, TBackend> createBackend,
        Action<TBackend> disposeUnattachedBackend,
        Func<TBackend, ViewportMetrics> getMetrics,
        Func<TBackend, ViewportMetrics, TProbe> createProbe,
        Func<TProbe, RaviaRendererSelectionResult, float, TSession> takeSession,
        out TSession session,
        out RaviaRendererSelectionResult selection)
        where TBackend : class
        where TProbe : class, IRendererStartupProbe =>
        _coordinator.RunSecondaryStartupSequence(
            winOpts,
            createBackend,
            disposeUnattachedBackend,
            getMetrics,
            createProbe,
            takeSession,
            out session,
            out selection);

    public void Wake() => _coordinator.WakeupTargetSession?.Backend.PostWakeup();

    public void ClearWakeupLatch()
    {
        IReadOnlyList<DesktopWindowSession> sessions = _coordinator.Sessions;
        for (int i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].Backend is MacOsWindowBackend macBackend)
            {
                macBackend.ClearWakeupPending();
            }
        }
    }

    public AutoreleasePoolScope EnterAutoreleasePool() =>
        new(ObjCRuntime.AutoreleasePoolPush(), &PopAutoreleasePool);

    public void WaitAndPumpEvents(double? timeoutSeconds)
    {
        IReadOnlyList<DesktopWindowSession> sessions = _coordinator.Sessions;
        if (sessions.Count == 0)
        {
            return;
        }

        DesktopWindowSession pumpSession = _coordinator.KeySession ?? sessions[0];
        var pumpBackend = (MacOsWindowBackend)pumpSession.Backend;
        nint nsApp = pumpBackend.ApplicationHandle;
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint untilDate = timeoutSeconds.HasValue
                ? ObjCRuntime.MsgSend_IntPtr_Double(pumpBackend.ClsNSDate, pumpBackend.SelDateWithInterval, timeoutSeconds.Value)
                : ObjCRuntime.MsgSend_IntPtr(pumpBackend.ClsNSDate, pumpBackend.SelDistantFuture);

            nint ev = ObjCRuntime.MsgSend_NextEvent(nsApp, pumpBackend.SelNextEvent, NsEventMaskAny, untilDate, pumpBackend.DefaultRunLoopMode, true);
            bool processedAny = false;
            while (ev != 0)
            {
                processedAny = true;
                RouteSingleAppKitEvent(nsApp, pumpBackend, ev);
                if (sessions.Count == 0 || _coordinator.ShutdownToken.IsCancellationRequested)
                {
                    break;
                }

                ev = ObjCRuntime.MsgSend_NextEvent(nsApp, pumpBackend.SelNextEvent, NsEventMaskAny, 0, pumpBackend.DefaultRunLoopMode, true);
            }

            if (processedAny)
            {
                ObjCRuntime.MsgSend_Void(nsApp, pumpBackend.SelUpdateWindows);
            }

            _coordinator.DrainManagerActions();
            for (int i = 0; i < sessions.Count; i++)
            {
                sessions[i].Backend.DrainMainThreadActions();
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        _coordinator.Dispose();
    }

    private static void PopAutoreleasePool(nint pool) => ObjCRuntime.AutoreleasePoolPop(pool);

    private void OnPrimaryBackendCreated(INativeWindowBackend backend)
    {
        var macBackend = (MacOsWindowBackend)backend;
        _appLifecycleOwner = macBackend;
        _appAppleHostHooks = macBackend.AppleHostHooks;
        _appDeepLinkSource = macBackend.DeepLinkHostSource;
    }

    private void ConfigureDefaultMacBridgeServices(RaviaBridgeServices bridgeServices, IBridgeHostContext appHostContext)
    {
        _ = appHostContext;
        RestorationOptions restorationOptions = _appConfig?.RestorationOptions ?? default;
        _restorationHostSource ??= new MacOsRestorationHostSource(_primaryOptions.Title, restorationOptions);

        bridgeServices.RegisterOrUpdateDefault<IClipboard>(static () => new MacOsClipboard());
        bridgeServices.RegisterOrUpdateDefault<IBackgroundTasks>(static () => MacOsBackgroundTasks.Instance, ownsLifetime: false);
        bridgeServices.RegisterOrUpdateDefault<IRestorationState>(() => new HostRestorationState(_restorationHostSource, restorationOptions));
    }

    private void ReleaseAppWideResources()
    {
        _appLifecycleOwner?.ReleaseAppWideResources();
        _appLifecycleOwner = null;
        _appAppleHostHooks = null;
        _appDeepLinkSource = null;
        _restorationHostSource?.Dispose();
        _restorationHostSource = null;
    }

    private void RouteSingleAppKitEvent(nint nsApp, MacOsWindowBackend fallbackPumpBackend, nint ev)
    {
        nint selType = ObjCRuntime.RegisterSelector("type");
        ulong evType = ObjCRuntime.MsgSend_Ulong(ev, selType);
        if (evType == 15) // NSEventTypeApplicationDefined (wakeup)
        {
            ClearWakeupLatch();
            fallbackPumpBackend.DispatchEvent(ev);
            return;
        }

        nint evWindow = ObjCRuntime.MsgSend_IntPtr(ev, ObjCRuntime.RegisterSelector("window"));
        nint keyWindow = evWindow == 0 ? ObjCRuntime.MsgSend_IntPtr(nsApp, ObjCRuntime.RegisterSelector("keyWindow")) : 0;
        if (MacOsWindowRegistry.TryResolveEventTarget(evWindow, keyWindow, out MacOsWindowBackend? target))
        {
            target.DispatchEventForSelf(ev, evType);
            return;
        }

        // Non-Ravia NSWindow (NSOpenPanel, NSSavePanel, NSPrintPanel, Touch ID sheet): forward straight to AppKit.
        ObjCRuntime.MsgSend_Void_IntPtr(nsApp, fallbackPumpBackend.SelSendEvent, ev);
    }

    /// <summary>
    /// Internal presentation-anchor lookup implemented by <see cref="ManagerBridgeHostContext"/> so
    /// app-wide <see cref="Bridge.MacOsShare"/> and <see cref="Bridge.MacOsWebAuthenticator"/> services
    /// can anchor pickers/sheets to the active window at invocation time without aliasing window-scoped
    /// <see cref="IMacOsWindowContext"/> or <see cref="IHostWindowLifecycle"/> extensions (<c>D4.2</c>).
    /// </summary>
    internal interface IMacOsPresentationAnchorProvider
    {
        nint ResolvePresentationWindowHandle();
        nint ResolvePresentationViewHandle();
    }

    /// <summary>
    /// App-wide <see cref="IBridgeHostContext"/> for shared app services (menu bar, deep links,
    /// restoration, external textures). By locked <c>M9.1D</c> <c>D4.2</c> contract, this context
    /// NEVER aliases window-scoped <see cref="IMacOsWindowContext"/> or <see cref="IHostWindowLifecycle"/>
    /// via a shifting active window — per-window consumers resolve those from <see cref="IRaviaWindow.HostContext"/>.
    /// </summary>
    internal sealed class ManagerBridgeHostContext(MacOsWindowManager owner, DesktopWindowCoordinator coordinator)
        : IBridgeHostContext, IMacOsPresentationAnchorProvider
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => owner._appLifecycleOwner?.ApplicationHandle ?? 0;
        public string ApplicationTitle => owner._primaryOptions.Title;
        public bool IsMainThread => owner.IsMainThread;
        public CancellationToken ShutdownToken => coordinator.ShutdownToken;

        public nint ResolvePresentationWindowHandle()
        {
            DesktopWindowSession? active = coordinator.KeySession ?? coordinator.MainSession;
            return active is { IsClosed: false } ? active.Backend.BridgeHostContext?.WindowHandle ?? 0 : 0;
        }

        public nint ResolvePresentationViewHandle()
        {
            DesktopWindowSession? active = coordinator.KeySession ?? coordinator.MainSession;
            return active is { IsClosed: false } ? active.Backend.BridgeHostContext?.ViewHandle ?? 0 : 0;
        }

        public void PostMainThreadAction(Action action) => _ = coordinator.TryPostManagerAction(action);

        public bool TryPostMainThreadAction(Action action) => coordinator.TryPostManagerAction(action);

        public void RequestClose() => coordinator.RequestGuardedQuitFromUser();

        public void GetLogicalContentSize(out float width, out float height)
        {
            DesktopWindowSession? active = coordinator.KeySession ?? coordinator.MainSession;
            if (active is not null)
            {
                ViewportMetrics m = active.Backend.CurrentMetrics;
                width = m.LogicalWidth;
                height = m.LogicalHeight;
            }
            else
            {
                width = owner._primaryOptions.LogicalWidth;
                height = owner._primaryOptions.LogicalHeight;
            }
        }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (coordinator.SharedExternalTextures is TExtension sharedTextures)
            {
                extension = sharedTextures;
                return true;
            }

            if (owner._appAppleHostHooks is TExtension appleHooks)
            {
                extension = appleHooks;
                return true;
            }

            if (owner._appDeepLinkSource is TExtension deepLinks)
            {
                extension = deepLinks;
                return true;
            }

            if (owner._restorationHostSource is TExtension restorationSource)
            {
                extension = restorationSource;
                return true;
            }

            // Explicitly forbid aliasing window-scoped IMacOsWindowContext / IHostWindowLifecycle to ActiveHost.
            extension = null;
            return false;
        }
    }

    private sealed class ManagerDiagnosticsDispatcher(MacOsWindowBackend backend, DesktopWindowCoordinator coordinator)
        : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => true;
        public bool IsUiThread => backend.IsMainThread;
        public bool CanResizeWindow => true;

        public bool TryPost(Action callback) =>
            coordinator.TryPostManagerAction(() =>
            {
                callback();
                coordinator.WakeEventLoop();
            });

        public void ResizeWindow(float logicalWidth, float logicalHeight) =>
            backend.SetContentSize(logicalWidth, logicalHeight);
    }
}
