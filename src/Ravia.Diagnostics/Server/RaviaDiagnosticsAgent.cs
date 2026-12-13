using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// Loopback-only (<c>127.0.0.1</c>) JSON-RPC 2.0 WebSocket diagnostics server and in-engine GPU overlay
/// session implementing <see cref="IRaviaDiagnosticsSession"/>. Supports multiple concurrent loopback
/// clients (e.g., <see cref="RaviaRemoteDriver"/> + MCP bridge), CSWSH <c>Origin</c> protection,
/// automatic ephemeral port fallback when port <c>5921</c> is busy, and <c>0 B</c> steady-state GC when detached.
/// </summary>
public sealed partial class RaviaDiagnosticsAgent : IRaviaDiagnosticsSession
{
    /// <summary>Default loopback TCP port (<c>ws://127.0.0.1:5921/</c>) per <c>doc/roadmap/milestones/m4.md</c> §0 <c>R8</c>.</summary>
    public const int DefaultPort = 5921;

    /// <summary>Maximum allowed hold or drag gesture duration in seconds (<c>60.0s</c>).</summary>
    public const double MaxGestureDurationSeconds = 60.0;

    /// <summary>Maximum allowed interpolation step count for a single <c>driver.drag</c> gesture (<c>1,000</c>).</summary>
    public const int MaxDragSteps = 1_000;

    private const string ServerVersionString = "0.4.1";
    private const int MaxServerRequestBytes = 4 * 1024 * 1024;
    private const int MaxRuntimeErrorBufferCount = 128;

    private static int s_registered;

    private readonly FrameLoopController _controller;
    private readonly IDiagnosticsHostDispatcher _dispatcher;
    private readonly TouchScrollGestureRecognizer _touchRecognizer;
    private readonly string _applicationTitle;
    private readonly string? _authToken;
    private readonly TcpListener _listener;
    private readonly Uri _boundEndpoint;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _rpcLock = new(1, 1);
    private readonly Lock _errorLock = new();
    private readonly List<RuntimeErrorRecord> _runtimeErrors = new();
    private Exception? _lastRecordedException;
    private readonly Lock _clientsLock = new();
    private readonly List<ClientSession> _clients = new();
    private readonly Task _acceptLoopTask;

    private int _activeClientCount;
    private DiagnosticsOverlayOptions _overlayOptions = new();
    private uint _inspectedNodeIndex = ElementNode.NoneIndex;
    private uint _inspectedOwnerCompId;
    private uint _inspectedOwnerStableKey;
    private bool _hasInspectedPoint;
    private UiPoint _inspectedPoint;
    private InputModality _currentModality;
    private double _virtualClockSeconds;
    private int _nextTouchPointerId = 1;
    private long _lastFrameAllocBytes;
    private int _disposedInt;

