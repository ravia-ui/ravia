using System.Buffers;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// Options configuring <see cref="RaviaRemoteDriver.ConnectAsync(RaviaRemoteDriverOptions?, CancellationToken)"/>.
/// </summary>
public sealed class RaviaRemoteDriverOptions
{
    /// <summary>Loopback WebSocket endpoint (defaults to <c>ws://127.0.0.1:5921/</c>).</summary>
    public Uri Endpoint { get; init; } = new("ws://127.0.0.1:5921/");

    /// <summary>Optional bearer token sent on the WebSocket HTTP Upgrade request when authentication is configured.</summary>
    public string? AuthToken { get; init; }

    /// <summary>Connection timeout (default <c>10 s</c>).</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Live-application E2E automation and live-inspection client implementing <see cref="IRaviaDriver"/>
/// over <c>ws://127.0.0.1:5921</c> JSON-RPC 2.0 with zero Playwright, Patrol, Appium, or XCUITest dependencies.
/// </summary>
public sealed partial class RaviaRemoteDriver : IRaviaDriver
{
    private const int MaxClientResponseBytes = 32 * 1024 * 1024;

    private readonly ClientWebSocket _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonRpcResponseEnvelope>> _pending = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Task _receiveLoopTask;
    private long _nextId;
    private int _disposed;

    private RaviaRemoteDriver(ClientWebSocket socket, Uri endpoint)
    {
        _socket = socket;
        Endpoint = endpoint;
        StartNotificationDispatchLoop();
        _receiveLoopTask = Task.Run(() => ReceiveLoopAsync(_disposeCts.Token));
    }

    /// <summary>Connected diagnostics WebSocket endpoint.</summary>
    public Uri Endpoint { get; }

    /// <summary>Connects to <paramref name="endpoint"/> (default <c>ws://127.0.0.1:5921/</c>).</summary>
    public static Task<RaviaRemoteDriver> ConnectAsync(
        Uri? endpoint = null,
        string? authToken = null,
        CancellationToken ct = default) =>
        ConnectAsync(
            new RaviaRemoteDriverOptions
            {
                Endpoint = endpoint ?? new Uri("ws://127.0.0.1:5921/"),
                AuthToken = authToken,
            },
            ct);

