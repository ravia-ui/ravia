using System.Buffers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace Ravia.Diagnostics;

internal readonly record struct WebSocketHandshakeResult(
    WebSocket? Socket,
    int HttpStatusCode,
    string Reason);

internal readonly record struct WebSocketHandshakeInfo(
    WebSocket? Socket,
    int HttpStatusCode,
    string Reason,
    string RequestPath);

internal static class WebSocketHandshake
{
    private const string Rfc6455Guid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private const int MaxHeaderBytes = 8192;

    public static async Task<WebSocketHandshakeResult> AcceptAsync(
        Stream stream,
        string? expectedAuthToken,
        CancellationToken ct)
    {
        WebSocketHandshakeInfo info = await AcceptAsync(
            stream,
            expectedAuthToken,
            originValidator: null,
            pathValidator: null,
            ct).ConfigureAwait(false);
        return new WebSocketHandshakeResult(info.Socket, info.HttpStatusCode, info.Reason);
    }

    public static async Task<WebSocketHandshakeInfo> AcceptAsync(
        Stream stream,
        string? expectedAuthToken,
        Func<string, string?, bool>? originValidator,
        Func<string, bool>? pathValidator,
        CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxHeaderBytes);
        try
        {
            int total = 0;
            int headerEnd = -1;
            while (total < MaxHeaderBytes)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(total, MaxHeaderBytes - total), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    return new WebSocketHandshakeInfo(null, 400, "Connection closed before HTTP header terminator.", string.Empty);
                }

