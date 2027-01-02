using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host;

internal sealed partial class DesktopWindowCoordinator
{
    internal void RecordPrimaryRendererSelection(
        in RaviaRendererSelectionResult selection,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts = default)
    {
        _primaryRendererSelection = selection;
        _hasPrimaryRendererSelection = true;
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            _primaryRendererStartupSummary = new RaviaDiagnosticsRendererStartupSummary(
                TotalAttempts: selection.TotalAttempts,
                WgpuProbed: selection.WgpuProbed,
                Attempts: attempts.IsEmpty ? Array.Empty<RaviaRendererAttemptRecord>() : attempts.ToArray());
        }
    }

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
        DesktopRendererStartupCoordinator.RunSecondaryStartupSequence(
            _hasPrimaryRendererSelection,
            in _primaryRendererSelection,
            winOpts,
            createBackend,
            disposeUnattachedBackend,
            getMetrics,
            createProbe,
            takeSession,
            out session,
            out selection);

    internal void InitializeBridgeBeforePrimaryHost(
        SystemColorScheme initialOsScheme,
        out RaviaBridgeServices? raviaBridgeServices)
    {
        ExternalTextureHost sharedTextures = _sharedExternalTextures
            ??= new ExternalTextureHost(TryPostManagerAction, _externalTextureStagingBytes);

        if (_appConfig is { HasAppearanceConfiguration: true })
        {
            _appearanceCoordinator ??= HostAppearanceCoordinator.FromConfiguration(
                _appConfig,
                initialOsScheme: initialOsScheme,
                fallbackLightPalette: null,
                fallbackDarkPalette: null,
                postToUiThread: TryPostManagerAction,
                isUiThread: () => _hooks.EventPump.IsMainThread,
                coalesceNotifications: true);
        }

        if (_appConfig is not null)
        {
            bool hasCustomBridgeFactory = _primaryOptions.BridgeFactory is not null;
            RaviaBridgeServices bridgeServices = RaviaAppConfiguration.ResolveBridgeServices(_primaryOptions.BridgeFactory, _appHostContext);
            if (hasCustomBridgeFactory)
            {
                bridgeServices.RegisterDefaultIfMissing<IWindowManager>(this, ownsLifetime: false);
                bridgeServices.RegisterDefaultIfMissing<IExternalTextureHost>(sharedTextures, ownsLifetime: false);
            }
            else
            {
                bridgeServices.RegisterOrUpdateDefault<IWindowManager>(this, ownsLifetime: false);
                bridgeServices.RegisterOrUpdateDefault<IExternalTextureHost>(sharedTextures, ownsLifetime: false);
            }

            if (_appearanceCoordinator is not null)
            {
                bridgeServices.RegisterOrUpdateDefault(_appearanceCoordinator, ownsLifetime: false);
                bridgeServices.RegisterOrUpdateDefault<IAppearanceService>(_appearanceCoordinator, ownsLifetime: false);
            }

            if (!hasCustomBridgeFactory)
            {
                _hooks.ConfigureDefaultBridgeServices?.Invoke(bridgeServices, _appHostContext);
            }

            RaviaPluginContext pluginContext = _appConfig.ApplyToHost(
                _appHostContext,
                bridgeServices,
                sharedTextures,
                _pluginDisposables,
                _imageFetcherFactory,
                _videoPlayerFactory);
            _imageFetcherFactory = pluginContext.ImageFetcherFactory ?? _imageFetcherFactory;
            _videoPlayerFactory = pluginContext.VideoPlayerFactory ?? _videoPlayerFactory;
            _customNativeHostBackend = pluginContext.NativeHostBackend;
            _bridge = bridgeServices;
            raviaBridgeServices = bridgeServices;
        }
        else if (_primaryOptions.BridgeFactory is not null)
        {
            _bridge = _primaryOptions.BridgeFactory(_appHostContext);
            raviaBridgeServices = _bridge as RaviaBridgeServices;
            raviaBridgeServices?.RegisterOrUpdateDefault<IWindowManager>(this, ownsLifetime: false);
        }
        else
        {
            var fallbackBridge = new RaviaBridgeServices();
            fallbackBridge.RegisterOrUpdateDefault<IWindowManager>(this, ownsLifetime: false);
            fallbackBridge.RegisterOrUpdateDefault<IExternalTextureHost>(sharedTextures, ownsLifetime: false);
            _hooks.ConfigureDefaultBridgeServices?.Invoke(fallbackBridge, _appHostContext);
            fallbackBridge.RegisterDefaultIfMissing<IClipboard>(static () => new InMemoryClipboard());
            _bridge = fallbackBridge;
            raviaBridgeServices = fallbackBridge;
        }
    }

    private bool TryInitializePrimaryBackendAndSession(
        out INativeWindowBackend? primaryBackend,
        out RaviaGpuContext? primaryGpuContext,
        out IDesktopWindowRendererSession? primarySession)
    {
        primaryBackend = null;
        primaryGpuContext = null;
        primarySession = null;

        RaviaRendererResolution preResolution = RaviaRendererCli.ResolvePolicy(
            _primaryOptions.RendererMode,
            _appConfig.ResolveCommandLineArgs(),
            Environment.GetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName));
        IRendererFailureReporter failureReporter = HasExplicitFailureReporter()
            ? _appConfig!.ResolveFailureReporter(isInteractiveSession: true)
            : _hooks.GetDefaultFailureReporter(true);
        bool softwareCompiled = (_hooks.QueryIsSoftwareCompiled ?? RaviaApp.QueryIsSoftwareCompiledSafe)();
        RaviaSoftwareRendererPolicyState softwarePolicy = _hooks.QuerySoftwarePolicy is not null
            ? _hooks.QuerySoftwarePolicy()
            : RaviaSoftwareRendererPolicy.Current;

        if (!DesktopRendererStartupCoordinator.TryCheckPreWindowSoftwareAllowed(
            in preResolution,
            softwareCompiled,
            softwarePolicy,
            out RaviaRendererFailureInfo preFailure,
            out RaviaRendererAttemptRecord preAttempt))
        {
            Span<RaviaRendererAttemptRecord> preAttempts = stackalloc RaviaRendererAttemptRecord[1];
            preAttempts[0] = preAttempt;
            failureReporter.ReportTerminalFailure(in preFailure, preAttempts, isInteractiveSession: true);
            return false;
        }

        _sharedExternalTextures = new ExternalTextureHost(TryPostManagerAction, _externalTextureStagingBytes);
        bool createGpuSurface = preResolution.EffectiveMode != RaviaRendererMode.SoftwareOnly;
        INativeWindowBackend backend = _hooks.CreateBackend(_primaryOptions, true, createGpuSurface);
        RaviaGpuContext? gpuContext = null;
        IDesktopWindowRendererSession? session = null;
        try
        {
            backend.AttachExternalTextureHost(_sharedExternalTextures);
            _hooks.OnPrimaryBackendCreated?.Invoke(backend);

            gpuContext = _hooks.UsesNativeGpuContext ? new RaviaGpuContext() : null;
            ViewportMetrics initialMetrics = backend.CurrentMetrics;
            var request = new RaviaRendererSelectionRequest(
                AppRequestedMode: preResolution.RequestedMode,
                PhysicalWidth: initialMetrics.PhysicalWidth,
                PhysicalHeight: initialMetrics.PhysicalHeight,
                DpiScale: initialMetrics.DpiScale,
                MaxImageCacheBytes: _primaryOptions.MaxImageCacheBytes,
                RequireCpuPresenter: true,
                InheritedBackend: null,
                InheritedPolicyResolution: preResolution);

            Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
            IDesktopRendererStartupProbe? probe = _hooks.CreateStartupProbe(backend, _primaryOptions, initialMetrics);
            try
            {
                RaviaRendererSelectionResult selection = RaviaRendererSelector.Select(probe, in request, attempts, out int attemptCount);
                if (!selection.Succeeded)
                {
                    probe.Dispose();
                    probe = null;
                    gpuContext?.Dispose();
                    backend.Dispose();

                    RaviaRendererFailureInfo failure = DesktopRendererStartupCoordinator.BuildTerminalFailure(in selection, in preResolution);
                    failureReporter.ReportTerminalFailure(in failure, attempts[..attemptCount], isInteractiveSession: true);
                    return false;
                }

                session = probe.TakeSession(gpuContext, in selection, initialMetrics.DpiScale);
                RecordPrimaryRendererSelection(in selection, attempts[..attemptCount]);
            }
            finally
            {
                probe?.Dispose();
            }

            primaryBackend = backend;
            primaryGpuContext = gpuContext;
            primarySession = session;
            return true;
        }
        catch
        {
            session?.Dispose();
            gpuContext?.Dispose();
            backend.Dispose();
            throw;
        }
    }

    private bool HasExplicitFailureReporter() =>
        _appConfig is not null && _appConfig.HasExplicitFailureReporter();

    private DesktopWindowSession OpenSecondaryWindowOnMainThread(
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

        RaviaGpuContext? secondaryGpuContext = null;
        IDesktopWindowRendererSession? secondarySession = null;
        INativeWindowBackend? secondaryBackend = null;
        try
        {
            secondaryBackend = RunSecondaryStartupSequence(
                winOpts,
                createBackend: createGpuSurface => _hooks.CreateBackend(winOpts, false, createGpuSurface),
                disposeUnattachedBackend: static unattached => unattached.Dispose(),
                getMetrics: static created => created.CurrentMetrics,
                createProbe: (created, metrics) => _hooks.CreateStartupProbe(created, winOpts, metrics),
                takeSession: (probe, selection, dpiScale) =>
                {
                    secondaryGpuContext = _hooks.UsesNativeGpuContext ? new RaviaGpuContext() : null;
                    secondarySession = probe.TakeSession(secondaryGpuContext, in selection, dpiScale);
                    return secondarySession;
                },
                out IDesktopWindowRendererSession takenSession,
                out _);
            secondarySession = takenSession;
        }
        catch
        {
            secondarySession?.Dispose();
            secondaryGpuContext?.Dispose();
            secondaryBackend?.Dispose();
            throw;
        }

        DesktopWindowSession host;
        try
        {
            host = new DesktopWindowSession(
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
                secondarySession,
                preserveSceneInitialPalette: rawContent is IRaviaScene rawScene && AppearanceHostWiring.ShouldPreserveSceneInitialPalette(rawScene));
        }
        catch
        {
            secondarySession.Dispose();
            secondaryBackend.Dispose();
            secondaryGpuContext?.Dispose();
            throw;
        }

        _hosts.Add(host);
        _keyHost = host;
        UpdateWakeupTargetSession();
        WindowOpened?.Invoke(host);
        _ = host.TryRenderInitialFrame();
        return host;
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
        CleanupAppWideServicesOnce();
        MarkAllClosedForTeardown(_hosts, reverseOrder: true);
    }

    private void CleanupAppWideServicesOnce()
    {
        if (Interlocked.Exchange(ref _appServicesCleanedUp, 1) != 0)
        {
            return;
        }

        _hooks.FlushAppRestoration?.Invoke();
        _crashHookInstaller?.Dispose();
        _crashHookInstaller = null;
        BackgroundTaskHandlerRegistry.SetActiveHostServices(null, null);
    }

    internal readonly struct UiOrClosedAwaitable(
        DesktopWindowCoordinator coordinator,
        ValueTask<bool> guardTask,
        CancellationToken windowCloseToken,
        Func<bool> onClosedFallback)
    {
        public UiOrClosedAwaiter GetAwaiter() => new(coordinator, guardTask, windowCloseToken, onClosedFallback);
    }

    internal sealed class UiOrClosedAwaiter(
        DesktopWindowCoordinator coordinator,
        ValueTask<bool> guardTask,
        CancellationToken windowCloseToken,
        Func<bool> onClosedFallback) : System.Runtime.CompilerServices.ICriticalNotifyCompletion
    {
        private int _resumed;
        private int _unregistered;
        private bool _completedByClose;
        private Action? _continuation;
        private CancellationTokenRegistration _shutdownReg;
        private CancellationTokenRegistration _windowReg;

        public bool IsCompleted
        {
            get
            {
                if (guardTask.IsCompleted)
                {
                    return true;
                }

                if (coordinator._shutdownToken.IsCancellationRequested || windowCloseToken.IsCancellationRequested)
                {
                    _completedByClose = true;
                    return true;
                }

                return false;
            }
        }

        public bool GetResult() =>
            _completedByClose || !guardTask.IsCompleted
                ? onClosedFallback()
                : guardTask.GetAwaiter().GetResult();

        public void OnCompleted(Action continuation) => UnsafeOnCompleted(continuation);

        public void UnsafeOnCompleted(Action continuation)
        {
            _continuation = continuation;

            try
            {
                _shutdownReg = coordinator._shutdownToken.Register(
                    static obj => ((UiOrClosedAwaiter)obj!).CompleteFromClose(requireUiThread: false),
                    this);

                if (windowCloseToken.CanBeCanceled)
                {
                    _windowReg = windowCloseToken.Register(
                        static obj => ((UiOrClosedAwaiter)obj!).CompleteFromClose(requireUiThread: true),
                        this);
                }
            }
            catch (ObjectDisposedException)
            {
                CompleteFromClose(requireUiThread: false);
                return;
            }

            if (Volatile.Read(ref _resumed) != 0)
            {
                UnregisterOnce();
                return;
            }

            // Capture SynchronizationContext (RaviaUiSynchronizationContext) via default ValueTaskAwaiter
            // so completions during RunEventLoop drain synchronously on the UI thread with zero ThreadPool hops,
            // while _shutdownReg and _windowReg guarantee completion if the window or coordinator shuts down.
            guardTask.GetAwaiter().UnsafeOnCompleted(() =>
            {
                UnregisterOnce();
                if (coordinator.IsMainThread || coordinator._shutdownToken.IsCancellationRequested || windowCloseToken.IsCancellationRequested)
                {
                    ResumeOnce();
                    return;
                }

                if (!coordinator.TryPostManagerAction(ResumeOnce))
                {
                    _completedByClose = true;
                    ResumeOnce();
                }
            });
        }

        private void CompleteFromClose(bool requireUiThread)
        {
            UnregisterOnce();
            if (requireUiThread && !coordinator.IsMainThread && !coordinator._shutdownToken.IsCancellationRequested)
            {
                if (coordinator.TryPostManagerAction(() =>
                {
                    _completedByClose = true;
                    ResumeOnce();
                }))
                {
                    return;
                }
            }

            _completedByClose = true;
            ResumeOnce();
        }

        private void UnregisterOnce()
        {
            if (Interlocked.Exchange(ref _unregistered, 1) == 0)
            {
                _ = _shutdownReg.Unregister();
                _ = _windowReg.Unregister();
            }
        }

        private void ResumeOnce()
        {
            if (Interlocked.Exchange(ref _resumed, 1) == 0)
            {
                _continuation?.Invoke();
            }
        }
    }

    internal UiOrClosedAwaitable AwaitOnUiOrClosed(
        ValueTask<bool> guardTask,
        CancellationToken windowCloseToken,
        Func<bool> onClosedFallback) =>
        new(this, guardTask, windowCloseToken, onClosedFallback);

    private async ValueTask<bool> EvaluateCoordinatedCloseAsync(CancellationToken cancellationToken)
    {
        if (_coordinatedCloseInFlight)
        {
            return false;
        }

        _coordinatedCloseInFlight = true;
        try
        {
            DesktopWindowSession[] snapshot = _hosts.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                DesktopWindowSession candidate = snapshot[i];
                if (candidate.IsClosed)
                {
                    continue;
                }

                bool allow = await AwaitOnUiOrClosed(
                    candidate.EvaluateCloseGuardOnlyAsync(cancellationToken),
                    candidate.ClosedToken,
                    () => candidate.IsClosed);
                if (_shutdownToken.IsCancellationRequested)
                {
                    return AreAllClosed(snapshot);
                }

                if (!allow)
                {
                    return false;
                }
            }

            CleanupAppWideServicesOnce();
            MarkAllClosedForTeardown(snapshot);
            return true;
        }
        finally
        {
            _coordinatedCloseInFlight = false;
        }
    }

    private static bool AreAllClosed(DesktopWindowSession[] snapshot)
    {
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (!snapshot[i].IsClosed)
            {
                return false;
            }
        }

        return true;
    }

    internal static void MarkAllClosedForTeardown(IReadOnlyList<DesktopWindowSession> sessions, bool reverseOrder = false)
    {
        List<Exception>? errors = null;
        if (reverseOrder)
        {
            for (int i = sessions.Count - 1; i >= 0; i--)
            {
                try
                {
                    sessions[i].MarkClosedForTeardown();
                }
                catch (Exception ex)
                {
                    errors ??= new List<Exception>(1);
                    errors.Add(ex);
                }
            }
        }
        else
        {
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    sessions[i].MarkClosedForTeardown();
                }
                catch (Exception ex)
                {
                    errors ??= new List<Exception>(1);
                    errors.Add(ex);
                }
            }
        }

        if (errors is { Count: 1 })
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
        }
        else if (errors is { Count: > 1 })
        {
            throw new AggregateException(errors);
        }
    }

    private static async Task AwaitCoordinatedCloseAsync(ValueTask<bool> task, DesktopWindowCoordinator coordinator)
    {
        try
        {
            _ = await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Keep windows open if a close guard cancels.
        }
        catch (Exception ex)
        {
            // Keep windows open if a close guard throws, and report via diagnostics/crash sink.
            coordinator.ReportTeardownError(ex, "RequestGuardedQuitFromUser");
        }
    }
}
