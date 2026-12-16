using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;

namespace Ravia.Diagnostics;

/// <summary>
/// Loopback WebSocket diagnostics relay seam bridging local CLI/IDE/MCP JSON-RPC 2.0 clients
/// (<c>ws://127.0.0.1:&lt;port&gt;/</c>) with an outbound Debug browser WebAssembly tab
/// (<c>/ravia-web-agent</c>) using strict exact-port loopback <c>Origin</c> pinning and zero argv secrets.
/// </summary>
public interface IWebDiagnosticsRelay : IAsyncDisposable
{
    /// <summary>Loopback WebSocket endpoint bound by this relay (for example <c>ws://127.0.0.1:5921/</c>).</summary>
    Uri BoundEndpoint { get; }

    /// <summary>Actual loopback TCP port bound by this relay.</summary>
    int BoundPort { get; }

    /// <summary><c>true</c> while a browser WebAssembly diagnostics agent is connected on <c>/ravia-web-agent</c>.</summary>
    bool IsBrowserAgentConnected { get; }

    /// <summary>
    /// Pins the allowed browser <c>Origin</c> for <c>/ravia-web-agent</c> upgrades to the exact
    /// loopback scheme and port of the active <c>WasmAppHost</c> dev server.
    /// </summary>
    void PinAllowedBrowserOrigin(Uri devServerListeningUri);
}

/// <summary>
/// Loopback-only (<c>127.0.0.1</c>) JSON-RPC 2.0 WebSocket relay server for <c>ravia run -t web</c>.
/// Rejects cross-origin local client upgrades on <c>/</c>, rejects <c>/ravia-web-agent</c> upgrades
/// until <see cref="PinAllowedBrowserOrigin"/> is called, accepts equivalent loopback origins
/// (<c>127.0.0.1</c>, <c>localhost</c>, <c>[::1]</c>) on the exact pinned scheme and port, returns
/// HTTP <c>404</c> for unknown paths, enforces a <c>4 MiB</c> frame cap, multiplexes concurrent
/// client JSON-RPC <c>id</c>s, and fails in-flight requests fast with <c>-32003</c> on browser reload.
/// </summary>
public sealed class WebDiagnosticsRelayServer : IWebDiagnosticsRelay
{
    /// <summary>Dedicated WebSocket path used by the Debug browser WebAssembly agent.</summary>
    public const string AgentPath = "/ravia-web-agent";

    /// <summary>Maximum allowed single JSON-RPC WebSocket message size (<c>4 MiB</c>).</summary>
    public const int MaxRelayMessageBytes = 4 * 1024 * 1024;

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _stateLock = new();
    private readonly List<RelaySocket> _localClients = new();
    private readonly ConcurrentDictionary<long, PendingRequest> _pending = new();
    private readonly Task _acceptLoopTask;

    private Uri? _pinnedListeningUri;
    private RelaySocket? _activeAgent;
    private long _nextRelayId;
    private int _disposed;

    private WebDiagnosticsRelayServer(TcpListener listener, int boundPort)
    {
        _listener = listener;
        BoundPort = boundPort;
        BoundEndpoint = new Uri($"ws://127.0.0.1:{boundPort.ToString(CultureInfo.InvariantCulture)}/");
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    /// <inheritdoc />
    public Uri BoundEndpoint { get; }

    /// <inheritdoc />
    public int BoundPort { get; }

    /// <inheritdoc />
    public bool IsBrowserAgentConnected
    {
        get
        {
            lock (_stateLock)
            {
                return _activeAgent is { Socket.State: WebSocketState.Open };
            }
        }
    }

    /// <summary>
    /// Starts a loopback <see cref="WebDiagnosticsRelayServer"/> bound to <c>127.0.0.1:<paramref name="port"/></c>
    /// (pass <c>0</c> for an ephemeral loopback port).
    /// </summary>
    public static WebDiagnosticsRelayServer Start(int port = RaviaDiagnosticsAgent.DefaultPort)
    {
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Relay port must be in 0..65535.");
        }

        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        int actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        return new WebDiagnosticsRelayServer(listener, actualPort);
    }

