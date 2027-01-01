using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.Alpha2GapsTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class Alpha2GapsTests
{
    // ── Must-Fail #1 (G1): Horizontal <Virtualize Orientation="Horizontal"> ─────────────────────

    [Fact]
    public void HorizontalVirtualize_Windowing_VariableWidth_GapColumn_CompensateOffsetX_ZeroGc()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(400, 140);

        var root = new HorizontalFilmstripComponent(itemCount: 2_000);
        var scene = new ComponentScene<HorizontalFilmstripComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 140f, 1f));

        // Frame 1: settles variable widths cleanly before present.
        FrameStepResult f1 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f1.Kind);
        Assert.Equal(Orientation.Horizontal, root.LastWindow.Orientation);
        Assert.Equal(0, root.LastWindow.StartIndex);
        Assert.InRange(root.LastRenderedCount, 3, 20);
        Assert.Equal(root.LastWindow.TopSpacerPx, root.LastWindow.LeadingSpacerPx);
        Assert.Equal(root.LastWindow.BottomSpacerPx, root.LastWindow.TrailingSpacerPx);
        Assert.True(root.LastWindow.TrailingSpacerPx > 150_000f);

        // Scroll horizontally deep into the 2,000-item filmstrip (offsetX = 12,000px).
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 12_000f, 0f, scene.Host);
        _ = controller.StepIfDirty();
        Assert.True(root.LastWindow.StartIndex > 100);
        Assert.True(root.LastWindow.LeadingSpacerPx > 8_000f);
        Assert.InRange(root.LastRenderedCount, 3, 20);

        // Pre-viewport horizontal anchor compensation: widen an overscan item strictly before LastScrollOffset.
        float offsetBefore = GetScrollX(scene.Host, scene.RootId, 10u);
        root.ExtraWideIndex = root.LastWindow.StartIndex;
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        if (controller.IsDirty)
        {
            _ = controller.StepIfDirty();
        }

        float offsetAfter = GetScrollX(scene.Host, scene.RootId, 10u);
        Assert.True(offsetAfter > offsetBefore, $"Expected CompensateOffsetX to advance OffsetX ({offsetBefore} -> {offsetAfter}).");

        // Warm one scroll step then assert 0 B GC across steady-state horizontal scroll frames.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 12_120f, 0f, scene.Host);
        _ = controller.StepIfDirty();

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8; i++)
        {
            scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 12_160f + (i * 20f), 0f, scene.Host);
            _ = controller.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
    }

    [Fact]
    public void ImageCache_DistinctConstraints_DynamicEdit_SvgFit_OnLoad_And_ZeroGc()
    {
        byte[] png400x200 = CreateSolidPngBytes(400, 200, 30, 180, 90, 255);
        ImageSource sharedPhoto = ImageSource.FromBytes("ravia://alpha2/shared-photo", png400x200);
        ImageSource inlineSvg = ImageSource.FromSvgMarkup(
            "ravia://alpha2/inline-svg",
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 100\"><rect width=\"200\" height=\"100\" fill=\"#20a0ff\"/></svg>");

        using var gpu = new RaviaGpuContext();
        // Direct GPU FFI fit assertions for raster & SVG.
        Assert.True(RaviaGpuContext.TryDecodeImageOffThreadFit(
            png400x200,
            maxWidthPx: 160,
            maxHeightPx: 120,
            maxEdgePx: 0,
            RaviaImageDecoderMode.PureRust,
            out nint decodedPtr,
            out DecodedImageMetadata rasterMeta));
        Assert.Equal(400u, rasterMeta.NaturalWidth);
        Assert.Equal(200u, rasterMeta.NaturalHeight);
        Assert.Equal(160u, rasterMeta.DecodedWidth);
        Assert.Equal(80u, rasterMeta.DecodedHeight);
        gpu.FreeDecoded(decodedPtr);

        byte[] svgBytes = System.Text.Encoding.UTF8.GetBytes(inlineSvg.SvgMarkup!);
        Assert.True(gpu.TryRasterizeSvgOffThreadFit(
            svgBytes,
            maxWidthPx: 80,
            maxHeightPx: 100,
            maxEdgePx: 0,
            out nint svgPtr,
            out DecodedImageMetadata svgMeta));
        Assert.Equal(80u, svgMeta.DecodedWidth);
        Assert.Equal(40u, svgMeta.DecodedHeight);
        gpu.FreeDecoded(svgPtr);

        // Synchronous ImageCacheManager + ComponentHost: distinct constraints do not collide,
        // dynamic constraint update invalidates slot, OnLoad fires, and steady-state render is 0 B GC.
        using var arena = new FrameArena();
        using var headless = new RaviaHeadlessRenderer(400, 300);
        using var cache = new ImageCacheManager(gpu) { SynchronousMode = true };

        var root = new ConstrainedImageHostComponent(sharedPhoto, inlineSvg);
        var scene = new ComponentScene<ConstrainedImageHostComponent>(root);
        scene.Host.AttachPlatformServices(gpu, null, cache);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 300f, 1f));

        _ = controller.StepIfDirty();
        // Two constraints on the same URI + 1 SVG = 3 distinct entries (no collision!).
        Assert.Equal(3, cache.EntryCount);
        Assert.True(root.OnLoadCount >= 1);

        // Dynamic constraint change on slot 1 creates a new cache entry without breaking OnLoad.
        int entriesBefore = cache.EntryCount;
        root.ThumbConstraint = new ImageDecodeConstraint(decodeWidth: 96, decodeHeight: 96);
        root.TriggerDirty();
        _ = controller.StepIfDirty();
        Assert.True(cache.EntryCount > entriesBefore);

        // Steady-state 0 B GC once images are resident.
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 6; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }

    [Fact]
    public async Task TryDecodeStreamAsync_UnmanagedMemoryStream_UsesRemainingBytesFromPosition()
    {
        byte[] png = CreateSolidPngBytes(16, 12, 40, 120, 220, 255);
        const int PrefixBytes = 16;
        byte[] framed = new byte[PrefixBytes + png.Length];
        Array.Fill(framed, (byte)0xA5, 0, PrefixBytes);
        Buffer.BlockCopy(png, 0, framed, PrefixBytes, png.Length);

        // 1. Exact span-length & byte-range check via capturing backend (catches Length vs Length - Position OOB read).
        var capturing = new SpanCapturingDecoderBackend();
        using var capturingCache = new ImageCacheManager(capturing);
        var pinned = System.Runtime.InteropServices.GCHandle.Alloc(framed, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            using UnmanagedMemoryStream ums = CreateUnmanagedStream(pinned.AddrOfPinnedObject(), framed.Length);
            ums.Position = PrefixBytes;
            ImageCacheManager.EmbeddedDecodeOutcome outcome =
                await capturingCache.TryDecodeStreamAsync(ums, bucketPx: 64, CancellationToken.None);
            Assert.True(outcome.Success);
            Assert.Equal(png.Length, capturing.LastDecodedLength);
            Assert.Equal(png, capturing.LastDecodedBytes);

            // At EOF (remaining == 0), must fail cleanly without invoking the decoder.
            int callsBeforeEof = capturing.DecodeCalls;
            ums.Position = framed.Length;
            ImageCacheManager.EmbeddedDecodeOutcome eofOutcome =
                await capturingCache.TryDecodeStreamAsync(ums, bucketPx: 64, CancellationToken.None);
            Assert.False(eofOutcome.Success);
            Assert.Equal(callsBeforeEof, capturing.DecodeCalls);

            // 2. End-to-end real Rust PNG decode from non-zero UnmanagedMemoryStream position.
            using var gpu = new RaviaGpuContext();
            using var realCache = new ImageCacheManager(gpu);
            ums.Position = PrefixBytes;
            ImageCacheManager.EmbeddedDecodeOutcome realOutcome =
                await realCache.TryDecodeStreamAsync(ums, bucketPx: 64, CancellationToken.None);
            Assert.True(realOutcome.Success);
            Assert.Equal(16u, realOutcome.Metadata.NaturalWidth);
            Assert.Equal(12u, realOutcome.Metadata.NaturalHeight);
            gpu.FreeDecoded(realOutcome.DecodedPtr);
        }
        finally
        {
            pinned.Free();
        }
    }

    private static unsafe UnmanagedMemoryStream CreateUnmanagedStream(nint baseAddress, long length) =>
        new((byte*)baseAddress, length);

    // ── Must-Fail #6 (G8): RaviaApp.SmokeCheck single-theme support ────────────────────────────

    [Fact]
    public void SmokeCheck_SingleTheme_EnableThemeToggleKeyFalse_TakesCachedRedraw()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 200);

        ThemePalette customLight = ThemePalettes.Light;
        customLight.SetColor(24, ThemeColorRgba.FromHexRgba(0xF5F3EFFF));
        var root = new SimpleBoxComponent();
        var singleThemeScene = new ComponentScene<SimpleBoxComponent>(
            root,
            initialPalette: customLight,
            enableThemeToggleKey: false,
            lightPalette: customLight,
            darkPalette: ThemePalettes.Dark,
            initialDarkTheme: false);
        Assert.False(singleThemeScene.EnableThemeToggleKey);
        Assert.False(RaviaApp.ResolveSmokeThemeToggleEnabled(appConfig: null, singleThemeScene));

        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(singleThemeScene, arena, renderer, ViewportMetrics.FromLogical(320f, 200f, 1f));
        _ = controller.StepIfDirty();
        Assert.Equal(1, controller.FullRenderCount);

        // Pressing KeyCode.T directly on a single-theme scene must remain idle (no accidental theme flip).
        controller.HandleKeyDown(KeyCode.T);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Stage 3 programmatic single-theme swap exercises O(1) CachedThemeRedraw with 0 relayouts and preserves ActivePalette.
        bool ok = RaviaApp.RunSmokeThemeSwapStage(controller, enableThemeToggleKey: false, out FrameStepResult swapStep);
        Assert.True(ok);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, swapStep.Kind);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.Equal(1, controller.CachedRedrawCount);
        Assert.Equal(customLight, controller.ActivePalette);

        // Dual-theme scene with enableThemeToggleKey: true still exercises KeyCode.T toggle cleanly.
        var dualScene = new ComponentScene<SimpleBoxComponent>(
            new SimpleBoxComponent(),
            initialPalette: ThemePalettes.Dark,
            enableThemeToggleKey: true,
            lightPalette: ThemePalettes.Light,
            darkPalette: ThemePalettes.Dark,
            initialDarkTheme: true);
        Assert.True(dualScene.EnableThemeToggleKey);
        Assert.True(RaviaApp.ResolveSmokeThemeToggleEnabled(appConfig: null, dualScene));

        using var arena2 = new FrameArena();
        var controller2 = new FrameLoopController(dualScene, arena2, renderer, ViewportMetrics.FromLogical(320f, 200f, 1f));
        _ = controller2.StepIfDirty();
        bool okDual = RaviaApp.RunSmokeThemeSwapStage(controller2, enableThemeToggleKey: true, out FrameStepResult swapStep2);
        Assert.True(okDual);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, swapStep2.Kind);
        Assert.Equal(ThemePalettes.Light, controller2.ActivePalette);
    }

    // ── Helpers & Test Components ──────────────────────────────────────────────────────────────

    private static float GetScrollX(ComponentHost host, ComponentId ownerId, uint stableKey)
    {
        _ = host.ScrollStates.UseScrollState(ownerId, stableKey, ScrollDirection.Horizontal, 400f, 140f, host.CurrentFrame, out float x, out _, out _);
        return x;
    }

    private static byte[] CreateSolidPngBytes(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = a;
        }

        return PngCodec.EncodeRgba8(new RgbaImage(width, height, rgba));
    }

    private sealed class HorizontalFilmstripComponent : RaviaComponent
    {
        private readonly int _itemCount;
        public int ExtraWideIndex { get; set; } = -1;
        public VirtualizeWindow LastWindow { get; private set; }
        public int LastRenderedCount { get; private set; }

        public HorizontalFilmstripComponent(int itemCount) => _itemCount = itemCount;

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style svStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapColumn = 8f,
            };
            _ = b.OpenScrollView(in svStyle, ScrollDirection.Horizontal, showScrollbar: false, selfId.Value, stableKey: 10u);

            VirtualizeWindow win = b.BeginVirtualize(
                selfId.Value,
                stableKey: 20u,
                itemCount: _itemCount,
                estimatedItemSize: 80f,
                overscan: 2,
                resetKey: 0,
                orientation: Orientation.Horizontal);
            LastWindow = win;
            LastRenderedCount = win.EndIndex - win.StartIndex;

            for (int i = win.StartIndex; i < win.EndIndex; i++)
            {
                _ = b.BeginVirtualizeItem(win.SlotIndex, i, win.Orientation);
                float width = i == ExtraWideIndex ? 160f : (i % 3 == 0 ? 96f : 72f);
                Style itemStyle = Style.Default with
                {
                    Width = Dimension.Px(width),
                    Height = Dimension.Percent(100f),
                    FlexShrink = 0f,
                };
                _ = b.Box(in itemStyle);
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in win);
            b.CloseScrollView();
        }
    }

    private sealed class ConstrainedImageHostComponent : RaviaComponent
    {
        private readonly ImageSource _photo;
        private readonly ImageSource _svg;
        public ImageDecodeConstraint ThumbConstraint { get; set; } = new(decodeWidth: 164, decodeHeight: 232);
        public int OnLoadCount { get; private set; }

        public ConstrainedImageHostComponent(ImageSource photo, ImageSource svg)
        {
            _photo = photo;
            _svg = svg;
        }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenBox(in root);

            ImageDecodeConstraint thumb = ThumbConstraint;
            Style thumbStyle = Style.Default with { Width = Dimension.Px(82f), Height = Dimension.Px(116f) };
            _ = b.Image(in thumbStyle, in _photo, in thumb, ImageFit.Cover, componentId: selfId.Value, stableKey: 1u, eventSlotId: 1);

            var heroCap = new ImageDecodeConstraint(maxDecodeEdge: 320);
            Style heroStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(120f) };
            _ = b.Image(in heroStyle, in _photo, in heroCap, ImageFit.Contain, componentId: selfId.Value, stableKey: 2u, eventSlotId: 2);

            var svgCap = new ImageDecodeConstraint(decodeWidth: 80, decodeHeight: 40);
            Style svgStyle = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
            _ = b.Image(in svgStyle, in _svg, in svgCap, ImageFit.Contain, componentId: selfId.Value, stableKey: 3u, eventSlotId: 3);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent ev)
        {
            if (ev.Kind == UiEventKind.ImageLoad)
            {
                OnLoadCount++;
            }
        }
    }

    private sealed class SpanCapturingDecoderBackend : IImageDecoderBackend
    {
        private object? _owner;

        public int DecodeCalls { get; private set; }

        public int LastDecodedLength { get; private set; }

        public byte[] LastDecodedBytes { get; private set; } = [];

        public bool TryDecodeOffThread(
            ReadOnlySpan<byte> encodedBytes,
            uint maxTargetPx,
            out nint decodedPtr,
            out DecodedImageMetadata metadata)
        {
            DecodeCalls++;
            LastDecodedLength = encodedBytes.Length;
            LastDecodedBytes = encodedBytes.ToArray();
            decodedPtr = 1;
            metadata = new DecodedImageMetadata(16, 12, 16, 12);
            return true;
        }

        public void FreeDecoded(nint decodedPtr)
        {
        }

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            handle = new ImageHandle(1, 1);
            return true;
        }

        public void ReleaseImage(ImageHandle handle)
        {
        }

        public int DrainEvictedImages(Span<ImageHandle> evictedHandles) => 0;

        public bool TryClaimImageManagerOwner(object owner)
        {
            if (_owner is null || ReferenceEquals(_owner, owner))
            {
                _owner = owner;
                return true;
            }

            return false;
        }

        public void ReleaseImageManagerOwner(object owner)
        {
            if (ReferenceEquals(_owner, owner))
            {
                _owner = null;
            }
        }
    }

    private sealed class SimpleBoxComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.Box(in s);
        }
    }
}