    /// <summary>Connects to a running <see cref="RaviaDiagnosticsAgent"/> using <paramref name="options"/>.</summary>
    public static async Task<RaviaRemoteDriver> ConnectAsync(
        RaviaRemoteDriverOptions? options,
        CancellationToken ct = default)
    {
        RaviaRemoteDriverOptions effective = options ?? new RaviaRemoteDriverOptions();
        var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        if (!string.IsNullOrEmpty(effective.AuthToken))
        {
            ws.Options.SetRequestHeader("Authorization", "Bearer " + effective.AuthToken);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (effective.ConnectTimeout > TimeSpan.Zero)
        {
            timeoutCts.CancelAfter(effective.ConnectTimeout);
        }

        try
        {
            await ws.ConnectAsync(effective.Endpoint, timeoutCts.Token).ConfigureAwait(false);
        }
        catch
        {
            ws.Dispose();
            throw;
        }

        return new RaviaRemoteDriver(ws, effective.Endpoint);
    }

    // -----------------------------------------------------------------------
    // Live Diagnostics & Inspector Extensions (beyond IRaviaDriver)
    // -----------------------------------------------------------------------

    /// <summary>Queries server version, title, active client count, and viewport metrics.</summary>
    public Task<DiagnosticsServerInfo> GetServerInfoAsync(CancellationToken ct = default) =>
        CallRequiredAsync(
            "diagnostics.getServerInfo",
            RaviaDiagnosticsJsonContext.Default.DiagnosticsServerInfo,
            ct);

    /// <summary>
    /// Inspects <paramref name="target"/>, returning its projected <see cref="UiTreeNode"/>, compile-time
    /// <c>.ravia</c> <c>SourceMap</c> (including C# control parent call-site fallback), box-model edges,
    /// owning identity metadata, and reflection-free component parameter/field state.
    /// </summary>
    public Task<DiagnosticsElementInspection?> InspectElementAsync(UiTarget target, CancellationToken ct = default) =>
        CallNullableAsync(
            "diagnostics.inspectElement",
            new RpcTargetParams(target),
            RaviaDiagnosticsJsonContext.Default.RpcTargetParams,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsElementInspection,
            ct);

    /// <summary>
    /// Scans the active <see cref="FrameArena"/> on the remote UI thread for the first duplicate interactive
    /// or measured-canvas (<see cref="ElementKind.Canvas"/>) target identity, or returns <c>null</c> when none exists.
    /// </summary>
    public Task<DiagnosticsDuplicateTargetInfo?> GetDuplicateTargetAsync(CancellationToken ct = default) =>
        CallNullableAsync(
            "diagnostics.getDuplicateTarget",
            RaviaDiagnosticsJsonContext.Default.DiagnosticsDuplicateTargetInfo,
            ct);

    /// <summary>Updates the in-engine GPU Box-Model, HUD, Safe-Area, Memoization-Flash, or Tap-to-Pick overlay.</summary>
    public async Task SetOverlayOptionsAsync(DiagnosticsOverlayOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = await CallRequiredAsync(
            "diagnostics.setOverlay",
            options,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsOverlayOptions,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <summary>Hides all in-engine GPU diagnostics overlay layers and exits Tap-to-Pick mode.</summary>
    public Task ClearOverlayAsync(CancellationToken ct = default) =>
        SetOverlayOptionsAsync(new DiagnosticsOverlayOptions(), ct);

    /// <summary>Applies a live transient Tailwind utility tweak (e.g., <c>"px-6 py-3 bg-accent rounded-xl"</c>) to <paramref name="target"/>.</summary>
    public Task SetStyleOverrideAsync(UiTarget target, string tailwindClasses, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tailwindClasses);
        return SetStyleOverrideAsync(target, new StyleOverridePatch { TailwindClasses = tailwindClasses }, ct);
    }

    /// <summary>Applies a structured <see cref="StyleOverridePatch"/> to <paramref name="target"/> without recompiling.</summary>
    public async Task SetStyleOverrideAsync(UiTarget target, StyleOverridePatch patch, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(patch);
        _ = await CallRequiredAsync(
            "diagnostics.setStyleOverride",
            new RpcSetStyleOverrideParams(target, patch),
            RaviaDiagnosticsJsonContext.Default.RpcSetStyleOverrideParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <summary>Clears any transient live <see cref="StyleOverride"/> applied to <paramref name="target"/>.</summary>
    public async Task ClearStyleOverrideAsync(UiTarget target, CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "diagnostics.clearStyleOverride",
            new RpcTargetParams(target),
            RaviaDiagnosticsJsonContext.Default.RpcTargetParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <summary>Clears all transient live <see cref="StyleOverride"/> patches across all mounted components.</summary>
    public async Task<int> ClearStyleOverridesAsync(CancellationToken ct = default)
    {
        RpcClearStyleOverridesResult res = await CallRequiredAsync(
            "diagnostics.clearAllStyleOverrides",
            RaviaDiagnosticsJsonContext.Default.RpcClearStyleOverridesResult,
            ct).ConfigureAwait(false);
        return res.ClearedCount;
    }

    /// <summary>Clears all buffered runtime errors recorded on the remote <see cref="RaviaDiagnosticsAgent"/>.</summary>
    public async Task ClearRuntimeErrorsAsync(CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "diagnostics.clearRuntimeErrors",
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Queries Hot Reload capability, <see cref="RaviaHotReloadRegistry.UpdateCount"/>,
    /// <see cref="ComponentHost.HotReloadGeneration"/>, and mounted component count on the remote app.
    /// </summary>
    public Task<DiagnosticsHotReloadStatus> GetHotReloadStatusAsync(CancellationToken ct = default) =>
        CallRequiredAsync(
            "diagnostics.getHotReloadStatus",
            RaviaDiagnosticsJsonContext.Default.DiagnosticsHotReloadStatus,
            ct);

    /// <summary>
    /// Triggers a stateful Hot Reload invalidation on the remote UI thread without losing component state
    /// or restarting the GPU swapchain.
    /// </summary>
    public Task<RpcHotReloadTriggerResult> TriggerHotReloadAsync(CancellationToken ct = default) =>
        CallRequiredAsync(
            "diagnostics.triggerHotReload",
            RaviaDiagnosticsJsonContext.Default.RpcHotReloadTriggerResult,
            ct);

    /// <summary>
    /// Pushes compiled metadata/IL/PDB deltas to a Debug/CoreCLR remote app after validating <paramref name="mvid"/>.
    /// </summary>
    public Task<RpcHotReloadTriggerResult> ApplyMetadataDeltaAsync(
        Guid mvid,
        ReadOnlyMemory<byte> metadataDelta,
        ReadOnlyMemory<byte> ilDelta,
        ReadOnlyMemory<byte> pdbDelta = default,
        CancellationToken ct = default)
    {
        var request = new RpcApplyMetadataDeltaParams(
            mvid,
            Convert.ToBase64String(metadataDelta.Span),
            Convert.ToBase64String(ilDelta.Span),
            pdbDelta.IsEmpty ? null : Convert.ToBase64String(pdbDelta.Span));
        return ApplyMetadataDeltaAsync(request, ct);
    }

    /// <summary>
    /// Pushes a raw <see cref="RpcApplyMetadataDeltaParams"/> payload to <c>diagnostics.applyMetadataDelta</c>.
    /// </summary>
    public Task<RpcHotReloadTriggerResult> ApplyMetadataDeltaAsync(
        RpcApplyMetadataDeltaParams request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CallRequiredAsync(
            "diagnostics.applyMetadataDelta",
            request,
            RaviaDiagnosticsJsonContext.Default.RpcApplyMetadataDeltaParams,
            RaviaDiagnosticsJsonContext.Default.RpcHotReloadTriggerResult,
            ct);
    }

    /// <summary>
    /// Patches every mounted element originating from <paramref name="filePath"/> at 1-based <paramref name="line"/>
    /// in a single round-trip RPC, resetting removed scalar properties and returning <c>RequiresRebuild = true</c>
    /// whenever non-resettable layout/variant tokens changed.
    /// </summary>
    public Task<RpcApplySourceStylePatchResult> ApplySourceStylePatchAsync(
        string filePath,
        int line,
        string newClasses,
        string? baselineClasses = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(line);
        ArgumentNullException.ThrowIfNull(newClasses);
        return CallRequiredAsync(
            "diagnostics.applySourceStylePatch",
            new RpcApplySourceStylePatchParams(filePath, line, newClasses, baselineClasses),
            RaviaDiagnosticsJsonContext.Default.RpcApplySourceStylePatchParams,
            RaviaDiagnosticsJsonContext.Default.RpcApplySourceStylePatchResult,
            ct);
    }

    // -----------------------------------------------------------------------
    // IRaviaDriver — Queries, Viewport, Theme, Settle, Telemetry & Screenshots
    // -----------------------------------------------------------------------

    /// <inheritdoc />
    public Task<UiElementRef?> FindByKeyAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return CallNullableAsync(
            "driver.findByKey",
            new RpcFindByKeyParams(key),
            RaviaDiagnosticsJsonContext.Default.RpcFindByKeyParams,
            RaviaDiagnosticsJsonContext.Default.UiElementRef,
            ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<UiElementRef>> FindAllByKeyAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return await CallRequiredAsync(
            "driver.findAllByKey",
            new RpcFindByKeyParams(key),
            RaviaDiagnosticsJsonContext.Default.RpcFindByKeyParams,
            RaviaDiagnosticsJsonContext.Default.UiElementRefArray,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<UiElementRef?> FindByTextAsync(
        string text,
        TextMatchMode matchMode = TextMatchMode.Exact,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        return CallNullableAsync(
            "driver.findByText",
            new RpcFindByTextParams(text, matchMode),
            RaviaDiagnosticsJsonContext.Default.RpcFindByTextParams,
            RaviaDiagnosticsJsonContext.Default.UiElementRef,
            ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<UiElementRef>> FindAllByTextAsync(
        string text,
        TextMatchMode matchMode = TextMatchMode.Exact,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        return await CallRequiredAsync(
            "driver.findAllByText",
            new RpcFindByTextParams(text, matchMode),
            RaviaDiagnosticsJsonContext.Default.RpcFindByTextParams,
            RaviaDiagnosticsJsonContext.Default.UiElementRefArray,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<UiElementRef?> FindByAriaLabelAsync(string label, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);
        return CallNullableAsync(
            "driver.findByAriaLabel",
            new RpcFindByAriaLabelParams(label),
            RaviaDiagnosticsJsonContext.Default.RpcFindByAriaLabelParams,
            RaviaDiagnosticsJsonContext.Default.UiElementRef,
            ct);
    }

    /// <inheritdoc />
    public Task<UiElementRef?> FindByRoleAsync(
        AccessibilityRole role,
        string? label = null,
        CancellationToken ct = default) =>
        CallNullableAsync(
            "driver.findByRole",
            new RpcFindByRoleParams(role, label),
            RaviaDiagnosticsJsonContext.Default.RpcFindByRoleParams,
            RaviaDiagnosticsJsonContext.Default.UiElementRef,
            ct);

    /// <inheritdoc />
    public async Task SetViewportAsync(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 1f,
        InputModality? modality = null,
        SafeAreaInsets? safeArea = null,
        CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "driver.setViewport",
            new RpcSetViewportParams(logicalWidth, logicalHeight, dpiScale, modality, safeArea),
            RaviaDiagnosticsJsonContext.Default.RpcSetViewportParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "driver.setTheme",
            new RpcSetThemeParams(mode),
            RaviaDiagnosticsJsonContext.Default.RpcSetThemeParams,
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<SettleResult> WaitForSettledAsync(SettleOptions? options = null, CancellationToken ct = default) =>
        CallRequiredAsync(
            "driver.waitForSettled",
            options ?? SettleOptions.Default,
            RaviaDiagnosticsJsonContext.Default.SettleOptions,
            RaviaDiagnosticsJsonContext.Default.SettleResult,
            ct);

    /// <inheritdoc />
    public Task<UiTreeSnapshot> GetTreeAsync(CancellationToken ct = default) =>
        CallRequiredAsync("driver.getTree", RaviaDiagnosticsJsonContext.Default.UiTreeSnapshot, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RuntimeErrorRecord>> GetRuntimeErrorsAsync(CancellationToken ct = default) =>
        await CallRequiredAsync("driver.getRuntimeErrors", RaviaDiagnosticsJsonContext.Default.RuntimeErrorRecordArray, ct).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default) =>
        CallRequiredAsync("driver.getFrameMetrics", RaviaDiagnosticsJsonContext.Default.FrameMetricsSnapshot, ct);

    /// <inheritdoc />
    public async Task<byte[]> CapturePngAsync(CancellationToken ct = default)
    {
        RpcCapturePngResult res = await CallRequiredAsync(
            "driver.capturePng",
            RaviaDiagnosticsJsonContext.Default.RpcCapturePngResult,
            ct).ConfigureAwait(false);
        return Convert.FromBase64String(res.PngBase64);
    }

    /// <inheritdoc />
    public async Task<RgbaImage> CaptureScreenshotAsync(CancellationToken ct = default)
    {
        byte[] pngBytes = await CapturePngAsync(ct).ConfigureAwait(false);
        return PngCodec.Decode(pngBytes);
    }

    // -----------------------------------------------------------------------
    // Transport & JSON-RPC Correlation
    // -----------------------------------------------------------------------

    private async Task<TResult> CallRequiredAsync<TResult>(
        string method,
        JsonTypeInfo<TResult> resultTypeInfo,
        CancellationToken ct)
    {
        JsonElement resultEl = await SendRpcAsync(method, paramElement: null, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(resultEl, resultTypeInfo)
            ?? throw new InvalidOperationException($"RPC '{method}' returned null.");
    }

    private async Task<TResult> CallRequiredAsync<TParams, TResult>(
        string method,
        TParams parameters,
        JsonTypeInfo<TParams> paramsTypeInfo,
        JsonTypeInfo<TResult> resultTypeInfo,
        CancellationToken ct)
    {
        JsonElement paramEl = JsonSerializer.SerializeToElement(parameters, paramsTypeInfo);
        JsonElement resultEl = await SendRpcAsync(method, paramEl, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(resultEl, resultTypeInfo)
            ?? throw new InvalidOperationException($"RPC '{method}' returned null.");
    }

    private async Task<TResult?> CallNullableAsync<TResult>(
        string method,
        JsonTypeInfo<TResult> resultTypeInfo,
        CancellationToken ct)
        where TResult : class
    {
        JsonElement resultEl = await SendRpcAsync(method, paramElement: null, ct).ConfigureAwait(false);
        if (resultEl.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return JsonSerializer.Deserialize(resultEl, resultTypeInfo);
    }

    private async Task<TResult?> CallNullableAsync<TParams, TResult>(
        string method,
        TParams parameters,
        JsonTypeInfo<TParams> paramsTypeInfo,
        JsonTypeInfo<TResult> resultTypeInfo,
        CancellationToken ct)
        where TResult : class
    {
        JsonElement paramEl = JsonSerializer.SerializeToElement(parameters, paramsTypeInfo);
        JsonElement resultEl = await SendRpcAsync(method, paramEl, ct).ConfigureAwait(false);
        if (resultEl.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return JsonSerializer.Deserialize(resultEl, resultTypeInfo);
    }

    private async Task<JsonElement> SendRpcAsync(string method, JsonElement? paramElement, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ct.ThrowIfCancellationRequested();

        long id = Interlocked.Increment(ref _nextId);
        using JsonDocument idDoc = JsonDocument.Parse(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var req = new JsonRpcRequestEnvelope
        {
            Id = idDoc.RootElement.Clone(),
            Method = method,
            Params = paramElement,
        };
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(req, RaviaDiagnosticsJsonContext.Default.JsonRpcRequestEnvelope);

        var tcs = new TaskCompletionSource<JsonRpcResponseEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, tcs))
        {
            throw new InvalidOperationException("Duplicate JSON-RPC request ID.");
        }

        using CancellationTokenRegistration reg = ct.Register(
            state =>
            {
                var (owner, reqId) = ((RaviaRemoteDriver, long))state!;
                if (owner._pending.TryRemove(reqId, out var pendingTcs))
                {
                    pendingTcs.TrySetCanceled(ct);
                    _ = owner.TrySendCancelNotificationAsync(reqId);
                }
            },
            (this, id));

        try
        {
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await _socket.SendAsync(utf8, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }

            JsonRpcResponseEnvelope resp = await tcs.Task.ConfigureAwait(false);
            if (resp.Error is { } err)
            {
                throw MapRpcError(err);
            }

            if (resp.Result is not { } result)
            {
                using JsonDocument nullDoc = JsonDocument.Parse("null");
                return nullDoc.RootElement.Clone();
            }

            return result;
        }
        finally
        {
            _ = ((IDictionary<long, TaskCompletionSource<JsonRpcResponseEnvelope>>)_pending).Remove(id);
        }
    }

    private async Task TrySendCancelNotificationAsync(long requestId)
    {
        if (Volatile.Read(ref _disposed) != 0 || _socket.State != WebSocketState.Open)
        {
            return;
        }

        string json = $"{{\"jsonrpc\":\"2.0\",\"method\":\"rpc.cancel\",\"params\":{{\"id\":{requestId.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}}}";
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(json);
        try
        {
            await _sendLock.WaitAsync(_disposeCts.Token).ConfigureAwait(false);
            try
            {
                if (_socket.State == WebSocketState.Open)
                {
                    await _socket.SendAsync(utf8, WebSocketMessageType.Text, endOfMessage: true, _disposeCts.Token).ConfigureAwait(false);
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }
        catch
        {
            // Best-effort cancellation notification; ignore races with socket close/dispose.
        }
    }

    private static Exception MapRpcError(JsonRpcErrorDetail err) => err.Code switch
    {
        DiagnosticsRpcErrorCodes.AssertionFailed or DiagnosticsRpcErrorCodes.SurfaceUnavailable =>
            new RaviaAssertionException(err.Message),
        DiagnosticsRpcErrorCodes.NotSupported =>
            new NotSupportedException(err.Message),
        DiagnosticsRpcErrorCodes.InvalidParams =>
            new ArgumentException(err.Message),
        _ => new InvalidOperationException($"Ravia.Diagnostics RPC error ({err.Code}): {err.Message}"),
    };

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        byte[] recvChunk = ArrayPool<byte>.Shared.Rent(32 * 1024);
        using var ms = new MemoryStream(8192);
        Exception? fault = null;
        try
        {
            while (!ct.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult res;
                do
                {
                    res = await _socket.ReceiveAsync(recvChunk, ct).ConfigureAwait(false);
                    if (res.MessageType == WebSocketMessageType.Close)
                    {
                        fault = new IOException("Diagnostics WebSocket server closed the connection.");
                        return;
                    }

                    if (ms.Length + res.Count > MaxClientResponseBytes)
                    {
                        fault = new InvalidOperationException("Diagnostics WebSocket response exceeded 32 MiB cap.");
                        return;
                    }

                    ms.Write(recvChunk, 0, res.Count);
                }
                while (!res.EndOfMessage);

                if (res.MessageType != WebSocketMessageType.Text || ms.Length == 0)
                {
                    continue;
                }

                ReadOnlyMemory<byte> payloadSlice = ms.GetBuffer().AsMemory(0, (int)ms.Length);
                using (JsonDocument doc = JsonDocument.Parse(payloadSlice))
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    bool hasId = root.TryGetProperty("id", out JsonElement idProp) && idProp.ValueKind != JsonValueKind.Null && idProp.ValueKind != JsonValueKind.Undefined;
                    if (hasId)
                    {
                        if (idProp.ValueKind == JsonValueKind.Number &&
                            idProp.TryGetInt64(out long id) &&
                            _pending.TryRemove(id, out var tcs))
                        {
                            JsonRpcResponseEnvelope? resp = JsonSerializer.Deserialize(
                                payloadSlice.Span,
                                RaviaDiagnosticsJsonContext.Default.JsonRpcResponseEnvelope);
                            if (resp is not null)
                            {
                                tcs.TrySetResult(resp);
                            }
                        }

                        continue;
                    }

                    if (root.TryGetProperty("method", out JsonElement methodProp) &&
                        methodProp.ValueKind == JsonValueKind.String &&
                        methodProp.GetString() is { Length: > 0 } methodName &&
                        root.TryGetProperty("params", out JsonElement paramsProp))
                    {
                        EnqueueServerNotification(methodName, paramsProp.Clone());
                    }
                }
            }
        }
        catch (Exception ex)
        {
            fault = ex;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(recvChunk);
            Exception completionEx = fault ?? new ObjectDisposedException(nameof(RaviaRemoteDriver));
            foreach (KeyValuePair<long, TaskCompletionSource<JsonRpcResponseEnvelope>> kv in _pending)
            {
                if (_pending.TryRemove(kv.Key, out var pendingTcs))
                {
                    pendingTcs.TrySetException(completionEx);
                }
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client dispose", closeCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore shutdown races.
        }

        _disposeCts.Cancel();
        try
        {
            await _receiveLoopTask.ConfigureAwait(false);
        }
        catch
        {
            // Ignore receive loop shutdown.
        }

        await StopNotificationDispatchLoopAsync().ConfigureAwait(false);

        _socket.Dispose();
        _sendLock.Dispose();
        _disposeCts.Dispose();
    }
}
