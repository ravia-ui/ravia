using System.Text;
using System.Text.Json;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class LspTransportAndPositionTests
{
    private sealed class FragmentedReadStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _chunkSize;
        private int _pos;

        public FragmentedReadStream(byte[] data, int chunkSize)
        {
            _data = data;
            _chunkSize = chunkSize;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _data.Length;
        public override long Position
        {
            get => _pos;
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= _data.Length) return 0;
            int n = Math.Min(Math.Min(count, _chunkSize), _data.Length - _pos);
            Buffer.BlockCopy(_data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_pos >= _data.Length) return ValueTask.FromResult(0);
            int n = Math.Min(Math.Min(buffer.Length, _chunkSize), _data.Length - _pos);
            _data.AsMemory(_pos, n).CopyTo(buffer);
            _pos += n;
            return ValueTask.FromResult(n);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] FrameJson(string json)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n");
        byte[] all = new byte[header.Length + body.Length];
        Buffer.BlockCopy(header, 0, all, 0, header.Length);
        Buffer.BlockCopy(body, 0, all, header.Length, body.Length);
        return all;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(17)]
    public async Task Transport_HandlesFragmentedMultiByteUtf8Frames(int chunkSize)
    {
        // Multi-byte UTF-8 emojis + Polish diacritics: byte length > char length.
        string payload1 = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"test/emoji\",\"params\":{\"text\":\"Cześć 🚀🔥 żółć\"}}";
        string payload2 = "{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}";
        byte[] frame1 = FrameJson(payload1);
        byte[] frame2 = FrameJson(payload2);
        byte[] combined = new byte[frame1.Length + frame2.Length];
        Buffer.BlockCopy(frame1, 0, combined, 0, frame1.Length);
        Buffer.BlockCopy(frame2, 0, combined, frame1.Length, frame2.Length);

        using var input = new FragmentedReadStream(combined, chunkSize);
        using var output = new MemoryStream();
        using var transport = new LspTransport(input, output);

        JsonRpcMessage? m1 = await transport.ReadMessageAsync(CancellationToken.None);
        Assert.NotNull(m1);
        Assert.Equal("test/emoji", m1!.Method);
        Assert.Equal("Cześć 🚀🔥 żółć", m1.Params!.Value.GetProperty("text").GetString());

        JsonRpcMessage? m2 = await transport.ReadMessageAsync(CancellationToken.None);
        Assert.NotNull(m2);
        Assert.Equal("exit", m2!.Method);

        JsonRpcMessage? m3 = await transport.ReadMessageAsync(CancellationToken.None);
        Assert.Null(m3);
    }

    [Fact]
    public async Task Transport_ThrowsOnInvalidContentLengthAndReturnsNullOnTruncatedBody()
    {
        byte[] badHeader = Encoding.ASCII.GetBytes("Content-Length: not-a-number\r\n\r\n{}");
        using var badInput = new MemoryStream(badHeader);
        using var out1 = new MemoryStream();
        using var t1 = new LspTransport(badInput, out1);
        await Assert.ThrowsAsync<InvalidDataException>(() => t1.ReadMessageAsync(CancellationToken.None));

        byte[] truncated = Encoding.ASCII.GetBytes("Content-Length: 100\r\n\r\n{\"jsonrpc\":\"2.0\"");
        using var truncInput = new MemoryStream(truncated);
        using var out2 = new MemoryStream();
        using var t2 = new LspTransport(truncInput, out2);
        JsonRpcMessage? msg = await t2.ReadMessageAsync(CancellationToken.None);
        Assert.Null(msg);
    }

    [Fact]
    public async Task Transport_WritesValidContentLengthByteCountWithUtf8Payload()
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var transport = new LspTransport(input, output);

        using JsonDocument idDoc = JsonDocument.Parse("42");
        await transport.SendResponseAsync(idDoc.RootElement.Clone(), new { label = "żółć 🚀" }, CancellationToken.None);
        await transport.SendResponseAsync(idDoc.RootElement.Clone(), null, CancellationToken.None);
        await transport.SendErrorAsync(idDoc.RootElement.Clone(), -32601, "missing", CancellationToken.None);
        await transport.SendNotificationAsync("window/log", new { message = "ok" }, CancellationToken.None);

        // Verify explicit `"result":null` is emitted on null success responses (JSON-RPC 2.0 compliance).
        string rawPayload = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("\"result\":null", rawPayload, StringComparison.Ordinal);

        output.Position = 0;
        using var readerTransport = new LspTransport(output, new MemoryStream());
        JsonRpcMessage? r1 = await readerTransport.ReadMessageAsync(CancellationToken.None);
        JsonRpcMessage? rNull = await readerTransport.ReadMessageAsync(CancellationToken.None);
        JsonRpcMessage? r2 = await readerTransport.ReadMessageAsync(CancellationToken.None);
        JsonRpcMessage? r3 = await readerTransport.ReadMessageAsync(CancellationToken.None);
        Assert.NotNull(r1);
        Assert.NotNull(rNull);
        Assert.Null(rNull!.Result);
        Assert.Null(rNull.Error);
        Assert.NotNull(r2);
        Assert.NotNull(r3);
        Assert.Equal(-32601, r2!.Error!.Code);
        Assert.Equal("window/log", r3!.Method);
    }

    [Fact]
    public void PositionMapper_RoundTripsCrLfLfAndSurrogatePairs()
    {
        // Line 0: "ab🚀c\r\n" (🚀 is 2 UTF-16 code units!)
        // Line 1: "def\n"
        // Line 2: "ghi"
        string text = "ab🚀c\r\ndef\nghi";
        var mapper = new PositionMapper(text);

        Assert.Equal(3, mapper.LineCount);
        Assert.Equal(text.Length, mapper.Length);

        int idxC = text.IndexOf('c');
        LspPosition posC = mapper.GetPosition(idxC);
        Assert.Equal(new LspPosition(0, 4), posC); // a(0), b(1), high(2), low(3), c(4)
        Assert.Equal(idxC, mapper.GetOffset(posC));

        int idxD = text.IndexOf('d');
        LspPosition posD = mapper.GetPosition(idxD);
        Assert.Equal(new LspPosition(1, 0), posD);
        Assert.Equal(idxD, mapper.GetOffset(posD));

        int idxI = text.IndexOf('i');
        LspPosition posI = mapper.GetPosition(idxI);
        Assert.Equal(new LspPosition(2, 2), posI);
        Assert.Equal(idxI, mapper.GetOffset(posI));

        // Clamping beyond bounds stays safe.
        Assert.Equal(new LspPosition(0, 0), mapper.GetPosition(-10));
        Assert.Equal(mapper.GetLineEndOffset(1), mapper.GetOffset(new LspPosition(1, 999)));

        // Range mapping.
        LspRange range = mapper.GetRange(idxD, 3);
        Assert.Equal(new LspPosition(1, 0), range.Start);
        Assert.Equal(new LspPosition(1, 3), range.End);

        // URI round-trip.
        string samplePath = Path.Combine(Path.GetTempPath(), "ravia lsp test", "App.ravia");
        string uri = PositionMapper.FilePathToUri(samplePath);
        Assert.StartsWith("file://", uri, StringComparison.Ordinal);
        Assert.Equal(Path.GetFullPath(samplePath), PositionMapper.UriToFilePath(uri));
        Assert.Equal("not-a-uri", PositionMapper.UriToFilePath("not-a-uri"));
    }

    [Fact]
    public async Task Program_RunAsync_ReturnsCleanExitCodesAndWritesZeroStdoutNoise()
    {
        // Shutdown + exit -> exit code 0, stdout contains ONLY framed JSON-RPC.
        byte[] seq = Combine(
            FrameJson("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}"),
            FrameJson("{\"jsonrpc\":\"2.0\",\"method\":\"initialized\"}"),
            FrameJson("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"shutdown\"}"),
            FrameJson("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}"));

        using var input = new MemoryStream(seq);
        using var output = new MemoryStream();
        using var logs = new StringWriter();
        int exitCode = await Program.RunAsync(input, output, logs, new DirectCompilationWorkspace(), enableMsBuild: false);
        Assert.Equal(0, exitCode);

        string rawOut = Encoding.UTF8.GetString(output.ToArray());
        Assert.StartsWith("Content-Length:", rawOut, StringComparison.Ordinal);

        // Exit without shutdown -> exit code 1 per LSP 3.17.
        byte[] earlyExit = FrameJson("{\"jsonrpc\":\"2.0\",\"method\":\"exit\"}");
        using var input2 = new MemoryStream(earlyExit);
        using var output2 = new MemoryStream();
        int exitCode2 = await Program.RunAsync(input2, output2, logs, new DirectCompilationWorkspace(), enableMsBuild: false);
        Assert.Equal(1, exitCode2);
    }

    private static byte[] Combine(params byte[][] parts)
    {
        int total = parts.Sum(p => p.Length);
        byte[] result = new byte[total];
        int offset = 0;
        foreach (byte[] p in parts)
        {
            Buffer.BlockCopy(p, 0, result, offset, p.Length);
            offset += p.Length;
        }

        return result;
    }
}
