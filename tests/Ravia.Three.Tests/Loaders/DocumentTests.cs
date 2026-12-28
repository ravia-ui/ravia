using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class DocumentTests
{
    private const string Root = "asset://Demo/models/fox.gltf";
    private const string Minimal = """{"asset":{"version":"2.0"},"nodes":[{}],"scenes":[{"nodes":[0]}]}""";
    private static MemoryStream Source(string text) => new(Encoding.UTF8.GetBytes(text));

    internal sealed class Loop : IDisposable
    {
        private readonly ConcurrentQueue<Action> _posts = new();
        private Action<long>? _frame;
        private long _serial;
        internal readonly LoadingManager Manager;

        internal Loop()
        {
            Manager = NewManager();
        }

        internal volatile bool RejectPosts;

        /// <summary>Runs posts on another thread, as a wrong dispatcher does.</summary>
        internal volatile bool PostElsewhere;

        private bool Post(Action action)
        {
            if (RejectPosts) return false;
            if (PostElsewhere) _ = Task.Run(action);
            else _posts.Enqueue(action);
            return true;
        }

        private bool Next(Action<long> frame)
        {
            Assert.Null(_frame);
            _frame = frame;
            return true;
        }

        internal bool Other(Action<long> frame) => Next(frame);
        internal LoadingManager NewManager(CancellationToken shutdown = default) => new(shutdown, Post, Next);

        internal long Advance()
        {
            var frame = _frame!;
            _frame = null;
            long before = GC.GetAllocatedBytesForCurrentThread();
            frame(++_serial);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        internal bool HasPendingPost => !_posts.IsEmpty;
        internal void WaitForFrame() => Wait(() => _frame is not null, false);

        internal void Wait(Func<bool> done, bool advance = true)
        {
            long until = Environment.TickCount64 + 10000;
            while (!done())
            {
                while (_posts.TryDequeue(out var a)) a();
                if (advance && _frame is { } frame)
                {
                    _frame = null;
                    frame(++_serial);
                }

                Assert.True(Environment.TickCount64 < until, "Timed out waiting for asset delivery.");
                Thread.Sleep(1);
            }
        }

        public void Dispose() => Manager.Dispose();
    }

    [Fact]
    public async Task WorkerValidatesSidecarsAndCoalescesWithoutSharingDisposal()
    {
        using var loop = new Loop();
        int owner = Environment.CurrentManagedThreadId;
        int reads = 0;
        var progress = new List<LoadProgress>();
        loop.Manager.Progress += _ => throw new InvalidOperationException();
        loop.Manager.Progress += progress.Add;
        using var cancel = new CancellationTokenSource();
        var loader = new GLTFLoader((pkg, path) =>
        {
            Assert.NotEqual(owner, Environment.CurrentManagedThreadId);
            Assert.Equal("Demo", pkg);
            Interlocked.Increment(ref reads);
            return path switch
            {
                "models/fox.gltf" => Source("""
                    {"asset":{"version":"2.0"},"extensionsUsed":["EXTRA","KHR_materials_unlit"],"nodes":[{}],"scenes":[{"nodes":[0]}],
                     "buffers":[{"uri":"../data/fox.bin","byteLength":4},{"uri":"data:application/octet-stream;base64,AQID","byteLength":3}]}
                    """),
                "data/fox.bin" => new MemoryStream([1, 2, 3, 4]),
                _ => null,
            };
        }, loop.Manager);
        long baseline = AssetWorker.Retained.Used;
        var first = loader.ParseAsync(Root);
        var cancelled = loader.ParseAsync(Root, cancel.Token);
        cancel.Cancel();
        loop.Wait(() => cancelled.IsCanceled, false);
        loop.WaitForFrame();
        Assert.False(first.IsCompleted);
        for (int i = 0; i < 10; i++)
        {
            using var stop = new CancellationTokenSource();
            var temporary = loader.ParseAsync(Root, stop.Token);
            stop.Cancel();
            loop.Wait(() => temporary.IsCanceled, false);
        }

        var second = loader.ParseAsync(Root);
        loop.Wait(() => first.IsCompleted && second.IsCompleted);
        using var one = await first;
        using var two = await second;
        Assert.NotSame(one, two);
        Assert.Equal(2, reads);
        Assert.Equal(1, one.SceneCount);
        Assert.Equal(1, two.NodeCount);
        Assert.Single(two.Warnings);
        Assert.Empty(two.RequiredExtensions);
        Assert.Equal(LoadStage.Started, progress[0].Stage);
        Assert.Equal(LoadStage.Completed, progress[^1].Stage);
        Assert.Equal(3, progress[^1].Completed);
        Assert.Equal(progress[^1].Total, progress[^1].Bytes);
        Assert.True(progress.Zip(progress.Skip(1), (a, b) => a.Bytes <= b.Bytes).All(x => x));
        one.Dispose();
        Assert.True(AssetWorker.Retained.Used > baseline);
        two.Dispose();
        Assert.Equal(baseline, AssetWorker.Retained.Used);
    }

    [Theory]
    [InlineData("""{"asset":{"version":"1.0"}}""", "Malformed")]
    [InlineData("""{"asset":{"version":"2.0","version":"2.0"}}""", "Malformed")]
    [InlineData("""{"asset":{"version":"2.0"},"extensionsRequired":["KHR_draco_mesh_compression"]}""", "Unsupported")]
    [InlineData("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":5,"uri":"data:application/octet-stream;base64,AQID"}]}""", "Malformed")]
    [InlineData("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":3,"uri":"data:text/plain;base64,AQID"}]}""", "InvalidDataUri")]
    [InlineData("""{"asset":{"version":"2.0"},"nodes":[{"children":[0]}]}""", "Malformed")]
    [InlineData("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":3,"uri":"../../outside"}]}""", "InvalidSource")]
    [InlineData("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":3,"uri":"asset://Elsewhere/file"}]}""", "InvalidSource")]
    public void RefusesInvalidDataBeforePublication(string text, string expected)
    {
        using var loop = new Loop();
        var loader = new GLTFLoader((_, _) => Source(text), loop.Manager);
        var request = loader.ParseAsync(Root);
        loop.Wait(() => request.IsCompleted);
        Assert.Equal(expected, Assert.IsType<GltfLoadException>(request.Exception!.InnerException).Code);
    }

    [Theory]
    [InlineData("asset://X/%2e%2e/a")]
    [InlineData("asset://X/d%252ff")]
    [InlineData("asset://X/a%5cb")]
    [InlineData("asset://X/%00")]
    [InlineData("https://user:pw@example.test/a")]
    [InlineData("file:///etc/hosts")]
    [InlineData("C:\\foo")]
    [InlineData("//bad")]
    [InlineData("asset://X/file?x")]
    public void InvalidAddressesFailWithoutOpening(string address) =>
        Assert.Throws<GltfLoadException>(() => ModelAddress.Resolve(address));

    [Fact]
    public void ShutdownDiscardsPendingCompletion()
    {
        long baseline = AssetWorker.Retained.Used;
        using var loop = new Loop();
        var loader = new GLTFLoader((_, _) => Source(Minimal), loop.Manager);
        var task = loader.ParseAsync(Root);
        loop.WaitForFrame();
        loop.Dispose();
        loop.Wait(() => task.IsCanceled && AssetWorker.Retained.Used == baseline, false);
        Assert.True(task.IsCanceled);
        Assert.Equal(baseline, AssetWorker.Retained.Used);
    }

    private sealed class Handler(bool redirect) : HttpMessageHandler
    {
        internal readonly List<Uri> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            var msg = new HttpResponseMessage(redirect ? HttpStatusCode.Redirect : HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(Minimal),
            };
            msg.Headers.Location = new Uri("https://other.invalid/file");
            return Task.FromResult(msg);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TrustedTransportSanitizesAndRejectsRedirects(bool redirect)
    {
        using var loop = new Loop();
        using var handler = new Handler(redirect);
        using var http = new HttpClient(handler);
        var loader = new GLTFLoader((_, _) => null, loop.Manager, http);
        var task = loader.ParseAsync("https://example.test/a?token=hidden");
        loop.Wait(() => task.IsCompleted);
        Assert.Single(handler.Requests);
        if (redirect)
        {
            var error = Assert.IsType<GltfLoadException>(task.Exception!.InnerException);
            Assert.Equal("HttpFailure", error.Code);
            Assert.DoesNotContain("hidden", error.Message);
        }
        else
        {
            using var doc = await task;
            Assert.Equal(1, doc.SceneCount);
        }
    }
    [Fact]
    public async Task PublicationDoesNotInvokeUserWorkInFrame()
    {
        using var loop = new Loop();
        using var second = loop.NewManager();
        Assert.Same(loop.Manager.Pump, second.Pump);
        var loader = new GLTFLoader((_, _) => Source(Minimal), loop.Manager);
        int published = 0;
        loop.Manager.Progress += value =>
        {
            if (value.Stage == LoadStage.Completed)
            {
                published++;
                GC.KeepAlive(new object());
            }
        };

        for (int i = 0; i < 10; i++)
        {
            var result = loader.ParseAsync(Root);
            loop.WaitForFrame();
            long allocated = loop.Advance();
            if (i > 1) Assert.Equal(0, allocated);
            Assert.Equal(i, published);
            Assert.False(result.IsCompleted);
            loop.Wait(() => result.IsCompleted);
            using var doc = await result;
            Assert.Equal(i + 1, published);
        }
    }

    [Fact]
    public void ShutdownSignalDoesNotRunObserversOrAllocateInTheFrame()
    {
        for (int i = 0; i < 10; i++)
        {
            using var loop = new Loop();
            using var stop = new CancellationTokenSource();
            using var manager = loop.NewManager(stop.Token);
            int terminalThread = 0;
            manager.Progress += progress =>
            {
                if (progress.Stage == LoadStage.Cancelled) terminalThread = Environment.CurrentManagedThreadId;
            };
            var loader = new GLTFLoader((_, _) => Source(Minimal), manager);
            var task = loader.ParseAsync(Root);
            loop.WaitForFrame();
            if (i == 0)
            {
                var thread = new Thread(stop.Cancel);
                thread.Start();
                thread.Join();
            }
            else
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                stop.Cancel();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (i > 2) Assert.Equal(0, allocated);
            }

            Assert.Equal(0, terminalThread);
            loop.Wait(() => task.IsCanceled && terminalThread != 0, false);
            Assert.Equal(Environment.CurrentManagedThreadId, terminalThread);
            Assert.Equal(0, manager.Pump.Count);
        }
    }

    [Fact]
    public async Task CancelWithoutAdvancingUnlinksEveryDelivery()
    {
        using var loop = new Loop();
        var loader = new GLTFLoader((_, _) => Source(Minimal), loop.Manager);
        for (int i = 0; i < 100; i++)
        {
            using var stop = new CancellationTokenSource();
            var task = loader.ParseAsync(Root, stop.Token);
            loop.Wait(() => loop.Manager.Pump.Count != 0, false);
            if (i == 50) RaviaHotReloadRegistry.NotifyHotReload(null);
            else
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                stop.Cancel();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (i > 1) Assert.Equal(0, allocated);
            }
            loop.Wait(() => task.IsCanceled && loop.Manager.Pump.Count == 0, false);
            Assert.Equal(0, loop.Manager.Pump.Count);
        }

        var final = loader.ParseAsync(Root);
        loop.Wait(() => final.IsCompleted);
        using var doc = await final;
        Assert.Equal(1, doc.SceneCount);
    }

    [Fact]
    public void SaturationAndCancellationFromStart()
    {
        using var loop = new Loop();
        var loader = new GLTFLoader((_, _) => Source(Minimal), loop.Manager);
        using var stop = new CancellationTokenSource();
        loop.Manager.Progress += value =>
        {
            if (value.Stage == LoadStage.Started) stop.Cancel();
        };
        var cancelled = loader.ParseAsync(Root, stop.Token);
        loop.Wait(() => cancelled.IsCanceled, false);
        loop.Wait(() => AssetWorker.Requests.CurrentCount == 5);
        var tasks = Enumerable.Range(0, 5).Select(i => loader.ParseAsync(Root + i)).ToArray();
        var limit = loader.ParseAsync(Root + "limit");
        Assert.Equal("Limit", Assert.IsType<GltfLoadException>(limit.Exception!.InnerException).Code);
        loop.Wait(() => loop.Manager.Pump.Count == 5, false);
        loop.Dispose();
        loop.Wait(() => tasks.All(t => t.IsCanceled), false);
        Assert.All(tasks, t => Assert.True(t.IsCanceled));
    }

    private sealed class BlockingHandler : HttpMessageHandler
    {
        internal readonly ManualResetEventSlim Started = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Started.Set();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public void HttpAbortReleasesWorker()
    {
        using var loop = new Loop();
        using var handler = new BlockingHandler();
        using var http = new HttpClient(handler);
        using var stop = new CancellationTokenSource();
        var loader = new GLTFLoader((_, _) => null, loop.Manager, http);
        var task = loader.ParseAsync("https://example.test/a", stop.Token);
        Assert.True(handler.Started.Wait(TimeSpan.FromSeconds(5)));
        stop.Cancel();
        loop.Wait(() => AssetWorker.Requests.CurrentCount == 5);
        Assert.True(task.IsCanceled);
        Assert.Equal(1, AssetWorker.Worker.CurrentCount);
    }

    [Theory]
    [InlineData("https://example.test")]
    [InlineData("https://example.test/")]
    public async Task RelativeRootKeepsAuthority(string path)
    {
        using var loop = new Loop();
        using var handler = new Handler(false);
        using var http = new HttpClient(handler);
        var loader = new GLTFLoader((_, _) => null, loop.Manager, http) { Path = path };
        var task = loader.ParseAsync("fox.gltf");
        loop.Wait(() => task.IsCompleted);
        using var doc = await task;
        Assert.Equal("https://example.test/fox.gltf", Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public void RejectsMismatchedImageTypesAndMalformedDirectory()
    {
        using var data = new AssetBuffer(64);
        Assert.Throws<GltfLoadException>(() => GltfTransport.Decode("image\ndata:image/jpeg;base64,iVBORw==", 6, data));
        Assert.Throws<GltfLoadException>(() => GltfTransport.Decode("image\ndata:image/png;base64,/9g=", 6, data));
        Assert.Throws<AssetFailure>(() => GltfDocument.ValidateTable([7, 1, 0, 0, 0, 0, 0]));
        Assert.Throws<AssetFailure>(() => GltfDocument.ValidateTable([7, 1, 0, 0, 0, 5, 1, 0, 0, 0, 255, 0]));
        Assert.Throws<AssetFailure>(() => GltfDocument.ValidateTable([7, 1, 0, 0, 0, 5, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 240, 127]));
        var stale = Assert.Throws<AssetFailure>(() => GltfDocument.Validate(new ModelHeader(1, 0, 0, [], [], [new("table-v1", 3, 0)]), 2));
        Assert.Equal(4, stale.Status);
        Assert.Throws<AssetFailure>(() => GltfDocument.Validate(new ModelHeader(2, 0, 0, [], [], [new("manifest", 0, 0)]), 2));
    }

    [Fact]
    public void DirectoryAndFailureWireShapesUseExplicitAotContracts()
    {
        const string wire = """
            {"version":2,"scenes":1,"nodes":2,"extensions":["EXT_meshopt_compression"],"required":["EXT_meshopt_compression"],"sections":[{"kind":"table-v1","length":75,"index":0},{"kind":"buffer","length":18,"index":1},{"kind":"decoded","length":22,"index":0}]}
            """;
        var header = JsonSerializer.Deserialize(wire, AssetJson.Default.ModelHeader)!;
        GltfDocument.Validate(header, 4);
        // Freeze the first guard from 248a48b GltfDocument.Validate. Even a
        // directory without a decoded section must fail on an old reader.
        static void LegacyVersionGate(ModelHeader candidate)
        {
            if (candidate.Version != 1) throw new AssetFailure(3, string.Empty);
        }

        Assert.Equal(3, Assert.Throws<AssetFailure>(() => LegacyVersionGate(header)).Status);
        LegacyVersionGate(header with { Version = 1 });
        Assert.Equal(wire, JsonSerializer.Serialize(header, AssetJson.Default.ModelHeader));
        const string failure = """{"pointer":"/images","resource":4}""";
        var diagnostic = JsonSerializer.Deserialize(failure, AssetJson.Default.AssetDiagnostic)!;
        Assert.Equal(failure, JsonSerializer.Serialize(diagnostic, AssetJson.Default.AssetDiagnostic));
        var error = new GltfLoadException("Malformed", "asset://Gallery/models/panel.glb", diagnostic.Pointer, diagnostic.Resource);
        Assert.Equal("/images", error.Pointer);
        Assert.Equal(4, error.ResourceIndex);
        Assert.Equal("asset://Gallery/models/panel.glb", error.Location);
    }

    [Fact]
    public void UnknownLargeIntegerPayloadRemainsExact()
    {
        byte[] digits = "-18446744073709551617"u8.ToArray();
        byte[] table = [7, 1, 0, 0, 0, 5, 1, 0, 0, 0, (byte)'x', 9, (byte)digits.Length, 0, 0, 0, .. digits];
        GltfDocument.ValidateTable(table);
        table[^1] = (byte)'e';
        Assert.Throws<AssetFailure>(() => GltfDocument.ValidateTable(table));
        table[^1] = (byte)'7';
        table[^20] = (byte)'0';
        Assert.Throws<AssetFailure>(() => GltfDocument.ValidateTable(table));
    }

    [Theory]
    [InlineData(259)]
    [InlineData(260)]
    [InlineData(261)]
    public void DirectorySectionCeilingIncludesTheDirectory(int count)
    {
        var sections = new SectionInfo[count - 1];
        sections[0] = new("table-v1", 5, 0);
        for (int i = 1; i < sections.Length - 1; i++) sections[i] = new("buffer", 4, i - 1);
        sections[^1] = new("decoded", 20, 0);
        var header = new ModelHeader(2, 1, 1, [], [], sections);
        if (count > 260) Assert.Throws<AssetFailure>(() => GltfDocument.Validate(header, count));
        else GltfDocument.Validate(header, count);
        sections[1] = new("decoded", 20, 0);
        Assert.Throws<AssetFailure>(() => GltfDocument.Validate(header, count));
    }

    [Fact]
    public void InlineFrameRequestRejectsReentrancy()
    {
        using var manager = new LoadingManager(CancellationToken.None, static _ => false, static action =>
        {
            action(1);
            return true;
        });
        var item = new Probe();
        manager.Pump.Enqueue(item);
        Assert.True(item.Abandoned);
        Assert.Equal(0, manager.Pump.Count);
    }

    private sealed class Probe : AssetDelivery
    {
        private bool _abandoned;
        internal override bool Abandoned => _abandoned;
        internal override void Abandon() => _abandoned = true;
        internal override void Deliver() => throw new InvalidOperationException();
    }
    private static bool StaticNext(Action<long> frame) => false;

    private sealed class DeadlineProbe(int delay) : AssetDelivery
    {
        internal int Calls;
        internal override bool Abandoned => false;
        internal override void Abandon() => throw new InvalidOperationException();
        internal override void Deliver()
        {
            Calls++;
            if (delay != 0) Thread.Sleep(delay);
        }
    }

    [Fact]
    public void SeparateManagersShareOneDeadlinePerScheduler()
    {
        using var loop = new Loop();
        using var other = loop.NewManager();
        var first = new DeadlineProbe(5);
        var second = new DeadlineProbe(0);
        loop.Manager.Pump.Enqueue(first);
        other.Pump.Enqueue(second);
        loop.Advance();
        Assert.Equal(1, first.Calls);
        Assert.Equal(0, second.Calls);
        loop.WaitForFrame();
        loop.Advance();
        Assert.Equal(1, second.Calls);
        Assert.NotSame(other.Pump, AssetPump.For(loop.Other));
        Assert.Same(AssetPump.For(new Func<Action<long>, bool>(StaticNext)),
            AssetPump.For(new Func<Action<long>, bool>(StaticNext)));
    }

    [Fact]
    public void CancellationIsTerminalForEveryObserver()
    {
        using var loop = new Loop();
        using var stop = new CancellationTokenSource();
        loop.Manager.Progress += _ => stop.Cancel();
        var stages = new List<LoadStage>();
        loop.Manager.Progress += p => stages.Add(p.Stage);
        var loader = new GLTFLoader((_, _) => Source(Minimal), loop.Manager);
        var cancelled = loader.ParseAsync(Root, stop.Token);
        loop.Wait(() => cancelled.IsCanceled, false);
        loop.Wait(() => stages.Count == 2 && AssetWorker.Requests.CurrentCount == 5);
        Assert.Equal([LoadStage.Started, LoadStage.Cancelled], stages);
    }

    [Fact]
    public void ProgressPostedBeforeCancellationIsNotReportedAfterIt()
    {
        using var loop = new Loop();
        var stages = new List<LoadStage>();
        loop.Manager.Progress += p => stages.Add(p.Stage);
        var loader = new GLTFLoader((_, _) => Source(Minimal), loop.Manager);

        // The loader handles a cancellation on a pool thread. Repeat, so that posted progress runs before that.
        for (int i = 0; i < 20; i++)
        {
            stages.Clear();
            using var stop = new CancellationTokenSource();
            var cancelled = loader.ParseAsync(Root, stop.Token);
            Assert.True(SpinWait.SpinUntil(() => loop.HasPendingPost, 10000));
            stop.Cancel();
            loop.Wait(() => stages.Contains(LoadStage.Cancelled) && AssetWorker.Requests.CurrentCount == 5, false);
            Assert.True(cancelled.IsCanceled);
            Assert.Equal([LoadStage.Started, LoadStage.Cancelled], stages);
        }
    }

    [Fact]
    public void ProgressPostedBeforeShutdownIsNotReportedAfterIt()
    {
        using var loop = new Loop();
        var stages = new List<LoadStage>();
        for (int i = 0; i < 20; i++)
        {
            stages.Clear();
            using var manager = loop.NewManager();
            manager.Progress += p => stages.Add(p.Stage);
            var stopped = new GLTFLoader((_, _) => Source(Minimal), manager).ParseAsync(Root);
            Assert.True(SpinWait.SpinUntil(() => loop.HasPendingPost, 10000));
            manager.Dispose();
            loop.Wait(() => stages.Contains(LoadStage.Cancelled) && AssetWorker.Requests.CurrentCount == 5, false);
            Assert.True(stopped.IsCanceled);
            Assert.Equal([LoadStage.Started, LoadStage.Cancelled], stages);
        }
    }

    [Fact]
    public async Task ProgressContinuesWhileAnotherCallerStillWaits()
    {
        using var loop = new Loop();
        var stages = new List<LoadStage>();
        loop.Manager.Progress += p => stages.Add(p.Stage);
        var loader = new GLTFLoader((_, _) => Source(Minimal), loop.Manager);
        for (int i = 0; i < 20; i++)
        {
            stages.Clear();
            using var stop = new CancellationTokenSource();
            var kept = loader.ParseAsync(Root);
            var cancelled = loader.ParseAsync(Root, stop.Token);
            Assert.True(SpinWait.SpinUntil(() => loop.HasPendingPost, 10000));
            stop.Cancel();
            loop.Wait(() => kept.IsCompleted && cancelled.IsCanceled && AssetWorker.Requests.CurrentCount == 5);
            using GltfDocument document = await kept;
            Assert.Equal(LoadStage.Started, stages[0]);
            Assert.True(stages.Count > 2);
            Assert.Equal(LoadStage.Completed, stages[^1]);
            Assert.DoesNotContain(LoadStage.Cancelled, stages);
        }
    }
}