    /// <inheritdoc />
    public void PinAllowedBrowserOrigin(Uri devServerListeningUri)
    {
        ArgumentNullException.ThrowIfNull(devServerListeningUri);
        if (!devServerListeningUri.IsAbsoluteUri ||
            !IsHttpOrHttps(devServerListeningUri.Scheme) ||
            !IsLoopbackHost(devServerListeningUri.Host))
        {
            throw new ArgumentException("Pinned dev server listening URI must be an absolute loopback http/https URI.", nameof(devServerListeningUri));
        }

        lock (_stateLock)
        {
            _pinnedListeningUri = devServerListeningUri;
        }
    }

    /// <summary>
    /// Validates whether a browser <c>Origin</c> header matches the exact pinned dev-server scheme and port
    /// across equivalent loopback hosts (<c>127.0.0.1</c>, <c>localhost</c>, <c>[::1]</c>).
    /// </summary>
    public static bool IsOriginAllowedForPinnedServer(string? originHeader, Uri? pinnedListeningUri)
    {
        if (pinnedListeningUri is null || string.IsNullOrWhiteSpace(originHeader))
        {
            return false;
        }

        if (!pinnedListeningUri.IsAbsoluteUri ||
            !IsHttpOrHttps(pinnedListeningUri.Scheme) ||
            !IsLoopbackHost(pinnedListeningUri.Host))
        {
            return false;
        }

        if (!Uri.TryCreate(originHeader.Trim(), UriKind.Absolute, out Uri? originUri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(originUri.UserInfo) ||
            !string.Equals(originUri.AbsolutePath, "/", StringComparison.Ordinal) ||
            !string.IsNullOrEmpty(originUri.Query) ||
            !string.IsNullOrEmpty(originUri.Fragment))
        {
            return false;
        }

        if (!string.Equals(originUri.Scheme, pinnedListeningUri.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (originUri.Port != pinnedListeningUri.Port)
        {
            return false;
        }

        return IsLoopbackHost(originUri.Host);
    }

    private static bool IsHttpOrHttps(string scheme) =>
        string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool IsLoopbackHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        string trimmed = host.Trim();
        return string.Equals(trimmed, "127.0.0.1", StringComparison.Ordinal) ||
            string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "::1", StringComparison.Ordinal) ||
            string.Equals(trimmed, "[::1]", StringComparison.Ordinal);
    }

    private bool IsKnownPath(string path) =>
        string.Equals(path, "/", StringComparison.Ordinal) ||
        string.Equals(path, AgentPath, StringComparison.Ordinal);

    private bool ValidateOrigin(string path, string? origin)
    {
        if (string.Equals(path, AgentPath, StringComparison.Ordinal))
        {
            Uri? pinned;
            lock (_stateLock)
            {
                pinned = _pinnedListeningUri;
            }

            return IsOriginAllowedForPinnedServer(origin, pinned);
        }

        // Standard local RPC clients on `/` must never carry a browser Origin header (CSWSH protection).
        return string.IsNullOrEmpty(origin);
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

            _ = Task.Run(() => HandleConnectionAsync(tcp, ct), CancellationToken.None);
        }
    }

