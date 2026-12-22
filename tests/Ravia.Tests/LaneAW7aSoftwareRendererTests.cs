using Ravia.Gpu;
using Ravia.Samples.M14.A;
using Ravia.Samples.M14.Shared;
using Ravia.Samples.M2a2;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Blocking Must-Fail verification suite for Lane A Wave 7A (<c>A7a</c> / <c>M14a.1</c>):
/// headless <c>tiny-skia</c> CPU software renderer prototype.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW7aSoftwareRendererTests
{
    private sealed class OpaqueBackdropWrapper<TChild> : RaviaComponent
        where TChild : RaviaComponent, new()
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style bg = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in bg, selfId.Value, 1u);
            bool mounted = b.TryGetChild(selfId, 1u, 1u, out TChild? child, out ComponentId childId);
            if (!mounted || child is null)
            {
                child = new TChild();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            b.RenderChild(child, childId, !mounted);
            b.CloseCol();
        }
    }

    private sealed class DegradedM13FxScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(160f),
                Direction = FlexDirection.Row,
                Padding = Edges.All(12f),
                GapColumn = 12f,
                Background = ColorToken.FromHexRgba(0x111827FFu),
            };
            uint rootNode = b.OpenRow(in root, selfId.Value, 1u);

            LightSceneDesc lightScene = LightSceneDesc.Default with
            {
                AmbientIntensity = 0.2f,
                Flags = LightSceneFlags.EnableShadows | LightSceneFlags.ClipToSceneBounds,
            };
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(80f, 60f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 48f, radius: 200f),
            ];
            b.AttachLightScene(rootNode, in lightScene, lights);

            // LiquidGlass + BackdropBlur card with translucent base fill -> degrades to opaque fallback.
            Style glassStyle = Style.Default with
            {
                Width = Dimension.Px(136f),
                Height = Dimension.Px(136f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.FromHexRgba(0x33415530u),
            };
            uint glassNode = b.OpenBox(in glassStyle, selfId.Value, 2u);
            StyleOverride blurOverride = StyleOverride.Empty.WithBackdropBlur(12f);
            b.ApplyStyleOverrideEffects(glassNode, in blurOverride);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 10f, refractionStrength: 0.3f);
            b.AttachFxDescriptor(glassNode, in glass);
            b.CloseBox();

            // ProceduralFx / MeshGradient fill card with transparent base -> degrades to fallback color.
            Style meshStyle = Style.Default with
            {
                Width = Dimension.Px(136f),
                Height = Dimension.Px(136f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.Transparent,
            };
            uint meshNode = b.OpenBox(in meshStyle, selfId.Value, 3u);
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x1D4ED8FFu),
                ColorToken.FromHexRgba(0x7C3AEDFFu),
                ColorToken.FromHexRgba(0x0E7490FFu),
                ColorToken.FromHexRgba(0x0F172AFFu));
            b.AttachFxDescriptor(meshNode, in mesh);
            b.CloseBox();

            b.CloseRow();
        }
    }

    // Must-Fail #1: Native software lifecycle, stride, alpha formats, unpremul math & bounds.
    [Fact]
    public unsafe void LaneAW7a_NativeSoftwareLifecycle_StrideAlphaFormatsAndBounds()
    {
        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        Assert.True(caps.IsSoftwareCompiled);
        Assert.Equal(128u, caps.MaxCpuBufferMiB);
        Assert.Equal(48u, caps.DefaultCpuImageCacheMiB);

        var invalidOpts = new RaviaSoftwareRendererOptions { Width = 0, Height = 64 };
        Assert.Equal(RaviaStatus.InvalidArgument, RaviaSoftwareRenderer.TryCreate(in invalidOpts, out RaviaSoftwareRenderer? badSw));
        Assert.Null(badSw);

        var overBudgetOpts = new RaviaSoftwareRendererOptions { Width = 16_384, Height = 16_384 };
        Assert.Equal(RaviaStatus.BudgetExceeded, RaviaSoftwareRenderer.TryCreate(in overBudgetOpts, out RaviaSoftwareRenderer? bigSw));
        Assert.Null(bigSw);

        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        ThemePalette dark = ThemePalettes.Dark;

        RaviaCpuPixelFormat[] formats =
        [
            RaviaCpuPixelFormat.Rgba8Premul,
            RaviaCpuPixelFormat.Bgra8Premul,
            RaviaCpuPixelFormat.Rgba8Straight,
        ];

        foreach (RaviaCpuPixelFormat fmt in formats)
        {
            var opts = new RaviaSoftwareRendererOptions
            {
                Width = 64,
                Height = 48,
                PreferredFormat = fmt,
                Flags = 0,
                MaxImageCacheBytes = 0,
            };

            Assert.Equal(RaviaStatus.Ok, RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? created));
            Assert.NotNull(created);
            using RaviaSoftwareRenderer renderer = created;

            Assert.Equal(64u, renderer.PhysicalWidth);
            Assert.Equal(48u, renderer.PhysicalHeight);
            Assert.Equal(64 * 48 * 4, renderer.RequiredRgba8ByteLength);
            Assert.Equal(fmt, renderer.NativePixelFormat);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, renderer.RendererInfo.ActiveBackend);
            Assert.False(renderer.RendererInfo.WgpuInitialized);

            // Before Frame 1 -> CacheInvalidated (with dimensions still reported).
            Assert.Equal(RaviaStatus.CacheInvalidated, renderer.AcquireFrameLease(out RaviaCpuPixelLease preLease));
            Assert.False(preLease.IsValid);
            Assert.Equal(RaviaStatus.CacheInvalidated, renderer.CopyRgba8Straight(Span<byte>.Empty, out uint qw, out uint qh));
            Assert.Equal((64u, 48u), (qw, qh));

            // Empty packet succeeds cleanly with 0 draw calls.
            _ = arena.BeginFrame(64f, 48f, 1f);
            Assert.Equal(RaviaStatus.Ok, renderer.RenderFrame(context, arena, in dark, out RaviaRenderStats emptyStats));
            Assert.Equal(0u, emptyStats.DrawCalls);

            // Render translucent box (R=200, G=100, B=50, A=128) to validate premul/BGRA/straight conversions.
            FrameBuilder b = arena.BeginFrame(64f, 48f, 1f);
            Style translucent = Style.Default with
            {
                Width = Dimension.Px(64f),
                Height = Dimension.Px(48f),
                Background = ColorToken.FromHexRgba(0xC8643280u),
            };
            _ = b.OpenBox(in translucent, 1u, 1u);
            b.CloseBox();
            Assert.Equal(RaviaStatus.Ok, renderer.RenderFrame(context, arena, in dark, out RaviaRenderStats boxStats));
            Assert.True(boxStats.DrawCalls >= 1u);

            Assert.Equal(RaviaStatus.Ok, renderer.AcquireFrameLease(out RaviaCpuPixelLease lease));
            using (lease)
            {
                RaviaCpuPixelBufferView view = lease.View;
                Assert.True(view.IsValid);
                Assert.Equal(64u, view.Width);
                Assert.Equal(48u, view.Height);
                Assert.Equal(64u * 4u, view.StrideBytes);
                Assert.Equal((nuint)(64 * 48 * 4), view.ByteLength);
                Assert.Equal(fmt, view.PixelFormat);
                Assert.Equal(RaviaCpuColorSpace.Srgb, view.ColorSpace);
                Assert.Equal(2u, view.Generation);

                ReadOnlySpan<byte> bytes = new((void*)view.DataPtr, (int)view.ByteLength);
                if (fmt == RaviaCpuPixelFormat.Rgba8Premul)
                {
                    Assert.InRange(bytes[0], 99, 101);
                    Assert.InRange(bytes[1], 49, 51);
                    Assert.InRange(bytes[2], 24, 26);
                    Assert.Equal(128, bytes[3]);
                }
                else if (fmt == RaviaCpuPixelFormat.Bgra8Premul)
                {
                    Assert.InRange(bytes[0], 24, 26);
                    Assert.InRange(bytes[1], 49, 51);
                    Assert.InRange(bytes[2], 99, 101);
                    Assert.Equal(128, bytes[3]);
                }
                else
                {
                    Assert.InRange(bytes[0], 198, 202);
                    Assert.InRange(bytes[1], 98, 102);
                    Assert.InRange(bytes[2], 48, 52);
                    Assert.Equal(128, bytes[3]);
                }
            }

            // CopyRgba8Straight dimension query, undersized OutOfMemory, and straight output.
            Assert.Equal(RaviaStatus.Ok, renderer.CopyRgba8Straight(Span<byte>.Empty, out qw, out qh));
            Assert.Equal((64u, 48u), (qw, qh));
            Assert.Equal(RaviaStatus.OutOfMemory, renderer.CopyRgba8Straight(new byte[16], out _, out _));

            byte[] straight = new byte[renderer.RequiredRgba8ByteLength];
            Assert.Equal(RaviaStatus.Ok, renderer.CopyRgba8Straight(straight, out _, out _));
            Assert.InRange(straight[0], 198, 202);
            Assert.InRange(straight[1], 98, 102);
            Assert.InRange(straight[2], 48, 52);
            Assert.Equal(128, straight[3]);

            // Resize invalidation & RequiredRgba8ByteLength update.
            Assert.Equal(RaviaStatus.InvalidArgument, renderer.Resize(0, 48));
            Assert.Equal(RaviaStatus.BudgetExceeded, renderer.Resize(16_384, 16_384));
            Assert.Equal(RaviaStatus.Ok, renderer.Resize(80, 40));
            Assert.Equal(80 * 40 * 4, renderer.RequiredRgba8ByteLength);
            Assert.Equal(RaviaStatus.CacheInvalidated, renderer.AcquireFrameLease(out _));
        }
    }

    // Must-Fail #2: Scoped lease conflict guards & deferred Dispose() without throw or UAF.
    [Fact]
    public unsafe void LaneAW7a_ScopedLease_ConflictGuardsAndDeferredDispose()
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        var opts = new RaviaSoftwareRendererOptions
        {
            Width = 64,
            Height = 64,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
        };

        var renderer = new RaviaSoftwareRenderer(in opts);
        ThemePalette dark = ThemePalettes.Dark;

        FrameBuilder b = arena.BeginFrame(64f, 64f, 1f);
        Style boxStyle = Style.Default with
        {
            Width = Dimension.Px(64f),
            Height = Dimension.Px(64f),
            Background = ColorToken.FromHexRgba(0x1D4ED8FFu),
        };
        _ = b.OpenBox(in boxStyle, 1u, 1u);
        b.CloseBox();

        Assert.Equal(RaviaStatus.Ok, renderer.RenderFrame(context, arena, in dark, out _));
        Assert.Equal(RaviaStatus.Ok, renderer.AcquireFrameLease(out RaviaCpuPixelLease lease));
        Assert.True(lease.IsValid);
        uint gen1 = lease.View.Generation;
        Assert.Equal(1u, gen1);

        // Overlapping operations while leased fail cleanly with RenderFailed.
        Assert.Equal(RaviaStatus.RenderFailed, renderer.AcquireFrameLease(out _));
        Assert.Equal(RaviaStatus.RenderFailed, renderer.RenderFrame(context, arena, out _));
        Assert.Equal(RaviaStatus.RenderFailed, renderer.Resize(32, 32));

        // Release -> resize -> re-render increments generation monotonically.
        lease.Dispose();
        lease.Dispose(); // idempotent
        Assert.Equal(RaviaStatus.Ok, renderer.Resize(32, 32));
        Assert.Equal(RaviaStatus.Ok, renderer.RenderFrame(context, arena, in dark, out _));
        Assert.Equal(RaviaStatus.Ok, renderer.AcquireFrameLease(out RaviaCpuPixelLease lease2));
        Assert.True(lease2.View.Generation > gen1);

        // Dispose while leased defers native teardown until lease2.Dispose() (0 throw, 0 UAF).
        renderer.Dispose();
        Assert.Equal(RaviaStatus.InvalidHandle, renderer.Resize(16, 16));
        ReadOnlySpan<byte> stillReadable = new((void*)lease2.View.DataPtr, (int)lease2.View.ByteLength);
        Assert.Equal(0xFF, stillReadable[3]);
        lease2.Dispose();
        renderer.Dispose(); // idempotent
    }

    // Must-Fail #3: CPU-only M14SharedFormScene capture via RaviaTestHost with zero wgpu init.
    [Fact]
    public async Task LaneAW7a_SharedFormScene_CpuOnlyCapture_ZeroWgpu()
    {
        using RaviaTestHost host = RaviaTestHost.Create(new M14SharedFormScene(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            DpiScale = 1f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });

        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, host.RendererInfo.ActiveBackend);
        Assert.False(host.RendererInfo.WgpuInitialized);
        Assert.Equal(RenderCapabilities.None, host.ActiveCapabilities);

        RgbaImage initial = await host.CaptureScreenshotAsync();
        Assert.Equal(960, initial.Width);
        Assert.Equal(620, initial.Height);
        Assert.True(CountNonTransparentPixels(initial.Pixels) > 50_000);
        Assert.False(host.RendererInfo.WgpuInitialized);

        // Focus m14-note-input, enter text, and verify rendered pixels visibly change.
        await host.EnterTextAsync(UiTarget.ByKey("m14-note-input"), " + CPU typed", clearExisting: false);
        RgbaImage afterTyping = await host.CaptureScreenshotAsync();
        Assert.True(CountDifferentPixels(initial.Pixels, afterTyping.Pixels, threshold: 4) > 50);

        // Submit form and verify status + rendered pixels update.
        await host.TapAsync(UiTarget.ByKey("m14-submit-btn"));
        Assert.Equal("Submitted", (await host.FindByKeyAsync("m14-shared-status"))?.Text);
        RgbaImage afterSubmit = await host.CaptureScreenshotAsync();
        Assert.True(CountDifferentPixels(afterTyping.Pixels, afterSubmit.Pixels, threshold: 4) > 20);

        await host.WaitForSettledAsync();
        host.AssertIdleZeroRenders();
        Assert.False(host.RendererInfo.WgpuInitialized);
    }

    // Must-Fail #4: GPU vs CPU pixel parity on M14SharedFormScene (1x & 2x) + primitives + transparent premul.
    [Fact]
    public unsafe void LaneAW7a_GpuVsCpuParity_SharedFormAndPrimitives_WithinSw3Tolerance()
    {
        // A. Shared form wrapped in opaque bg-app backdrop at 1x (960x620) and 2x (960x620 physical @ 480x310 logical).
        AssertOffscreenGpuCpuParity<OpaqueBackdropWrapper<M14SharedFormScene>>(960u, 620u, 1f);
        AssertOffscreenGpuCpuParity<OpaqueBackdropWrapper<M14SharedFormScene>>(960u, 620u, 2f);

        // B. Direct primitive parity (rounded boxes, uniform & fractional-DPI asymmetric borders, gradients, shaped text)
        //    + 0 layout-box drift + transparent-background Rgba8Premul parity.
        const uint w = 320;
        const uint h = 200;
        const float dpi = 1.25f;
        ThemePalette dark = ThemePalettes.Dark;

        using var gpuCtx = new RaviaGpuContext();
        using var cpuCtx = new RaviaGpuContext();
        using var gpuArena = new FrameArena();
        using var cpuArena = new FrameArena();
        gpuArena.SetRenderCapabilities(RenderCapabilities.None);
        cpuArena.SetRenderCapabilities(RenderCapabilities.None);

        BuildPrimitiveParityScene(gpuArena, w / dpi, h / dpi, dpi, opaqueBackdrop: true);
        BuildPrimitiveParityScene(cpuArena, w / dpi, h / dpi, dpi, opaqueBackdrop: true);

        using var headless = new RaviaHeadlessRenderer(w, h);
        var swOpts = new RaviaSoftwareRendererOptions { Width = w, Height = h, PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul };
        using var software = new RaviaSoftwareRenderer(in swOpts);

        byte[] gpuPixels = new byte[headless.RequiredBufferLength];
        byte[] cpuPixels = new byte[software.RequiredRgba8ByteLength];
        _ = headless.RenderFrame(gpuCtx, gpuArena, in dark, gpuPixels);
        Assert.Equal(RaviaStatus.Ok, software.RenderFrame(cpuCtx, cpuArena, in dark, out _));
        Assert.Equal(RaviaStatus.Ok, software.CopyRgba8Straight(cpuPixels, out _, out _));

        // 0 layout-box drift between GPU and CPU layout passes.
        ReadOnlySpan<LayoutBox> gpuBoxes = gpuArena.ActiveLayoutBoxes;
        ReadOnlySpan<LayoutBox> cpuBoxes = cpuArena.ActiveLayoutBoxes;
        Assert.Equal(gpuBoxes.Length, cpuBoxes.Length);
        for (int i = 0; i < gpuBoxes.Length; i++)
        {
            Assert.Equal(gpuBoxes[i], cpuBoxes[i]);
        }

        AssertWithinSw3Tolerance(gpuPixels, cpuPixels, label: "Opaque primitive card @ 1.25x");
        // SW3 interior flat-fill <= 2/255 parity checks (backdrop, card interior, asymCard interior).
        AssertInteriorPatchWithinTolerance(gpuPixels, cpuPixels, w, h, centerX: 300, centerY: 180, halfSize: 2, maxChannelDelta: 2, label: "Primitive backdrop interior @ 1.25x");
        AssertInteriorPatchWithinTolerance(gpuPixels, cpuPixels, w, h, centerX: 230, centerY: 50, halfSize: 2, maxChannelDelta: 2, label: "Primitive card interior @ 1.25x");
        AssertInteriorPatchWithinTolerance(gpuPixels, cpuPixels, w, h, centerX: 140, centerY: 120, halfSize: 2, maxChannelDelta: 2, label: "Primitive asymCard interior @ 1.25x");

        // C. Transparent-background Rgba8Premul lease parity against raw RaviaHeadlessRenderer premul output.
        BuildPrimitiveParityScene(gpuArena, w / dpi, h / dpi, dpi, opaqueBackdrop: false);
        BuildPrimitiveParityScene(cpuArena, w / dpi, h / dpi, dpi, opaqueBackdrop: false);
        _ = headless.RenderFrame(gpuCtx, gpuArena, in dark, gpuPixels);
        Assert.Equal(RaviaStatus.Ok, software.RenderFrame(cpuCtx, cpuArena, in dark, out _));
        Assert.Equal(RaviaStatus.Ok, software.AcquireFrameLease(out RaviaCpuPixelLease premulLease));
        using (premulLease)
        {
            ReadOnlySpan<byte> cpuPremul = new((void*)premulLease.View.DataPtr, (int)premulLease.View.ByteLength);
            AssertWithinSw3Tolerance(gpuPixels, cpuPremul, label: "Transparent Rgba8Premul lease @ 1.25x");
        }
    }

    // Must-Fail #5: Bounded CPU image cache, LRU eviction, TrimImageCache, DetachContext & BC7 substitute.
    [Fact]
    public void LaneAW7a_ImageCache_BoundsLruTrimDetach_AndCompressedFallback()
    {
        var opts = new RaviaSoftwareRendererOptions
        {
            Width = 128,
            Height = 128,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            MaxImageCacheBytes = 0, // 0 -> 48 MiB default
        };
        using var software = new RaviaSoftwareRenderer(in opts);
        Assert.True(software.TryGetImageCacheStats(out RaviaImageCacheStats initStats));
        Assert.Equal(CpuPixelBufferBounds.DefaultImageCacheBytes, initStats.BudgetBytes);
        Assert.Equal(0UL, initStats.ResidentBytes);

        // Clamp budget to 1 MiB.
        Assert.Equal(RaviaStatus.Ok, software.SetImageCacheBudget(1024UL * 1024UL));
        Assert.True(software.TryGetImageCacheStats(out RaviaImageCacheStats budStats));
        Assert.Equal(1024UL * 1024UL, budStats.BudgetBytes);

        using var arena = new FrameArena();
        ThemePalette dark = ThemePalettes.Dark;

        using (var context = new RaviaGpuContext())
        {
            byte[] img1Pixels = new byte[512 * 512 * 4];
            img1Pixels.AsSpan().Fill(220);
            ImageHandle h1 = context.StageRawRgba8(img1Pixels, 512, 512);
            RenderSingleImageFrame(software, context, arena, in dark, h1);
            Assert.True(software.TryGetImageCacheStats(out RaviaImageCacheStats after1));
            Assert.Equal(512UL * 512UL * 4UL, after1.ResidentBytes);

            // Stage second 1 MiB image -> evicts unpinned h1 into context eviction queue.
            byte[] img2Pixels = new byte[512 * 512 * 4];
            img2Pixels.AsSpan().Fill(140);
            ImageHandle h2 = context.StageRawRgba8(img2Pixels, 512, 512);
            RenderSingleImageFrame(software, context, arena, in dark, h2);
            Span<ImageHandle> evicted = stackalloc ImageHandle[8];
            int evCount = context.DrainEvictedImages(evicted);
            Assert.True(evCount >= 1);
            Assert.True(software.TryGetImageCacheStats(out RaviaImageCacheStats after2));
            Assert.Equal(512UL * 512UL * 4UL, after2.ResidentBytes);

            // Stage BC7 compressed DDS -> renders visible substitute without record_failed!
            byte[] bc7Dds = ProceduralMediaFixtures.CreateDdsBc7(16, 16);
            Assert.True(context.TryDecodeCompressedOffThread(bc7Dds, out nint bc7Ptr, out _));
            Assert.True(context.TryStageCompressedOnUiThread(bc7Ptr, out ImageHandle bc7Handle));
            RenderSingleImageFrame(software, context, arena, in dark, bc7Handle);
            Span<ImageHandle> failed = stackalloc ImageHandle[4];
            Assert.Equal(0, context.DrainFailedImages(failed));
            byte[] rgba = new byte[software.RequiredRgba8ByteLength];
            Assert.Equal(RaviaStatus.Ok, software.CopyRgba8Straight(rgba, out _, out _));
            Assert.True(CountNonTransparentPixels(rgba) > 100);

            // TrimImageCache(aggressive: true) frees resident bytes.
            software.TrimImageCache(context, aggressive: true);
            Assert.True(software.TryGetImageCacheStats(out RaviaImageCacheStats trimmed));
            Assert.Equal(0UL, trimmed.ResidentBytes);

            // Re-stage h3, render, then dispose context -> ravia_software_detach_context frees bytes automatically.
            ImageHandle h3 = context.StageRawRgba8(img1Pixels, 512, 512);
            RenderSingleImageFrame(software, context, arena, in dark, h3);
            Assert.True(software.TryGetImageCacheStats(out RaviaImageCacheStats beforeDetach));
            Assert.Equal(512UL * 512UL * 4UL, beforeDetach.ResidentBytes);
        }

        Assert.True(software.TryGetImageCacheStats(out RaviaImageCacheStats afterDetach));
        Assert.Equal(0UL, afterDetach.ResidentBytes);
    }

    // Must-Fail #6: Unconditional M13 GPU-FX degradation even when FrameArena leaves ActiveCapabilities == AllGpu.
    [Fact]
    public async Task LaneAW7a_DegradedM13Fx_LegibleFallback_ZeroExtraFrames()
    {
        // Direct FrameArena with ActiveCapabilities == AllGpu (not manually cleared).
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        var opts = new RaviaSoftwareRendererOptions { Width = 320, Height = 160 };
        using var software = new RaviaSoftwareRenderer(in opts);

        var host = new ComponentHost();
        host.AttachPlatformServices(context, clipboard: null, images: null);
        ComponentId rootId = host.MountRoot(new DegradedM13FxScene());
        host.BeginRenderFrame();
        InteractionSnapshot interaction = default;
        FrameBuilder ui = arena.BeginFrame(320f, 160f, 1f, in interaction, host);
        host.RenderRoot(ref ui, rootId);
        ThemePalette dark = ThemePalettes.Dark;
        Assert.Equal(RaviaStatus.Ok, software.RenderFrame(context, arena, in dark, out RaviaRenderStats stats));
        Assert.True(stats.DrawCalls >= 3u);

        byte[] rgba = new byte[software.RequiredRgba8ByteLength];
        Assert.Equal(RaviaStatus.Ok, software.CopyRgba8Straight(rgba, out _, out _));
        // Glass card interior (~x=80, y=80) and MeshGradient card interior (~x=228, y=80) must both be opaque/legible.
        int glassOff = (80 * 320 + 80) * 4;
        int meshOff = (80 * 320 + 228) * 4;
        Assert.True(rgba[glassOff + 3] >= 240, $"Glass card alpha should degrade to opaque fallback, got {rgba[glassOff + 3]}");
        Assert.Equal(0x1D, rgba[meshOff]);
        Assert.Equal(0x4E, rgba[meshOff + 1]);
        Assert.Equal(0xD8, rgba[meshOff + 2]);
        Assert.Equal(0xFF, rgba[meshOff + 3]);

        // Also verify 0 idle frames in RaviaTestHost SoftwareOnly.
        using RaviaTestHost testHost = RaviaTestHost.Create(new DegradedM13FxScene(), new RaviaTestHostOptions
        {
            LogicalWidth = 320f,
            LogicalHeight = 160f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });
        Assert.False(testHost.RendererInfo.WgpuInitialized);
        _ = await testHost.CaptureScreenshotAsync();
        await testHost.WaitForSettledAsync();
        testHost.AssertIdleZeroRenders();
    }

    // Must-Fail #7: 0 B steady-state managed GC across software render, lease, copy & M14SharedFormScene loop.
    [Fact]
    public void LaneAW7a_ZeroGc_SteadyStateSoftwareRenderLeaseAndCopy()
    {
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        var opts = new RaviaSoftwareRendererOptions
        {
            Width = 320,
            Height = 200,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
        };
        using var software = new RaviaSoftwareRenderer(in opts);
        byte[] copyBuf = new byte[software.RequiredRgba8ByteLength];
        ThemePalette dark = ThemePalettes.Dark;

        using RaviaTestHost host = RaviaTestHost.Create(new M14SharedFormScene(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
            EnableGpuRendering = true,
        });

        // Warm up JIT, Taffy caches, glyph atlas, and present_buf.
        for (int i = 0; i < 4; i++)
        {
            _ = host.StepFrame();
            FrameBuilder warmB = arena.BeginFrame(320f, 200f, 1f);
            Style card = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderRadius = Corners.All(12f),
            };
            _ = warmB.OpenBox(in card, 1u, 1u);
            warmB.CloseBox();
            Assert.Equal(RaviaStatus.Ok, software.RenderFrame(context, arena, in dark, out _));
            Assert.Equal(RaviaStatus.Ok, software.AcquireFrameLease(out RaviaCpuPixelLease warmLease));
            warmLease.Dispose();
            Assert.Equal(RaviaStatus.Ok, software.CopyRgba8Straight(copyBuf, out _, out _));
        }

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = host.StepFrame();
            FrameBuilder b = arena.BeginFrame(320f, 200f, 1f);
            Style card = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderRadius = Corners.All(12f),
            };
            _ = b.OpenBox(in card, 1u, 1u);
            b.CloseBox();

            if (software.RenderFrame(context, arena, in dark, out _) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Software render failed.");
            }

            if (software.AcquireFrameLease(out RaviaCpuPixelLease lease) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Software acquire lease failed.");
            }

            using (lease)
            {
                if (!lease.View.IsValid)
                {
                    throw new InvalidOperationException("Invalid pixel view.");
                }
            }

            if (software.CopyRgba8Straight(copyBuf, out _, out _) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Software copy failed.");
            }
        }, warmupIterations: 3, measuredIterations: 25, label: "LaneAW7a software render/lease/copy zero-GC");
    }

    // Must-Fail #8: RaviaOffscreenRenderer SoftwareOnly PNG export + CreateShared guard + LaneAShowcasePage smoke.
    [Fact]
    public async Task LaneAW7a_OptOutMobileOffscreenShowcaseAndSnippets()
    {
        // 1. RaviaOffscreenRenderer.CreateShared rejects SoftwareOnly with ArgumentException.
        using var dummySurface = new RaviaGpuSurface(0);
        var swOffscreenOpts = new OffscreenRenderOptions(
            width: 320u,
            height: 200u,
            dpiScale: 1f,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly);
        Assert.Throws<ArgumentException>(() => RaviaOffscreenRenderer.CreateShared(dummySurface, swOffscreenOpts));

        // 2. RaviaOffscreenRenderer.CreateStandalone(SoftwareOnly) exports valid lossless PNG with 0 wgpu init.
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(swOffscreenOpts);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, offscreen.RendererInfo.ActiveBackend);
        Assert.False(offscreen.RendererInfo.WgpuInitialized);
        Assert.Equal(320u, offscreen.PhysicalWidth);
        Assert.Equal(200u, offscreen.PhysicalHeight);

        using RaviaEncodedImage png = offscreen.RenderComponentToPng(new OpaqueBackdropWrapper<M14SharedFormScene>());
        ReadOnlySpan<byte> pngBytes = png.AsSpan();
        Assert.True(pngBytes.Length > 100);
        // PNG magic signature: 89 50 4E 47 0D 0A 1A 0A.
        Assert.Equal(0x89, pngBytes[0]);
        Assert.Equal(0x50, pngBytes[1]);
        Assert.Equal(0x4E, pngBytes[2]);
        Assert.Equal(0x47, pngBytes[3]);

        // Resize + re-render works cleanly on CPU offscreen renderer.
        offscreen.Resize(240u, 160u, 1f);
        Assert.Equal(240u, offscreen.PhysicalWidth);
        Assert.Equal(160u, offscreen.PhysicalHeight);
        byte[] resizedRgba = new byte[offscreen.RequiredRgba8ByteLength];
        _ = offscreen.RenderComponentToRgba8(new OpaqueBackdropWrapper<M14SharedFormScene>(), resizedRgba);
        Assert.True(CountNonTransparentPixels(resizedRgba) > 10_000);

        // 3. LaneAShowcasePage renders cleanly in RaviaTestHost SoftwareOnly with 0 VisualLinter issues & 0 idle frames.
        using RaviaTestHost showcaseHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });
        Assert.False(showcaseHost.RendererInfo.WgpuInitialized);
        Assert.NotNull(await showcaseHost.FindByKeyAsync("lane-a-status"));
        Assert.NotNull(await showcaseHost.FindByKeyAsync("lane-a-badge"));
        showcaseHost.AssertNoVisualIssues();

        await showcaseHost.TapAsync(UiTarget.ByKey("lane-a-fit-toggle"));
        await showcaseHost.TapAsync(UiTarget.ByKey("lane-a-capture-btn"));
        UiElementRef? readout = await showcaseHost.FindByKeyAsync("lane-a-snapshot-readout");
        Assert.NotNull(readout);
        Assert.Contains("Gen=1", readout.Text ?? string.Empty, StringComparison.Ordinal);

        await showcaseHost.WaitForSettledAsync();
        showcaseHost.AssertNoVisualIssues();
        showcaseHost.AssertIdleZeroRenders();
    }

    private static void RenderSingleImageFrame(
        RaviaSoftwareRenderer software,
        RaviaGpuContext context,
        FrameArena arena,
        in ThemePalette palette,
        ImageHandle handle)
    {
        FrameBuilder b = arena.BeginFrame(128f, 128f, 1f);
        Style imgStyle = Style.Default with
        {
            Width = Dimension.Px(64f),
            Height = Dimension.Px(64f),
            BorderRadius = Corners.All(8f),
        };
        _ = b.Image(in imgStyle, ImageSource.FromHandle(handle), componentId: 1u, stableKey: 1u);
        Assert.Equal(RaviaStatus.Ok, software.RenderFrame(context, arena, in palette, out _));
    }

    private static void BuildPrimitiveParityScene(
        FrameArena arena,
        float logicalW,
        float logicalH,
        float dpiScale,
        bool opaqueBackdrop)
    {
        FrameBuilder b = arena.BeginFrame(logicalW, logicalH, dpiScale);
        Style root = Style.Default with
        {
            Width = Dimension.Px(logicalW),
            Height = Dimension.Px(logicalH),
            Direction = FlexDirection.Column,
            Padding = Edges.All(12f),
            GapRow = 8f,
            Background = opaqueBackdrop ? ColorToken.FromTheme(ThemeColorId.AppBackground) : ColorToken.Transparent,
        };
        _ = b.OpenCol(in root, 1u, 1u);

        Style card = Style.Default with
        {
            Width = Dimension.Px(200f),
            Height = Dimension.Px(56f),
            Padding = Edges.All(10f),
            Background = ColorToken.FromHexRgba(0x1E293BFFu),
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromHexRgba(0x475569FFu),
        };
        _ = b.OpenBox(in card, 1u, 2u);
        Style txt = Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromHexRgba(0xF8FAFCFFu),
        };
        _ = b.Text(in txt, "Parity Card"u8, 1u, 3u);
        b.CloseBox();

        Style asymCard = Style.Default with
        {
            Width = Dimension.Px(200f),
            Height = Dimension.Px(40f),
            Background = ColorToken.FromHexRgba(0x0F172AFFu),
            BorderRadius = Corners.All(8f),
            BorderColor = ColorToken.FromHexRgba(0x3B82F6FFu),
        };
        uint asymNode = b.OpenBox(in asymCard, 1u, 4u);
        StyleOverride asymBorders = StyleOverride.Empty.WithBorderLeft(4f);
        b.ApplyStyleOverrideLayout(asymNode, in asymBorders);
        b.CloseBox();

        Style gradCard = Style.Default with
        {
            Width = Dimension.Px(200f),
            Height = Dimension.Px(32f),
            Background = ColorToken.FromHexRgba(0x111827FFu),
            BorderRadius = Corners.All(8f),
        };
        uint gradNode = b.OpenBox(in gradCard, 1u, 5u);
        GradientSpec grad = GradientSpec.LinearRadians(
            MathF.PI * 0.5f,
            ColorToken.FromHexRgba(0x2563EBFFu),
            ColorToken.FromHexRgba(0x9333EAFFu));
        _ = b.TryAttachGradient(gradNode, in grad);
        b.CloseBox();

        b.CloseCol();
    }

    private static void AssertOffscreenGpuCpuParity<TComponent>(uint width, uint height, float dpiScale)
        where TComponent : RaviaComponent, new()
    {
        using var gpuOffscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: width,
            height: height,
            dpiScale: dpiScale,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.HardwareOnly));
        using var cpuOffscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: width,
            height: height,
            dpiScale: dpiScale,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly));

        byte[] gpuRgba = new byte[gpuOffscreen.RequiredRgba8ByteLength];
        byte[] cpuRgba = new byte[cpuOffscreen.RequiredRgba8ByteLength];
        _ = gpuOffscreen.RenderComponentToRgba8(new TComponent(), gpuRgba);
        _ = cpuOffscreen.RenderComponentToRgba8(new TComponent(), cpuRgba);

        AssertWithinSw3Tolerance(gpuRgba, cpuRgba, label: $"{typeof(TComponent).Name} {width}x{height}@{dpiScale}x");
        // SW3 interior flat-fill <= 2/255 parity check on opaque backdrop padding margins.
        AssertInteriorPatchWithinTolerance(
            gpuRgba,
            cpuRgba,
            width,
            height,
            centerX: 5,
            centerY: 5,
            halfSize: 2,
            maxChannelDelta: 2,
            label: $"{typeof(TComponent).Name} top-left backdrop interior @{dpiScale}x");
        AssertInteriorPatchWithinTolerance(
            gpuRgba,
            cpuRgba,
            width,
            height,
            centerX: (int)width - 6,
            centerY: (int)height - 6,
            halfSize: 2,
            maxChannelDelta: 2,
            label: $"{typeof(TComponent).Name} bottom-right backdrop interior @{dpiScale}x");
    }

    private static void AssertInteriorPatchWithinTolerance(
        ReadOnlySpan<byte> gpu,
        ReadOnlySpan<byte> cpu,
        uint width,
        uint height,
        int centerX,
        int centerY,
        int halfSize,
        int maxChannelDelta,
        string label)
    {
        int x0 = Math.Max(0, centerX - halfSize);
        int y0 = Math.Max(0, centerY - halfSize);
        int x1 = Math.Min((int)width - 1, centerX + halfSize);
        int y1 = Math.Min((int)height - 1, centerY + halfSize);
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int off = (y * (int)width + x) * 4;
                int dr = Math.Abs(gpu[off] - cpu[off]);
                int dg = Math.Abs(gpu[off + 1] - cpu[off + 1]);
                int db = Math.Abs(gpu[off + 2] - cpu[off + 2]);
                int da = Math.Abs(gpu[off + 3] - cpu[off + 3]);
                int maxDiff = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
                Assert.True(
                    maxDiff <= maxChannelDelta,
                    $"{label}: interior pixel ({x},{y}) GPU=({gpu[off]},{gpu[off + 1]},{gpu[off + 2]},{gpu[off + 3]}) vs CPU=({cpu[off]},{cpu[off + 1]},{cpu[off + 2]},{cpu[off + 3]}) exceeded {maxChannelDelta}/255 SW3 flat-fill tolerance.");
            }
        }
    }

    private static void AssertWithinSw3Tolerance(ReadOnlySpan<byte> gpu, ReadOnlySpan<byte> cpu, string label)
    {
        Assert.Equal(gpu.Length, cpu.Length);
        int totalPixels = gpu.Length / 4;
        int overThreshold = 0;
        for (int i = 0; i < gpu.Length; i += 4)
        {
            int dr = Math.Abs(gpu[i] - cpu[i]);
            int dg = Math.Abs(gpu[i + 1] - cpu[i + 1]);
            int db = Math.Abs(gpu[i + 2] - cpu[i + 2]);
            int da = Math.Abs(gpu[i + 3] - cpu[i + 3]);
            int maxDiff = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
            if (maxDiff > 4)
            {
                overThreshold++;
            }
        }

        double pct = (100.0 * overThreshold) / Math.Max(1, totalPixels);
        Assert.True(pct <= 2.0, $"{label}: {pct:F3}% pixels ({overThreshold}/{totalPixels}) exceeded 4/255 SW3 tolerance.");
    }

    private static int CountNonTransparentPixels(ReadOnlySpan<byte> rgba)
    {
        int count = 0;
        for (int i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 0)
            {
                count++;
            }
        }

        return count;
    }

    private static int CountDifferentPixels(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int threshold)
    {
        int diff = 0;
        int len = Math.Min(a.Length, b.Length);
        for (int i = 0; i < len; i += 4)
        {
            int maxDelta = Math.Max(
                Math.Max(Math.Abs(a[i] - b[i]), Math.Abs(a[i + 1] - b[i + 1])),
                Math.Max(Math.Abs(a[i + 2] - b[i + 2]), Math.Abs(a[i + 3] - b[i + 3])));
            if (maxDelta > threshold)
            {
                diff++;
            }
        }

        return diff;
    }
}
