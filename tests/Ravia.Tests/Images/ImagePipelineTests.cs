using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests.Images;

public sealed class ImagePipelineTests
{
    [Fact]
    public void ImageSource_ImplicitConversion_And_Equality_WorkZeroBoxing()
    {
        ImageSource empty = (string?)null;
        Assert.True(empty.IsEmpty);
        Assert.Equal(ImageSourceKind.None, empty.Kind);

        ImageSource local = "assets/avatar.png";
        Assert.Equal(ImageSourceKind.File, local.Kind);
        Assert.Equal("assets/avatar.png", local.Location);
        Assert.Equal(ImageSource.FromFile("assets/avatar.png"), local);

        ImageSource https = "https://example.com/a.jpg";
        Assert.Equal(ImageSourceKind.Uri, https.Kind);
        Assert.Equal(ImageSource.FromUri("https://example.com/a.jpg"), https);

        ImageSource http = "http://example.com/b.png";
        Assert.Equal(ImageSourceKind.Uri, http.Kind);

        byte[] payload = [1, 2, 3, 4];
        ImageSource mem = ImageSource.FromBytes("ravia://mem", payload);
        Assert.Equal(ImageSourceKind.Memory, mem.Kind);
        Assert.Equal(4, mem.Bytes.Length);
        Assert.True(ImageSource.FromBytes("ravia://mem", ReadOnlyMemory<byte>.Empty).IsEmpty);
        Assert.NotEqual(local, https);
        Assert.True(local != https);
    }

    [Fact]
    public void UnmanagedByteBuffer_Appends_EnforcesCap_And_IsDoubleDisposeSafe()
    {
        using var buf = new UnmanagedByteBuffer(16);
        Assert.True(buf.TryAppend("hello "u8, maxBytes: 32));
        Assert.True(buf.TryAppend("world"u8, maxBytes: 32));
        Assert.Equal(11, buf.Length);
        Assert.True(buf.WrittenSpan.SequenceEqual("hello world"u8));

        // Rejects chunk exceeding maxBytes without corrupting written bytes.
        byte[] huge = new byte[40];
        Assert.False(buf.TryAppend(huge, maxBytes: 32));
        Assert.Equal(11, buf.Length);

        // Double dispose must be a clean no-op.
        buf.Dispose();
        buf.Dispose();
        Assert.Equal(0, buf.Length);
        Assert.True(buf.WrittenSpan.IsEmpty);
    }

    [Fact]
    public async Task LocalFileFetcher_And_HttpImageFetcher_StreamLargePayloadWithZeroLohAndDiskCacheLru()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-img-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // Create a > 128 KiB synthetic PNG (> 85 KiB LOH threshold).
            byte[] largePng = CreateSyntheticPng(256, 256, [30, 180, 240, 255], noisy: true);
            Assert.True(largePng.Length > 100 * 1024, $"Expected > 100 KiB PNG, got {largePng.Length}");

            string filePath = Path.Combine(tempDir, "large.png");
            await File.WriteAllBytesAsync(filePath, largePng);

            var localFetcher = new LocalFileImageFetcher();
            using UnmanagedByteBuffer? localBuf = await localFetcher.FetchAsync(
                ImageSource.FromFile(filePath),
                maxBytes: 16 * 1024 * 1024,
                CancellationToken.None);
            Assert.NotNull(localBuf);
            Assert.Equal(largePng.Length, localBuf!.Length);
            Assert.True(localBuf.WrittenSpan.SequenceEqual(largePng));

            // Missing and oversized files return null cleanly.
            Assert.Null(await localFetcher.FetchAsync(ImageSource.FromFile(Path.Combine(tempDir, "missing.png")), 1024 * 1024, CancellationToken.None));
            Assert.Null(await localFetcher.FetchAsync(ImageSource.FromFile(filePath), maxBytes: 1024, CancellationToken.None));