    private async Task HandleConnectionAsync(TcpClient tcp, CancellationToken ct)
    {
        tcp.NoDelay = true;
        NetworkStream stream = tcp.GetStream();
        WebSocketHandshakeInfo handshake;
        try
        {
            handshake = await WebSocketHandshake.AcceptAsync(
                stream,
                expectedAuthToken: null,
                originValidator: ValidateOrigin,
                pathValidator: IsKnownPath,
                ct).ConfigureAwait(false);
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

        var peer = new RelaySocket(tcp, handshake.Socket);
        if (string.Equals(handshake.RequestPath, AgentPath, StringComparison.Ordinal))
        {
            await RunBrowserAgentLoopAsync(peer, ct).ConfigureAwait(false);
        }
        else
        {
            await RunLocalClientLoopAsync(peer, ct).ConfigureAwait(false);
        }
    }

    private async Task RunBrowserAgentLoopAsync(RelaySocket agent, CancellationToken ct)
    {
        RelaySocket? displaced = null;
        lock (_stateLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                agent.Dispose();
                return;
            }

            displaced = _activeAgent;
            _activeAgent = agent;
        }

        if (displaced is not null)
        {
            FailPendingForAgent(displaced, "Browser WebAssembly diagnostics session reloaded; retry request.");
            displaced.Dispose();
        }

        try
        {
            await PumpMessagesAsync(agent, HandleAgentMessageAsync, ct).ConfigureAwait(false);
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeAgent, agent))
                {
                    _activeAgent = null;
                }
            }

            FailPendingForAgent(agent, "Browser WebAssembly diagnostics session disconnected.");
            agent.Dispose();
        }
    }

    private async Task RunLocalClientLoopAsync(RelaySocket client, CancellationToken ct)
    {
        lock (_stateLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                client.Dispose();
                return;
            }

            _localClients.Add(client);
        }

        try
        {
            await PumpMessagesAsync(client, (payload, token) => HandleClientMessageAsync(client, payload, token), ct).ConfigureAwait(false);
        }
        finally
        {
            lock (_stateLock)
            {
                _localClients.Remove(client);
            }

            foreach (KeyValuePair<long, PendingRequest> kv in _pending)
            {
                if (ReferenceEquals(kv.Value.Client, client))
                {
                    _ = _pending.TryRemove(kv.Key, out PendingRequest? removed);
                    _ = removed;
                }
            }

            client.Dispose();
        }
    }

    private async Task HandleClientMessageAsync(RelaySocket client, byte[] payload, CancellationToken ct)
    {
        string? originalRawId;
        bool hasId;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                await client.SendAsync(BuildErrorBytes(null, DiagnosticsRpcErrorCodes.InvalidRequest, "JSON-RPC payload must be an object."), ct).ConfigureAwait(false);
                return;
            }

            hasId = root.TryGetProperty("id", out JsonElement idEl);
            originalRawId = hasId ? idEl.GetRawText() : null;
        }
        catch (JsonException)
        {
            await client.SendAsync(BuildErrorBytes(null, DiagnosticsRpcErrorCodes.ParseError, "Invalid JSON-RPC payload."), ct).ConfigureAwait(false);
            return;
        }

        RelaySocket? agent;
        lock (_stateLock)
        {
            agent = _activeAgent;
        }

        if (agent is null || agent.Socket.State != WebSocketState.Open)
        {
            if (hasId)
            {
                await client.SendAsync(
                    BuildErrorBytes(originalRawId, DiagnosticsRpcErrorCodes.SurfaceUnavailable, "No active browser WebAssembly diagnostics session is connected yet."),
                    ct).ConfigureAwait(false);
            }

            return;
        }

        if (!hasId)
        {
            await agent.SendAsync(payload, ct).ConfigureAwait(false);
            return;
        }

        long relayId = Interlocked.Increment(ref _nextRelayId);
        byte[] rewritten = RewriteJsonRpcId(payload, relayId.ToString(CultureInfo.InvariantCulture));
        _pending[relayId] = new PendingRequest(client, agent, originalRawId!);

        bool sent = await agent.SendAsync(rewritten, ct).ConfigureAwait(false);
        if (!sent && _pending.TryRemove(relayId, out PendingRequest? removed) && removed is not null)
        {
            _ = await removed.Client.SendAsync(
                BuildErrorBytes(removed.OriginalRawId, DiagnosticsRpcErrorCodes.SurfaceUnavailable, "Browser WebAssembly diagnostics session disconnected while forwarding request."),
                ct).ConfigureAwait(false);
        }
    }

    private async Task HandleAgentMessageAsync(byte[] payload, CancellationToken ct)
    {
        long relayId;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("id", out JsonElement idEl) ||
                idEl.ValueKind != JsonValueKind.Number ||
                !idEl.TryGetInt64(out relayId))
            {
                return;
            }
        }
        catch (JsonException)
        {
            return;
        }

        if (_pending.TryRemove(relayId, out PendingRequest? pending) && pending is not null)
        {
            byte[] restored = RewriteJsonRpcId(payload, pending.OriginalRawId);
            await pending.Client.SendAsync(restored, ct).ConfigureAwait(false);
        }
    }

    private void FailPendingForAgent(RelaySocket targetAgent, string message)
    {
        foreach (KeyValuePair<long, PendingRequest> kv in _pending)
        {
            if (ReferenceEquals(kv.Value.Agent, targetAgent) &&
                _pending.TryRemove(kv.Key, out PendingRequest? req) &&
                req is not null)
            {
                byte[] err = BuildErrorBytes(req.OriginalRawId, DiagnosticsRpcErrorCodes.SurfaceUnavailable, message);
                _ = Task.Run(() => req.Client.SendAsync(err, CancellationToken.None));
            }
        }
    }

    private static async Task PumpMessagesAsync(
        RelaySocket peer,
        Func<byte[], CancellationToken, Task> onMessageAsync,
        CancellationToken ct)
    {
        byte[] chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        using var buffer = new MemoryStream(4096);
        try
        {
            while (!ct.IsCancellationRequested && peer.Socket.State == WebSocketState.Open)
            {
                buffer.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await peer.Socket.ReceiveAsync(chunk, ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        try
                        {
                            await peer.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Ignore peer close race.
                        }

                        return;
                    }

                    if (buffer.Length + result.Count > MaxRelayMessageBytes)
                    {
                        try
                        {
                            await peer.Socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "Message exceeded 4 MiB limit.", CancellationToken.None).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Ignore peer close race.
                        }

                        return;
                    }

                    buffer.Write(chunk, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text || buffer.Length == 0)
                {
                    continue;
                }

                await onMessageAsync(buffer.ToArray(), ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
        {
            // Normal disconnect or shutdown.
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private static byte[] RewriteJsonRpcId(byte[] utf8Json, string replacementRawIdJson)
    {
        using JsonDocument doc = JsonDocument.Parse(utf8Json);
        using var ms = new MemoryStream(utf8Json.Length + 32);
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            bool wroteId = false;
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "id", StringComparison.Ordinal))
                {
                    writer.WritePropertyName("id");
                    writer.WriteRawValue(replacementRawIdJson);
                    wroteId = true;
                }
                else
                {
                    prop.WriteTo(writer);
                }
            }

            if (!wroteId)
            {
                writer.WritePropertyName("id");
                writer.WriteRawValue(replacementRawIdJson);
            }

            writer.WriteEndObject();
        }

        return ms.ToArray();
    }

    private static byte[] BuildErrorBytes(string? rawIdJson, int code, string message)
    {
        using var ms = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            if (!string.IsNullOrWhiteSpace(rawIdJson))
            {
                writer.WriteRawValue(rawIdJson);
            }
            else
            {
                writer.WriteNullValue();
            }

            writer.WriteStartObject("error");
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return ms.ToArray();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        _listener.Stop();

        RelaySocket? agentSnapshot;
        RelaySocket[] clientSnapshot;
        lock (_stateLock)
        {
            agentSnapshot = _activeAgent;
            _activeAgent = null;
            clientSnapshot = _localClients.ToArray();
            _localClients.Clear();
        }

        _pending.Clear();
        agentSnapshot?.Dispose();
        for (int i = 0; i < clientSnapshot.Length; i++)
        {
            clientSnapshot[i].Dispose();
        }

        try
        {
            await _acceptLoopTask.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
        }
        catch
        {
            // Non-blocking teardown.
        }

        _cts.Dispose();
    }

    private sealed record PendingRequest(RelaySocket Client, RelaySocket Agent, string OriginalRawId);

    private sealed class RelaySocket(TcpClient tcp, WebSocket socket) : IDisposable
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private int _disposed;

        public WebSocket Socket { get; } = socket;

        public async Task<bool> SendAsync(byte[] payload, CancellationToken ct)
        {
            if (Volatile.Read(ref _disposed) != 0 || Socket.State != WebSocketState.Open)
            {
                return false;
            }

            try
            {
                await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            try
            {
                if (Volatile.Read(ref _disposed) == 0 && Socket.State == WebSocketState.Open)
                {
                    await Socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
                    return true;
                }

                return false;
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
            {
                return false;
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                Socket.Dispose();
            }
            catch
            {
                // Best-effort cleanup.
            }

            try
            {
                tcp.Dispose();
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }
}
