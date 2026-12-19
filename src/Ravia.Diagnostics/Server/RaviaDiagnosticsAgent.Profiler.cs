using System.Text.Json;
using Ravia.Host;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private readonly DiagnosticsProfilerCollector _profiler = new();
    private readonly RaviaDiagnosticsNetworkStore _networkStore = RaviaDiagnosticsNetworkStore.Default;

    /// <inheritdoc />
    public bool IsProfilerRecording => Volatile.Read(ref _activeClientCount) > 0 || IsOverlayActive;

    /// <inheritdoc />
    public bool NeedsPreOverlayLayoutBoxes =>
        _overlayOptions.ShowBoxModel ||
        _overlayOptions.PickMode ||
        _overlayOptions.ShowMemoizationFlash;

    /// <summary>
    /// Fast-path off-UI-thread RPC handler for <c>profiler.getFrames</c> and <c>network.getRequests</c>,
    /// serving directly from lock-protected ring buffers without contending on <c>_rpcLock</c> or the UI thread.
    /// </summary>
    private bool TryHandleOffUiProfilerOrNetworkRpc(string method, JsonElement? rawParams, out JsonElement result)
    {
        if (string.Equals(method, "profiler.getFrames", StringComparison.Ordinal))
        {
            RpcProfilerQueryParams q = ReadOptionalParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcProfilerQueryParams)
                ?? new RpcProfilerQueryParams();
            DiagnosticsProfilerFramesSnapshot snapshot = _profiler.GetFramesSnapshot(
                q.Limit ?? 120,
                q.SinceSequence ?? 0L);
            result = ToElement(snapshot, RaviaDiagnosticsJsonContext.Default.DiagnosticsProfilerFramesSnapshot);
            return true;
        }

        if (string.Equals(method, "network.getRequests", StringComparison.Ordinal))
        {
            RpcNetworkQueryParams q = ReadOptionalParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcNetworkQueryParams)
                ?? new RpcNetworkQueryParams();
            DiagnosticsNetworkSnapshot snapshot = _networkStore.GetSnapshot(
                q.Limit ?? 100,
                q.SinceSequence ?? 0L);
            result = ToElement(snapshot, RaviaDiagnosticsJsonContext.Default.DiagnosticsNetworkSnapshot);
            return true;
        }

        result = default;
        return false;
    }

    private async Task<JsonElement> HandleGetMemoMissesRpcAsync(JsonElement? rawParams, CancellationToken ct)
    {
        RpcProfilerQueryParams q = ReadOptionalParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcProfilerQueryParams)
            ?? new RpcProfilerQueryParams();
        int limit = Math.Clamp(q.Limit ?? 100, 1, ComponentHost.MemoizationMissRingCapacity);
        long sinceSeq = q.SinceSequence ?? 0L;

        DiagnosticsMemoMissSnapshot snapshot = await RunOnUiAsync(() => BuildMemoMissSnapshotOnUi(limit, sinceSeq), ct).ConfigureAwait(false);
        return ToElement(snapshot, RaviaDiagnosticsJsonContext.Default.DiagnosticsMemoMissSnapshot);
    }

    private async Task<JsonElement> HandleGetVramRpcAsync(CancellationToken ct)
    {
        DiagnosticsVramBreakdown vram = await RunOnUiAsync(() => _profiler.CaptureVramBreakdown(_controller), ct).ConfigureAwait(false);
        return ToElement(vram, RaviaDiagnosticsJsonContext.Default.DiagnosticsVramBreakdown);
    }

    private async Task<JsonElement> HandleProfilerResetRpcAsync(CancellationToken ct)
    {
        _profiler.Reset();
        await RunOnUiAsync(() => _controller.Scene.DiagnosticsComponentHost?.ResetMemoProfilingCounters(), ct).ConfigureAwait(false);
        return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
    }

    private JsonElement HandleNetworkClearRpc()
    {
        _networkStore.Clear();
        return ToElement(new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);
    }

    private DiagnosticsMemoMissSnapshot BuildMemoMissSnapshotOnUi(int limit, long sinceSequence)
    {
        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        if (host is null)
        {
            return new DiagnosticsMemoMissSnapshot
            {
                LatestSequence = 0L,
                TotalMemoMissCount = 0L,
                TotalMemoHitCount = 0L,
                Misses = Array.Empty<DiagnosticsMemoMissRecord>(),
            };
        }

        MemoizationMissRecord[] scratch = new MemoizationMissRecord[limit];
        int copied = host.CopyMemoMissRecords(scratch, sinceSequence, out long latestSeq);
        DiagnosticsMemoMissRecord[] dto = copied == 0
            ? Array.Empty<DiagnosticsMemoMissRecord>()
            : new DiagnosticsMemoMissRecord[copied];
        for (int i = 0; i < copied; i++)
        {
            ref readonly MemoizationMissRecord rec = ref scratch[i];
            dto[i] = new DiagnosticsMemoMissRecord
            {
                Sequence = rec.Sequence,
                FrameNumber = rec.FrameNumber,
                ComponentId = rec.ComponentId.Value,
                ParentComponentId = rec.ParentComponentId.Value,
                ComponentTypeName = rec.ComponentType?.Name ?? "Component",
                Reason = rec.Reason,
                NodeCount = rec.NodeCount,
            };
        }

        return new DiagnosticsMemoMissSnapshot
        {
            LatestSequence = latestSeq,
            TotalMemoMissCount = host.TotalMemoMissCount,
            TotalMemoHitCount = host.MemoizedSubtreeHitCount,
            Misses = dto,
        };
    }

    private DiagnosticsServerInfo BuildServerInfo()
    {
        PruneStaleOverridePatchesOnUi();
        ViewportMetrics m = _controller.CurrentMetrics;
        return new DiagnosticsServerInfo(
            ServerVersionString,
            _applicationTitle,
            _boundEndpoint.ToString(),
            ActiveClientCount,
            _dispatcher.IsLiveClockHost,
            _dispatcher.CanResizeWindow,
            m.LogicalWidth,
            m.LogicalHeight,
            m.DpiScale)
        {
            ActiveOverrideCount = _activeOverridePatches.Count,
            LanEnabled = _lanEnabled,
            LanHost = _lanEnabled ? _lanHost : null,
            Renderer = BuildRendererInfoOnUi(),
        };
    }

    private DiagnosticsRendererInfo BuildRendererInfoOnUi()
    {
        RaviaRendererInfo info = _controller.RendererInfo;
        RaviaDiagnosticsRendererStartupSummary? startup = _rendererStartup;
        DiagnosticsRendererAttemptInfo[] attempts = Array.Empty<DiagnosticsRendererAttemptInfo>();
        if (startup is { Attempts: { Length: > 0 } rawAttempts })
        {
            attempts = new DiagnosticsRendererAttemptInfo[rawAttempts.Length];
            for (int i = 0; i < rawAttempts.Length; i++)
            {
                RaviaRendererAttemptRecord rec = rawAttempts[i];
                attempts[i] = new DiagnosticsRendererAttemptInfo
                {
                    AttemptIndex = rec.AttemptIndex,
                    BackendKind = rec.BackendKind,
                    FailureStage = rec.FailureStage,
                    StatusCode = rec.StatusCode,
                    Succeeded = rec.Succeeded,
                    IsFallbackAdapter = rec.IsFallbackAdapter,
                };
            }
        }

        int attemptCount = startup is { } s ? Math.Max(s.TotalAttempts, attempts.Length) : 0;
        bool wgpuProbed = startup is { } summary ? summary.WgpuProbed : info.WgpuInitialized;

        return new DiagnosticsRendererInfo
        {
            RequestedMode = info.RequestedMode,
            ActiveBackend = info.ActiveBackend,
            ActiveCapabilitiesMask = (uint)info.ActiveCapabilities,
            SoftwareCompiled = info.SoftwareCompiled,
            WgpuInitialized = info.WgpuInitialized,
            PreferSystemSoftwareAdapter = info.PreferSystemSoftwareAdapter,
            IgnoredEnvironmentOverride = info.IgnoredEnvironmentOverride,
            LastFailureStage = info.LastFailureStage,
            AdapterName = info.AdapterName,
            StartupAttemptCount = attemptCount,
            WgpuProbed = wgpuProbed,
            StartupAttempts = attempts,
        };
    }

    private static T? ReadOptionalParams<T>(JsonElement? rawParams, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
        where T : class
    {
        if (rawParams is not { ValueKind: JsonValueKind.Object } obj)
        {
            return null;
        }

        return JsonSerializer.Deserialize(obj, typeInfo);
    }
}