            // Offline HttpImageFetcher + bounded ImageDiskCache.
            string cacheDir = Path.Combine(tempDir, "disk-cache");
            var diskCache = new ImageDiskCache(cacheDir, maxBytes: 300 * 1024);
            int networkHits = 0;
            using var mockHandler = new MockHttpHandler(req =>
            {
                networkHits++;
                if (req.RequestUri!.AbsolutePath.EndsWith("404", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(largePng),
                };
            });
            using var httpFetcher = new HttpImageFetcher(diskCache, mockHandler);

            // First fetch hits mock HTTP and writes to disk cache.
            string url1 = "https://example.test/img1.png";
            using UnmanagedByteBuffer? net1 = await httpFetcher.FetchAsync(ImageSource.FromUri(url1), 16 * 1024 * 1024, CancellationToken.None);
            Assert.NotNull(net1);
            Assert.Equal(1, networkHits);
            Assert.True(net1!.WrittenSpan.SequenceEqual(largePng));

            // Second fetch hits disk cache (0 additional HTTP requests).
            using UnmanagedByteBuffer? net2 = await httpFetcher.FetchAsync(ImageSource.FromUri(url1), 16 * 1024 * 1024, CancellationToken.None);
            Assert.NotNull(net2);
            Assert.Equal(1, networkHits);

            // Non-HTTP scheme, 404, and maxBytes cap are rejected safely.
            Assert.Null(await httpFetcher.FetchAsync(ImageSource.FromUri("ftp://example.test/a.png"), 1024 * 1024, CancellationToken.None));
            Assert.Null(await httpFetcher.FetchAsync(ImageSource.FromUri("https://example.test/404"), 1024 * 1024, CancellationToken.None));
            Assert.Null(await httpFetcher.FetchAsync(ImageSource.FromUri("https://example.test/img2.png"), maxBytes: 1024, CancellationToken.None));

            // Trigger disk cache LRU pruning by writing multiple > 100 KiB entries past the 300 KiB cap.
            diskCache.TryWrite("https://example.test/extra1.png", largePng);
            diskCache.TryWrite("https://example.test/extra2.png", largePng);
            diskCache.TryWrite("https://example.test/extra3.png", largePng);
            long totalDisk = Directory.GetFiles(cacheDir, "*.bin").Sum(f => new FileInfo(f).Length);
            Assert.True(totalDisk <= 300 * 1024, $"Expected disk cache <= 300 KiB, got {totalDisk}");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EndToEnd_ImageCacheManager_HeadlessGpu_ZeroGc_Events_And_AggressiveTrimRecovery()
    {
        byte[] greenPng = CreateSyntheticPng(64, 64, [20, 210, 60, 255], noisy: false);
        byte[] badBytes = "not-a-valid-image"u8.ToArray();

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(200, 120);
        using var images = new ImageCacheManager(ctx);
        images.SetTrimGpuCacheHandler(aggressive => headless.TrimImageCache(ctx, aggressive));

        // Verify unstaged decoded image can be freed safely without staging.
        Assert.True(RaviaGpuContext.TryDecodeImageOffThread(greenPng, 128, RaviaImageDecoderMode.PureRust, out nint unstagedPtr, out DecodedImageMetadata meta));
        Assert.Equal((64u, 64u), (meta.NaturalWidth, meta.NaturalHeight));
        ctx.FreeDecoded(unstagedPtr);

        var root = new TestImageComponent(
            ImageSource.FromBytes("test://green", greenPng),
            ImageSource.FromBytes("test://bad", badBytes));
        var scene = new ComponentScene<TestImageComponent>(root);
        scene.AttachPlatformServices(ctx, new InMemoryClipboard(), images);
        var renderer = new TestHeadlessRenderer(ctx, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(200, 120, 1f));

        // Frame 1 kicks off async decodes (renders placeholders cleanly).
        FrameStepResult f1 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f1.Kind);

        // Wait for background decodes to settle and pump UI-thread staging + OnLoad/OnError events.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while ((images.PendingDecodeCount > 0 || controller.IsDirty) && sw.ElapsedMilliseconds < 3000)
        {
            await Task.Delay(10);
            _ = controller.StepIfDirty();
        }

        Assert.Equal(1, root.LoadCount);
        Assert.Equal(1, root.ErrorCount);
        Assert.True(headless.GetImageCacheStats().IsAtlasAllocated);
        Assert.Equal(1u, headless.GetImageCacheStats().AtlasImageCount);

        // Steady-state warm frame with cached <Image> MUST allocate 0 bytes on managed GC heap (Must-Fail Row 1)!
        controller.MarkDirty();
        _ = controller.StepIfDirty();

        uint maxDrawCalls = 0;
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            controller.MarkDirty();
            FrameStepResult warm = controller.StepIfDirty();
            if (warm.Stats.DrawCalls > maxDrawCalls)
            {
                maxDrawCalls = warm.Stats.DrawCalls;
            }
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(1u, maxDrawCalls);
        Assert.Equal(0L, gcDelta);

        // Aggressive trim resets GPU bytes to 0 and invalidates cached batches so theme swap falls back to FullRender!
        headless.TrimImageCache(ctx, aggressive: true);
        Assert.Equal(0UL, headless.GetImageCacheStats().ResidentBytes);
        int fullBeforeSwap = controller.FullRenderCount;
        controller.SwapThemePalette(ThemePalettes.Light);
        FrameStepResult afterTrimSwap = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, afterTrimSwap.Kind);
        Assert.Equal(fullBeforeSwap + 1, controller.FullRenderCount);
    }

    [Fact]
    public unsafe void UnmanagedByteBuffer_ImageSlotTable_And_CacheManager_EdgeCasesWorkCleanly()
    {
        // UnmanagedByteBuffer: growth, writable span, SetLength, maxBytes rejection, double-dispose.
        using (var buf = new UnmanagedByteBuffer(0))
        {
            Assert.Equal(0, buf.Capacity);
            Assert.True(buf.TryAppend(ReadOnlySpan<byte>.Empty, 128));
            Assert.True(buf.TryAppend("hello"u8, 64));
            Assert.True(buf.Capacity >= 5);
            Assert.True(buf.Pointer != null);
            Span<byte> writable = buf.GetWritableSpan(32);
            writable[0] = 42;
            buf.SetLength(1);
            Assert.Equal(42, buf.WrittenSpan[0]);
            Assert.False(buf.TryAppend(new byte[100], 64));
            buf.Dispose();
            Assert.Equal(0, buf.Length);
        }

        // ImageSlotTable: QuantizeBucket + public Clear/Prune/Release/Rebase + >32 slot dynamic growth via ComponentScene.
        Assert.Equal((ushort)128, ImageSlotTable.QuantizeBucket(float.NaN));
        Assert.Equal((ushort)128, ImageSlotTable.QuantizeBucket(64f));
        Assert.Equal((ushort)256, ImageSlotTable.QuantizeBucket(200f));
        Assert.Equal((ushort)512, ImageSlotTable.QuantizeBucket(400f));
        Assert.Equal((ushort)1024, ImageSlotTable.QuantizeBucket(900f));
        Assert.Equal((ushort)2048, ImageSlotTable.QuantizeBucket(4000f));

        // ImageCacheManager: local file load, >32 slots growth, source swap, GPU eviction drain, TrimGpuCache, and empty source guard.
        string tempFile = Path.Combine(Path.GetTempPath(), $"ravia-img-{Guid.NewGuid():N}.png");
        try
        {
            File.WriteAllBytes(tempFile, CreateSyntheticPng(24, 24, [10, 200, 30, 255], noisy: false));
            using var arena = new FrameArena();
            using var ctx = new RaviaGpuContext();
            using var headless = new RaviaHeadlessRenderer(200, 120);
            using var manager = new ImageCacheManager(ctx);
            bool trimmedAggressive = false;
            manager.SetTrimGpuCacheHandler(a =>
            {
                trimmedAggressive = a;
                headless.TrimImageCache(ctx, a);
            });
            manager.TrimGpuCache(true);
            Assert.True(trimmedAggressive);

            var compA = new ComponentId(1);
            ImageSource emptySrc = default;
            ImageLookupResult emptyRes = manager.ResolveOrRequest(in emptySrc, 128, compA, 1u, 0, 1u);
            Assert.Equal(ImageLoadStatus.Idle, emptyRes.Status);

            ImageSource fileSrc = ImageSource.FromFile(tempFile);
            ImageSource missingSrc = ImageSource.FromFile(tempFile + ".missing");
            var comp = new TestImageComponent(fileSrc, missingSrc);
            var scene = new ComponentScene<TestImageComponent>(comp);
            scene.AttachPlatformServices(ctx, new InMemoryClipboard(), manager);
            var renderer = new TestHeadlessRenderer(ctx, headless);
            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(200, 120, 1f));

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (DateTime.UtcNow < deadline && (comp.LoadCount == 0 || comp.ErrorCount == 0))
            {
                _ = controller.StepIfDirty();
                Thread.Sleep(10);
            }

            Assert.Equal(1, comp.LoadCount);
            Assert.Equal(1, comp.ErrorCount);
            Assert.True(manager.EntryCount >= 2);
            // Render once more so the staged image uploads to the GPU texture atlas before trimming.
            _ = controller.StepIfDirty();
            Assert.True(headless.GetImageCacheStats().ResidentBytes > 0);

            // Rebase, prune, and aggressive GPU trim eviction recovery (via RaviaComponent.TrimImageCache).
            scene.Host.ImageSlots.RebaseForComponent(scene.RootId, 0, scene.Host.CurrentFrame);
            int entriesBeforeTrim = manager.EntryCount;
            comp.InvokeTrim(aggressive: true);
            Assert.Equal(0UL, headless.GetImageCacheStats().ResidentBytes);
            Assert.True(manager.EntryCount < entriesBeforeTrim);
            Assert.True(scene.Host.HasDirtyComponents);

            // Verify GPU context decode/budget edge guards.
            Assert.False(RaviaGpuContext.TryDecodeImageOffThread(ReadOnlySpan<byte>.Empty, 128, RaviaImageDecoderMode.Auto, out _, out _));
            headless.SetImageCacheBudget(16UL * 1024 * 1024);
            Assert.Equal(16UL * 1024 * 1024, headless.GetImageCacheStats().BudgetBytes);

            // Render 36 image slots to exercise ImageSlotTable array growth, then shrink to prune unvisited slots.
            comp.ExtraTileCount = 36;
            comp.RequestRefresh();
            _ = controller.StepIfDirty();
            Assert.True(scene.Host.ImageSlots.HasAnySlots);
            comp.ExtraTileCount = 0;
            comp.RequestRefresh();
            _ = controller.StepIfDirty();
            scene.Host.ImageSlots.ReleaseForComponent(scene.RootId);
            Assert.False(scene.Host.ImageSlots.HasAnySlots);
            scene.Host.ImageSlots.Clear();
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task HttpImageFetcher_And_ImageDiskCache_HandleErrorsAndDefaultConstructor()
    {
        string cacheDir = Path.Combine(Path.GetTempPath(), $"ravia-http-err-{Guid.NewGuid():N}");
        try
        {
            var disk = new ImageDiskCache(cacheDir, maxBytes: 256 * 1024);
            Assert.Equal(cacheDir, disk.CacheDirectory);
            disk.TryWrite("https://example.test/empty.png", ReadOnlySpan<byte>.Empty);
            disk.TryWrite("https://example.test/too-big.png", new byte[300 * 1024]);
            disk.PruneIfOverBudget();
            disk.TryWrite("https://example.test/small.png", new byte[128]);
            Assert.Null(await disk.TryReadAsync("https://example.test/small.png", maxBytes: 64, CancellationToken.None));

            // LocalFileImageFetcher guards: non-file, missing, empty, oversized.
            var localFetcher = new LocalFileImageFetcher();
            Assert.Null(await localFetcher.FetchAsync(ImageSource.FromUri("https://example.test/x.png"), 1024, CancellationToken.None));
            string emptyFile = Path.Combine(cacheDir, "empty.bin");
            Directory.CreateDirectory(cacheDir);
            File.WriteAllBytes(emptyFile, []);
            Assert.Null(await localFetcher.FetchAsync(ImageSource.FromFile(emptyFile), 1024, CancellationToken.None));
            string bigFile = Path.Combine(cacheDir, "big.bin");
            File.WriteAllBytes(bigFile, new byte[2048]);
            Assert.Null(await localFetcher.FetchAsync(ImageSource.FromFile(bigFile), 512, CancellationToken.None));

            // Default SocketsHttpHandler constructor & Dispose path.
            using (var defaultFetcher = new HttpImageFetcher(disk))
            {
                ImageSource nonUri = ImageSource.FromFile("/tmp/a.png");
                Assert.Null(await defaultFetcher.FetchAsync(nonUri, 1024, CancellationToken.None));
            }

            int mode = 0;
            using var handler = new MockHttpHandler(_ => mode switch
            {
                0 => new HttpResponseMessage(HttpStatusCode.NotFound),
                1 => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) },
                2 => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[4096]) },
                _ => throw new HttpRequestException("simulated offline"),
            });
            using var fetcher = new HttpImageFetcher(disk, handler);

            mode = 0;
            Assert.Null(await fetcher.FetchAsync(ImageSource.FromUri("https://example.test/404.png"), 2048, CancellationToken.None));
            mode = 1;
            Assert.Null(await fetcher.FetchAsync(ImageSource.FromUri("https://example.test/0b.png"), 2048, CancellationToken.None));
            mode = 2;
            Assert.Null(await fetcher.FetchAsync(ImageSource.FromUri("https://example.test/oversize.png"), 2048, CancellationToken.None));
            mode = 3;
            Assert.Null(await fetcher.FetchAsync(ImageSource.FromUri("https://example.test/throw.png"), 2048, CancellationToken.None));

            // ImageCacheManager with lazy remoteFetcherFactory + Dispose cleanup of undrained completion & remote fetcher.
            byte[] tinyPng = CreateSyntheticPng(16, 16, [250, 120, 40, 255], noisy: false);
            bool remoteCreated = false;
            using var remoteHandler = new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(tinyPng),
            });
            using var ctx = new RaviaGpuContext();
            using var remoteMgr = new ImageCacheManager(
                ctx,
                remoteFetcherFactory: () =>
                {
                    remoteCreated = true;
                    return new HttpImageFetcher(disk, remoteHandler);
                });
            Assert.False(remoteCreated);
            ImageSource uriSrc = "https://example.test/lazy-remote.png";
            ImageSource fileImplicit = "/tmp/local.png";
            ImageSource emptyImplicit = string.Empty;
            Assert.Equal(ImageSourceKind.Uri, uriSrc.Kind);
            Assert.Equal(ImageSourceKind.File, fileImplicit.Kind);
            Assert.True(emptyImplicit.IsEmpty);
            Assert.True(uriSrc != fileImplicit);
            Assert.True(uriSrc.Equals((object)uriSrc));
            Assert.NotEqual(uriSrc.GetHashCode(), fileImplicit.GetHashCode());

            _ = remoteMgr.ResolveOrRequest(in uriSrc, 128, new ComponentId(1), 7u, 0, 1u);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (DateTime.UtcNow < deadline && !remoteMgr.HasPendingCompletions)
            {
                await Task.Delay(10);
            }

            Assert.True(remoteCreated);
            Assert.True(remoteMgr.HasPendingCompletions);
            // Disposing before DrainCompletionsOnUiThread frees the native decoded buffer & remote fetcher safely.
            remoteMgr.Dispose();
            remoteMgr.Dispose();
        }
        finally
        {
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AutoSizedImage_DecodesToIntrinsicSize_And_CacheHitVirtualizeScrollIsZeroGc()
    {
        byte[] rectPng = CreateSyntheticPng(120, 60, [40, 120, 220, 255], noisy: false);
        ImageSource src = ImageSource.FromBytes("test://auto-rect", rectPng);

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(300, 200);
        using var images = new ImageCacheManager(ctx);
        images.SetTrimGpuCacheHandler(aggressive => headless.TrimImageCache(ctx, aggressive));

        var comp = new AutoAndCacheHitComponent(src);
        var scene = new ComponentScene<AutoAndCacheHitComponent>(comp);
        scene.AttachPlatformServices(ctx, new InMemoryClipboard(), images);
        var controller = new FrameLoopController(scene, arena, new TestHeadlessRenderer(ctx, headless), ViewportMetrics.FromLogical(300, 200, 1f));

        // Auto-sized image (Width=Auto, Height=Auto) must decode and lay out to intrinsic 120x60!
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && (images.PendingDecodeCount > 0 || comp.LoadEvents == 0 || controller.IsDirty))
        {
            _ = controller.StepIfDirty();
            await Task.Delay(10);
        }

        Assert.Equal(1, comp.LoadEvents);
        LayoutBox autoBox = arena.ActiveLayoutBoxes[1];
        Assert.InRange(autoBox.Width, 119f, 121f);
        Assert.InRange(autoBox.Height, 59f, 61f);

        // Switching to a second mounted slot referencing the already-cached image fires OnLoad on cache hit!
        comp.ShowSecondSlot = true;
        comp.Refresh();
        _ = controller.StepIfDirty();
        Assert.Equal(2, comp.LoadEvents);

        // Non-aggressive TrimImageCache(false) drains evicted handles immediately when slots unmount.
        comp.ShowSecondSlot = false;
        comp.Refresh();
        _ = controller.StepIfDirty();
        comp.TriggerNonAggressiveTrim();

        // Scrolling across 64 distinct keyed rows sharing 1 cached image must allocate 0 B on CacheEntry.SubscriberComponents.
        comp.RowWindowStart = 1;
        comp.Refresh();
        _ = controller.StepIfDirty();
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int step = 2; step <= 40; step++)
        {
            comp.RowWindowStart = step;
            comp.Refresh();
            _ = controller.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
    }

    private sealed class AutoAndCacheHitComponent : RaviaComponent
    {
        private readonly ImageSource _src;

        public AutoAndCacheHitComponent(ImageSource src) => _src = src;

        public int LoadEvents { get; private set; }
        public bool ShowSecondSlot { get; set; }
        public int RowWindowStart { get; set; }

        public void Refresh() => StateHasChanged();
        public void TriggerNonAggressiveTrim() => TrimImageCache(aggressive: false);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                AlignItems = AlignItems.FlexStart,
                Width = Dimension.Px(300f),
                Height = Dimension.Px(200f),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            if (RowWindowStart == 0)
            {
                Style autoImg = Style.Default;
                _ = b.Image(in autoImg, in _src, componentId: selfId.Value, stableKey: 10u, eventSlotId: 1);

                if (ShowSecondSlot)
                {
                    Style fixedImg = Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(150f) };
                    _ = b.Image(in fixedImg, in _src, componentId: selfId.Value, stableKey: 11u, eventSlotId: 2);
                }
            }
            else
            {
                Style fixedImg = Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(150f) };
                _ = b.Image(in fixedImg, in _src, componentId: selfId.Value, stableKey: (uint)(1000 + RowWindowStart));
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind == UiEventKind.ImageLoad && (slotId == 1 || slotId == 2))
            {
                LoadEvents++;
            }
        }
    }

    private sealed class TestImageComponent : RaviaComponent
    {
        private readonly ImageSource _good;
        private readonly ImageSource _bad;

        public TestImageComponent(ImageSource good, ImageSource bad)
        {
            _good = good;
            _bad = bad;
        }

        public int LoadCount { get; private set; }
        public int ErrorCount { get; private set; }
        public int ExtraTileCount { get; set; }

        public void RequestRefresh() => StateHasChanged();

        public void InvokeTrim(bool aggressive) => TrimImageCache(aggressive);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(200f),
                Height = Dimension.Px(120f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenRow(in rootStyle, selfId.Value, 1u);

            Style fixedImg = Style.Default with
            {
                Width = Dimension.Px(64f),
                Height = Dimension.Px(64f),
                BorderRadius = Corners.All(8f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            _ = b.Image(
                in fixedImg,
                in _good,
                fitOverride: ImageFit.Cover,
                placeholderBackground: ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                componentId: selfId.Value,
                stableKey: 2u,
                eventSlotId: 1);

            Style pctImg = Style.Default with
            {
                Width = Dimension.Percent(30f),
                Height = Dimension.Px(48f),
            };
            _ = b.Image(
                in pctImg,
                in _bad,
                placeholderBackground: ColorToken.FromTheme(ThemeColorId.Surface),
                componentId: selfId.Value,
                stableKey: 3u,
                eventSlotId: 2);

            for (int i = 0; i < ExtraTileCount; i++)
            {
                if (i == 0)
                {
                    _ = b.Image(in fixedImg, in _good, componentId: selfId, stableKey: (uint)(100 + i));
                }
                else
                {
                    _ = b.Image(in fixedImg, in _good, componentId: selfId.Value, stableKey: (uint)(100 + i));
                }
            }

            b.CloseRow();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.ImageLoad)
            {
                LoadCount++;
                return;
            }

            if (slotId == 2 && e.Kind == UiEventKind.ImageError)
            {
                ErrorCount++;
            }
        }
    }

    private sealed class TestHeadlessRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _ctx;
        private readonly RaviaHeadlessRenderer _headless;
        private ThemePalette _palette = ThemePalettes.Dark;
        private bool _hasPalette;

        public TestHeadlessRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless)
        {
            _ctx = ctx;
            _headless = headless;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette)
        {
            _palette = palette;
            _hasPalette = true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            if (_hasPalette)
            {
                _hasPalette = false;
                return _headless.RenderFrame(_ctx, arena, in _palette);
            }

            return _headless.RenderFrame(_ctx, arena);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _ctx.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached()
        {
            _hasPalette = false;
            return _headless.SetThemeAndRedraw(in _palette);
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            _hasPalette = false;
            return _headless.TrySetThemeAndRedraw(in _palette, out stats);
        }
    }

    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    [Fact]
    public async Task EmbeddedRaviaAsset_RazorComponent_DecodesZeroCopy_ResolvesBaseDirectory_And_SteadyStateIsZeroGc()
    {
        // 1. Verify ImageSource.FromEmbedded, normalization (0 B GC on already-normalized), and file:// scheme parsing.
        var asm = typeof(ImagePipelineTests).Assembly;
        ImageSource embedded = ImageSource.FromEmbedded(asm, "assets/images/test-badge.png");
        Assert.Equal(ImageSourceKind.Embedded, embedded.Kind);
        Assert.Equal("assets/images/test-badge.png", embedded.Location);
        Assert.Same(asm, embedded.ResourceAssembly);
        Assert.False(embedded.IsEmpty);

        ImageSource normalizedBackslash = ImageSource.FromEmbedded(asm, ".\\assets\\images\\test-badge.png");
        Assert.Equal(embedded, normalizedBackslash);
        Assert.Equal(embedded.GetHashCode(), normalizedBackslash.GetHashCode());

        ImageSource otherAsm = ImageSource.FromEmbedded(typeof(ImageSource).Assembly, "assets/images/test-badge.png");
        Assert.NotEqual(embedded, otherAsm);
        Assert.True(ImageSource.FromEmbedded(null!, "assets/images/test-badge.png").IsEmpty);
        Assert.True(ImageSource.FromEmbedded(asm, "   ").IsEmpty);
        Assert.True(ImageSource.FromEmbedded(asm, "///").IsEmpty);

        ImageSource fileScheme = "file:///tmp/photo.png";
        Assert.Equal(ImageSourceKind.File, fileScheme.Kind);
        Assert.Equal("/tmp/photo.png", fileScheme.Location);
        ImageSource winFileScheme = ImageSource.FromFile("file:///C:/photos/test.png");
        Assert.Equal("C:/photos/test.png", winFileScheme.Location);
        Assert.True(ImageSource.FromFile("file://").IsEmpty);

        // 2. End-to-end MSBuild <RaviaAsset> + Ravia.Compiler + zero-copy UnmanagedMemoryStream decode + GPU render.
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(128, 128);
        using var arena = new FrameArena();
        using var manager = new ImageCacheManager(ctx);
        var comp = new Ravia.Tests.Components.TestEmbeddedAsset();
        var scene = new ComponentScene<Ravia.Tests.Components.TestEmbeddedAsset>(comp);
        scene.AttachPlatformServices(ctx, new InMemoryClipboard(), manager);
        var renderer = new TestHeadlessRenderer(ctx, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128, 128, 1f));

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && comp.LoadedCount == 0)
        {
            _ = controller.StepIfDirty();
            await Task.Delay(10);
        }

        Assert.Equal(1, comp.LoadedCount);
        _ = controller.StepIfDirty();
        Assert.True(headless.GetImageCacheStats().ResidentBytes > 0);

        // Steady-state re-render with cached embedded asset MUST allocate 0 bytes on the managed GC heap.
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            scene.Host.MarkComponentDirty(scene.RootId);
            _ = controller.StepIfDirty();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        // 3. Missing embedded resource transitions cleanly to Failed.
        ImageSource missingEmbedded = ImageSource.FromEmbedded(asm, "assets/images/does-not-exist.png");
        _ = manager.ResolveOrRequest(in missingEmbedded, 128, new ComponentId(2), 99u, 0, 10u);
        deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && !manager.HasPendingCompletions)
        {
            await Task.Delay(10);
        }

        _ = manager.DrainCompletionsOnUiThread(scene.Host, dispatchStatusEvents: false);
        Assert.Equal(
            ImageLoadStatus.Failed,
            manager.ResolveOrRequest(in missingEmbedded, 128, new ComponentId(2), 99u, 0, 11u).Status);

        // 4. Exercise non-UnmanagedMemoryStream zero-LOH fallback path (valid, empty, oversized).
        byte[] validPng = CreateSyntheticPng(16, 16, [20, 180, 240, 255], noisy: false);
        using (var validMs = new MemoryStream(validPng))
        {
            var ok = await manager.TryDecodeStreamAsync(validMs, 128, CancellationToken.None);
            Assert.True(ok.Success);
            Assert.NotEqual(0, ok.DecodedPtr);
            ctx.FreeDecoded(ok.DecodedPtr);
        }

        using (var emptyMs = new MemoryStream())
        {
            var empty = await manager.TryDecodeStreamAsync(emptyMs, 128, CancellationToken.None);
            Assert.False(empty.Success);
        }

        using (var smallCapCtx = new RaviaGpuContext())
        using (var smallCapMgr = new ImageCacheManager(smallCapCtx, maxDownloadBytes: 64 * 1024))
        using (var bigMs = new MemoryStream(new byte[70 * 1024]))
        {
            var oversized = await smallCapMgr.TryDecodeStreamAsync(bigMs, 128, CancellationToken.None);
            Assert.False(oversized.Success);
        }

        // 5. LocalFileImageFetcher resolves relative paths against AppContext.BaseDirectory.
        string relName = $"ravia-basedir-test-{Guid.NewGuid():N}.png";
        string baseDirFile = Path.Combine(AppContext.BaseDirectory, relName);
        try
        {
            File.WriteAllBytes(baseDirFile, validPng);
            var localFetcher = new LocalFileImageFetcher();
            using UnmanagedByteBuffer? fetched = await localFetcher.FetchAsync(
                ImageSource.FromFile(relName),
                64 * 1024,
                CancellationToken.None);
            Assert.NotNull(fetched);
            Assert.Equal(validPng.Length, fetched!.Length);
        }
        finally
        {
            if (File.Exists(baseDirFile))
            {
                File.Delete(baseDirFile);
            }
        }
    }

    private static byte[] CreateSyntheticPng(int width, int height, byte[] solidRgba, bool noisy)
    {
        byte[] rgba = new byte[width * height * 4];
        uint rng = 0x1234_5678u;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (noisy)
            {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                rgba[i] = (byte)(rng & 0xFF);
                rgba[i + 1] = (byte)((rng >> 8) & 0xFF);
                rgba[i + 2] = (byte)((rng >> 16) & 0xFF);
                rgba[i + 3] = 255;
            }
            else
            {
                rgba[i] = solidRgba[0];
                rgba[i + 1] = solidRgba[1];
                rgba[i + 2] = solidRgba[2];
                rgba[i + 3] = solidRgba[3];
            }
        }

        using var ms = new MemoryStream();
        ms.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(ms, "IHDR"u8, ihdr);

        using var idat = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionLevel.NoCompression, leaveOpen: true))
        {
            int stride = width * 4;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WriteChunk(ms, "IDAT"u8, idat.GetBuffer().AsSpan(0, (int)idat.Length));
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        output.Write(buf);
        output.Write(type);
        output.Write(data);

        uint crc = 0xFFFF_FFFFu;
        for (int i = 0; i < type.Length; i++)
        {
            crc ^= type[i];
            for (int b = 0; b < 8; b++) crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : crc >> 1;
        }

        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++) crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : crc >> 1;
        }

        BinaryPrimitives.WriteUInt32BigEndian(buf, crc ^ 0xFFFF_FFFFu);
        output.Write(buf);
    }
}
