using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Shared multi-window desktop host coordinator implementing <see cref="IWindowManager"/> over an
/// <see cref="IDesktopEventPump"/>, <see cref="DesktopWindowSession"/>s, and
/// <see cref="DesktopWindowLoopScheduler"/> at 0.0% idle CPU and <c>0 B</c> steady-state GC (<c>M9.1D</c>).
/// </summary>
internal sealed partial class DesktopWindowCoordinator : IWindowManager, IDisposable
{
    private readonly WindowOptions _primaryOptions;
    private readonly RaviaAppConfiguration? _appConfig;
    private readonly DesktopCoordinatorHostHooks _hooks;
    private readonly List<DesktopWindowSession> _hosts = new(4);
    private readonly List<IDisposable> _pluginDisposables = new();
    private readonly Lock _mainThreadQueueLock = new();
    private readonly Queue<Action> _managerActions = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly CancellationToken _shutdownToken;
    private readonly IBridgeHostContext _appHostContext;
    private readonly int _mainThreadId;
    private readonly ulong _externalTextureStagingBytes;

    private IRaviaBridge? _bridge;
    private HostAppearanceCoordinator? _appearanceCoordinator;
    private ExternalTextureHost? _sharedExternalTextures;
    private IRaviaDiagnosticsSession? _diagnosticsSession;
    private RaviaCrashHookInstaller? _crashHookInstaller;
    private Func<IImageFetcher>? _imageFetcherFactory;
    private Func<IVideoPlayerFactory>? _videoPlayerFactory;
    private INativeHostBackend? _customNativeHostBackend;
    private DesktopWindowSession? _mainHost;
    private DesktopWindowSession? _keyHost;
    private DesktopWindowSession? _wakeupTargetSession;
    private RaviaRendererSelectionResult _primaryRendererSelection;
    private bool _hasPrimaryRendererSelection;
    private RaviaDiagnosticsRendererStartupSummary? _primaryRendererStartupSummary;
    private int _nextWindowId = 1;
    private int _hasPendingManagerActions;
    private volatile bool _coordinatedCloseInFlight;
    private int _appServicesCleanedUp;
    private int _disposedFlag;

    internal DesktopWindowCoordinator(
        WindowOptions primaryOptions,
        RaviaAppConfiguration? appConfig,
        DesktopCoordinatorHostHooks hooks)
    {
        ArgumentNullException.ThrowIfNull(hooks);
        _primaryOptions = primaryOptions;
        _appConfig = appConfig;
        _hooks = hooks;
        _shutdownToken = _shutdownCts.Token;
        _mainThreadId = Environment.CurrentManagedThreadId;
        ShutdownMode = primaryOptions.ShutdownMode;
        _externalTextureStagingBytes = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultDesktopStagingBytes;
        _appHostContext = hooks.CreateAppHostContext?.Invoke(this) ?? new DefaultAppBridgeHostContext(this);
    }

    public bool IsSupported => true;
    public WindowShutdownMode ShutdownMode { get; }
    public IRaviaWindow? MainWindow => _mainHost is { IsClosed: false } ? _mainHost : null;
    public IReadOnlyList<IRaviaWindow> Windows => _hosts;

