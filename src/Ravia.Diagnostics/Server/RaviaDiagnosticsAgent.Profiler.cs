using System.Text.Json;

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