    private RaviaDiagnosticsAgent(
        FrameLoopController controller,
        IDiagnosticsHostDispatcher dispatcher,
        TcpListener listener,
        Uri boundEndpoint,
        string applicationTitle,
        string? authToken)
    {
        _controller = controller;
        _dispatcher = dispatcher;
        _touchRecognizer = new TouchScrollGestureRecognizer(controller);
        _listener = listener;
        _boundEndpoint = boundEndpoint;
        _applicationTitle = applicationTitle;
        _authToken = authToken;
        _currentModality = controller.CurrentMetrics.InitialModality;
        if (ShouldEnableDefaultPerfPill(controller))
        {
            _overlayOptions = _overlayOptions with { ShowPerfPill = true };
        }

        _lastObservedFullRenderCount = controller.FullRenderCount;
        _lastObservedNodeCount = (int)controller.Arena.NodeCount;
        _eventWaitHandles = [_eventSignal, _shutdownSignal];
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    /// <inheritdoc />
    public Uri BoundEndpoint => _boundEndpoint;

    /// <summary>Number of currently connected loopback WebSocket clients.</summary>
    public int ActiveClientCount => Volatile.Read(ref _activeClientCount);

    /// <inheritdoc />
    public bool IsOverlayActive => _overlayOptions.HasAnyActiveLayer;

    /// <inheritdoc />
    public bool IsPickModeActive => _overlayOptions.PickMode;

    /// <summary>
    /// Idempotently registers <see cref="RaviaDiagnosticsAgent"/> with <see cref="RaviaDiagnosticsRegistry"/>
    /// (invoked automatically in <c>Debug</c> / <c>EnableRaviaDiagnostics=true</c> apps via <c>Ravia.Diagnostics.targets</c>).
    /// </summary>
    public static void EnsureRegistered()
    {
        if (Interlocked.CompareExchange(ref s_registered, 1, 0) == 0)
        {
            RaviaDiagnosticsRegistry.RegisterFactory(CreateSessionFromRegistry);
            RaviaDiagnosticsRegistry.RegisterHttpHandlerWrapper(static inner => new RaviaDiagnosticsHttpHandler(inner));
        }
    }

    internal static void ResetRegistrationForTests()
    {
        Volatile.Write(ref s_registered, 0);
        RaviaDiagnosticsRegistry.RegisterFactory(null);
        RaviaDiagnosticsRegistry.RegisterHttpHandlerWrapper(null);
    }

    /// <summary>
    /// Starts and attaches a <see cref="RaviaDiagnosticsAgent"/> directly onto <paramref name="controller"/>
    /// (used by explicit hosts and in-process loopback tests).
    /// </summary>
    public static RaviaDiagnosticsAgent Attach(
        FrameLoopController controller,
        IDiagnosticsHostDispatcher dispatcher,
        RaviaDiagnosticsHostOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(dispatcher);

        string title = string.IsNullOrWhiteSpace(options.ApplicationTitle) ? "RaviaApp" : options.ApplicationTitle;
        string? token = options.AuthToken ?? Environment.GetEnvironmentVariable("RAVIA_DIAGNOSTICS_TOKEN");
        ResolveRequestedPort(options.Port, out int requestedPort, out bool explicitPort);

        TcpListener listener = BindLoopbackListener(requestedPort, explicitPort, out int actualPort, out bool fellBackToEphemeral);
        var endpoint = new Uri($"ws://127.0.0.1:{actualPort.ToString(CultureInfo.InvariantCulture)}/");
        if (fellBackToEphemeral)
        {
            Console.Error.WriteLine($"[Ravia.Diagnostics] Default port {DefaultPort} is already in use; bound diagnostics agent to {endpoint}");
        }

        var agent = new RaviaDiagnosticsAgent(controller, dispatcher, listener, endpoint, title, token);
        controller.AttachDiagnosticsSession(agent);
        return agent;
    }

    private static IRaviaDiagnosticsSession? CreateSessionFromRegistry(
        FrameLoopController controller,
        IDiagnosticsHostDispatcher dispatcher,
        RaviaDiagnosticsHostOptions options)
    {
        string? enabledEnv = Environment.GetEnvironmentVariable("RAVIA_DIAGNOSTICS");
        if (string.Equals(enabledEnv, "0", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(enabledEnv, "false", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        ResolveRequestedPort(options.Port, out int requestedPort, out bool explicitPort);
        string title = string.IsNullOrWhiteSpace(options.ApplicationTitle) ? "RaviaApp" : options.ApplicationTitle;
        string? token = options.AuthToken ?? Environment.GetEnvironmentVariable("RAVIA_DIAGNOSTICS_TOKEN");
        TcpListener listener = BindLoopbackListener(requestedPort, explicitPort, out int actualPort, out bool fellBack);
        var endpoint = new Uri($"ws://127.0.0.1:{actualPort.ToString(CultureInfo.InvariantCulture)}/");
        if (fellBack)
        {
            Console.Error.WriteLine($"[Ravia.Diagnostics] Default port {DefaultPort} is already in use; bound diagnostics agent to {endpoint}");
        }

        return new RaviaDiagnosticsAgent(controller, dispatcher, listener, endpoint, title, token);
    }

    private static void ResolveRequestedPort(int? optionPort, out int port, out bool isExplicit)
    {
        if (optionPort.HasValue)
        {
            if (optionPort.Value is < 0 or > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(optionPort), optionPort.Value, "Diagnostics port must be 0..65535.");
            }

            port = optionPort.Value;
            isExplicit = true;
            return;
        }

        string? envPort = Environment.GetEnvironmentVariable("RAVIA_DIAGNOSTICS_PORT");
        if (!string.IsNullOrWhiteSpace(envPort) &&
            int.TryParse(envPort.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedEnv) &&
            parsedEnv is >= 0 and <= 65535)
        {
            port = parsedEnv;
            isExplicit = true;
            return;
        }

        port = DefaultPort;
        isExplicit = false;
    }

    private static TcpListener BindLoopbackListener(
        int requestedPort,
        bool isExplicit,
        out int actualPort,
        out bool fellBackToEphemeral)
    {
        fellBackToEphemeral = false;
        var primary = new TcpListener(IPAddress.Loopback, requestedPort);
        try
        {
            primary.Start();
            actualPort = ((IPEndPoint)primary.LocalEndpoint).Port;
            return primary;
        }
        catch (SocketException) when (!isExplicit && requestedPort != 0)
        {
            primary.Stop();
            // Try sequential discovery ports 5922..5925 first so simultaneous Desktop + iOS Simulator apps
            // are auto-discovered by IDE inspector panels before falling back to an OS-assigned ephemeral port.
            if (requestedPort == DefaultPort)
            {
                for (int candidatePort = DefaultPort + 1; candidatePort <= DefaultPort + 4; candidatePort++)
                {
                    var candidate = new TcpListener(IPAddress.Loopback, candidatePort);
                    try
                    {
                        candidate.Start();
                        actualPort = ((IPEndPoint)candidate.LocalEndpoint).Port;
                        fellBackToEphemeral = true;
                        return candidate;
                    }
                    catch (SocketException)
                    {
                        candidate.Stop();
                    }
                }
            }

            var fallback = new TcpListener(IPAddress.Loopback, 0);
            fallback.Start();
            actualPort = ((IPEndPoint)fallback.LocalEndpoint).Port;
            fellBackToEphemeral = true;
            return fallback;
        }
    }

    /// <inheritdoc />
    public bool HandleKeyDown(KeyCode key, KeyModifiers modifiers, FrameLoopController controller)
    {
        if (key != KeyCode.F12)
        {
            return false;
        }

        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        if (!_overlayOptions.HasInspectorOverlayLayer)
        {
            _overlayOptions = _overlayOptions with
            {
                ShowBoxModel = true,
                ShowHud = true,
                ShowSafeAreas = true,
                ShowMemoizationFlash = shift,
                PickMode = true,
            };
        }
        else if (shift)
        {
            _overlayOptions = _overlayOptions with
            {
                ShowMemoizationFlash = !_overlayOptions.ShowMemoizationFlash,
            };
        }
        else
        {
            _overlayOptions = _overlayOptions with
            {
                ShowBoxModel = false,
                ShowHud = false,
                ShowSafeAreas = false,
                ShowMemoizationFlash = false,
                PickMode = false,
                InspectedTarget = null,
            };
            _inspectedNodeIndex = ElementNode.NoneIndex;
            _inspectedOwnerCompId = 0;
            _inspectedOwnerStableKey = 0;
            _hasInspectedPoint = false;
        }

        SyncComponentHostAttachment(controller);
        controller.MarkDirty();
        return true;
    }

    /// <inheritdoc />
    public bool InterceptPointerEvent(in PointerInputEvent e, FrameLoopController controller, FrameArena arena)
    {
        if (TryInterceptDevMenuPointerEvent(in e, controller))
        {
            return true;
        }

        if (!_overlayOptions.PickMode)
        {
            return false;
        }

        if (e.Kind == PointerEventKind.Leave)
        {
            _hasInspectedPoint = false;
            if (_inspectedNodeIndex != ElementNode.NoneIndex)
            {
                _inspectedNodeIndex = ElementNode.NoneIndex;
                _inspectedOwnerCompId = 0;
                _inspectedOwnerStableKey = 0;
                controller.MarkDirty();
            }

            return true;
        }

        if (e.Kind is PointerEventKind.Move or PointerEventKind.Down or PointerEventKind.Up)
        {
            _hasInspectedPoint = false;
            DiagnosticsHitMatch hit = HitTester.HitTestAnyVisibleNode(arena, e.X, e.Y);
            uint nextNode = hit.IsMatch ? hit.OwnerNodeIndex : ElementNode.NoneIndex;
            uint nextComp = hit.IsMatch ? hit.ComponentId : 0u;
            uint nextKey = hit.IsMatch ? hit.StableKey : 0u;

            if (nextNode != _inspectedNodeIndex ||
                nextComp != _inspectedOwnerCompId ||
                nextKey != _inspectedOwnerStableKey)
            {
                _inspectedNodeIndex = nextNode;
                _inspectedOwnerCompId = nextComp;
                _inspectedOwnerStableKey = nextKey;
                controller.MarkDirty();
                if (e.Kind == PointerEventKind.Move && hit.IsMatch)
                {
                    RecordPickForPushZeroGc(controller, nextNode, nextComp, nextKey, e.X, e.Y, locked: false);
                }
            }

            // Primary click locks selection and exits active pick tracking while keeping Box-Model visible.
            if (e.Kind == PointerEventKind.Up && e.Button == PointerButton.Primary && hit.IsMatch)
            {
                _overlayOptions = _overlayOptions with
                {
                    ShowBoxModel = true,
                    PickMode = false,
                };
                controller.MarkDirty();
                RecordPickForPushZeroGc(controller, nextNode, nextComp, nextKey, e.X, e.Y, locked: true);
            }

            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public void AppendOverlay(scoped ref FrameBuilder builder, FrameLoopController controller, FrameArena arena)
    {
        uint preOverlayNodeCount = builder.NodeCount;
        RefreshInspectedNodeIndexZeroGc(arena, preOverlayNodeCount);

        int totalErrors = 0;
        int copiedErrors = 0;
        long totalNet = 0L;
        int copiedNet = 0;
        if (_overlayOptions.ShowDevMenu)
        {
            copiedErrors = CopyLatestRuntimeErrorsZeroGc(_devMenuState.ErrorScratch, out totalErrors);
            totalNet = _networkStore.TotalCapturedCount;
            copiedNet = _networkStore.CopyLatestZeroGc(_devMenuState.NetworkScratch);
        }

        DiagnosticsOverlayRenderer.AppendOverlay(
            ref builder,
            controller,
            arena,
            _overlayOptions,
            _inspectedNodeIndex,
            _inspectedOwnerCompId,
            _inspectedOwnerStableKey,
            preOverlayNodeCount,
            _lastFrameAllocBytes,
            _devMenuState,
            _profiler,
            totalErrors,
            _devMenuState.ErrorScratch.AsSpan(0, copiedErrors),
            totalNet,
            _devMenuState.NetworkScratch.AsSpan(0, copiedNet));
    }

    /// <inheritdoc />
    public void OnAfterFrame(FrameLoopController controller, in RaviaRenderStats stats, long frameAllocatedBytes = 0)
    {
        long cleanAlloc = Math.Max(0L, frameAllocatedBytes);
        _lastFrameAllocBytes = cleanAlloc;
        _profiler.RecordFrameZeroGc(controller, in stats, cleanAlloc);
        RecordFrameForPushZeroGc(controller, in stats, cleanAlloc);
    }

    /// <inheritdoc />
    public void RecordRuntimeError(Exception exception, string source)
    {
        if (exception is null)
        {
            return;
        }

        var record = new RuntimeErrorRecord(
            DateTimeOffset.UtcNow,
            source,
            exception.GetType().FullName ?? exception.GetType().Name,
            exception.Message,
            exception.StackTrace);

        lock (_errorLock)
        {
            if (ReferenceEquals(_lastRecordedException, exception))
            {
                return;
            }

            _lastRecordedException = exception;
            if (_runtimeErrors.Count >= MaxRuntimeErrorBufferCount)
            {
                _runtimeErrors.RemoveAt(0);
            }

            _runtimeErrors.Add(record);
        }
    }

    /// <summary>Clears all buffered runtime errors recorded on this diagnostics session.</summary>
    public void ClearRuntimeErrors()
    {
        lock (_errorLock)
        {
            _runtimeErrors.Clear();
            _lastRecordedException = null;
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient tcp;
            try
            {
                tcp = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(tcp, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
    {
        tcp.NoDelay = true;
        NetworkStream stream = tcp.GetStream();
        WebSocketHandshakeResult handshake;
        try
        {
            handshake = await WebSocketHandshake.AcceptAsync(stream, _authToken, ct).ConfigureAwait(false);
        }
        catch
        {
            tcp.Dispose();
            return;
        }

        if (handshake.Socket is null)
        {
            tcp.Dispose();
            return;
        }

        var client = new ClientSession(tcp, handshake.Socket, ct);
        lock (_clientsLock)
        {
            if (Volatile.Read(ref _disposedInt) != 0)
            {
                client.Dispose();
                return;
            }

            _clients.Add(client);
        }

        int newCount = Interlocked.Increment(ref _activeClientCount);
        if (newCount == 1)
        {
            await TryRunOnUiNoThrowAsync(() => SyncComponentHostAttachment(_controller)).ConfigureAwait(false);
        }

        try
        {
            await PumpClientMessagesAsync(client).ConfigureAwait(false);
        }
        finally
        {
            lock (_clientsLock)
            {
                _clients.Remove(client);
                RecomputeEventSubscriberAggregatesLocked();
            }

            client.CancelSession();
            await client.AwaitInFlightAsync().ConfigureAwait(false);

            int rem = Interlocked.Decrement(ref _activeClientCount);
            if (rem == 0 && Volatile.Read(ref _disposedInt) == 0)
            {
                await TryRunOnUiNoThrowAsync(() => SyncComponentHostAttachment(_controller)).ConfigureAwait(false);
            }

            client.Dispose();
        }
    }

    private async Task PumpClientMessagesAsync(ClientSession client)
    {
        CancellationToken ct = client.SessionToken;
        byte[] recvChunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        using var payloadBuffer = new MemoryStream(4096);
        try
        {
            while (!ct.IsCancellationRequested && client.Socket.State == WebSocketState.Open)
            {
                payloadBuffer.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await client.Socket.ReceiveAsync(recvChunk, ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        client.CancelSession();
                        try
                        {
                            await client.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Ignore peer close race.
                        }

                        return;
                    }

                    if (payloadBuffer.Length + result.Count > MaxServerRequestBytes)
                    {
                        byte[] errBytes = SerializeErrorResponse(null, DiagnosticsRpcErrorCodes.InvalidRequest, "JSON-RPC request exceeded 4 MiB limit.");
                        await client.SendAsync(errBytes, ct).ConfigureAwait(false);
                        return;
                    }

                    payloadBuffer.Write(recvChunk, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text || payloadBuffer.Length == 0)
                {
                    continue;
                }

                byte[] messageCopy = payloadBuffer.ToArray();
                if (TryHandleRpcCancelNotification(messageCopy, client, out long? numericRequestId))
                {
                    continue;
                }

                client.EnqueueRpc(numericRequestId, async rpcCt =>
                {
                    try
                    {
                        byte[]? responseBytes = await ProcessJsonRpcMessageAsync(client, messageCopy, rpcCt).ConfigureAwait(false);
                        if (responseBytes is not null && !rpcCt.IsCancellationRequested)
                        {
                            await client.SendAsync(responseBytes, client.SessionToken).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
                    {
                        // Canceled request or disconnected session.
                    }
                });
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
        {
            // Normal client disconnect or shutdown.
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(recvChunk);
        }
    }

    private static bool TryHandleRpcCancelNotification(ReadOnlySpan<byte> utf8Payload, ClientSession client, out long? numericRequestId)
    {
        numericRequestId = null;
        try
        {
            JsonRpcRequestEnvelope? peek = JsonSerializer.Deserialize(utf8Payload, RaviaDiagnosticsJsonContext.Default.JsonRpcRequestEnvelope);
            if (peek is null)
            {
                return false;
            }

            if (peek.Id is null &&
                string.Equals(peek.Method, "rpc.cancel", StringComparison.Ordinal) &&
                peek.Params is { ValueKind: JsonValueKind.Object } paramObj &&
                paramObj.TryGetProperty("id", out JsonElement idProp) &&
                idProp.TryGetInt64(out long cancelId))
            {
                client.CancelRpc(cancelId);
                return true;
            }

            if (peek.Id is { ValueKind: JsonValueKind.Number } reqIdEl && reqIdEl.TryGetInt64(out long parsedId))
            {
                numericRequestId = parsedId;
            }
        }
        catch (JsonException)
        {
            // Malformed JSON will be reported cleanly by ProcessJsonRpcMessageAsync.
        }

        return false;
    }

    private void SyncComponentHostAttachment(FrameLoopController controller)
    {
        bool shouldAttach = Volatile.Read(ref _activeClientCount) > 0 || IsOverlayActive;
        controller.Scene.DiagnosticsComponentHost?.SetDiagnosticsAttached(shouldAttach);
    }

    private async Task<T> RunOnUiAsync<T>(Func<T> func, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_dispatcher.IsUiThread)
        {
            return func();
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration reg = ct.Register(static s => ((TaskCompletionSource<T>)s!).TrySetCanceled(), tcs);
        bool posted = _dispatcher.TryPost(() =>
        {
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        if (!posted)
        {
            throw new ObjectDisposedException(nameof(RaviaDiagnosticsAgent), "Host UI dispatcher has shut down.");
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    private Task RunOnUiAsync(Action action, CancellationToken ct) =>
        RunOnUiAsync(() => { action(); return true; }, ct);

    private async Task TryRunOnUiNoThrowAsync(Action action)
    {
        try
        {
            await RunOnUiAsync(action, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Ignore shutdown races during detach.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedInt, 1) != 0)
        {
            return;
        }

        bool pumpJoinedCleanly = StopEventPumpForDispose();
        _cts.Cancel();
        _listener.Stop();

        ClientSession[] snapshot;
        lock (_clientsLock)
        {
            snapshot = _clients.ToArray();
            _clients.Clear();
            RecomputeEventSubscriberAggregatesLocked();
        }

        for (int i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].Dispose();
        }

        try
        {
            _acceptLoopTask.Wait(TimeSpan.FromMilliseconds(250));
        }
        catch
        {
            // Non-blocking teardown.
        }

        if (_dispatcher.IsUiThread)
        {
            _controller.Scene.DiagnosticsComponentHost?.SetDiagnosticsAttached(false);
        }
        else
        {
            _ = _dispatcher.TryPost(() => _controller.Scene.DiagnosticsComponentHost?.SetDiagnosticsAttached(false));
        }

        if (pumpJoinedCleanly)
        {
            _eventSignal.Dispose();
            _shutdownSignal.Dispose();
        }

        _rpcLock.Dispose();
        _cts.Dispose();
    }
}
