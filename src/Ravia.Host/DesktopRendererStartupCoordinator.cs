using System.Globalization;
using System.Text;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Shared, OS-independent desktop renderer startup, secondary-window backend inheritance,
/// native GPU failure formatting, and CPU resize clamping helpers (<c>M9.1D</c> / <c>M14</c>).
/// </summary>
internal static class DesktopRendererStartupCoordinator
{
    private const uint WgpuDeviceTypeCpu = 4u;

    /// <summary>
    /// Validates pre-window <see cref="RaviaRendererMode.SoftwareOnly"/> compilation state and managed
    /// permission policy so disallowed CPU builds fail cleanly before allocating or flashing a native OS window.
    /// </summary>
    internal static bool TryCheckPreWindowSoftwareCompiled(
        in RaviaRendererResolution preResolution,
        bool isSoftwareCompiled,
        out RaviaRendererFailureInfo failure,
        out RaviaRendererAttemptRecord attempt) =>
        TryCheckPreWindowSoftwareAllowed(
            in preResolution,
            isSoftwareCompiled,
            RaviaSoftwareRendererPolicy.Current,
            out failure,
            out attempt);

    /// <summary>
    /// Validates pre-window <see cref="RaviaRendererMode.SoftwareOnly"/> compilation state and an explicit
    /// <see cref="RaviaSoftwareRendererPolicyState"/>, reporting managed policy separately from compiled support.
    /// </summary>
    internal static bool TryCheckPreWindowSoftwareAllowed(
        in RaviaRendererResolution preResolution,
        bool isSoftwareCompiled,
        RaviaSoftwareRendererPolicyState softwarePolicy,
        out RaviaRendererFailureInfo failure,
        out RaviaRendererAttemptRecord attempt)
    {
        if (preResolution.EffectiveMode == RaviaRendererMode.SoftwareOnly)
        {
            if (!isSoftwareCompiled)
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

            if (!softwarePolicy.IsDirectCreationAllowed)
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
                    Summary: RaviaSoftwareRendererPolicy.FormatDisabledSummary(softwarePolicy, forHostAutomaticFallback: false),
                    Detail: RaviaSoftwareRendererPolicy.FormatDisabledDetail(softwarePolicy, forHostAutomaticFallback: false));
                return false;
            }
        }

        attempt = default;
        failure = default;
        return true;
    }

    /// <summary>
    /// Deterministic, unit-testable coordinator for primary startup policy check, window creation,
    /// selection, pre-report unattached-window disposal, and single-owner failure reporting.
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
        where TBackend : class =>
        TryRunPrimaryStartupSequence(
            in preResolution,
            isSoftwareCompiled,
            RaviaSoftwareRendererPolicy.Current,
            failureReporter,
            createBackend,
            disposeUnattachedBackend,
            createProbe,
            getMetrics,
            maxImageCacheBytes,
            out backend,
            out selection);

    /// <summary>
    /// Deterministic, unit-testable coordinator for primary startup policy check with an explicit
    /// <see cref="RaviaSoftwareRendererPolicyState"/>, window creation, selection, pre-report disposal,
    /// and single-owner failure reporting.
    /// </summary>
    internal static bool TryRunPrimaryStartupSequence<TBackend>(
        in RaviaRendererResolution preResolution,
        bool isSoftwareCompiled,
        RaviaSoftwareRendererPolicyState softwarePolicy,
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

        if (!TryCheckPreWindowSoftwareAllowed(
            in preResolution,
            isSoftwareCompiled,
            softwarePolicy,
            out RaviaRendererFailureInfo preFailure,
            out RaviaRendererAttemptRecord preAttempt))
        {
            Span<RaviaRendererAttemptRecord> preAttempts = stackalloc RaviaRendererAttemptRecord[1];
            preAttempts[0] = preAttempt;
            failureReporter.ReportTerminalFailure(in preFailure, preAttempts, isInteractiveSession: true);
            return false;
        }

        bool createGpuSurface = preResolution.EffectiveMode != RaviaRendererMode.SoftwareOnly;
        TBackend createdBackend = createBackend(createGpuSurface);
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
    /// Deterministic coordinator for secondary-window backend inheritance: derives
    /// <see cref="RaviaRendererSelectionRequest.CreateForSecondaryWindow"/> from the recorded primary
    /// selection, skips GPU surface creation when <see cref="RaviaRendererBackendKind.BuiltInCpu"/> is
    /// inherited, and on failure disposes the unattached backend before throwing
    /// <see cref="RaviaRendererSelectionException"/> without invoking any modal failure dialog.
    /// </summary>
    internal static TBackend RunSecondaryStartupSequence<TBackend, TProbe, TSession>(
        bool hasPrimarySelection,
        in RaviaRendererSelectionResult primarySelection,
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
        bool createGpuSurface = !hasPrimarySelection ||
            primarySelection.RendererInfo.ActiveBackend != RaviaRendererBackendKind.BuiltInCpu;
        TBackend createdBackend = createBackend(createGpuSurface);
        TProbe? probe = null;
        bool backendDisposed = false;
        try
        {
            ViewportMetrics initialMetrics = getMetrics(createdBackend);
            RaviaRendererSelectionRequest request = hasPrimarySelection
                ? RaviaRendererSelectionRequest.CreateForSecondaryWindow(
                    in primarySelection,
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

    internal static RaviaRendererFailureInfo BuildTerminalFailure(
        in RaviaRendererSelectionResult selection,
        in RaviaRendererResolution resolution) =>
        selection.Failure ?? new RaviaRendererFailureInfo(
            RequestedMode: resolution.RequestedMode,
            FailureStage: RaviaRendererFailureStage.AllBackendsFailed,
            StatusCode: (uint)RaviaStatus.GpuInitFailed,
            AttemptCount: selection.TotalAttempts,
            Summary: "Renderer startup failed.");

    internal static bool IsFallbackGpuReport(
        in RaviaGpuSelectionReport report,
        ReadOnlySpan<RaviaAdapterAttemptInfo> nativeAttempts)
    {
        if (report.SelectedBackend == RaviaRendererBackendKind.SystemSoftwareGpu ||
            report.SelectedWgpuDeviceType == WgpuDeviceTypeCpu)
        {
            return true;
        }

        int count = Math.Min((int)report.AttemptCount, nativeAttempts.Length);
        for (int i = 0; i < count; i++)
        {
            RaviaAdapterAttemptFlags flags = nativeAttempts[i].Flags;
            if ((flags & RaviaAdapterAttemptFlags.Succeeded) != 0 &&
                (flags & RaviaAdapterAttemptFlags.FallbackAdapter) != 0)
            {
                return true;
            }
        }

        return false;
    }

    internal static string FormatNativeFailureDetail(
        in RaviaGpuSelectionReport report,
        ReadOnlySpan<RaviaAdapterAttemptInfo> nativeAttempts,
        RaviaStatus status)
    {
        int count = Math.Min((int)report.AttemptCount, nativeAttempts.Length);
        if (count <= 0)
        {
            return $"Native GPU probe failed ({report.TerminalFailureStage}, status={status}).";
        }

        var sb = new StringBuilder(192);
        sb.Append("Native GPU attempts (")
            .Append(report.AttemptCount.ToString(CultureInfo.InvariantCulture))
            .Append("): ");
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                sb.Append("; ");
            }

            RaviaAdapterAttemptInfo attempt = nativeAttempts[i];
            sb.Append('#').Append(attempt.AttemptIndex.ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append((RaviaRendererBackendKind)attempt.BackendKind)
                .Append(" stage=").Append((RaviaRendererFailureStage)attempt.FailureStage)
                .Append(" status=").Append(attempt.Status)
                .Append(" devType=").Append(attempt.WgpuDeviceType.ToString(CultureInfo.InvariantCulture));
            if (attempt.VendorId != 0 || attempt.DeviceId != 0)
            {
                sb.Append(" pci=0x").Append(attempt.VendorId.ToString("X4", CultureInfo.InvariantCulture))
                    .Append(":0x").Append(attempt.DeviceId.ToString("X4", CultureInfo.InvariantCulture));
            }

            if ((attempt.Flags & RaviaAdapterAttemptFlags.FallbackAdapter) != 0)
            {
                sb.Append(" [fallback]");
            }
        }

        return sb.ToString();
    }

    internal static ViewportMetrics ClampMetricsForCpuResize(ViewportMetrics metrics)
    {
        float dpi = float.IsFinite(metrics.DpiScale) && metrics.DpiScale > 0f ? metrics.DpiScale : 1f;
        uint w = Math.Clamp(metrics.PhysicalWidth, 1u, CpuPixelBufferBounds.MaxDimension);
        uint h = Math.Clamp(metrics.PhysicalHeight, 1u, CpuPixelBufferBounds.MaxDimension);
        if (CpuPixelBufferBounds.TryComputeBufferLength(w, h, out _, out _))
        {
            return w == metrics.PhysicalWidth && h == metrics.PhysicalHeight
                ? metrics
                : ViewportMetrics.FromLogical(w / dpi, h / dpi, dpi);
        }

        double maxPixels = CpuPixelBufferBounds.MaxBufferBytes / 4.0;
        double currentPixels = (double)w * h;
        double scale = Math.Sqrt(maxPixels / currentPixels);
        uint clampedW = Math.Clamp((uint)Math.Floor(w * scale), 1u, CpuPixelBufferBounds.MaxDimension);
        uint clampedH = Math.Clamp((uint)Math.Floor(h * scale), 1u, CpuPixelBufferBounds.MaxDimension);
        while (!CpuPixelBufferBounds.TryComputeBufferLength(clampedW, clampedH, out _, out _) &&
               (clampedW > 1u || clampedH > 1u))
        {
            if (clampedW >= clampedH && clampedW > 1u)
            {
                clampedW--;
            }
            else if (clampedH > 1u)
            {
                clampedH--;
            }
        }

        ViewportMetrics result = ViewportMetrics.FromLogical(clampedW / dpi, clampedH / dpi, dpi);
        while (!CpuPixelBufferBounds.TryComputeBufferLength(result.PhysicalWidth, result.PhysicalHeight, out _, out _) &&
               (clampedW > 1u || clampedH > 1u))
        {
            if (clampedW >= clampedH && clampedW > 1u)
            {
                clampedW--;
            }
            else if (clampedH > 1u)
            {
                clampedH--;
            }

            result = ViewportMetrics.FromLogical(clampedW / dpi, clampedH / dpi, dpi);
        }

        return result;
    }
}
