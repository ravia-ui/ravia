using System.Buffers.Binary;
using System.IO.Compression;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneAW4ImagePlaceholderTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class LaneAW4ImagePlaceholderTests
{
    // Must-Fail Test #3
    [Fact]
    public unsafe void AbiSizes_LayoutReuse_AspectPresets_DiagnosticsPreserve_AndSyntheticFitFlag()
    {
        // 1. Exact C-ABI struct sizes unchanged.
        Assert.Equal(256, sizeof(ElementNode));
        Assert.Equal(280, sizeof(FramePacket));
        Assert.Equal(32, sizeof(NodeExt));

        // 2. NodeExt bit packing parity (alpha + synthetic flag independence).
        NodeExt ext = NodeExt.Default;
        Assert.False(ext.HasImageCrossfade);
        Assert.False(ext.ImageIsSyntheticPlaceholder);
        Assert.Equal(1f, ext.ImageCrossfadeAlpha);

        ext.ImagePlaceholderHandle = new ImageHandle(42, 7);
        ext.ImageIsSyntheticPlaceholder = true;
        ext.ImageCrossfadeAlpha = 0.5f;
        Assert.Equal(new ImageHandle(42, 7), ext.ImagePlaceholderHandle);
        Assert.True(ext.HasImageCrossfade);
        Assert.True(ext.ImageIsSyntheticPlaceholder);
        Assert.InRange(ext.ImageCrossfadeAlpha, 0.499f, 0.501f);

        ext.ClearImageCrossfade();
        Assert.False(ext.HasImageCrossfade);
        Assert.True(ext.ImageIsSyntheticPlaceholder); // bit 16 preserved!
        ext.ImageIsSyntheticPlaceholder = false;
        ext.ImageCrossfadeAlpha = 0f;
        Assert.True(ext.HasImageCrossfade);
        Assert.False(ext.ImageIsSyntheticPlaceholder);
        Assert.Equal(0f, ext.ImageCrossfadeAlpha);

        // 3. Auto-axis ThumbHash CustomAspectRatio respects AspectRatioPreset, aspect-[w/h], and Ravia.Diagnostics!
        using var arena = new FrameArena();
        var mockBackend = new MockPlaceholderDecoderBackend();
        using var images = new ImageCacheManager(mockBackend);
        var host = new ComponentHost();
        host.AttachPlatformServices(textMetrics: null, clipboard: null, images: images);

        var aspectComp = new AspectAndDiagnosticsComponent();
        ComponentId compId = host.MountRoot(aspectComp);

        // Set a diagnostics patch: CursorStyle on node key 10 (must be preserved!), and explicit CustomAspectRatio clear on key 13.
        NodeExtPatch cursorPatch = NodeExtPatch.ForCursorStyle(CursorStyle.Pointer);
        NodeExtPatch clearAspectPatch = NodeExtPatch.ForCustomAspectRatio(null);
        host.SetDiagnosticsStyleOverride(compId, 10u, StyleOverride.Empty.WithNodeExt(in cursorPatch));
        host.SetDiagnosticsStyleOverride(compId, 13u, StyleOverride.Empty.WithNodeExt(in clearAspectPatch));

        RenderHostFrame(host, arena, 400f, 300f, 1f);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<ushort> extIndices = arena.ActiveNodeExtIndices;
        ReadOnlySpan<NodeExt> exts = arena.ActiveNodeExts;

        // Key 10: w-200 h-auto, AspectRatioPreset.None -> gets ThumbHash phAspect (~1.75) AND preserves diagnostics CursorStyle.Pointer!
        NodeExt extAuto = FindNodeExtByKey(nodes, extIndices, exts, 10u);
        Assert.True(extAuto.HasCustomAspectRatio);
        Assert.InRange(extAuto.CustomAspectRatio, 1.5f, 2.0f);
        Assert.Equal(CursorStyle.Pointer, extAuto.CursorStyle);
        Assert.True(extAuto.ImagePlaceholderHandle.IsValid);
        Assert.True(extAuto.ImageIsSyntheticPlaceholder);

        // Key 11: w-200 h-auto, AspectRatioPreset.Square -> must NOT clobber aspect-square with CustomAspectRatio!
        NodeExt extSquare = FindNodeExtByKey(nodes, extIndices, exts, 11u);
        Assert.False(extSquare.HasCustomAspectRatio);
        Assert.True(extSquare.ImagePlaceholderHandle.IsValid);

        // Key 12: w-200 h-auto + aspect-[21/9] via AttachNodeVisuals -> keeps 21/9 (~2.333) AND placeholder handle!
        NodeExt extCustom = FindNodeExtByKey(nodes, extIndices, exts, 12u);
        Assert.True(extCustom.HasCustomAspectRatio);
        Assert.InRange(extCustom.CustomAspectRatio, 2.32f, 2.35f);
        Assert.True(extCustom.ImagePlaceholderHandle.IsValid);

        // Key 13: w-200 h-auto with Ravia.Diagnostics CustomAspectRatio patch clearing aspect -> must NOT re-apply phAspect!
        NodeExt extDiagCleared = FindNodeExtByKey(nodes, extIndices, exts, 13u);
        Assert.False(extDiagCleared.HasCustomAspectRatio);
        Assert.True(extDiagCleared.ImagePlaceholderHandle.IsValid);

        // 4. Headless GPU test: NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER remaps Fit::None->Cover & bypasses ImageCrop
        //    ONLY for synthetic placeholders, preserving Fit::None for non-synthetic Gapless PreviousHandle!
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(200, 200);
        Span<byte> red32 = stackalloc byte[32 * 32 * 4];
        for (int i = 0; i < red32.Length; i += 4)
        {
            red32[i] = 240;
            red32[i + 1] = 30;
            red32[i + 2] = 30;
            red32[i + 3] = 255;
        }

        Assert.True(ctx.TryStageRawRgba8OnUiThread(red32, 32, 32, out ImageHandle smallRedHandle));
        byte[] pixelBuf = new byte[headless.RequiredBufferLength];

        // Case A: Synthetic placeholder (ImageIsSyntheticPlaceholder = true) with Fit=None & Zoom=4 crop on 200x200 box.
        {
            FrameBuilder fb = arena.BeginFrame(200f, 200f, 1f);
            Style st = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(200f),
                ImageFit = ImageFit.None,
                Background = ColorToken.FromRgba(10, 10, 10, 255),
            };
            uint idx = fb.Image(in st, ImageSource.None);
            _ = fb.TryAttachImageCrop(idx, new ImageCrop(0.5f, 0.5f, 4f));
            // Attach placeholder via raw NodeExt write on arena.
            NodeExt synthExt = arena.ActiveNodeExtIndices[(int)idx] != 0
                ? arena.ActiveNodeExts[arena.ActiveNodeExtIndices[(int)idx] - 1]
                : NodeExt.Default;
            synthExt.ImagePlaceholderHandle = smallRedHandle;
            synthExt.ImageIsSyntheticPlaceholder = true;
            WriteNodeExt(arena, idx, synthExt);
        }

        _ = headless.RenderFrame(ctx, arena, pixelBuf);
        // Corner (10, 10) must be covered by remapped Cover fit (red > 200), NOT dark background!
        int cornerOff = ((10 * 200) + 10) * 4;
        Assert.True(pixelBuf[cornerOff] > 200, $"Expected synthetic Fit=None->Cover to fill corner (10,10), got R={pixelBuf[cornerOff]}");

        // Case B: Non-synthetic Gapless PreviousHandle (ImageIsSyntheticPlaceholder = false) with Fit=None on 200x200 box.
        {
            FrameBuilder fb = arena.BeginFrame(200f, 200f, 1f);
            Style st = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(200f),
                ImageFit = ImageFit.None,
                Background = ColorToken.FromRgba(10, 10, 10, 255),
            };
            uint idx = fb.Image(in st, ImageSource.None);
            NodeExt gaplessExt = NodeExt.Default;
            gaplessExt.ImagePlaceholderHandle = smallRedHandle;
            gaplessExt.ImageIsSyntheticPlaceholder = false;
            WriteNodeExt(arena, idx, gaplessExt);
        }

        _ = headless.RenderFrame(ctx, arena, pixelBuf);
        // Corner (10, 10) must stay dark background (32x32 centered at 84..116), while center (100, 100) is red!
        Assert.True(pixelBuf[cornerOff] < 30, $"Expected non-synthetic Fit=None corner (10,10) to remain dark background, got R={pixelBuf[cornerOff]}");
        int centerOff = ((100 * 200) + 100) * 4;
        Assert.True(pixelBuf[centerOff] > 200, $"Expected non-synthetic Fit=None center (100,100) to be red, got R={pixelBuf[centerOff]}");
    }

    // Must-Fail Test #4
    [Fact]
    public async Task AsyncLoad_ThumbHashCrossfade_WithOnLoad_Gapless_BgFade_ZeroGc_AndZeroIdleCpu()
    {
        byte[] greenPng = CreateSolidPng(64, 64, 20, 235, 40, 255);
        byte[] bluePng = CreateSolidPng(64, 64, 30, 80, 240, 255);
        byte[] redPng = CreateSolidPng(64, 64, 235, 30, 30, 255);

        var gate1 = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate3 = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetcher = new GatedFetcher(uri => uri switch
        {
            "https://test.ravia/green.png" => gate1.Task,
            "https://test.ravia/red.png" => gate2.Task,
            "https://test.ravia/blue.png" => gate3.Task,
            _ => Task.FromResult<byte[]?>(null),
        });

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(200, 200);
        using var images = new ImageCacheManager(ctx, remoteFetcherFactory: () => fetcher);
        images.SetTrimGpuCacheHandler(aggressive => headless.TrimImageCache(ctx, aggressive));

        var host = new ComponentHost();
        host.AttachPlatformServices(textMetrics: null, clipboard: null, images: images);

        var comp = new SingleImageTestComponent
        {
            Source = ImageSource.FromUri("https://test.ravia/green.png"),
            ThumbHash = LandscapeThumbHash,
            PlaceholderBg = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            TransitionMs = 180,
            BindOnLoad = true,
        };
        _ = host.MountRoot(comp);
        byte[] pixels = new byte[headless.RequiredBufferLength];

        // Frame 1 (Loading): renders ThumbHash placeholder (non-black pixels, 0 animations).
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        _ = headless.RenderFrame(ctx, arena, pixels);
        host.ImageSlots.SyncFromLayout(arena, host, host.CurrentFrame);
        Assert.Equal(0, host.Animations.ActiveCount);
        (byte phR, byte phG, byte phB) = SampleRgb(pixels, 200, 100, 100);
        Assert.True(phR + phG + phB > 30, $"Expected visible ThumbHash pixels on Frame 1, got ({phR},{phG},{phB})");

        // Complete async fetch & drain with dispatchStatusEvents: true (fires OnLoad BEFORE Render!).
        gate1.SetResult(greenPng);
        await WaitForCompletionsAsync(images);
        Assert.True(images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true));
        Assert.Equal(1, comp.OnLoadCount);

        // Render Frame 2 (t = 0): cross-fade MUST start despite OnLoad having already fired!
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        _ = headless.RenderFrame(ctx, arena, pixels);
        Assert.Equal(1, host.Animations.ActiveCount);
        Assert.True(arena.ActiveNodeExts[0].HasImageCrossfade);

        // Step 90 ms -> mid-fade (0 < t < 1): blends ThumbHash + attenuated theme Placeholder + final green!
        // Note AnimationPool clamps single Step to MaxFrameDeltaSeconds (50 ms), so step in 16 ms frames.
        for (int s = 0; s < 5; s++)
        {
            host.Animations.Step(0.016f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        _ = headless.RenderFrame(ctx, arena, pixels);
        (byte midR, byte midG, byte midB) = SampleRgb(pixels, 200, 100, 100);
        Assert.True(midG > phG, $"Expected green channel to rise mid-fade: phG={phG}, midG={midG}");
        // Verify placeholderBackground stayed theme-bound with attenuated alpha (O(1) theme switch preserved!).
        ColorToken midBg = arena.ActiveNodes[1].Style.Background;
        Assert.False(midBg.IsLiteral);
        Assert.True(midBg.HasThemeAlphaScale);
        Assert.True(midBg.ThemeAlphaMultiplier < 0.98f);

        // Steady-state cross-fade frames allocate 0 B GC!
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int s = 0; s < 3; s++)
        {
            host.Animations.Step(0.016f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);

        // Finish remaining fade duration -> settles cleanly with 0 active animations (0.0% idle CPU) & pure green pixels!
        for (int s = 0; s < 10; s++)
        {
            host.Animations.Step(0.020f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        _ = headless.RenderFrame(ctx, arena, pixels);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0, host.Animations.AllocatedCount);
        (byte endR, byte endG, byte endB) = SampleRgb(pixels, 200, 100, 100);
        Assert.InRange(endR, (byte)10, (byte)35);
        Assert.InRange(endG, (byte)220, (byte)245);
        Assert.InRange(endB, (byte)25, (byte)55);

        // Part B: <Image Gapless="true" OnLoad="..." TransitionMs="180" /> preserves PreviousHandle across OnLoad!
        comp.Gapless = true;
        comp.ThumbHash = null;
        comp.PlaceholderBg = ColorToken.Transparent;
        comp.Source = ImageSource.FromUri("https://test.ravia/red.png");
        comp.MarkDirty();
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        gate2.SetResult(redPng);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
        for (int s = 0; s < 14; s++)
        {
            host.Animations.Step(0.020f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        Assert.Equal(0, host.Animations.ActiveCount);
        _ = headless.RenderFrame(ctx, arena, pixels);
        Assert.True(SampleRgb(pixels, 200, 100, 100).R > 210);

        // Swap to blue.png while Gapless=true + OnLoad + TransitionMs=180!
        comp.Source = ImageSource.FromUri("https://test.ravia/blue.png");
        comp.MarkDirty();
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        _ = headless.RenderFrame(ctx, arena, pixels);
        // While loading blue.png, Gapless keeps red PreviousHandle visible.
        Assert.True(SampleRgb(pixels, 200, 100, 100).R > 210);

        int loadsBeforeBlue = comp.OnLoadCount;
        gate3.SetResult(bluePng);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
        Assert.Equal(loadsBeforeBlue + 1, comp.OnLoadCount);

        // Render Frame after OnLoad: PreviousHandle (red) is preserved as non-synthetic underlay!
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        Assert.Equal(1, host.Animations.ActiveCount);
        NodeExt gaplessFadeExt = arena.ActiveNodeExts[0];
        Assert.True(gaplessFadeExt.HasImageCrossfade);
        Assert.True(gaplessFadeExt.ImagePlaceholderHandle.IsValid);
        Assert.False(gaplessFadeExt.ImageIsSyntheticPlaceholder);

        // Mid-fade blends red + blue!
        for (int s = 0; s < 4; s++)
        {
            host.Animations.Step(0.016f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        _ = headless.RenderFrame(ctx, arena, pixels);
        (byte gMidR, _, byte gMidB) = SampleRgb(pixels, 200, 100, 100);
        Assert.True(gMidR > 60 && gMidB > 60, $"Expected red+blue Gapless blend mid-fade, got R={gMidR} B={gMidB}");

        // Settle to pure blue, ActiveCount == 0.
        for (int s = 0; s < 12; s++)
        {
            host.Animations.Step(0.020f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        _ = headless.RenderFrame(ctx, arena, pixels);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.True(SampleRgb(pixels, 200, 100, 100).B > 210);
    }

    // Must-Fail Test #5
    [Fact]
    public async Task WarmCacheHit_SynchronousMode_AndSameSourceBucketUpgrade_ZeroFlicker()
    {
        byte[] cyanPng = CreateSolidPng(128, 128, 30, 210, 230, 255);
        ImageSource memSrc = ImageSource.FromBytes("test://warm-cyan", cyanPng);

        // 1. SynchronousMode (RaviaOffscreenRenderer): 0 animation slots, immediate Ready.
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var imagesSync = new ImageCacheManager(ctx) { SynchronousMode = true };
        var syncHost = new ComponentHost();
        syncHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: imagesSync);
        var syncComp = new SingleImageTestComponent
        {
            Source = memSrc,
            ThumbHash = LandscapeThumbHash,
            TransitionMs = 180,
            UsePercentWidth = true, // Post-layout Percent/Auto bucket!
        };
        _ = syncHost.MountRoot(syncComp);
        RenderHostFrame(syncHost, arena, 200f, 200f, 1f);
        ctx.ComputeLayout(arena);
        _ = syncHost.ImageSlots.SyncFromLayoutAndReportUpgrades(arena, syncHost, syncHost.CurrentFrame);
        RenderHostFrame(syncHost, arena, 200f, 200f, 1f);
        Assert.Equal(0, syncHost.Animations.AllocatedCount);
        Assert.Equal(0, syncHost.Animations.ActiveCount);
        Assert.True(arena.ActiveNodes[1].ImageHandle.IsValid);

        // 2. Warm cache hit (both fixed-pixel AND Percent/Auto post-layout bucket): 0 animation slots!
        using var ctx2 = new RaviaGpuContext();
        using var images = new ImageCacheManager(ctx2);
        var host = new ComponentHost();
        host.AttachPlatformServices(textMetrics: null, clipboard: null, images: images);

        // Pre-warm both 128 and 256 buckets asynchronously.
        _ = images.ResolveOrRequest(in memSrc, 128, new ComponentId(1), 1u, 0, 1u);
        _ = images.ResolveOrRequest(in memSrc, 256, new ComponentId(1), 2u, 0, 1u);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: false);

        // Fixed-pixel 100x100 warm hit (bucket 128)
        var fixedComp = new SingleImageTestComponent
        {
            Source = memSrc,
            ThumbHash = LandscapeThumbHash,
            TransitionMs = 180,
            WidthPx = 100f,
            HeightPx = 100f,
        };
        _ = host.MountRoot(fixedComp);
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        Assert.Equal(0, host.Animations.AllocatedCount);
        Assert.True(arena.ActiveNodes[1].ImageHandle.IsValid);

        // Post-layout Percent/Auto warm hit (200x200 -> bucket 256)
        fixedComp.UsePercentWidth = true;
        fixedComp.StableKey = 77u; // Fresh slot!
        fixedComp.MarkDirty();
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        ctx2.ComputeLayout(arena);
        _ = host.ImageSlots.SyncFromLayoutAndReportUpgrades(arena, host, host.CurrentFrame);
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        Assert.Equal(0, host.Animations.AllocatedCount);
        Assert.Equal(0, host.Animations.ActiveCount);
        ImageHandle h256 = arena.ActiveNodes[1].ImageHandle;
        Assert.True(h256.IsValid);

        // 3. Same-source live-resize bucket upgrade (256 -> 1024) on settled image (HasPresentedReady == true):
        //    must hold h256 on screen while 1024 is Loading (no flash to ThumbHash) and perform 0 re-fade on Ready!
        var gateUpgrade = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var upgradeFetcher = new GatedFetcher(_ => gateUpgrade.Task);
        using var ctx3 = new RaviaGpuContext();
        using var imagesUpgrade = new ImageCacheManager(ctx3, remoteFetcherFactory: () => upgradeFetcher);
        var upHost = new ComponentHost();
        upHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: imagesUpgrade);
        ImageSource resizeUri = ImageSource.FromUri("https://test.ravia/resize.png");

        // Pre-warm 256 bucket synchronously so initial render is settled.
        imagesUpgrade.SynchronousMode = true;
        var upComp = new SingleImageTestComponent
        {
            Source = ImageSource.FromBytes("test://resize-src", cyanPng),
            ThumbHash = LandscapeThumbHash,
            TransitionMs = 180,
            UsePercentWidth = true,
            HeightPx = 200f,
            Gapless = false,
        };
        _ = upHost.MountRoot(upComp);
        RenderHostFrame(upHost, arena, 200f, 200f, 1f);
        ctx3.ComputeLayout(arena);
        _ = upHost.ImageSlots.SyncFromLayoutAndReportUpgrades(arena, upHost, upHost.CurrentFrame);
        RenderHostFrame(upHost, arena, 200f, 200f, 1f);
        ImageHandle initial256 = arena.ActiveNodes[1].ImageHandle;
        Assert.True(initial256.IsValid);
        Assert.Equal(0, upHost.Animations.AllocatedCount);

        // Switch to async mode and resize viewport to 800x800 (triggers 256 -> 1024 bucket upgrade!).
        imagesUpgrade.SynchronousMode = false;
        upComp.HeightPx = 800f;
        upComp.MarkDirty();
        RenderHostFrame(upHost, arena, 800f, 800f, 1f);
        ctx3.ComputeLayout(arena);
        bool upgraded = upHost.ImageSlots.SyncFromLayoutAndReportUpgrades(arena, upHost, upHost.CurrentFrame);
        Assert.True(upgraded);

        // Next render while 1024 bucket is in-flight: must STILL hold initial256 handle on screen (NOT placeholder)!
        upComp.MarkDirty();
        RenderHostFrame(upHost, arena, 800f, 800f, 1f);
        Assert.Equal(initial256, arena.ActiveNodes[1].ImageHandle);
        Assert.Equal(0, upHost.Animations.AllocatedCount);

        // Wait for 1024 decode completion -> drains and swaps cleanly with 0 re-fade!
        await WaitForCompletionsAsync(imagesUpgrade);
        _ = imagesUpgrade.DrainCompletionsOnUiThread(upHost, dispatchStatusEvents: true);
        RenderHostFrame(upHost, arena, 800f, 800f, 1f);
        Assert.True(arena.ActiveNodes[1].ImageHandle.IsValid);
        Assert.NotEqual(initial256, arena.ActiveNodes[1].ImageHandle);
        Assert.Equal(0, upHost.Animations.AllocatedCount);
        Assert.Equal(0, upHost.Animations.ActiveCount);

        // 4. ImageSource.FromHandle: 0 animation slots.
        upComp.Source = ImageSource.FromHandle(initial256);
        upComp.MarkDirty();
        RenderHostFrame(upHost, arena, 200f, 200f, 1f);
        Assert.Equal(0, upHost.Animations.AllocatedCount);
        _ = resizeUri;
    }

    // Must-Fail Test #6
    [Fact]
    public async Task PrefersReducedMotion_InstantSwap_MidFadeSettle_AndPoolExhaustionFallback()
    {
        byte[] orangePng = CreateSolidPng(64, 64, 245, 130, 20, 255);
        var gate1 = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate3 = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetcher = new GatedFetcher(uri => uri switch
        {
            "https://test.ravia/rm1.png" => gate1.Task,
            "https://test.ravia/rm2.png" => gate2.Task,
            "https://test.ravia/poolfull.png" => gate3.Task,
            _ => Task.FromResult<byte[]?>(null),
        });

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(120, 120);
        using var images = new ImageCacheManager(ctx, remoteFetcherFactory: () => fetcher);
        var host = new ComponentHost();
        host.AttachPlatformServices(textMetrics: null, clipboard: null, images: images);

        var comp = new SingleImageTestComponent
        {
            Source = ImageSource.FromUri("https://test.ravia/rm1.png"),
            ThumbHash = LandscapeThumbHash,
            TransitionMs = 300,
            WidthPx = 120f,
            HeightPx = 120f,
        };
        ComponentId rootId = host.MountRoot(comp);
        byte[] pixels = new byte[headless.RequiredBufferLength];

        // 1. ReducedMotion enabled BEFORE load completes -> instant swap, 0 animation slots, full orange pixels!
        host.Animations.SetReducedMotion(true, host);
        RenderHostFrame(host, arena, 120f, 120f, 1f);
        gate1.SetResult(orangePng);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
        RenderHostFrame(host, arena, 120f, 120f, 1f);
        _ = headless.RenderFrame(ctx, arena, pixels);
        Assert.Equal(0, host.Animations.AllocatedCount);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.True(SampleRgb(pixels, 120, 60, 60).R > 220);

        // 2. Toggle ReducedMotion ON mid-fade -> snaps immediately to 1.0 with ActiveCount == 0!
        host.Animations.SetReducedMotion(false, host);
        comp.Source = ImageSource.FromUri("https://test.ravia/rm2.png");
        comp.MarkDirty();
        RenderHostFrame(host, arena, 120f, 120f, 1f);
        gate2.SetResult(orangePng);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
        RenderHostFrame(host, arena, 120f, 120f, 1f);
        Assert.Equal(1, host.Animations.ActiveCount);

        host.Animations.SetReducedMotion(true, host);
        RenderHostFrame(host, arena, 120f, 120f, 1f);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0, host.Animations.AllocatedCount);
        Assert.Equal(0u, arena.NodeExtCount);

        // 3. Saturate all 256 AnimationPool slots with active springs before decode completes ->
        //    start-frame SampleImageCrossfade returns (1f, false), clears CrossfadeActive, snaps to 1.0 cleanly!
        host.Animations.SetReducedMotion(false, host);
        for (uint k = 1; k <= AnimationPool.DefaultCapacity; k++)
        {
            host.Animations.KickSpring(rootId, 10_000u + k, 0f, 100f, 50f, SpringConfig.Default);
        }

        Assert.Equal(AnimationPool.DefaultCapacity, host.Animations.ActiveCount);

        comp.Source = ImageSource.FromUri("https://test.ravia/poolfull.png");
        comp.MarkDirty();
        RenderHostFrame(host, arena, 120f, 120f, 1f);
        gate3.SetResult(orangePng);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
        RenderHostFrame(host, arena, 120f, 120f, 1f);

        // Cross-fade must NOT be stuck active when the pool is full!
        Assert.Equal(0u, arena.NodeExtCount);
        Assert.True(arena.ActiveNodes[1].ImageHandle.IsValid);
        _ = headless.RenderFrame(ctx, arena, pixels);
        Assert.True(SampleRgb(pixels, 120, 60, 60).R > 220);
    }

    // Must-Fail Test #7
    [Fact]
    public async Task PlaceholderCache_BoundedLru_SameFrameSafety_MemoizedEvictionRecovery_AndVirtualizeCancel()
    {
        // 1. 100 <Image> nodes sharing 1 ThumbHash call TryStageRawRgba8OnUiThread exactly once.
        var mockBackend = new MockPlaceholderDecoderBackend();
        using var manager = new ImageCacheManager(mockBackend);
        for (int i = 0; i < 100; i++)
        {
            ImageHandle h = manager.ResolveOrDecodePlaceholder(LandscapeThumbHash, null, currentFrame: 1u, out _);
            Assert.True(h.IsValid);
        }

        Assert.Equal(1, mockBackend.StageCount);
        Assert.Equal(1, manager.PlaceholderEntryCount);

        // 2. > 256 unique valid ThumbHashes in ONE frame never evict LastAccessedFrame == currentFrame!
        var mockLru = new MockPlaceholderDecoderBackend();
        using var lruMgr = new ImageCacheManager(mockLru);
        var uniqueHashes = new string[270];
        for (int i = 0; i < uniqueHashes.Length; i++)
        {
            uniqueHashes[i] = BuildUniqueValidThumbHash(i);
        }

        ImageHandle firstHandle = ImageHandle.None;
        for (int i = 0; i < 270; i++)
        {
            ImageHandle h = lruMgr.ResolveOrDecodePlaceholder(uniqueHashes[i], null, currentFrame: 1u, out float ratio);
            Assert.True(ratio > 0f);
            if (i < ImageCacheManager.MaxPlaceholderEntries)
            {
                Assert.True(h.IsValid, $"Expected valid handle for card #{i + 1}");
                if (i == 0)
                {
                    firstHandle = h;
                }
            }
            else
            {
                // Card #257+ falls back gracefully to solid Placeholder without evicting currentFrame entries!
                Assert.False(h.IsValid, $"Expected ImageHandle.None fallback for same-frame card #{i + 1}");
            }
        }

        Assert.Equal(ImageCacheManager.MaxPlaceholderEntries, lruMgr.PlaceholderEntryCount);
        Assert.Equal(0, mockLru.ReleaseCount);

        // 3. TouchPlaceholderHandle protects firstHandle on frame 2; inserting hash #257 on frame 2 evicts
        //    an untouched frame-1 entry BEFORE inserting (0 B resize)!
        Assert.True(lruMgr.TouchPlaceholderHandle(firstHandle, currentFrame: 2u));
        ImageHandle nextFrameHandle = lruMgr.ResolveOrDecodePlaceholder(uniqueHashes[260], null, currentFrame: 2u, out _);
        Assert.True(nextFrameHandle.IsValid);
        Assert.Equal(ImageCacheManager.MaxPlaceholderEntries, lruMgr.PlaceholderEntryCount);
        Assert.Equal(1, mockLru.ReleaseCount);
        Assert.True(lruMgr.TouchPlaceholderHandle(firstHandle, currentFrame: 2u)); // Still alive!

        // 4. Memoized child RaviaComponent holding a ThumbHash placeholder + aggressive GPU trim ->
        //    DrainEvictionsOnUiThread invalidates LastPlaceholderHandle, marks child dirty, recovers cleanly,
        //    and returns to 0.0% idle CPU (0 subsequent evictions / no wakeup loop)!
        var neverGate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowFetcher = new GatedFetcher(_ => neverGate.Task);
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(160, 160);
        using var gpuImages = new ImageCacheManager(ctx, remoteFetcherFactory: () => slowFetcher);
        gpuImages.SetTrimGpuCacheHandler(aggressive => headless.TrimImageCache(ctx, aggressive));

        var memoHost = new ComponentHost();
        memoHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: gpuImages);
        var memoParent = new MemoizedPlaceholderParent();
        _ = memoHost.MountRoot(memoParent);

        // Frame 1: child renders and stages ThumbHash placeholder.
        RenderHostFrame(memoHost, arena, 160f, 160f, 1f);
        _ = headless.RenderFrame(ctx, arena);
        memoHost.ImageSlots.SyncFromLayout(arena, memoHost, memoHost.CurrentFrame);
        Assert.Equal(1, memoParent.Child.RenderCount);

        // Frame 2: parent dirty, child clean -> memoized subtree replay (Child.RenderCount stays 1!).
        memoParent.BumpParentOnly();
        RenderHostFrame(memoHost, arena, 160f, 160f, 1f);
        _ = headless.RenderFrame(ctx, arena);
        memoHost.ImageSlots.SyncFromLayout(arena, memoHost, memoHost.CurrentFrame);
        Assert.Equal(1, memoParent.Child.RenderCount);

        // Aggressive GPU trim evicts the placeholder handle; DrainEvictionsOnUiThread MUST dirty the memoized child!
        headless.TrimImageCache(ctx, aggressive: true);
        int evicted = gpuImages.DrainEvictionsOnUiThread(memoHost);
        Assert.True(evicted > 0);
        Assert.True(memoHost.HasDirtyComponents);

        // Next frame re-renders the memoized child (re-staging the placeholder) and renders cleanly with 0 further evictions!
        RenderHostFrame(memoHost, arena, 160f, 160f, 1f);
        _ = headless.RenderFrame(ctx, arena);
        memoHost.ImageSlots.SyncFromLayout(arena, memoHost, memoHost.CurrentFrame);
        Assert.Equal(2, memoParent.Child.RenderCount);
        Assert.Equal(0, gpuImages.DrainEvictionsOnUiThread(memoHost));
        Assert.False(memoHost.HasDirtyComponents);

        // 5. Changing Src mid-fade cancels AnimationPool immediately, and unmounting (<Virtualize> recycle) prunes!
        byte[] greenPng = CreateSolidPng(32, 32, 20, 220, 40, 255);
        var gateA = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateB = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelFetcher = new GatedFetcher(u => u.EndsWith("/a.png", StringComparison.Ordinal) ? gateA.Task : gateB.Task);
        using var ctxCancel = new RaviaGpuContext();
        using var cancelImages = new ImageCacheManager(ctxCancel, remoteFetcherFactory: () => cancelFetcher);
        var cancelHost = new ComponentHost();
        cancelHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: cancelImages);
        var cancelComp = new SingleImageTestComponent
        {
            Source = ImageSource.FromUri("https://test.ravia/a.png"),
            ThumbHash = LandscapeThumbHash,
            TransitionMs = 300,
        };
        _ = cancelHost.MountRoot(cancelComp);

        RenderHostFrame(cancelHost, arena, 120f, 120f, 1f);
        gateA.SetResult(greenPng);
        await WaitForCompletionsAsync(cancelImages);
        _ = cancelImages.DrainCompletionsOnUiThread(cancelHost, dispatchStatusEvents: false);
        RenderHostFrame(cancelHost, arena, 120f, 120f, 1f);
        Assert.Equal(1, cancelHost.Animations.ActiveCount);

        // Swap Src mid-fade -> immediate cancellation (ActiveCount == 0)!
        cancelComp.Source = ImageSource.FromUri("https://test.ravia/b.png");
        cancelComp.MarkDirty();
        RenderHostFrame(cancelHost, arena, 120f, 120f, 1f);
        Assert.Equal(0, cancelHost.Animations.ActiveCount);

        // Restart fade on b.png, then unmount image (<Virtualize> scroll-out) -> PruneUnvisited clears ActiveCount == 0!
        gateB.SetResult(greenPng);
        await WaitForCompletionsAsync(cancelImages);
        _ = cancelImages.DrainCompletionsOnUiThread(cancelHost, dispatchStatusEvents: false);
        RenderHostFrame(cancelHost, arena, 120f, 120f, 1f);
        Assert.Equal(1, cancelHost.Animations.ActiveCount);

        cancelComp.MountImage = false;
        cancelComp.MarkDirty();
        RenderHostFrame(cancelHost, arena, 120f, 120f, 1f);
        Assert.Equal(0, cancelHost.Animations.ActiveCount);
        Assert.Equal(0, cancelHost.Animations.AllocatedCount);
    }

    [Fact]
    public async Task Round1Regressions_MemoizedLruTouch_EmptySrcTrimRecovery_AndGaplessNoBgPop()
    {
        // 1. Memoized child replayed BEFORE 256 unique dirty sibling placeholders in the same frame:
        //    TryCopySubtreeFromPreviousHalf touches ImagePlaceholderHandle during Render(), so the
        //    memoized child's placeholder is NOT evicted/released mid-frame.
        var mockBackend = new MockPlaceholderDecoderBackend();
        var neverGate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowFetcher = new GatedFetcher(_ => neverGate.Task);
        using var lruImages = new ImageCacheManager(mockBackend, remoteFetcherFactory: () => slowFetcher);
        var lruHost = new ComponentHost();
        lruHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: lruImages);

        var uniqueHashes = new string[ImageCacheManager.MaxPlaceholderEntries + 1];
        for (int i = 0; i < uniqueHashes.Length; i++)
        {
            uniqueHashes[i] = BuildUniqueValidThumbHash(i + 100);
        }

        var lruParent = new MemoizedPlaceholderParent
        {
            Child = { ThumbHash = uniqueHashes[0] },
        };
        _ = lruHost.MountRoot(lruParent);
        using var arena = new FrameArena();

        // Frame 1: child renders and stages uniqueHashes[0].
        RenderHostFrame(lruHost, arena, 400f, 400f, 1f);
        Assert.Equal(1, lruParent.Child.RenderCount);
        ImageHandle childHandle = FindNodeExtByKey(arena.ActiveNodes, arena.ActiveNodeExtIndices, arena.ActiveNodeExts, 99u).ImagePlaceholderHandle;
        Assert.True(childHandle.IsValid);
        Assert.Equal(1, mockBackend.StageCount);

        // Frame 2: parent dirty with 256 unique dirty sibling placeholders rendered AFTER clean memoized child.
        lruParent.DirtySiblingHashes = uniqueHashes[1..];
        lruParent.BumpParentOnly();
        RenderHostFrame(lruHost, arena, 400f, 400f, 1f);

        Assert.Equal(1, lruParent.Child.RenderCount); // Memoized replay!
        Assert.Equal(0, mockBackend.ReleaseCount);
        Assert.DoesNotContain(childHandle, mockBackend.ReleasedHandles);
        Assert.True(lruImages.TouchPlaceholderHandle(childHandle, lruHost.CurrentFrame));
        Assert.Equal(childHandle, FindNodeExtByKey(arena.ActiveNodes, arena.ActiveNodeExtIndices, arena.ActiveNodeExts, 99u).ImagePlaceholderHandle);

        // 1b. Reverse order: 256 dirty siblings rendered BEFORE a clean memoized child on Frame 3.
        //     Evicting the child's older placeholder handle must cause TryCopySubtreeFromPreviousHalf
        //     pre-scan to return false (falling back to a full Render instead of copying a released handle).
        var revBackend = new MockPlaceholderDecoderBackend();
        using var revImages = new ImageCacheManager(revBackend, remoteFetcherFactory: () => slowFetcher);
        var revHost = new ComponentHost();
        revHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: revImages);
        var revParent = new MemoizedPlaceholderParent
        {
            Child = { ThumbHash = uniqueHashes[0] },
            RenderDirtySiblingsBeforeChild = true,
        };
        _ = revHost.MountRoot(revParent);

        // Frame 1: child renders and stages uniqueHashes[0] (frame 1).
        RenderHostFrame(revHost, arena, 400f, 400f, 1f);
        Assert.Equal(1, revParent.Child.RenderCount);
        ImageHandle revOldHandle = FindNodeExtByKey(arena.ActiveNodes, arena.ActiveNodeExtIndices, arena.ActiveNodeExts, 99u).ImagePlaceholderHandle;
        Assert.True(revOldHandle.IsValid);

        // Frame 2: 256 unique dirty siblings render BEFORE clean memoized child, evicting revOldHandle.
        // Pre-scan sees TouchPlaceholderHandle(revOldHandle, frame2) == false and falls back to Render()!
        revParent.DirtySiblingHashes = uniqueHashes[1..];
        revParent.BumpParentOnly();
        RenderHostFrame(revHost, arena, 400f, 400f, 1f);

        Assert.Equal(2, revParent.Child.RenderCount); // Fell back to full Render (did NOT copy dangling handle)
        Assert.Contains(revOldHandle, revBackend.ReleasedHandles);
        if (TryFindNodeExtByKey(arena.ActiveNodes, arena.ActiveNodeExtIndices, arena.ActiveNodeExts, 99u, out NodeExt revAfterExt))
        {
            Assert.NotEqual(revOldHandle, revAfterExt.ImagePlaceholderHandle);
            Assert.False(revAfterExt.ImagePlaceholderHandle.IsValid);
        }

        // 2. Empty-Src <Image Src="" ThumbHash="..." /> inside a memoized child survives aggressive trim:
        //    DrainEvictionsOnUiThread dirties owner, re-stages cleanly, and returns to 0.0% idle CPU.
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(160, 160);
        using var emptyImages = new ImageCacheManager(ctx);
        emptyImages.SetTrimGpuCacheHandler(aggressive => headless.TrimImageCache(ctx, aggressive));

        var emptyHost = new ComponentHost();
        emptyHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: emptyImages);
        var emptyParent = new MemoizedPlaceholderParent
        {
            Child =
            {
                Source = ImageSource.None,
                ThumbHash = LandscapeThumbHash,
            },
        };
        _ = emptyHost.MountRoot(emptyParent);

        // Frame 1: empty-Src child stages synthetic ThumbHash and acquires an ImageSlot.
        RenderHostFrame(emptyHost, arena, 160f, 160f, 1f);
        _ = headless.RenderFrame(ctx, arena);
        emptyHost.ImageSlots.SyncFromLayout(arena, emptyHost, emptyHost.CurrentFrame);
        Assert.Equal(1, emptyParent.Child.RenderCount);
        Assert.True(emptyHost.ImageSlots.HasAnySlots);
        ImageHandle emptyFirstHandle = FindNodeExtByKey(arena.ActiveNodes, arena.ActiveNodeExtIndices, arena.ActiveNodeExts, 99u).ImagePlaceholderHandle;
        Assert.True(emptyFirstHandle.IsValid);

        // Frame 2: parent dirty, child clean -> memoized replay.
        emptyParent.BumpParentOnly();
        RenderHostFrame(emptyHost, arena, 160f, 160f, 1f);
        _ = headless.RenderFrame(ctx, arena);
        emptyHost.ImageSlots.SyncFromLayout(arena, emptyHost, emptyHost.CurrentFrame);
        Assert.Equal(1, emptyParent.Child.RenderCount);

        // Aggressive GPU trim evicts placeholder -> DrainEvictionsOnUiThread dirties memoized empty-Src child!
        headless.TrimImageCache(ctx, aggressive: true);
        int evicted = emptyImages.DrainEvictionsOnUiThread(emptyHost);
        Assert.True(evicted > 0);
        Assert.True(emptyHost.HasDirtyComponents);

        // Frame 3: re-renders child, re-stages placeholder cleanly, returns to 0.0% idle CPU.
        RenderHostFrame(emptyHost, arena, 160f, 160f, 1f);
        _ = headless.RenderFrame(ctx, arena);
        emptyHost.ImageSlots.SyncFromLayout(arena, emptyHost, emptyHost.CurrentFrame);
        Assert.Equal(2, emptyParent.Child.RenderCount);
        ImageHandle emptyRestagedHandle = FindNodeExtByKey(arena.ActiveNodes, arena.ActiveNodeExtIndices, arena.ActiveNodeExts, 99u).ImagePlaceholderHandle;
        Assert.True(emptyRestagedHandle.IsValid);
        Assert.NotEqual(emptyFirstHandle, emptyRestagedHandle);
        Assert.Equal(0, emptyImages.DrainEvictionsOnUiThread(emptyHost));
        Assert.False(emptyHost.HasDirtyComponents);

        // 3. Gapless="true" + Placeholder="bg-..." + TransitionMs="180" must NOT pop placeholderBackground at t = 0,
        //    and transitioning non-empty Src -> empty Src mid-crossfade cancels crossfade immediately.
        byte[] redPng = CreateSolidPng(64, 64, 235, 30, 30, 255);
        byte[] bluePng = CreateSolidPng(64, 64, 30, 80, 240, 255);
        var gateRed = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateBlue = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gaplessFetcher = new GatedFetcher(u => u.EndsWith("/r.png", StringComparison.Ordinal) ? gateRed.Task : gateBlue.Task);

        using var ctxGap = new RaviaGpuContext();
        using var gapImages = new ImageCacheManager(ctxGap, remoteFetcherFactory: () => gaplessFetcher);
        var gapHost = new ComponentHost();
        gapHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: gapImages);
        var gapComp = new SingleImageTestComponent
        {
            Source = ImageSource.FromUri("https://test.ravia/r.png"),
            ThumbHash = LandscapeThumbHash,
            PlaceholderBg = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Gapless = true,
            TransitionMs = 180,
        };
        _ = gapHost.MountRoot(gapComp);

        // Load and settle r.png.
        RenderHostFrame(gapHost, arena, 160f, 160f, 1f);
        gateRed.SetResult(redPng);
        await WaitForCompletionsAsync(gapImages);
        _ = gapImages.DrainCompletionsOnUiThread(gapHost, dispatchStatusEvents: true);
        for (int s = 0; s < 14; s++)
        {
            gapHost.Animations.Step(0.020f, gapHost);
            RenderHostFrame(gapHost, arena, 160f, 160f, 1f);
        }

        Assert.Equal(0, gapHost.Animations.ActiveCount);
        Assert.False(arena.ActiveNodes[1].Style.Background.IsVisible);

        // Swap to b.png while Gapless=true + PlaceholderBg visible + TransitionMs=180.
        gapComp.Source = ImageSource.FromUri("https://test.ravia/b.png");
        gapComp.MarkDirty();
        RenderHostFrame(gapHost, arena, 160f, 160f, 1f);
        Assert.False(arena.ActiveNodes[1].Style.Background.IsVisible); // Gapless holds r.png without placeholderBackground.

        gateBlue.SetResult(bluePng);
        await WaitForCompletionsAsync(gapImages);
        _ = gapImages.DrainCompletionsOnUiThread(gapHost, dispatchStatusEvents: true);

        // Frame at t = 0 of Gapless cross-fade: MUST NOT pop placeholderBackground in!
        RenderHostFrame(gapHost, arena, 160f, 160f, 1f);
        Assert.Equal(1, gapHost.Animations.ActiveCount);
        NodeExt gapExt = arena.ActiveNodeExts[0];
        Assert.True(gapExt.HasImageCrossfade);
        Assert.True(gapExt.ImagePlaceholderHandle.IsValid);
        Assert.False(gapExt.ImageIsSyntheticPlaceholder);
        Assert.False(arena.ActiveNodes[1].Style.Background.IsVisible);

        // Mid-fade still keeps Background transparent (no placeholderBackground bleed).
        gapHost.Animations.Step(0.032f, gapHost);
        RenderHostFrame(gapHost, arena, 160f, 160f, 1f);
        Assert.False(arena.ActiveNodes[1].Style.Background.IsVisible);

        // Transitioning non-empty Src -> empty Src mid-crossfade cancels crossfade and shows synthetic ThumbHash.
        gapComp.Source = ImageSource.None;
        gapComp.MarkDirty();
        RenderHostFrame(gapHost, arena, 160f, 160f, 1f);
        Assert.Equal(0, gapHost.Animations.ActiveCount);
        Assert.False(arena.ActiveNodes[1].ImageHandle.IsValid);
        NodeExt emptyFallbackExt = FindNodeExtByKey(arena.ActiveNodes, arena.ActiveNodeExtIndices, arena.ActiveNodeExts, gapComp.StableKey);
        Assert.True(emptyFallbackExt.ImagePlaceholderHandle.IsValid);
        Assert.True(emptyFallbackExt.ImageIsSyntheticPlaceholder);
        Assert.False(emptyFallbackExt.HasImageCrossfade);
    }

    private static void RenderHostFrame(ComponentHost host, FrameArena arena, float width, float height, float dpi = 1f)
    {
        host.BeginRenderFrame();
        InteractionSnapshot interaction = default;
        FrameBuilder fb = arena.BeginFrame(width, height, dpi, in interaction, host);
        host.RenderRoot(ref fb, host.RootId);
        host.PruneUnvisitedChildren();
    }

    private static async Task WaitForCompletionsAsync(ImageCacheManager images)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && !images.HasPendingCompletions && images.PendingDecodeCount > 0)
        {
            await Task.Delay(5);
        }

        while (DateTime.UtcNow < deadline && !images.HasPendingCompletions)
        {
            await Task.Delay(5);
        }

        Assert.True(images.HasPendingCompletions, "Timed out waiting for async image decode completion.");
    }

    private static (byte R, byte G, byte B) SampleRgb(byte[] rgba, int width, int x, int y)
    {
        int off = ((y * width) + x) * 4;
        return (rgba[off], rgba[off + 1], rgba[off + 2]);
    }

    private static bool TryFindNodeExtByKey(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<ushort> extIndices,
        ReadOnlySpan<NodeExt> exts,
        uint stableKey,
        out NodeExt ext)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                ushort idx = extIndices[i];
                if (idx == 0)
                {
                    ext = default;
                    return false;
                }

                ext = exts[idx - 1];
                return true;
            }
        }

        throw new InvalidOperationException($"Node with stableKey {stableKey} not found.");
    }

    private static NodeExt FindNodeExtByKey(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<ushort> extIndices,
        ReadOnlySpan<NodeExt> exts,
        uint stableKey)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                ushort idx = extIndices[i];
                Assert.NotEqual((ushort)0, idx);
                return exts[idx - 1];
            }
        }

        throw new InvalidOperationException($"Node with stableKey {stableKey} not found.");
    }

    private static unsafe void WriteNodeExt(FrameArena arena, uint nodeIndex, NodeExt ext)
    {
        FramePacket pkt = arena.BuildPacket();
        ushort existing = pkt.NodeExtIndices[nodeIndex];
        if (existing != 0)
        {
            pkt.NodeExts[existing - 1] = ext;
        }
        else
        {
            uint nextIdx = arena.NodeExtCount;
            pkt.NodeExts[nextIdx] = ext;
            pkt.NodeExtIndices[nodeIndex] = (ushort)(nextIdx + 1);
            arena.SyncNodeExtCounts(nextIdx + 1, arena.RichTextSpanCount);
        }
    }

    private static string BuildUniqueValidThumbHash(int seed)
    {
        byte[] raw = Convert.FromBase64String(LandscapeThumbHash);
        // Vary lDc (bits 0..5), pDc (bits 6..11), qDc (bits 12..17) safely without changing header16 dimensions/length!
        uint lDc = (uint)(seed % 64);
        uint pDc = (uint)((seed / 64) % 64);
        uint qDc = (uint)((seed / 4096) % 64);
        uint h24 = (uint)(raw[0] | (raw[1] << 8) | (raw[2] << 16));
        h24 = (h24 & 0xFFFC_0000u) | lDc | (pDc << 6) | (qDc << 12);
        raw[0] = (byte)(h24 & 0xFF);
        raw[1] = (byte)((h24 >> 8) & 0xFF);
        raw[2] = (byte)((h24 >> 16) & 0xFF);
        return Convert.ToBase64String(raw);
    }

    private static byte[] CreateSolidPng(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = a;
        }

        using var ms = new MemoryStream(width * height + 128);
        ms.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WritePngChunk(ms, "IHDR"u8, ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            int stride = width * 4;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WritePngChunk(ms, "IDAT"u8, idatMs.GetBuffer().AsSpan(0, (int)idatMs.Length));
        WritePngChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        output.Write(len);
        output.Write(type);
        output.Write(data);

        uint crc = 0xFFFF_FFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc ^ 0xFFFF_FFFFu);
        output.Write(len);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : crc >> 1;
            }
        }

        return crc;
    }

    private sealed class GatedFetcher(Func<string, Task<byte[]?>> resolver) : IImageFetcher
    {
        public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
        {
            if (source.Kind != ImageSourceKind.Uri || string.IsNullOrEmpty(source.Location))
            {
                return null;
            }

            byte[]? bytes = await resolver(source.Location).ConfigureAwait(false);
            if (bytes is null || bytes.Length == 0 || bytes.Length > maxBytes)
            {
                return null;
            }

            var buf = new UnmanagedByteBuffer(bytes.Length);
            if (!buf.TryAppend(bytes, maxBytes))
            {
                buf.Dispose();
                return null;
            }

            return buf;
        }
    }

    private sealed class SingleImageTestComponent : RaviaComponent
    {
        public ImageSource Source { get; set; }
        public string? ThumbHash { get; set; }
        public string? BlurHash { get; set; }
        public ColorToken PlaceholderBg { get; set; } = ColorToken.Transparent;
        public int TransitionMs { get; set; }
        public bool Gapless { get; set; }
        public bool BindOnLoad { get; set; }
        public bool UsePercentWidth { get; set; }
        public float WidthPx { get; set; } = 200f;
        public float HeightPx { get; set; } = 200f;
        public uint StableKey { get; set; } = 50u;
        public bool MountImage { get; set; } = true;
        public int OnLoadCount { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromRgba(0, 0, 0, 255),
            };
            b.OpenCol(in root, selfId.Value, 1u);
            if (MountImage)
            {
                Style img = Style.Default with
                {
                    Width = UsePercentWidth ? Dimension.Percent(100f) : Dimension.Px(WidthPx),
                    Height = Dimension.Px(HeightPx),
                };
                ImageSource src = Source;
                _ = b.Image(
                    in img,
                    in src,
                    fitOverride: ImageFit.Cover,
                    placeholderBackground: PlaceholderBg,
                    componentId: selfId.Value,
                    stableKey: StableKey,
                    eventSlotId: BindOnLoad ? (ushort)1 : ElementNode.NoEventSlot,
                    gapless: Gapless,
                    thumbHash: ThumbHash,
                    blurHash: BlurHash,
                    transitionMs: TransitionMs);
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.ImageLoad)
            {
                OnLoadCount++;
            }
        }
    }

    private sealed class AspectAndDiagnosticsComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
            b.OpenCol(in root, selfId.Value, 1u);
            ImageSource pending = ImageSource.FromUri("https://test.ravia/pending.png");

            Style autoNone = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Auto };
            _ = b.Image(in autoNone, in pending, componentId: selfId.Value, stableKey: 10u, thumbHash: LandscapeThumbHash);

            Style autoSquare = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Auto,
                AspectRatio = AspectRatioPreset.Square,
            };
            _ = b.Image(in autoSquare, in pending, componentId: selfId.Value, stableKey: 11u, thumbHash: LandscapeThumbHash);

            Style autoCustom = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Auto };
            uint customNode = b.Image(in autoCustom, in pending, componentId: selfId.Value, stableKey: 12u, thumbHash: LandscapeThumbHash);
            b.AttachNodeVisuals(customNode, 21f / 9f, hasCustomAspectRatio: true, GradientSpec.None, hasGradient: false);

            Style autoDiagCleared = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Auto };
            _ = b.Image(in autoDiagCleared, in pending, componentId: selfId.Value, stableKey: 13u, thumbHash: LandscapeThumbHash);

            b.CloseCol();
        }
    }

    [Fact]
    public async Task PercentWidthImage_WarmCacheRemount_PresentsFullPixelsOnFirstFrame_NoFlicker_ZeroGc()
    {
        byte[] greenPng = CreateSolidPng(128, 128, 25, 215, 70, 255);
        var warmGate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coldGate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetcher = new GatedFetcher(uri => uri switch
        {
            "https://test.ravia/percent-warm.png" => warmGate.Task,
            "https://test.ravia/percent-cold.png" => coldGate.Task,
            _ => Task.FromResult<byte[]?>(null),
        });

        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(200, 140);
        using var images = new ImageCacheManager(ctx, remoteFetcherFactory: () => fetcher);
        var comp = new SingleImageTestComponent
        {
            Source = ImageSource.FromUri("https://test.ravia/percent-warm.png"),
            ThumbHash = LandscapeThumbHash,
            PlaceholderBg = ColorToken.FromRgba(200, 30, 30, 255),
            TransitionMs = 180,
            UsePercentWidth = true,
            HeightPx = 140f,
            StableKey = 101u,
            BindOnLoad = true,
        };
        var scene = new ComponentScene<SingleImageTestComponent>(comp);
        scene.AttachPlatformServices(textMetrics: null, clipboard: null, images: images);

        using var arena = new FrameArena();
        var renderer = new HeadlessInspectingFrameRenderer(ctx, headless);
        var loop = new FrameLoopController(
            scene,
            arena,
            renderer,
            new ViewportMetrics(200f, 140f, 1f, 200u, 140u));

        // 1. Initial cold mount: presents ThumbHash placeholder while async fetch is in flight.
        _ = loop.StepIfDirty();
        Assert.Equal(1, loop.FullRenderCount);
        Assert.False(renderer.LastImageHandle.IsValid);
        Assert.True(renderer.LastImageHasPlaceholderExt);
        Assert.Equal(0, scene.Host.Animations.ActiveCount);

        // 2. Complete async load -> cross-fade runs and finishes, populating the warm cache.
        warmGate.SetResult(greenPng);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(scene.Host, dispatchStatusEvents: true);
        _ = loop.StepIfDirty();
        Assert.Equal(1, scene.Host.Animations.ActiveCount);

        for (int i = 0; i < 5; i++)
        {
            _ = loop.TickAnimations(0.05f);
            _ = loop.StepIfDirty();
        }
        Assert.Equal(0, scene.Host.Animations.ActiveCount);
        Assert.True(renderer.LastImageHandle.IsValid);
        ImageHandle warmHandle = renderer.LastImageHandle;
        Assert.False(renderer.LastImageHasPlaceholderExt);
        Assert.Equal(1, comp.OnLoadCount);

        // 3. Remount with a brand-new @key (identical to clicking "Warm Cache Remount (0 ms No-Flicker)")
        //    after the initial frame has already been rendered!
        int rendersBeforeRemount = loop.FullRenderCount;
        comp.StableKey = 202u;
        comp.MarkDirty();

        FrameStepResult remountStep = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, remountStep.Kind);
        Assert.Equal(rendersBeforeRemount + 1, loop.FullRenderCount);
        Assert.False(loop.IsDirty);
        Assert.Equal(warmHandle, renderer.LastImageHandle);
        Assert.False(renderer.LastImageHasPlaceholderExt);
        Assert.False(renderer.LastImageHasCrossfadeExt);
        Assert.Equal(0, scene.Host.Animations.ActiveCount);
        Assert.Equal(2, comp.OnLoadCount);
        (byte r, byte g, byte b) = SampleRgb(renderer.LastPixels, 200, 100, 70);
        Assert.True(r < 60 && g > 190 && b < 100, $"Expected full warm green pixels on first frame, got ({r},{g},{b})");

        // 4. Steady-state warm remount (reusing existing key/cache without first-time slot array growth) -> 0 B GC.
        comp.StableKey = 203u;
        comp.MarkDirty();
        _ = loop.StepIfDirty();
        Assert.Equal(warmHandle, renderer.LastImageHandle);
        Assert.False(renderer.LastImageHasPlaceholderExt);

        comp.StableKey = 204u;
        comp.MarkDirty();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = loop.StepIfDirty();
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, allocDelta);
        Assert.Equal(warmHandle, renderer.LastImageHandle);
        Assert.False(renderer.LastImageHasPlaceholderExt);
        Assert.Equal(0, scene.Host.Animations.ActiveCount);
        Assert.False(loop.IsDirty);

        // 5. Post-initial-frame COLD percent-width mount still presents ThumbHash placeholder cleanly
        //    on the first frame (without extra GPU present or loop) and cross-fades once loaded.
        int rendersBeforeCold = loop.FullRenderCount;
        comp.Source = ImageSource.FromUri("https://test.ravia/percent-cold.png");
        comp.StableKey = 303u;
        comp.MarkDirty();
        _ = loop.StepIfDirty();
        Assert.Equal(rendersBeforeCold + 1, loop.FullRenderCount);
        Assert.False(loop.IsDirty);
        Assert.False(renderer.LastImageHandle.IsValid);
        Assert.True(renderer.LastImageHasPlaceholderExt);
        Assert.Equal(0, scene.Host.Animations.ActiveCount);

        coldGate.SetResult(greenPng);
        await WaitForCompletionsAsync(images);
        _ = images.DrainCompletionsOnUiThread(scene.Host, dispatchStatusEvents: true);
        _ = loop.StepIfDirty();
        Assert.Equal(1, scene.Host.Animations.ActiveCount);
        Assert.True(renderer.LastImageHandle.IsValid);
        Assert.True(renderer.LastImageHasCrossfadeExt);
    }

    private sealed class HeadlessInspectingFrameRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _ctx;
        private readonly RaviaHeadlessRenderer _headless;
        public readonly byte[] LastPixels;

        public ImageHandle LastImageHandle { get; private set; }
        public bool LastImageHasPlaceholderExt { get; private set; }
        public bool LastImageHasCrossfadeExt { get; private set; }

        public HeadlessInspectingFrameRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless)
        {
            _ctx = ctx;
            _headless = headless;
            LastPixels = new byte[headless.RequiredBufferLength];
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) => _ = palette;

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _ctx.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RaviaRenderStats stats = _headless.RenderFrame(_ctx, arena, LastPixels);
            LastImageHandle = ImageHandle.None;
            LastImageHasPlaceholderExt = false;
            LastImageHasCrossfadeExt = false;

            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Kind == ElementKind.Image)
                {
                    LastImageHandle = nodes[i].ImageHandle;
                    if (arena.TryGetNodeExt((uint)i, out NodeExt ext))
                    {
                        LastImageHasPlaceholderExt = ext.ImagePlaceholderHandle.IsValid;
                        LastImageHasCrossfadeExt = ext.HasImageCrossfade;
                    }

                    break;
                }
            }

            return stats;
        }

        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class MemoizedPlaceholderChild : RaviaComponent
    {
        public ImageSource Source { get; set; } = ImageSource.FromUri("https://test.ravia/memo-pending.png");
        public string ThumbHash { get; set; } = LandscapeThumbHash;
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style st = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(120f) };
            ImageSource src = Source;
            _ = b.Image(in st, in src, componentId: selfId.Value, stableKey: 99u, thumbHash: ThumbHash);
        }
    }

    private sealed class MemoizedPlaceholderParent : RaviaComponent
    {
        private int _tick;
        public MemoizedPlaceholderChild Child { get; } = new();
        public string[]? DirtySiblingHashes { get; set; }
        public bool RenderDirtySiblingsBeforeChild { get; set; }

        public void BumpParentOnly()
        {
            _tick++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(160f) };
            b.OpenCol(in root, selfId.Value, 1u);

            if (RenderDirtySiblingsBeforeChild && DirtySiblingHashes is not null)
            {
                RenderDirtySiblings(ref b, selfId);
            }

            if (!b.TryGetChild(selfId, 200u, 1u, out MemoizedPlaceholderChild? child, out ComponentId childId))
            {
                child = Child;
                childId = b.MountChild(selfId, 200u, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);

            if (!RenderDirtySiblingsBeforeChild && DirtySiblingHashes is not null)
            {
                RenderDirtySiblings(ref b, selfId);
            }

            b.CloseCol();
            _ = _tick;
        }

        private void RenderDirtySiblings(ref FrameBuilder b, ComponentId selfId)
        {
            Style sibStyle = Style.Default with { Width = Dimension.Px(16f), Height = Dimension.Px(16f) };
            ImageSource empty = ImageSource.None;
            for (int i = 0; i < DirtySiblingHashes!.Length; i++)
            {
                _ = b.Image(
                    in sibStyle,
                    in empty,
                    componentId: selfId.Value,
                    stableKey: (uint)(1000 + i),
                    thumbHash: DirtySiblingHashes[i]);
            }
        }
    }
}
