using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("LaneEW3bNonParallel")]
public sealed class LaneEW3bNetworkInspectorTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class OneShotNonSeekableStream(byte[] payload) : Stream
    {
        private int _offset;
        public bool WasRead { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            WasRead = true;
            int avail = payload.Length - _offset;
            if (avail <= 0) return 0;
            int n = Math.Min(avail, count);
            Buffer.BlockCopy(payload, _offset, buffer, offset, n);
            _offset += n;
            return n;
        }
    }

    private sealed class ChunkedStreamContent(Stream stream) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context) =>
            stream.CopyToAsync(target);

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult(stream);

        // Intentionally return false so Content-Length is null (simulating HTTP chunked transfer encoding).
        protected override bool TryComputeLength(out long length)
        {
            length = 0L;
            return false;
        }

        public static ChunkedStreamContent Create(byte[] bytes, string mediaType)
        {
            var content = new ChunkedStreamContent(new OneShotNonSeekableStream(bytes));
            content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            return content;
        }
    }

    private sealed class InlineDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool TryPost(Action callback) { callback(); return true; }
    }

    private sealed class NullRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1u, 1u, 0u, 0u);
        public RaviaRenderStats RedrawCached() => new(1u, 1u, 0u, 0u);
    }

    private sealed class MinimalComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            _ = b.Box(in s, self.Value, 1u);
        }
    }

    [Fact]
    public async Task RedactsSensitiveHeaders_UriUserInfo_QueryParams_FragmentTokens_AndFormUrlEncodedBodies()
    {
        var store = new RaviaDiagnosticsNetworkStore(capacity: 16);
        var options = new NetworkInspectorOptions
        {
            CaptureBodyPreview = true,
            MaxBodyPreviewBytes = 1024,
            AdditionalRedactedHeaders = ["X-My-Custom-Header"],
        };

        var stub = new StubHttpHandler(static (_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            };
            resp.Headers.TryAddWithoutValidation("Set-Cookie", "sid=supersecretcookie; HttpOnly");
            resp.Headers.TryAddWithoutValidation("X-Request-Id", "req-42");
            return Task.FromResult(resp);
        });

        using var handler = new RaviaDiagnosticsHttpHandler(stub, options, store);
        using var client = new HttpClient(handler);

        using var req = new HttpRequestMessage(
            HttpMethod.Post,
            "https://alice:topsecret@api.example.com/v1/oauth?access_token=tok123&api_key=k99&key=exactkey&code=authcode&page=2#id_token=jwt999&state=safe");
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer bearer_secret");
        req.Headers.TryAddWithoutValidation("Proxy-Authorization", "Basic proxy_secret");
        req.Headers.TryAddWithoutValidation("Cookie", "session=cookie_secret");
        req.Headers.TryAddWithoutValidation("X-Api-Key", "header_key_secret");
        req.Headers.TryAddWithoutValidation("X-My-Custom-Header", "custom_secret");
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        req.Content = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("username", "alice"),
            new KeyValuePair<string, string>("password", "hunter2"),
            new KeyValuePair<string, string>("client_secret", "cs_987"),
        ]);

        using HttpResponseMessage resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("{\"ok\":true}", await resp.Content.ReadAsStringAsync());

        DiagnosticsNetworkSnapshot snap = store.GetSnapshot(limit: 10);
        Assert.Single(snap.Requests);
        DiagnosticsHttpRecord rec = snap.Requests[0];

        // Verify zero raw secrets leaked anywhere in URL, DisplayPath, headers, or form body!
        Assert.DoesNotContain("topsecret", rec.Url);
        Assert.DoesNotContain("alice:", rec.Url);
        Assert.DoesNotContain("tok123", rec.Url);
        Assert.DoesNotContain("k99", rec.Url);
        Assert.DoesNotContain("exactkey", rec.Url);
        Assert.DoesNotContain("authcode", rec.Url);
        Assert.DoesNotContain("jwt999", rec.Url);
        Assert.Contains("[REDACTED]@", rec.Url);
        Assert.Contains("page=2", rec.Url);
        Assert.Contains("state=safe", rec.Url);
        Assert.DoesNotContain("tok123", rec.DisplayPath);

        Assert.Equal("[REDACTED]", rec.RequestHeaders.First(static h => string.Equals(h.Name, "Authorization", StringComparison.OrdinalIgnoreCase)).Value);
        Assert.Equal("[REDACTED]", rec.RequestHeaders.First(static h => string.Equals(h.Name, "Proxy-Authorization", StringComparison.OrdinalIgnoreCase)).Value);
        Assert.Equal("[REDACTED]", rec.RequestHeaders.First(static h => string.Equals(h.Name, "Cookie", StringComparison.OrdinalIgnoreCase)).Value);
        Assert.Equal("[REDACTED]", rec.RequestHeaders.First(static h => string.Equals(h.Name, "X-Api-Key", StringComparison.OrdinalIgnoreCase)).Value);
        Assert.Equal("[REDACTED]", rec.RequestHeaders.First(static h => string.Equals(h.Name, "X-My-Custom-Header", StringComparison.OrdinalIgnoreCase)).Value);
        Assert.Equal("application/json", rec.RequestHeaders.First(static h => string.Equals(h.Name, "Accept", StringComparison.OrdinalIgnoreCase)).Value);

        Assert.Equal("[REDACTED]", rec.ResponseHeaders.First(static h => string.Equals(h.Name, "Set-Cookie", StringComparison.OrdinalIgnoreCase)).Value);
        Assert.Equal("req-42", rec.ResponseHeaders.First(static h => string.Equals(h.Name, "X-Request-Id", StringComparison.OrdinalIgnoreCase)).Value);

        Assert.NotNull(rec.RequestBodyPreview);
        Assert.Contains("username=alice", rec.RequestBodyPreview);
        Assert.DoesNotContain("hunter2", rec.RequestBodyPreview);
        Assert.DoesNotContain("cs_987", rec.RequestBodyPreview);
        Assert.Contains("password=[REDACTED]", rec.RequestBodyPreview);
        Assert.Contains("client_secret=[REDACTED]", rec.RequestBodyPreview);
    }

    [Fact]
    public async Task ChunkedLargeJsonStreamOver256KiB_StreamsIntactWithoutThrowing_AndTruncatesPreviewSafely()
    {
        // Build a 320 KiB chunked JSON payload (exceeds 256 KiB; Content-Length == null).
        string largeJson = "{\"payload\":\"" + new string('x', 320 * 1024) + "\"}";
        byte[] largeBytes = Encoding.UTF8.GetBytes(largeJson);

        var store = new RaviaDiagnosticsNetworkStore(capacity: 8);
        var options = new NetworkInspectorOptions
        {
            CaptureBodyPreview = true,
            MaxBodyPreviewBytes = 512,
        };

        var stub = new StubHttpHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = ChunkedStreamContent.Create(largeBytes, "application/json"),
            };
            return Task.FromResult(resp);
        });

        using var handler = new RaviaDiagnosticsHttpHandler(stub, options, store);
        using var client = new HttpClient(handler);

        using HttpResponseMessage response = await client.GetAsync("https://api.example.com/v1/stream");
        string callerBody = await response.Content.ReadAsStringAsync();

        // Caller MUST receive 100% of the 320 KiB body intact with zero truncation or exception!
        Assert.Equal(largeJson.Length, callerBody.Length);
        Assert.Equal(largeJson, callerBody);

        DiagnosticsNetworkSnapshot snap = store.GetSnapshot(limit: 10);
        Assert.Single(snap.Requests);
        DiagnosticsHttpRecord rec = snap.Requests[0];
        Assert.True(rec.BodyTruncated);
        Assert.NotNull(rec.ResponseBodyPreview);
        Assert.Equal(512, rec.ResponseBodyPreview!.Length);
        Assert.StartsWith("{\"payload\":\"xxxx", rec.ResponseBodyPreview);
    }

    [Fact]
    public async Task OneShotNonSeekableUploadStream_IsNeverConsumedByInspector()
    {
        byte[] uploadPayload = Encoding.UTF8.GetBytes("{\"chunk\":123}");
        var oneShot = new OneShotNonSeekableStream(uploadPayload);
        string? receivedByServer = null;

        var store = new RaviaDiagnosticsNetworkStore(capacity: 8);
        var stub = new StubHttpHandler(async (req, ct) =>
        {
            receivedByServer = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.Created);
        });

        using var handler = new RaviaDiagnosticsHttpHandler(
            stub,
            new NetworkInspectorOptions { CaptureBodyPreview = true },
            store);
        using var client = new HttpClient(handler);

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/v1/upload")
        {
            Content = new StreamContent(oneShot),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using HttpResponseMessage resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.Equal("{\"chunk\":123}", receivedByServer);

        DiagnosticsNetworkSnapshot snap = store.GetSnapshot(limit: 10);
        Assert.Single(snap.Requests);
        Assert.Null(snap.Requests[0].RequestBodyPreview);
    }

    [Fact]
    public async Task RingBufferCap_WrapHttpHandlerRegistrySeam_AndNetworkRpcRoundTrip()
    {
        RaviaDiagnosticsNetworkStore.Default.Clear();
        RaviaDiagnosticsAgent.EnsureRegistered();

        // Bounded ring cap check on dedicated store.
        var cappedStore = new RaviaDiagnosticsNetworkStore(capacity: 4);
        var stub = new StubHttpHandler(static (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using (var cappedHandler = new RaviaDiagnosticsHttpHandler(stub, store: cappedStore))
        using (var cappedClient = new HttpClient(cappedHandler))
        {
            for (int i = 0; i < 10; i++)
            {
                using HttpResponseMessage _ = await cappedClient.GetAsync($"https://api.example.com/item/{i}");
            }
        }

        DiagnosticsNetworkSnapshot cappedSnap = cappedStore.GetSnapshot(limit: 20);
        Assert.Equal(4, cappedSnap.Requests.Length);
        Assert.Equal(10L, cappedSnap.TotalCapturedCount);
        Assert.EndsWith("/item/6", cappedSnap.Requests[0].Url);
        Assert.EndsWith("/item/9", cappedSnap.Requests[^1].Url);

        // Verify RaviaDiagnosticsRegistry.WrapHttpHandler + network.getRequests & network.clear RPCs.
        HttpMessageHandler wrapped = RaviaDiagnosticsRegistry.WrapHttpHandler(
            new StubHttpHandler(static (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted))));
        Assert.IsType<RaviaDiagnosticsHttpHandler>(wrapped);

        using (var http = new HttpClient(wrapped))
        {
            using HttpResponseMessage resp = await http.GetAsync("https://api.example.com/v1/health?token=secret_rpc");
            Assert.Equal(HttpStatusCode.Accepted, resp.StatusCode);
        }

        var scene = new ComponentScene<MinimalComponent>(new MinimalComponent());
        using var arena = new FrameArena();
        var controller = new FrameLoopController(scene, arena, new NullRenderer(), ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineDispatcher(),
            new RaviaDiagnosticsHostOptions("NetRpcTest", Port: 0));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        DiagnosticsNetworkSnapshot rpcSnap = await driver.GetNetworkRequestsAsync(limit: 20);
        Assert.Contains(rpcSnap.Requests, static r => r.StatusCode == 202 && r.Url.Contains("token=[REDACTED]"));

        await driver.ClearNetworkRequestsAsync();
        DiagnosticsNetworkSnapshot afterClear = await driver.GetNetworkRequestsAsync(limit: 20);
        Assert.Empty(afterClear.Requests);
    }

    [Fact]
    public async Task SseAndNdjsonBypassBodyPeeking_SyncReadAsStreamWorks_MaxEntriesHonored_AndPeekThrowDisposesResponse()
    {
        // 1. SSE (text/event-stream) and NDJSON (application/x-ndjson) must bypass body peeking completely so live streams never hang!
        var sseStore = new RaviaDiagnosticsNetworkStore(capacity: 16);
        var sseStub = new StubHttpHandler((req, _) =>
        {
            string ct = req.RequestUri!.AbsolutePath.Contains("ndjson") ? "application/x-ndjson" : "text/event-stream";
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = ChunkedStreamContent.Create(Encoding.UTF8.GetBytes("data: hello\n\n"), ct),
            };
            return Task.FromResult(resp);
        });
        using (var sseHandler = new RaviaDiagnosticsHttpHandler(sseStub, new NetworkInspectorOptions { CaptureBodyPreview = true }, sseStore))
        using (var sseClient = new HttpClient(sseHandler))
        {
            using HttpResponseMessage sseResp = await sseClient.GetAsync("https://api.example.com/events");
            Assert.Equal("data: hello\n\n", await sseResp.Content.ReadAsStringAsync());

            using HttpResponseMessage ndResp = await sseClient.GetAsync("https://api.example.com/ndjson");
            Assert.Equal("data: hello\n\n", await ndResp.Content.ReadAsStringAsync());
        }

        DiagnosticsNetworkSnapshot sseSnap = sseStore.GetSnapshot(limit: 10);
        Assert.Equal(2, sseSnap.Requests.Length);
        Assert.All(sseSnap.Requests, static r => Assert.Null(r.ResponseBodyPreview));

        // 2. Synchronous ReadAsStream() works identically on PrefixedStreamContent!
        var syncStore = new RaviaDiagnosticsNetworkStore(capacity: 8);
        var syncStub = new StubHttpHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = ChunkedStreamContent.Create(Encoding.UTF8.GetBytes("{\"sync\":true,\"value\":12345}"), "application/json"),
            };
            return Task.FromResult(resp);
        });
        using (var syncHandler = new RaviaDiagnosticsHttpHandler(
            syncStub,
            new NetworkInspectorOptions { CaptureBodyPreview = true, MaxBodyPreviewBytes = 64 },
            syncStore))
        using (var syncClient = new HttpClient(syncHandler))
        {
            using HttpResponseMessage syncResp = await syncClient.GetAsync("https://api.example.com/sync");
            using Stream s = syncResp.Content.ReadAsStream();
            using var sr = new StreamReader(s, Encoding.UTF8);
            Assert.Equal("{\"sync\":true,\"value\":12345}", sr.ReadToEnd());
        }

        // 3. NetworkInspectorOptions.MaxEntries genuinely bounds retained entries and evicts oldest records!
        var customCapStore = new RaviaDiagnosticsNetworkStore();
        using (var capHandler = new RaviaDiagnosticsHttpHandler(
            new StubHttpHandler(static (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))),
            new NetworkInspectorOptions { MaxEntries = 3 },
            customCapStore))
        using (var capClient = new HttpClient(capHandler))
        {
            for (int i = 0; i < 6; i++)
            {
                using HttpResponseMessage _ = await capClient.GetAsync($"https://api.example.com/e/{i}");
            }
        }

        DiagnosticsNetworkSnapshot capSnap = customCapStore.GetSnapshot(limit: 10);
        Assert.Equal(3, customCapStore.Capacity);
        Assert.Equal(3, capSnap.Requests.Length);
        Assert.EndsWith("/e/3", capSnap.Requests[0].Url);
        Assert.EndsWith("/e/5", capSnap.Requests[^1].Url);

        // 4. Peek failure disposes HttpResponseMessage cleanly instead of leaking!
        var throwingContent = new ThrowingTrackDisposeContent();
        var leakStub = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = throwingContent }));
        using var leakHandler = new RaviaDiagnosticsHttpHandler(
            leakStub,
            new NetworkInspectorOptions { CaptureBodyPreview = true },
            new RaviaDiagnosticsNetworkStore(4));
        using var leakClient = new HttpClient(leakHandler);
        await Assert.ThrowsAsync<IOException>(() => leakClient.GetAsync("https://api.example.com/boom"));
        Assert.True(throwingContent.Disposed);
    }

    private sealed class ThrowingTrackDisposeContent : HttpContent
    {
        public bool Disposed { get; private set; }

        public ThrowingTrackDisposeContent()
        {
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(new IOException("Simulated stream read failure."));

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromException<Stream>(new IOException("Simulated stream read failure."));

        protected override bool TryComputeLength(out long length)
        {
            length = 0L;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