    internal IReadOnlyList<DesktopWindowSession> Sessions => _hosts;
    internal DesktopWindowSession? KeySession => _keyHost is { IsClosed: false } ? _keyHost : null;
    internal DesktopWindowSession? MainSession => _mainHost is { IsClosed: false } ? _mainHost : null;
    internal DesktopWindowSession? WakeupTargetSession => Volatile.Read(ref _wakeupTargetSession);
    internal bool IsMainThread => _hooks.EventPump.IsMainThread;
    internal ExternalTextureHost? SharedExternalTextures => _sharedExternalTextures;
    internal HostAppearanceCoordinator? AppearanceCoordinator => _appearanceCoordinator;
    internal bool HasExplicitAppearanceConfiguration => _appConfig is { HasAppearanceConfiguration: true };
    internal CancellationToken ShutdownToken => _shutdownToken;
    internal int MainThreadId => _mainThreadId;
    internal WindowOptions PrimaryOptions => _primaryOptions;
    internal RaviaRendererSelectionResult PrimaryRendererSelection => _primaryRendererSelection;
    internal RaviaDiagnosticsRendererStartupSummary? PrimaryRendererStartupSummary => _primaryRendererStartupSummary;
    internal bool HasPendingManagerActions => Volatile.Read(ref _hasPendingManagerActions) != 0;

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
        if (Volatile.Read(ref _disposedFlag) != 0 || cancellationToken.IsCancellationRequested || _shutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<IRaviaWindow?>(null);
        }

        if (_hooks.EventPump.IsMainThread)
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

        DesktopWindowSession? primaryHost = null;
        SynchronizationContext? previousSyncContext = SynchronizationContext.Current;
        IRaviaDiagnosticsSession? diagnosticsSession = null;

        try
        {
            if (!TryInitializePrimaryBackendAndSession(
                out INativeWindowBackend? primaryBackend,
                out RaviaGpuContext? primaryGpuContext,
                out IDesktopWindowRendererSession? primarySession))
            {
                return 1;
            }

            try
            {
                InitializeBridgeBeforePrimaryHost(primaryBackend!.CurrentAccessibilityPreferences.SystemColorScheme, out RaviaBridgeServices? rbs);

                bool preservePrimaryScenePalette = AppearanceHostWiring.ShouldPreservePrimaryScenePalette(_appConfig);
                primaryHost = new DesktopWindowSession(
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
                    primaryGpuContext,
                    primarySession!,
                    preserveSceneInitialPalette: preservePrimaryScenePalette);

                _mainHost = primaryHost;
                _keyHost = primaryHost;
                _hosts.Add(primaryHost);
                UpdateWakeupTargetSession();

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
                    primaryGpuContext?.Dispose();
                }

                throw;
            }

            if (RaviaDiagnosticsRegistry.IsSupported && _hooks.CreateDiagnosticsDispatcher is not null)
            {
                diagnosticsSession = RaviaDiagnosticsRegistry.TryAttach(
                    primaryHost.Controller,
                    _hooks.CreateDiagnosticsDispatcher(primaryHost),
                    new RaviaDiagnosticsHostOptions(
                        _primaryOptions.Title,
                        _primaryOptions.DiagnosticsPort,
                        _primaryOptions.DiagnosticsAuthToken,
                        _primaryRendererStartupSummary));
                _diagnosticsSession = diagnosticsSession;
            }

