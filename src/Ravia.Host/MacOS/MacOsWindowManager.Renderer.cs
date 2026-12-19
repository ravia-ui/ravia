using System.Diagnostics.CodeAnalysis;
using Ravia.Gpu;

namespace Ravia.Host.MacOS;

internal sealed partial class MacOsWindowManager
{
    private RaviaRendererSelectionResult _primaryRendererSelection;
    private bool _hasPrimaryRendererSelection;
    private RaviaDiagnosticsRendererStartupSummary? _primaryRendererStartupSummary;

    internal RaviaRendererSelectionResult PrimaryRendererSelection => _primaryRendererSelection;

    internal RaviaDiagnosticsRendererStartupSummary? PrimaryRendererStartupSummary => _primaryRendererStartupSummary;

    private RaviaRendererResolution ResolvePrimaryRendererPolicy() =>
        RaviaRendererCli.ResolvePolicy(
            _primaryOptions.RendererMode,
            _appConfig.ResolveCommandLineArgs(),
            Environment.GetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName));

    private IRendererFailureReporter ResolvePrimaryFailureReporter() =>
        _appConfig.ResolveFailureReporter(isInteractiveSession: true);

    /// <summary>
    /// Validates pre-window <see cref="RaviaRendererMode.SoftwareOnly"/> compilation state so
    /// uncompiled CPU builds fail cleanly before allocating or flashing an <c>NSWindow</c> (<c>M14</c> <c>D7b</c>).
    /// </summary>
    internal static bool TryCheckPreWindowSoftwareCompiled(
        in RaviaRendererResolution preResolution,
        bool isSoftwareCompiled,
        out RaviaRendererFailureInfo failure,
        out RaviaRendererAttemptRecord attempt)
    {
        if (preResolution.EffectiveMode == RaviaRendererMode.SoftwareOnly && !isSoftwareCompiled)
        {
            attempt = new RaviaRendererAttemptRecord(
                AttemptIndex: 0u,
                BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                FailureStage: RaviaRendererFailureStage.UnsupportedMode,
                StatusCode: (uint)RaviaStatus.Unsupported,
                Succeeded: false,
                IsFallbackAdapter: false);
            failure = new RaviaRendererFailureInfo(
                RequestedMode: preResolution.RequestedMode,
                FailureStage: RaviaRendererFailureStage.UnsupportedMode,
                StatusCode: (uint)RaviaStatus.Unsupported,
                AttemptCount: 1,
                Summary: "Built-in CPU software renderer is not compiled into this build.",
                Detail: "Built-in CPU software renderer feature is disabled (IsSoftwareCompiled == false).");
            return false;
        }

        attempt = default;
        failure = default;
        return true;
    }

    /// <summary>
    /// Deterministic, unit-testable coordinator for primary startup policy check, window creation,
    /// selection, pre-report unattached-window disposal, and single-owner failure reporting (<c>M14</c> <c>D7b</c>).
    /// </summary>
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
        where TBackend : class
    {
        backend = null;
        selection = default;

        if (!TryCheckPreWindowSoftwareCompiled(
            in preResolution,
            isSoftwareCompiled,
            out RaviaRendererFailureInfo preFailure,
            out RaviaRendererAttemptRecord preAttempt))
        {
            Span<RaviaRendererAttemptRecord> preAttempts = stackalloc RaviaRendererAttemptRecord[1];
            preAttempts[0] = preAttempt;
            failureReporter.ReportTerminalFailure(in preFailure, preAttempts, isInteractiveSession: true);
            return false;
        }

        bool createMetalLayer = preResolution.EffectiveMode != RaviaRendererMode.SoftwareOnly;
        TBackend createdBackend = createBackend(createMetalLayer);
        IRendererStartupProbe? probe = null;
        bool backendDisposed = false;
        try
        {
            ViewportMetrics metrics = getMetrics(createdBackend);
            var request = new RaviaRendererSelectionRequest(
                AppRequestedMode: preResolution.RequestedMode,
                PhysicalWidth: metrics.PhysicalWidth,
                PhysicalHeight: metrics.PhysicalHeight,
                DpiScale: metrics.DpiScale,
                MaxImageCacheBytes: maxImageCacheBytes,
                RequireCpuPresenter: true,
                InheritedBackend: null,
                InheritedPolicyResolution: preResolution);

            Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
            probe = createProbe(createdBackend);
            selection = RaviaRendererSelector.Select(probe, in request, attempts, out int attemptCount);
            if (!selection.Succeeded)
            {
                if (probe is IDisposable disposableProbe)
                {
                    disposableProbe.Dispose();
                    probe = null;
                }

                backendDisposed = true;
                disposeUnattachedBackend(createdBackend);
                RaviaRendererFailureInfo failure = BuildTerminalFailure(in selection, in preResolution);
                failureReporter.ReportTerminalFailure(in failure, attempts[..attemptCount], isInteractiveSession: true);
                return false;
            }

            backend = createdBackend;
            return true;
        }
        catch
        {
            if (probe is IDisposable disposableProbe)
            {
                disposableProbe.Dispose();
            }

            if (!backendDisposed)
            {
                disposeUnattachedBackend(createdBackend);
            }

            throw;
        }
    }

    /// <summary>
    /// Records the resolved primary-window renderer selection so subsequent secondary windows inherit
    /// its backend without re-probing <c>wgpu</c> (<c>M14</c> <c>D7b</c>), and optionally captures startup
    /// attempts for live diagnostics when <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is <c>true</c>.
    /// </summary>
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

    /// <summary>
    /// Deterministic, unit-testable instance coordinator for secondary-window backend inheritance
    /// shared directly with <see cref="CreateSecondaryBackendAndSession"/>: derives
    /// <see cref="RaviaRendererSelectionRequest.CreateForSecondaryWindow"/> from this manager's
    /// recorded primary selection, creates the secondary backend without <c>CAMetalLayer</c> when
    /// <see cref="RaviaRendererBackendKind.BuiltInCpu"/> is inherited, and on failure disposes the
    /// unattached backend and throws <see cref="RaviaRendererSelectionException"/> without invoking
    /// this manager's configured <see cref="IRendererFailureReporter"/> (<c>M14</c> <c>D7b</c>).
    /// </summary>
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
        where TProbe : class, IRendererStartupProbe
    {
        bool createMetalLayer = !_hasPrimaryRendererSelection ||
            _primaryRendererSelection.RendererInfo.ActiveBackend != RaviaRendererBackendKind.BuiltInCpu;
        TBackend createdBackend = createBackend(createMetalLayer);
        TProbe? probe = null;
        bool backendDisposed = false;
        try
        {
            ViewportMetrics initialMetrics = getMetrics(createdBackend);
            RaviaRendererSelectionRequest request = _hasPrimaryRendererSelection
                ? RaviaRendererSelectionRequest.CreateForSecondaryWindow(
                    in _primaryRendererSelection,
                    initialMetrics.PhysicalWidth,
                    initialMetrics.PhysicalHeight,
                    initialMetrics.DpiScale,
                    winOpts.MaxImageCacheBytes,
                    requireCpuPresenter: true)
                : new RaviaRendererSelectionRequest(
                    AppRequestedMode: winOpts.RendererMode,
                    PhysicalWidth: initialMetrics.PhysicalWidth,
                    PhysicalHeight: initialMetrics.PhysicalHeight,
                    DpiScale: initialMetrics.DpiScale,
                    MaxImageCacheBytes: winOpts.MaxImageCacheBytes,
                    RequireCpuPresenter: true);

            Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
            probe = createProbe(createdBackend, initialMetrics);
            selection = RaviaRendererSelector.Select(probe, in request, attempts, out _);
            if (!selection.Succeeded)
            {
                if (probe is IDisposable disposableProbe)
                {
                    disposableProbe.Dispose();
                    probe = null;
                }

                backendDisposed = true;
                disposeUnattachedBackend(createdBackend);
                RaviaRendererResolution secondaryRes = selection.PolicyResolution;
                RaviaRendererFailureInfo failure = BuildTerminalFailure(in selection, in secondaryRes);
                throw new RaviaRendererSelectionException(failure);
            }

            session = takeSession(probe, selection, initialMetrics.DpiScale);
            if (probe is IDisposable completedProbe)
            {
                completedProbe.Dispose();
                probe = null;
            }

            return createdBackend;
        }
        catch
        {
            if (probe is IDisposable disposableProbe)
            {
                disposableProbe.Dispose();
            }

            if (!backendDisposed)
            {
                disposeUnattachedBackend(createdBackend);
            }

            throw;
        }
    }

    [ExcludeFromCodeCoverage]
    private bool TryInitializePrimaryBackendAndSession(
        out MacOsWindowBackend? primaryBackend,
        out RaviaGpuContext? primaryGpuContext,
        out MacOsWindowRendererSession? primarySession)
    {
        primaryBackend = null;
        primaryGpuContext = null;
        primarySession = null;

        RaviaRendererResolution preResolution = ResolvePrimaryRendererPolicy();
        IRendererFailureReporter failureReporter = ResolvePrimaryFailureReporter();
        bool softwareCompiled = RaviaApp.QueryIsSoftwareCompiledSafe();

        if (!TryCheckPreWindowSoftwareCompiled(
            in preResolution,
            softwareCompiled,
            out RaviaRendererFailureInfo preFailure,
            out RaviaRendererAttemptRecord preAttempt))
        {
            Span<RaviaRendererAttemptRecord> preAttempts = stackalloc RaviaRendererAttemptRecord[1];
            preAttempts[0] = preAttempt;
            failureReporter.ReportTerminalFailure(in preFailure, preAttempts, isInteractiveSession: true);
            return false;
        }

        _sharedExternalTextures = new ExternalTextureHost(TryPostManagerAction, _externalTextureStagingBytes);
        bool createMetalLayer = preResolution.EffectiveMode != RaviaRendererMode.SoftwareOnly;
        var backend = new MacOsWindowBackend(
            _primaryOptions,
            isPrimaryWindow: true,
            deferAppWideTeardownToManager: true,
            createMetalLayer: createMetalLayer);
        RaviaGpuContext? gpuContext = null;
        MacOsWindowRendererSession? session = null;
        try
        {
            backend.AttachExternalTextureHost(_sharedExternalTextures);
            _appLifecycleOwner = backend;
            _appAppleHostHooks = backend.AppleHostHooks;
            _appDeepLinkSource = backend.DeepLinkHostSource;

            gpuContext = new RaviaGpuContext();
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
            using var probe = new MacOsRendererStartupProbe(backend, _primaryOptions, initialMetrics);
            RaviaRendererSelectionResult selection = RaviaRendererSelector.Select(probe, in request, attempts, out int attemptCount);
            if (!selection.Succeeded)
            {
                probe.Dispose();
                gpuContext.Dispose();
                backend.Dispose();

                RaviaRendererFailureInfo failure = BuildTerminalFailure(in selection, in preResolution);
                failureReporter.ReportTerminalFailure(in failure, attempts[..attemptCount], isInteractiveSession: true);
                return false;
            }

            session = probe.TakeSession(gpuContext, in selection, initialMetrics.DpiScale);
            RecordPrimaryRendererSelection(in selection, attempts[..attemptCount]);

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

    [ExcludeFromCodeCoverage]
    private void CreateSecondaryBackendAndSession(
        WindowOptions winOpts,
        out MacOsWindowBackend secondaryBackend,
        out RaviaGpuContext secondaryGpuContext,
        out MacOsWindowRendererSession secondarySession)
    {
        RaviaGpuContext? gpuContext = null;
        MacOsWindowRendererSession? session = null;
        MacOsWindowBackend? backend = null;
        try
        {
            backend = RunSecondaryStartupSequence(
                winOpts,
                createBackend: createMetalLayer => new MacOsWindowBackend(
                    winOpts,
                    isPrimaryWindow: false,
                    deferAppWideTeardownToManager: false,
                    createMetalLayer: createMetalLayer),
                disposeUnattachedBackend: unattached => unattached.Dispose(),
                getMetrics: created => created.CurrentMetrics,
                createProbe: (created, metrics) => new MacOsRendererStartupProbe(created, winOpts, metrics),
                takeSession: (probe, selection, dpiScale) =>
                {
                    gpuContext = new RaviaGpuContext();
                    session = probe.TakeSession(gpuContext, in selection, dpiScale);
                    return session;
                },
                out secondarySession,
                out _);
            secondaryBackend = backend;
            secondaryGpuContext = gpuContext!;
        }
        catch
        {
            session?.Dispose();
            gpuContext?.Dispose();
            backend?.Dispose();
            throw;
        }
    }

    private static RaviaRendererFailureInfo BuildTerminalFailure(
        in RaviaRendererSelectionResult selection,
        in RaviaRendererResolution resolution) =>
        selection.Failure ?? new RaviaRendererFailureInfo(
            RequestedMode: resolution.RequestedMode,
            FailureStage: RaviaRendererFailureStage.AllBackendsFailed,
            StatusCode: (uint)RaviaStatus.GpuInitFailed,
            AttemptCount: selection.TotalAttempts,
            Summary: "Renderer startup failed.");
}