                total += read;
                headerEnd = FindHeaderTerminator(buffer.AsSpan(0, total));
                if (headerEnd >= 0)
                {
                    break;
                }
            }

            if (headerEnd < 0)
            {
                await WriteErrorResponseAsync(stream, 431, "Request Header Fields Too Large", ct).ConfigureAwait(false);
                return new WebSocketHandshakeInfo(null, 431, "HTTP headers exceeded 8 KiB.", string.Empty);
            }

            string headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
            string[] lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0)
            {
                await WriteErrorResponseAsync(stream, 400, "Bad Request", ct).ConfigureAwait(false);
                return new WebSocketHandshakeInfo(null, 400, "Empty request line.", string.Empty);
            }

            string[] reqParts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (reqParts.Length < 3 ||
                !string.Equals(reqParts[0], "GET", StringComparison.OrdinalIgnoreCase) ||
                !reqParts[2].StartsWith("HTTP/1.1", StringComparison.OrdinalIgnoreCase))
            {
                await WriteErrorResponseAsync(stream, 400, "Bad Request", ct).ConfigureAwait(false);
                return new WebSocketHandshakeInfo(null, 400, "Expected HTTP/1.1 GET upgrade request.", string.Empty);
            }

            string requestTarget = reqParts[1];
            int queryIdx = requestTarget.IndexOf('?');
            string requestPath = queryIdx >= 0 ? requestTarget[..queryIdx] : requestTarget;

            if (pathValidator is not null && !pathValidator(requestPath))
            {
                await WriteErrorResponseAsync(stream, 404, "Not Found", ct).ConfigureAwait(false);
                return new WebSocketHandshakeInfo(null, 404, $"Unknown WebSocket endpoint path '{requestPath}'.", requestPath);
            }

            string? upgrade = null;
            string? connection = null;
            string? secKey = null;
            string? origin = null;
            string? authorization = null;

            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                string name = lines[i][..colon].Trim();
                string val = lines[i][(colon + 1)..].Trim();
                if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
                {
                    upgrade = val;
                }
                else if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                {
                    connection = val;
                }
                else if (name.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))
                {
                    secKey = val;
                }
                else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase))
                {
                    origin = val;
                }
                else if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
                {
                    authorization = val;
                }
            }

            bool hasConfiguredToken = !string.IsNullOrEmpty(expectedAuthToken);
            bool tokenMatches = hasConfiguredToken && MatchesBearerOrQueryToken(expectedAuthToken!, authorization, requestTarget);

            if (originValidator is not null)
            {
                if (!originValidator(requestPath, origin))
                {
                    await WriteErrorResponseAsync(stream, 403, "Forbidden", ct).ConfigureAwait(false);
                    return new WebSocketHandshakeInfo(null, 403, "Cross-origin WebSocket upgrade rejected (CSWSH protection).", requestPath);
                }
            }
            else if (!string.IsNullOrEmpty(origin) && !tokenMatches)
            {
                // Cross-Site WebSocket Hijacking (CSWSH) defense (D4):
                // Reject any browser-originated HTTP Upgrade carrying a non-empty Origin header unless an explicit
                // bearer token was configured and matched.
                await WriteErrorResponseAsync(stream, 403, "Forbidden", ct).ConfigureAwait(false);
                return new WebSocketHandshakeInfo(null, 403, "Cross-origin WebSocket upgrade rejected (CSWSH protection).", requestPath);
            }

            if (hasConfiguredToken && !tokenMatches)
            {
                await WriteErrorResponseAsync(stream, 401, "Unauthorized", ct).ConfigureAwait(false);
                return new WebSocketHandshakeInfo(null, 401, "Missing or invalid bearer token.", requestPath);
            }

            if (!string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase) ||
                connection is null ||
                connection.IndexOf("Upgrade", StringComparison.OrdinalIgnoreCase) < 0 ||
                string.IsNullOrWhiteSpace(secKey))
            {
                await WriteErrorResponseAsync(stream, 400, "Bad Request", ct).ConfigureAwait(false);
                return new WebSocketHandshakeInfo(null, 400, "Missing RFC 6455 Upgrade / Sec-WebSocket-Key headers.", requestPath);
            }

            string acceptKey = ComputeWebSocketAcceptKey(secKey);
            string responseHeaders =
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: " + acceptKey + "\r\n\r\n";
            byte[] respBytes = Encoding.ASCII.GetBytes(responseHeaders);
            await stream.WriteAsync(respBytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);

            WebSocket ws = WebSocket.CreateFromStream(
                stream,
                isServer: true,
                subProtocol: null,
                keepAliveInterval: TimeSpan.FromSeconds(30));
            return new WebSocketHandshakeInfo(ws, 101, "Switching Protocols", requestPath);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string ComputeWebSocketAcceptKey(string secWebSocketKey)
    {
        byte[] input = Encoding.ASCII.GetBytes(secWebSocketKey.Trim() + Rfc6455Guid);
#pragma warning disable CA5350 // SHA-1 is mandated by RFC 6455 §4.2.2 for Sec-WebSocket-Accept framing.
        byte[] digest = SHA1.HashData(input);
#pragma warning restore CA5350
        return Convert.ToBase64String(digest);
    }

    private static bool MatchesBearerOrQueryToken(string expectedToken, string? authorization, string requestTarget)
    {
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedToken);
        if (!string.IsNullOrEmpty(authorization) &&
            authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            string bearer = authorization["Bearer ".Length..].Trim();
            if (ConstantTimeEquals(expectedBytes, bearer))
            {
                return true;
            }
        }

        int qIdx = requestTarget.IndexOf('?');
        if (qIdx >= 0 && qIdx + 1 < requestTarget.Length)
        {
            string query = requestTarget[(qIdx + 1)..];
            string[] pairs = query.Split('&', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq > 0 && string.Equals(pairs[i][..eq], "token", StringComparison.Ordinal))
                {
                    string val = Uri.UnescapeDataString(pairs[i][(eq + 1)..]);
                    if (ConstantTimeEquals(expectedBytes, val))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool ConstantTimeEquals(ReadOnlySpan<byte> expected, string candidate)
    {
        byte[] candidateBytes = Encoding.UTF8.GetBytes(candidate);
        return CryptographicOperations.FixedTimeEquals(expected, candidateBytes);
    }

    private static int FindHeaderTerminator(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i <= data.Length - 4; i++)
        {
            if (data[i] == (byte)'\r' &&
                data[i + 1] == (byte)'\n' &&
                data[i + 2] == (byte)'\r' &&
                data[i + 3] == (byte)'\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task WriteErrorResponseAsync(Stream stream, int statusCode, string statusText, CancellationToken ct)
    {
        string payload = $"HTTP/1.1 {statusCode} {statusText}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n";
        byte[] bytes = Encoding.ASCII.GetBytes(payload);
        try
        {
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore broken client socket on error reply.
        }
    }
}