            var uiSyncContext = new RaviaUiSynchronizationContext(
                TryPostManagerAction,
                () => _hooks.EventPump.IsMainThread,
                _shutdownToken,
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
            _diagnosticsSession = null;
            diagnosticsSession?.Dispose();
            SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            Dispose();
        }
    }

    internal void NotifyWindowBecameKey(DesktopWindowSession host)
    {
        if (!host.IsClosed)
        {
            _keyHost = host;
            UpdateWakeupTargetSession();
        }
    }

    private void UpdateWakeupTargetSession()
    {
        DesktopWindowSession? candidate = _keyHost is { IsClosed: false }
            ? _keyHost
            : (_hosts.Count > 0 ? _hosts[0] : null);
        Volatile.Write(ref _wakeupTargetSession, candidate);
    }

    internal void WakeEventLoop() => _hooks.EventPump.Wake();

    internal bool TryPostManagerAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Volatile.Read(ref _disposedFlag) != 0 || _shutdownToken.IsCancellationRequested)
        {
            return false;
        }

        lock (_mainThreadQueueLock)
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || _shutdownToken.IsCancellationRequested)
            {
                return false;
            }

            _managerActions.Enqueue(action);
            Volatile.Write(ref _hasPendingManagerActions, 1);
        }

        WakeEventLoop();
        return true;
    }

    internal void DrainManagerActions()
    {
        // Lock-free fast-path: zero lock acquisition and 0 B GC on steady-state frames.
        if (Volatile.Read(ref _hasPendingManagerActions) == 0)
        {
            return;
        }

        // A producer can keep the appearance drain busy across many batches. Leave actions
        // posted during this batch for the next pump, with the pending flag still armed.
        int remaining;
        lock (_mainThreadQueueLock)
        {
            remaining = _managerActions.Count;
        }

        while (remaining-- > 0)
        {
            Action? next = null;
            lock (_mainThreadQueueLock)
            {
                if (_managerActions.Count > 0)
                {
                    next = _managerActions.Dequeue();
                }

                if (_managerActions.Count == 0)
                {
                    Volatile.Write(ref _hasPendingManagerActions, 0);
                }
            }

            if (next is null)
            {
                break;
            }

            using (_hooks.EventPump.EnterAutoreleasePool())
            {
                next();
            }
        }
    }

    internal ValueTask<bool> CloseMainWindowGuardedAsync(DesktopWindowSession mainHost, CancellationToken cancellationToken)
    {
        if (mainHost.IsClosed)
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

        try
        {
            ValueTask<bool> task = RequestQuitGuardedAsync();
            if (!task.IsCompleted)
            {
                _ = AwaitCoordinatedCloseAsync(task, this);
            }
            else if (task.IsFaulted)
            {
                _ = task.GetAwaiter().GetResult();
            }
        }
        catch (OperationCanceledException)
        {
            // Quit guard canceled; keep windows open.
        }
        catch (Exception ex)
        {
            ReportTeardownError(ex, "RequestGuardedQuitFromUser");
        }
    }

    private void RunEventLoop()
    {
        bool crossedWait = false;
        while (_hosts.Count > 0 && !_shutdownCts.IsCancellationRequested)
        {
            for (int i = 0; i < _hosts.Count; i++)
            {
                _hosts[i].RecoverySnapshot = crossedWait ? _hosts[i].Controller.Recovery.Ticket : 0;
            }

            DrainManagerActions();
            TeardownClosedHosts();
            if (_hosts.Count == 0)
            {
                break;
            }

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
                _hooks.EventPump.WaitAndPumpEvents(0.0);
                DrainManagerActions();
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
                DesktopWindowSession host = _hosts[i];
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

            bool hasRecoveryDeadline = false;
            int minRecoveryDelayMs = int.MaxValue;
            for (int i = 0; i < _hosts.Count; i++)
            {
                SurfaceRecoveryPump pump = _hosts[i].Controller.Recovery;
                if (pump.Ticket != 0)
                {
                    hasRecoveryDeadline = true;
                    if (pump.DelayMilliseconds < minRecoveryDelayMs)
                    {
                        minRecoveryDelayMs = pump.DelayMilliseconds;
                    }
                }
            }

            var summary = new DesktopLoopTickSummary(
                AnyAnimating: anyAnimating,
                AnyDirty: anyDirty,
                AnyRenderSkipped: anyRenderSkipped,
                MaxFrameMs: maxFrameMs,
                MinGestureDelaySeconds: minGestureDelay,
                HasRecoveryDeadline: hasRecoveryDeadline,
                MinRecoveryDelayMs: hasRecoveryDeadline ? minRecoveryDelayMs : 0);

            double? candidateTimeout = DesktopWindowLoopScheduler.ComputeWaitTimeoutSeconds(in summary);
            double? waitTimeout = DesktopWindowLoopScheduler.ResolveWaitTimeoutWithFence(
                _hooks.EventPump,
                candidateTimeout,
                ref _hasPendingManagerActions,
                _hosts);

            long waitStart = Stopwatch.GetTimestamp();
            _hooks.EventPump.WaitAndPumpEvents(waitTimeout);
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

    private void TeardownClosedHosts()
    {
        bool closedAny = false;
        for (int i = _hosts.Count - 1; i >= 0; i--)
        {
            DesktopWindowSession host = _hosts[i];
            if (!host.ShouldClose)
            {
                continue;
            }

            closedAny = true;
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

            UpdateWakeupTargetSession();
            try
            {
                host.Dispose();
            }
            catch (Exception ex)
            {
                ReportTeardownError(ex, "DesktopWindowSession.Dispose");
            }

            try
            {
                WindowClosed?.Invoke(host);
            }
            catch (Exception ex)
            {
                ReportTeardownError(ex, "WindowClosed");
            }

            if (wasMain && host.ForceTeardownChildren && ShutdownMode == WindowShutdownMode.OnMainWindowClose)
            {
                for (int j = _hosts.Count - 1; j >= 0; j--)
                {
                    try
                    {
                        _hosts[j].MarkClosedForTeardown();
                    }
                    catch (Exception ex)
                    {
                        ReportTeardownError(ex, "DesktopWindowSession.MarkClosedForTeardown");
                    }
                }

                TeardownClosedHosts();
                return;
            }
        }

        // Only flush restoration & release app-wide hooks when the last open window actually closes.
        if (closedAny && _hosts.Count == 0)
        {
            CleanupAppWideServicesOnce();
        }
    }

    internal void ReportTeardownError(Exception ex, string source)
    {
        bool reported = false;
        if (_diagnosticsSession is not null)
        {
            try
            {
                _diagnosticsSession.RecordRuntimeError(ex, source);
                reported = true;
            }
            catch
            {
                // Isolate diagnostics sink faults during window teardown.
            }
        }

        if (_crashHookInstaller is not null)
        {
            try
            {
                _crashHookInstaller.CaptureSyncContextFault(ex, source);
                reported = true;
            }
            catch
            {
                // Isolate crash reporter faults during window teardown.
            }
        }

        if (!reported)
        {
            Trace.WriteLine($"[Ravia.Host] Isolated {source} error: {ex}");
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

        CleanupAppWideServicesOnce();

        for (int i = _hosts.Count - 1; i >= 0; i--)
        {
            DesktopWindowSession host = _hosts[i];
            _hosts.RemoveAt(i);
            try
            {
                host.Dispose();
            }
            catch (Exception ex)
            {
                ReportTeardownError(ex, "DesktopWindowSession.Dispose");
            }
        }

        _mainHost = null;
        _keyHost = null;
        Volatile.Write(ref _wakeupTargetSession, null);

        RaviaApp.DisposePluginsReverse(_pluginDisposables);
        _appearanceCoordinator?.Dispose();
        _appearanceCoordinator = null;
        (_bridge as IDisposable)?.Dispose();
        _bridge = null;
        _sharedExternalTextures?.Dispose();
        _sharedExternalTextures = null;
        _hooks.ReleaseAppWideResources?.Invoke();
        _shutdownCts.Dispose();
    }

    private sealed class DefaultAppBridgeHostContext(DesktopWindowCoordinator owner) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => owner._primaryOptions.Title;
        public bool IsMainThread => owner._hooks.EventPump.IsMainThread;
        public CancellationToken ShutdownToken => owner._shutdownToken;
        public void PostMainThreadAction(Action action) => _ = owner.TryPostManagerAction(action);
        public bool TryPostMainThreadAction(Action action) => owner.TryPostManagerAction(action);
        public void RequestClose() => owner.RequestGuardedQuitFromUser();

        public void GetLogicalContentSize(out float width, out float height)
        {
            width = owner._primaryOptions.LogicalWidth;
            height = owner._primaryOptions.LogicalHeight;
        }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (owner._sharedExternalTextures is TExtension sharedTextures)
            {
                extension = sharedTextures;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
