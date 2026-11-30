using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ravia.LanguageServer.Protocol;

/// <summary>
/// Async <c>Content-Length</c> (UTF-8 byte count) JSON-RPC 2.0 stream transport for LSP 3.17.
/// Strictly writes framed JSON-RPC payloads only to <c>output</c>, never diagnostic logs.
/// </summary>
internal sealed class LspTransport : IDisposable
{
    private const int MaxPayloadBytes = 32 * 1024 * 1024;
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly byte[] _readBuffer = new byte[8192];
    private int _bufPos;
    private int _bufLen;

    public LspTransport(Stream input, Stream output)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public async Task<JsonRpcMessage?> ReadMessageAsync(CancellationToken ct)
    {
        int contentLength = -1;

        while (true)
        {
            string? line = await ReadHeaderLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                return null;
            }

            if (line.Length == 0)
            {
                if (contentLength >= 0)
                {
                    break;
                }

                continue;
            }

            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                string rawVal = line.Substring("Content-Length:".Length).Trim();
                if (!int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength) ||
                    contentLength < 0 ||
                    contentLength > MaxPayloadBytes)
                {
                    throw new InvalidDataException($"Invalid Content-Length header value: '{rawVal}'.");
                }
            }
        }

        byte[] payload = new byte[contentLength];
        int totalRead = 0;
        while (totalRead < contentLength)
        {
            int copied = CopyFromBuffer(payload, totalRead, contentLength - totalRead);
            if (copied > 0)
            {
                totalRead += copied;
                continue;
            }

            int n = await _input.ReadAsync(payload.AsMemory(totalRead, contentLength - totalRead), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return null;
            }

            totalRead += n;
        }

        return JsonSerializer.Deserialize<JsonRpcMessage>(payload, LspJson.Options);
    }

    public async Task SendResponseAsync(JsonElement id, object? result, CancellationToken ct)
    {
        var response = new JsonRpcSuccessResponse
        {
            Id = id,
            Result = result,
        };
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(response, LspJson.Options);
        await WriteFrameAsync(body, ct).ConfigureAwait(false);
    }

    public async Task SendErrorAsync(JsonElement id, int code, string message, CancellationToken ct)
    {
        var response = new JsonRpcErrorResponse
        {
            Id = id,
            Error = new JsonRpcError { Code = code, Message = message },
        };
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(response, LspJson.Options);
        await WriteFrameAsync(body, ct).ConfigureAwait(false);
    }

    public async Task SendNotificationAsync(string method, object? @params, CancellationToken ct)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(
            new { jsonrpc = "2.0", method, @params },
            LspJson.Options);
        await WriteFrameAsync(body, ct).ConfigureAwait(false);
    }

    public async Task WriteMessageAsync(JsonRpcMessage message, CancellationToken ct)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, LspJson.Options);
        await WriteFrameAsync(body, ct).ConfigureAwait(false);
    }

    private async Task WriteFrameAsync(byte[] utf8Body, CancellationToken ct)
    {
        string header = $"Content-Length: {utf8Body.Length}\r\n\r\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(header);

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(headerBytes, ct).ConfigureAwait(false);
            await _output.WriteAsync(utf8Body, ct).ConfigureAwait(false);
            await _output.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private int CopyFromBuffer(byte[] destination, int offset, int maxCount)
    {
        int available = _bufLen - _bufPos;
        if (available <= 0)
        {
            return 0;
        }

        int toCopy = Math.Min(available, maxCount);
        Buffer.BlockCopy(_readBuffer, _bufPos, destination, offset, toCopy);
        _bufPos += toCopy;
        return toCopy;
    }

    private async Task<string?> ReadHeaderLineAsync(CancellationToken ct)
    {
        var sb = new StringBuilder(64);
        bool anyByte = false;

        while (true)
        {
            if (_bufPos >= _bufLen)
            {
                _bufPos = 0;
                _bufLen = await _input.ReadAsync(_readBuffer, ct).ConfigureAwait(false);
                if (_bufLen == 0)
                {
                    return anyByte ? sb.ToString() : null;
                }
            }

            anyByte = true;
            byte b = _readBuffer[_bufPos++];
            if (b == (byte)'\n')
            {
                if (sb.Length > 0 && sb[sb.Length - 1] == '\r')
                {
                    sb.Length--;
                }

                return sb.ToString();
            }

            sb.Append((char)b);
        }
    }

    public void Dispose() => _writeLock.Dispose();
}
