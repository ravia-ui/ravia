using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.MacOS.Bridge;

namespace Ravia.Host.MacOS;

/// <summary>
/// Multi-window macOS desktop host coordinator owning the shared AppKit event loop, dynamic
/// <see cref="IBridgeHostContext"/>, shared <see cref="IRaviaBridge"/>, and all active
/// <see cref="MacOsWindowHost"/> windows at 0.0% idle CPU.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed partial class MacOsWindowManager : IWindowManager, IDisposable
{
    private const ulong NsEventMaskAny = ulong.MaxValue;

    private readonly WindowOptions _primaryOptions;
    private readonly RaviaAppConfiguration? _appConfig;
    private readonly List<MacOsWindowHost> _hosts = new(4);
    private readonly List<IDisposable> _pluginDisposables = new();
    private readonly Lock _mainThreadQueueLock = new();
    private readonly Queue<Action> _managerActions = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly ManagerBridgeHostContext _hostContext;
    private readonly int _mainThreadId;

    private IRaviaBridge? _bridge;
    private ExternalTextureHost? _sharedExternalTextures;
    private MacOsWindowBackend? _appLifecycleOwner;
    private IAppleHostHooks? _appAppleHostHooks;
    private IDeepLinkHostSource? _appDeepLinkSource;
    private MacOsRestorationHostSource? _restorationHostSource;
    private RaviaCrashHookInstaller? _crashHookInstaller;
    private Func<IImageFetcher>? _imageFetcherFactory;
    private Func<IVideoPlayerFactory>? _videoPlayerFactory;
    private INativeHostBackend? _customNativeHostBackend;
    private ulong _externalTextureStagingBytes;
    private MacOsWindowHost? _mainHost;
    private MacOsWindowHost? _keyHost;
    private int _nextWindowId = 1;
    private bool _coordinatedCloseInFlight;
    private int _disposedFlag;

    internal MacOsWindowManager(WindowOptions primaryOptions, RaviaAppConfiguration? appConfig)
    {
        _primaryOptions = primaryOptions;
        _appConfig = appConfig;
        _mainThreadId = Environment.CurrentManagedThreadId;
        ShutdownMode = primaryOptions.ShutdownMode;
        _hostContext = new ManagerBridgeHostContext(this);
        _externalTextureStagingBytes = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultDesktopStagingBytes;
    }

    public bool IsSupported => true;
    public WindowShutdownMode ShutdownMode { get; }
    public IRaviaWindow? MainWindow => _mainHost is { IsClosed: false } ? _mainHost : null;
    public IReadOnlyList<IRaviaWindow> Windows => _hosts;

    public event Action<IRaviaWindow>? WindowOpened;
    public event Action<IRaviaWindow>? WindowClosed;

    public bool TryGetWindow(WindowId id, [MaybeNullWhen(false)] out IRaviaWindow window)
    {
        for (int i = 0; i < _hosts.Count; i++)
        {
            if (_hosts[i].Id == id && !_hosts[i].IsClosed)
            {
                window = _hosts[i];
                return true;
            }
        }

        window = null;
        return false;
    }

    public ValueTask<IRaviaWindow?> OpenWindowAsync(
        WindowCreateOptions options,
        Func<object> contentFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(contentFactory);
        if (Volatile.Read(ref _disposedFlag) != 0 || cancellationToken.IsCancellationRequested || _shutdownCts.IsCancellationRequested)
        {
            return ValueTask.FromResult<IRaviaWindow?>(null);
        }

        if (Environment.CurrentManagedThreadId == _mainThreadId)
        {
            return ValueTask.FromResult<IRaviaWindow?>(OpenSecondaryWindowOnMainThread(options, contentFactory));
        }

        var tcs = new TaskCompletionSource<IRaviaWindow?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!TryPostManagerAction(() =>
        {
            if (cancellationToken.IsCancellationRequested || Volatile.Read(ref _disposedFlag) != 0)
            {
                _ = tcs.TrySetResult(null);
                return;
            }

            try
            {
                _ = tcs.TrySetResult(OpenSecondaryWindowOnMainThread(options, contentFactory));
            }
            catch (Exception ex)
            {
                _ = tcs.TrySetException(ex);
            }
        }))
        {
            return ValueTask.FromResult<IRaviaWindow?>(null);
        }

        return new ValueTask<IRaviaWindow?>(tcs.Task);
    }

    internal int RunPrimary(IRaviaScene primaryScene)
    {
        ArgumentNullException.ThrowIfNull(primaryScene);
        _imageFetcherFactory = _primaryOptions.ImageFetcherFactory;
        _videoPlayerFactory = _primaryOptions.VideoPlayerFactory;

        // Materialize primary host first so AppKit finishes launching and mainMenu/appDelegate exist.
        MacOsWindowHost? primaryHost = null;
        SynchronizationContext? previousSyncContext = SynchronizationContext.Current;
        IRaviaDiagnosticsSession? diagnosticsSession = null;

        try
        {
            // Resolve startup renderer policy (with pre-window uncompiled SoftwareOnly fast-fail),
            // materialize the primary AppKit backend with manager-owned app-wide teardown, and select
            // GPU vs CPU session before mounting the primary scene.
            if (!TryInitializePrimaryBackendAndSession(
                out MacOsWindowBackend? primaryBackend,
                out RaviaGpuContext? primaryGpuContext,
                out MacOsWindowRendererSession? primarySession))
            {
                return 1;
            }

            // Configure shared bridge BEFORE mounting the primary scene so Constructor DI & OnInitialized see all
            // bridges, IDeepLinkService, IAppleHostHooks, IExternalTextureHost, and IWindowManager.
            try
            {
                InitializeBridgeBeforePrimaryHost(out RaviaBridgeServices? rbs);

                primaryHost = new MacOsWindowHost(
                    this,
                    new WindowId(_nextWindowId++),
                    isMainWindow: true,
                    _primaryOptions,
                    primaryScene,
                    _bridge!,
                    _imageFetcherFactory,
                    _videoPlayerFactory,
                    _customNativeHostBackend,
                    _sharedExternalTextures!,
                    primaryBackend!,
                    primaryGpuContext!,
                    primarySession!);

                _mainHost = primaryHost;
                _keyHost = primaryHost;
                _hosts.Add(primaryHost);

                if (rbs is not null && _sharedExternalTextures is not null)
                {
                    rbs.RegisterOrUpdateDefault<IExternalTextureHost>(_sharedExternalTextures, ownsLifetime: false);
                }
            }
            catch
            {
                if (primaryHost is null)
                {
                    primarySession!.Dispose();
                    primaryBackend!.Dispose();
                    primaryGpuContext!.Dispose();
                }

                throw;
            }

            if (RaviaDiagnosticsRegistry.IsSupported)
            {
                diagnosticsSession = RaviaDiagnosticsRegistry.TryAttach(
                    primaryHost.Controller,
                    new ManagerDiagnosticsDispatcher(primaryHost.Backend, this),
                    new RaviaDiagnosticsHostOptions(
                        _primaryOptions.Title,
                        _primaryOptions.DiagnosticsPort,
                        _primaryOptions.DiagnosticsAuthToken,
                        _primaryRendererStartupSummary));
            }

            var uiSyncContext = new RaviaUiSynchronizationContext(
                TryPostManagerAction,
                () => Environment.CurrentManagedThreadId == _mainThreadId,
                _shutdownCts.Token,
                diagnosticsSession is null ? null : diagnosticsSession.RecordRuntimeError);
            SynchronizationContext.SetSynchronizationContext(uiSyncContext);

            _crashHookInstaller = RaviaCrashHookInstaller.TryCreateAndAttach(
                _appConfig,
                _bridge,
                primaryHost.Controller,
                uiSyncContext);
            BackgroundTaskHandlerRegistry.SetActiveHostServices(_bridge, _appConfig?.Services ?? (_bridge as IServiceProvider));

            WindowOpened?.Invoke(primaryHost);
            _ = primaryHost.TryRenderInitialFrame();

            RunEventLoop();
            return 0;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            Dispose();
        }
    }

    internal void NotifyWindowBecameKey(MacOsWindowHost host)
    {
        if (!host.IsClosed)
        {
            _keyHost = host;
        }
    }

    internal void WakeEventLoop()
    {
        MacOsWindowHost? target = _keyHost ?? (_hosts.Count > 0 ? _hosts[0] : null);
        target?.Backend.PostWakeup();
    }

    internal bool TryPostManagerAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Volatile.Read(ref _disposedFlag) != 0 || _shutdownCts.IsCancellationRequested)
        {
            return false;
        }

        lock (_mainThreadQueueLock)
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || _shutdownCts.IsCancellationRequested)
            {
                return false;
            }

            _managerActions.Enqueue(action);
        }

        WakeEventLoop();
        return true;
    }

    private void InitializeBridgeBeforePrimaryHost(out RaviaBridgeServices? raviaBridgeServices)
    {
        ExternalTextureHost sharedTextures = _sharedExternalTextures
            ??= new ExternalTextureHost(TryPostManagerAction, _externalTextureStagingBytes);
        RestorationOptions restorationOptions = _appConfig?.RestorationOptions ?? default;
        _restorationHostSource = new MacOsRestorationHostSource(_primaryOptions.Title, restorationOptions);
        if (_appConfig is not null)
        {
            var bridgeServices = new RaviaBridgeServices();
            bridgeServices.RegisterOrUpdateDefault<IClipboard>(static () => new MacOsClipboard());
            bridgeServices.RegisterOrUpdateDefault<IWindowManager>(this, ownsLifetime: false);
            bridgeServices.RegisterOrUpdateDefault<IExternalTextureHost>(sharedTextures, ownsLifetime: false);
            bridgeServices.RegisterOrUpdateDefault<IBackgroundTasks>(static () => MacOsBackgroundTasks.Instance, ownsLifetime: false);
            bridgeServices.RegisterOrUpdateDefault<IRestorationState>(() => new HostRestorationState(_restorationHostSource, restorationOptions));
            RaviaPluginContext pluginContext = _appConfig.ApplyToHost(
                _hostContext,
                bridgeServices,
                sharedTextures,
                _pluginDisposables);
            _imageFetcherFactory = pluginContext.ImageFetcherFactory ?? _imageFetcherFactory;
            _videoPlayerFactory = pluginContext.VideoPlayerFactory ?? _videoPlayerFactory;
            _customNativeHostBackend = pluginContext.NativeHostBackend;
            _bridge = bridgeServices;
            raviaBridgeServices = bridgeServices;
        }
        else if (_primaryOptions.BridgeFactory is not null)
        {
            _bridge = _primaryOptions.BridgeFactory(_hostContext);
            raviaBridgeServices = _bridge as RaviaBridgeServices;
            raviaBridgeServices?.RegisterOrUpdateDefault<IWindowManager>(this, ownsLifetime: false);
        }
        else
        {
            RaviaBridgeServices fallbackBridge = RaviaBridgeServices.WithClipboard(new MacOsClipboard());
            fallbackBridge.RegisterOrUpdateDefault<IWindowManager>(this, ownsLifetime: false);
            _bridge = fallbackBridge;
            raviaBridgeServices = fallbackBridge;
        }
    }

    private MacOsWindowHost OpenSecondaryWindowOnMainThread(
        WindowCreateOptions options,
        Func<object> contentFactory)
    {
        object rawContent = contentFactory()
            ?? throw new InvalidOperationException("OpenWindowAsync contentFactory returned null.");

        IRaviaScene scene = rawContent switch
        {
            IRaviaScene existingScene => existingScene,
            RaviaComponent component => ComponentSceneFactory.CreateForSecondaryComponent(
                component,
                _appConfig,
                _primaryOptions.FocusRingMode),
            _ => throw new InvalidOperationException(
                $"OpenWindowAsync contentFactory must return an IRaviaScene or RaviaComponent, got '{rawContent.GetType().FullName}'."),
        };

        if (_primaryOptions.FocusRingMode.HasValue && rawContent is IRaviaScene)
        {
            scene.ConfigureFocusRingMode(_primaryOptions.FocusRingMode.Value);
        }

        var winOpts = new WindowOptions(
            Title: options.Title,
            LogicalWidth: options.LogicalWidth,
            LogicalHeight: options.LogicalHeight,
            SmokeCheckMode: false,
            MaxImageCacheBytes: _primaryOptions.MaxImageCacheBytes,
            SmokeCheckOptions: null,
            ImageFetcherFactory: _imageFetcherFactory,
            BridgeFactory: null,
            MaxViewportBytes: _primaryOptions.MaxViewportBytes,
            MaxVideoBytes: _primaryOptions.MaxVideoBytes,
            VideoPlayerFactory: _videoPlayerFactory,
            FocusRingMode: _primaryOptions.FocusRingMode,
            MinLogicalWidth: options.MinLogicalWidth,
            MinLogicalHeight: options.MinLogicalHeight,
            MaxLogicalWidth: options.MaxLogicalWidth,
            MaxLogicalHeight: options.MaxLogicalHeight,
            InitialX: options.InitialX,
            InitialY: options.InitialY,
            InitialState: options.InitialState,
            TitleBarStyle: options.TitleBarStyle,
            Resizable: options.Resizable,
            EnableFileDrop: options.EnableFileDrop,
            CloseGuard: options.CloseGuard,
            ShutdownMode: ShutdownMode,
            CloseOnUnhandledEscape: options.CloseOnUnhandledEscape,
            Material: options.Material,
            EnableEdr: options.EnableEdr,
            RendererMode: _primaryOptions.RendererMode);

        CreateSecondaryBackendAndSession(
            winOpts,
            out MacOsWindowBackend secondaryBackend,
            out RaviaGpuContext secondaryGpuContext,
            out MacOsWindowRendererSession secondarySession);

        MacOsWindowHost host;
        try
        {
            host = new MacOsWindowHost(
                this,
                new WindowId(_nextWindowId++),
                isMainWindow: false,
                winOpts,
                scene,
                _bridge!,
                _imageFetcherFactory,
                _videoPlayerFactory,
                _customNativeHostBackend,
                _sharedExternalTextures!,
                secondaryBackend,
                secondaryGpuContext,
                secondarySession);
        }
        catch
        {
            secondarySession.Dispose();
            secondaryBackend.Dispose();
            secondaryGpuContext.Dispose();
            throw;
        }

        _hosts.Add(host);
        _keyHost = host;
        WindowOpened?.Invoke(host);
        _ = host.TryRenderInitialFrame();
        return host;
    }

    internal ValueTask<bool> CloseMainWindowGuardedAsync(MacOsWindowHost mainHost, CancellationToken cancellationToken)
    {
        if (mainHost.IsClosed)
        {
            return ValueTask.FromResult(true);
        }

        // Fast 0 B GC path when main and all open children pass CanCloseNow() synchronously.
        if (AllOpenWindowsCanCloseNow())
        {
            MarkAllOpenWindowsClosed();
            return ValueTask.FromResult(true);
        }

        return EvaluateCoordinatedCloseAsync(cancellationToken);
    }

    internal ValueTask<bool> RequestQuitGuardedAsync(CancellationToken cancellationToken = default)
    {
        if (_hosts.Count == 0)
        {
            return ValueTask.FromResult(true);
        }

        if (AllOpenWindowsCanCloseNow())
        {
            MarkAllOpenWindowsClosed();
            return ValueTask.FromResult(true);
        }

        return EvaluateCoordinatedCloseAsync(cancellationToken);
    }

    internal void RequestGuardedQuitFromUser()
    {
        if (_hosts.Count == 0)
        {
            if (!_shutdownCts.IsCancellationRequested)
            {
                _shutdownCts.Cancel();
            }

            return;
        }

        ValueTask<bool> task = RequestQuitGuardedAsync();
        if (!task.IsCompleted)
        {
            _ = AwaitCoordinatedCloseAsync(task);
        }
    }

    private bool AllOpenWindowsCanCloseNow()
    {
        for (int i = 0; i < _hosts.Count; i++)
        {
            if (!_hosts[i].IsClosed && !_hosts[i].CanCloseNowFastPath())
            {
                return false;
            }
        }

        return true;
    }

    private void MarkAllOpenWindowsClosed()
    {
        _restorationHostSource?.FlushSnapshot();
        _crashHookInstaller?.Dispose();
        _crashHookInstaller = null;
        BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);

        for (int i = _hosts.Count - 1; i >= 0; i--)
        {
            _hosts[i].MarkClosedForTeardown();
        }
    }

    private async ValueTask<bool> EvaluateCoordinatedCloseAsync(CancellationToken cancellationToken)
    {
        if (_coordinatedCloseInFlight)
        {
            return false;
        }

        _coordinatedCloseInFlight = true;
        try
        {
            MacOsWindowHost[] snapshot = _hosts.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                MacOsWindowHost candidate = snapshot[i];
                if (candidate.IsClosed)
                {
                    continue;
                }

                bool allow = await candidate.EvaluateCloseGuardOnlyAsync(cancellationToken).ConfigureAwait(false);
                if (!allow)
                {
                    return false;
                }
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].MarkClosedForTeardown();
            }

            return true;
        }
        finally
        {
            _coordinatedCloseInFlight = false;
        }
    }

    private static async Task AwaitCoordinatedCloseAsync(ValueTask<bool> task)
    {
        try
        {
            _ = await task.ConfigureAwait(false);
        }
        catch
        {
            // Keep windows open if a close guard throws.
        }
    }

    private void RunEventLoop()
    {
        // Bootstrap can present synchronously. A retry must cross the first AppKit wait.
        bool crossedWait = false;
        while (_hosts.Count > 0 && !_shutdownCts.IsCancellationRequested)
        {
            for (int i = 0; i < _hosts.Count; i++)
                _hosts[i].RecoverySnapshot = crossedWait ? _hosts[i].Controller.Recovery.Ticket : 0;
            DrainManagerActions();
            TeardownClosedHosts();
            if (_hosts.Count == 0)
            {
                break;
            }

            // Coalesce any already-queued AppKit events (pointer/scroll bursts) before rendering dirty windows.
            bool preAnyDirty = false;
            for (int i = 0; i < _hosts.Count; i++)
            {
                if (_hosts[i].Controller.IsDirty)
                {
                    preAnyDirty = true;
                    break;
                }
            }

            if (preAnyDirty)
            {
                WaitAndPumpSharedEvents(0.0);
                TeardownClosedHosts();
                if (_hosts.Count == 0)
                {
                    break;
                }
            }

            long nowTicks = Stopwatch.GetTimestamp();
            bool anyAnimating = false;
            bool anyDirty = false;
            bool anyRenderSkipped = false;
            double maxFrameMs = 0.0;
            float minGestureDelay = -1f;

            for (int i = 0; i < _hosts.Count; i++)
            {
                MacOsWindowHost host = _hosts[i];
                if (host.ShouldClose)
                {
                    continue;
                }

                _ = host.PumpTick(nowTicks, out bool skipped, out double elapsedMs);
                if (skipped)
                {
                    anyRenderSkipped = true;
                }

                if (elapsedMs > maxFrameMs)
                {
                    maxFrameMs = elapsedMs;
                }

                if (host.Controller.HasActiveAnimations)
                {
                    anyAnimating = true;
                }

                if (host.Controller.IsDirty)
                {
                    anyDirty = true;
                }

                float delay = host.Controller.NextGestureTimerDelaySeconds;
                if (delay >= 0f && (minGestureDelay < 0f || delay < minGestureDelay))
                {
                    minGestureDelay = delay;
                }
            }

            TeardownClosedHosts();
            if (_hosts.Count == 0)
            {
                break;
            }

            double? waitTimeout;
            if (anyAnimating)
            {
                waitTimeout = anyRenderSkipped || maxFrameMs < 2.0 ? 0.008 : 0.0;
            }
            else if (anyDirty)
            {
                waitTimeout = anyRenderSkipped ? 0.05 : 0.0;
            }
            else
            {
                waitTimeout = minGestureDelay >= 0f ? minGestureDelay : null;
            }

            for (int i = 0; i < _hosts.Count; i++)
            {
                var pump = _hosts[i].Controller.Recovery;
                if (pump.Ticket != 0)
                    waitTimeout = Math.Min(waitTimeout ?? double.MaxValue, pump.DelayMilliseconds / 1000.0);
            }

            long waitStart = Stopwatch.GetTimestamp();
            WaitAndPumpSharedEvents(waitTimeout);
            crossedWait = true;

            if (!anyAnimating && minGestureDelay >= 0f)
            {
                long afterWait = Stopwatch.GetTimestamp();
                float waitedSec = (float)Stopwatch.GetElapsedTime(waitStart, afterWait).TotalSeconds;
                for (int i = 0; i < _hosts.Count; i++)
                {
                    _hosts[i].TickGestureTimersAfterWait(waitedSec, afterWait);
                }
            }
        }
    }

    private void WaitAndPumpSharedEvents(double? timeoutSeconds)
    {
        if (_hosts.Count == 0)
        {
            return;
        }

        MacOsWindowBackend pumpBackend = (_keyHost is { IsClosed: false } ? _keyHost : _hosts[0]).Backend;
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
                if (_hosts.Count == 0 || _shutdownCts.IsCancellationRequested)
                {
                    break;
                }

                ev = ObjCRuntime.MsgSend_NextEvent(nsApp, pumpBackend.SelNextEvent, NsEventMaskAny, 0, pumpBackend.DefaultRunLoopMode, true);
            }

            if (processedAny)
            {
                ObjCRuntime.MsgSend_Void(nsApp, pumpBackend.SelUpdateWindows);
            }

            DrainManagerActions();
            for (int i = 0; i < _hosts.Count; i++)
            {
                _hosts[i].Backend.DrainMainThreadActions();
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private void RouteSingleAppKitEvent(nint nsApp, MacOsWindowBackend fallbackPumpBackend, nint ev)
    {
        nint selType = ObjCRuntime.RegisterSelector("type");
        ulong evType = ObjCRuntime.MsgSend_Ulong(ev, selType);
        if (evType == 15) // NSEventTypeApplicationDefined (wakeup)
        {
            // Clear _wakeupPending across ALL hosts so background windows never latch permanently at 1.
            for (int i = 0; i < _hosts.Count; i++)
            {
                _hosts[i].Backend.ClearWakeupPending();
            }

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

        // Non-Ravia NSWindow (NSOpenPanel, NSSavePanel, NSPrintPanel, Touch ID sheet): pass straight to AppKit untouched!
        ObjCRuntime.MsgSend_Void_IntPtr(nsApp, fallbackPumpBackend.SelSendEvent, ev);
    }

    private void TeardownClosedHosts()
    {
        _restorationHostSource?.FlushSnapshot();
        _crashHookInstaller?.Dispose();
        _crashHookInstaller = null;
        BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);

        for (int i = _hosts.Count - 1; i >= 0; i--)
        {
            MacOsWindowHost host = _hosts[i];
            if (!host.ShouldClose)
            {
                continue;
            }

            _hosts.RemoveAt(i);
            bool wasMain = host.IsMainWindow;
            if (ReferenceEquals(_keyHost, host))
            {
                _keyHost = _hosts.Count > 0 ? _hosts[^1] : null;
            }

            if (ReferenceEquals(_mainHost, host))
            {
                _mainHost = null;
            }

            host.Dispose();
            WindowClosed?.Invoke(host);

            if (wasMain && host.ForceTeardownChildren && ShutdownMode == WindowShutdownMode.OnMainWindowClose)
            {
                for (int j = _hosts.Count - 1; j >= 0; j--)
                {
                    _hosts[j].MarkClosedForTeardown();
                }

                // Tear down remaining secondary windows cleanly on this same pass (explicit force-close).
                TeardownClosedHosts();
                return;
            }
        }
    }

    private void DrainManagerActions()
    {
        while (true)
        {
            Action? next = null;
            lock (_mainThreadQueueLock)
            {
                if (_managerActions.Count > 0)
                {
                    next = _managerActions.Dequeue();
                }
            }

            if (next is null)
            {
                break;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                next();
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        if (!_shutdownCts.IsCancellationRequested)
        {
            _shutdownCts.Cancel();
        }

        _restorationHostSource?.FlushSnapshot();
        _crashHookInstaller?.Dispose();
        _crashHookInstaller = null;
        BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);

        for (int i = _hosts.Count - 1; i >= 0; i--)
        {
            MacOsWindowHost host = _hosts[i];
            _hosts.RemoveAt(i);
            host.Dispose();
        }

        _mainHost = null;
        _keyHost = null;

        RaviaApp.DisposePluginsReverse(_pluginDisposables);
        (_bridge as IDisposable)?.Dispose();
        _bridge = null;
        _sharedExternalTextures?.Dispose();
        _sharedExternalTextures = null;
        _appLifecycleOwner?.ReleaseAppWideResources();
        _appLifecycleOwner = null;
        _appAppleHostHooks = null;
        _appDeepLinkSource = null;
        _restorationHostSource?.Dispose();
        _restorationHostSource = null;
        _shutdownCts.Dispose();
    }

    private MacOsWindowHost? ActiveHost =>
        _keyHost is { IsClosed: false } ? _keyHost
        : _mainHost is { IsClosed: false } ? _mainHost
        : _hosts.Count > 0 ? _hosts[0] : null;

    private sealed class ManagerBridgeHostContext(MacOsWindowManager owner) : IBridgeHostContext
    {
        public nint WindowHandle => owner.ActiveHost?.Backend.WindowHandle ?? 0;
        public nint ViewHandle => owner.ActiveHost?.Backend.ViewHandle ?? 0;
        public nint ApplicationHandle => owner._appLifecycleOwner?.ApplicationHandle ?? owner.ActiveHost?.Backend.ApplicationHandle ?? 0;
        public string ApplicationTitle => owner._primaryOptions.Title;
        public bool IsMainThread => Environment.CurrentManagedThreadId == owner._mainThreadId;
        public CancellationToken ShutdownToken => owner._shutdownCts.Token;

        public void PostMainThreadAction(Action action) => _ = owner.TryPostManagerAction(action);

        public bool TryPostMainThreadAction(Action action) => owner.TryPostManagerAction(action);

        public void RequestClose() => owner.RequestGuardedQuitFromUser();

        public void GetLogicalContentSize(out float width, out float height)
        {
            MacOsWindowHost? active = owner.ActiveHost;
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
            if (owner._sharedExternalTextures is TExtension sharedTextures)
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

            MacOsWindowHost? host = owner.ActiveHost;
            if (host is not null && host.Backend.BridgeHostContext.TryGetHostExtension(out extension))
            {
                return true;
            }

            extension = null;
            return false;
        }
    }

    private sealed class ManagerDiagnosticsDispatcher(MacOsWindowBackend backend, MacOsWindowManager manager) : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => true;
        public bool IsUiThread => backend.IsMainThread;
        public bool CanResizeWindow => true;

        public bool TryPost(Action callback) =>
            manager.TryPostManagerAction(() =>
            {
                callback();
                manager.WakeEventLoop();
            });

        public void ResizeWindow(float logicalWidth, float logicalHeight) =>
            backend.SetContentSize(logicalWidth, logicalHeight);
    }
}
