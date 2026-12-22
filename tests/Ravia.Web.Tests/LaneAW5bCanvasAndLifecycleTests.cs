using System.Buffers.Binary;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane A5b (<c>M12a.2</c>) Must-Fail #3, #4, #6, #7, #8 and regression tests covering:
/// rich 2D <c>&lt;Canvas&gt;</c> binary encoding, Layer-0 solid <c>bg-*</c> seeding, straight-alpha
/// <c>tier = 1u</c> standalone upload, <c>OsTextScale</c> hash invalidation, O(1) vs 0-relayout theme swaps,
/// direct-path <c>Rect</c>/<c>Oval</c>/<c>MustFail07</c> non-regression, interleaved <c>ImageRect</c>
/// preamble replay, unkeyed <c>(0, 0)</c> sibling isolation, bounded <c>16 MB</c> VRAM LRU eviction,
/// <c>GPUDevice.lost</c> recovery, <c>document.visibilitychange</c> background VRAM purge + resume,
/// <see cref="WebGpuInteractiveShowcase"/> end-to-end rendering, and 60-frame exact <c>0 B</c> steady-state GC.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW5bCanvasAndLifecycleTests
{
    private const string SampleSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'>" +
        "<rect x='0' y='0' width='64' height='64' fill='#38bdf8' />" +
        "</svg>";

    private sealed class MF3RichAndDirectCanvasComponent : RaviaComponent
    {
        private readonly CanvasPath _bezier = BuildBezier();
        private readonly CanvasPath _svgStar = CanvasPath.ParseSvg("M 0 -16 L 5 -5 L 16 -5 L 7 3 L 10 14 L 0 7 L -10 14 L -7 3 L -16 -5 L -5 -5 Z");
        private readonly CanvasPoint[] _poly = [new(10f, 110f), new(60f, 90f), new(120f, 115f)];

        public bool UseThemeTokens { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(480f), Height = Dimension.Px(360f), GapRow = 12f }, selfId.Value, 1u);

            // 1. Rich <Canvas> with solid bg-surface + Multiply/Screen/Plus blends + gradients + Bezier + SVG + DrawText.
            Style richStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(160f),
                Background = UseThemeTokens ? ColorToken.FromTheme(ThemeColorId.Surface) : ColorToken.FromHexRgba(0x1E293BFFu),
                BorderRadius = Corners.All(10f),
            };
            CanvasDrawContext ctx = b.BeginCanvas(in richStyle, out uint richNode, out _, out _, selfId.Value, 10u);
            GradientSpec linGrad = GradientSpec.Linear(
                135f,
                UseThemeTokens ? ColorToken.FromTheme(ThemeColorId.Accent) : ColorToken.FromHexRgba(0x2563EBFFu),
                ColorToken.FromHexRgba(0x7C3AEDFFu));
            ctx.DrawPath(_bezier, in linGrad, GradientSpec.None, stroke: ColorToken.FromHexRgba(0xFFFFFFFFu), strokeWidth: 2f, fillRule: CanvasFillRule.EvenOdd, cap: CanvasLineCap.Round, join: CanvasLineJoin.Bevel, dashLength: 6f, gapLength: 3f);

            GradientSpec ellGrad = GradientSpec.Radial(ColorToken.FromHexRgba(0x38BDF8FFu), ColorToken.FromHexRgba(0x1E40AF80u), 0.5f, 0.5f, 0.7f, 0.35f);
            ctx.FillOvalGradient(160f, 12f, 120f, 60f, in ellGrad);

            ctx.PushTransform(CanvasTransform.Translate(220f, 110f).RotateDegrees(15f));
            ctx.FillPath(_svgStar, ColorToken.FromHexRgba(0xF59E0BFFu), CanvasFillRule.NonZero, blendMode: CanvasBlendMode.Multiply);
            ctx.PopTransform();

            ctx.DrawCircle(260f, 110f, 16f, fill: ColorToken.FromHexRgba(0x22D3EECCu), blendMode: CanvasBlendMode.Screen);
            ctx.DrawCircle(274f, 110f, 14f, fill: ColorToken.FromHexRgba(0xF43F5E99u), blendMode: CanvasBlendMode.Plus);
            ctx.DrawPolyline(_poly, 2.5f, ColorToken.FromHexRgba(0x34D399FFu));
            ctx.DrawDashedRect(8f, 8f, 120f, 60f, 6f, 1.5f, 5f, 3f, 0f, ColorToken.FromHexRgba(0xE2E8F0FFu), ColorToken.FromHexRgba(0x00000060u));
            ctx.DrawDashedLine(10f, 140f, 180f, 140f, 2f, 6f, 4f, 1f, ColorToken.FromHexRgba(0xF8FAFCFFu), roundCaps: true, haloColor: ColorToken.FromHexRgba(0x00000080u), haloWidth: 1f);
            ctx.DrawText(14f, 14f, 180f, 14f, UseThemeTokens ? ColorToken.FromTheme(ThemeColorId.TextPrimary) : ColorToken.FromHexRgba(0xFFFFFFFFu), "Canvas Label"u8);
            b.CommitCanvasCommands(richNode, ctx);
            b.EndCanvas();

            // 2. Direct-path <Canvas> verifying Rect stroke width (P8), Oval stroke width (P4), FillActive==0 fill mask, and MustFail07 unallocated ImageHandle(1,1).
            Style directStyle = Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(120f) };
            CanvasDrawContext dctx = b.BeginCanvas(in directStyle, out uint directNode, out _, out _, selfId.Value, 11u);
            dctx.StrokeRect(10f, 10f, 80f, 40f, ColorToken.FromHexRgba(0xFF0000FFu), strokeWidth: 3f, radius: 6f);
            dctx.DrawCircle(150f, 30f, 20f, fill: ColorToken.Transparent, stroke: ColorToken.FromHexRgba(0x00FF00FFu), strokeWidth: 4f);
            dctx.DrawImageRect(new ImageHandle(999u, 1u), 200f, 10f, 40f, 40f, 0.1f, 0.2f, 0.5f, 0.6f);
            b.CommitCanvasCommands(directNode, dctx);
            b.EndCanvas();

            b.CloseCol();
        }

        private static CanvasPath BuildBezier()
        {
            var p = new CanvasPath();
            p.MoveTo(14f, 60f);
            p.CubicTo(40f, 12f, 90f, 80f, 130f, 24f);
            p.QuadTo(145f, 52f, 120f, 70f);
            p.Close();
            return p;
        }
    }

    [Fact]
    public async Task MustFail03_Canvas2D_RichVector_BgSeed_Gradients_OsTextScale_StraightAlpha_AndMustFail07NonRegression()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.Equal(10, backend.BindGroupBindingCount);
        Assert.True(await host.InitializeAsync("ravia-canvas", 480f, 360f, 2f));

        var comp = new MF3RichAndDirectCanvasComponent { UseThemeTokens = true };
        ComponentId rootId = host.MountRoot(comp);

        // Verify Layer-0 binary header: version == 1 and HeaderFlagHasSeededBg set!
        ReadOnlySpan<byte> wire = backend.LastCanvasEncodedCommandBytes;
        Assert.True(wire.Length >= WebGpuCanvas2DEncoder.HeaderBytes);
        Assert.Equal(WebGpuCanvas2DEncoder.WireVersion, wire[0]);
        Assert.NotEqual(0, wire[1] & WebGpuCanvas2DEncoder.HeaderFlagHasSeededBg);

        // Verify straight-alpha standalone surface (tier == 1u, high-bit ID) and direct-path stroke/fill/MustFail07 fixes!
        bool sawRichSurface = false;
        bool sawDirectStrokeRect = false;
        bool sawDirectStrokeOval = false;
        bool sawUnallocatedImageFallback = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            uint tier = (inst.PackedMeta >> 24) & 0xFFu;
            if (kind == WebGpuPrimitiveInstance.KindImage && tier == 1u && inst.RadiiOrUv0 == 0f && inst.RadiiOrUv2 == 1f)
            {
                sawRichSurface = true;
            }

            if (kind == WebGpuPrimitiveInstance.KindQuad && MathF.Abs(inst.Param0 - 6f) < 0.01f && inst.PackedFillColor == 0u && inst.PackedBorderColor == 0xFF0000FFu)
            {
                sawDirectStrokeRect = true;
            }

            if (kind == WebGpuPrimitiveInstance.KindQuad && MathF.Abs(inst.Param0 - 8f) < 0.01f && inst.PackedFillColor == 0u && inst.PackedBorderColor == 0x00FF00FFu)
            {
                sawDirectStrokeOval = true;
            }

            if (kind == WebGpuPrimitiveInstance.KindImage && tier == 0u && MathF.Abs(inst.RadiiOrUv0 - 0.1f) < 0.001f && MathF.Abs(inst.RadiiOrUv2 - 0.5f) < 0.001f)
            {
                sawUnallocatedImageFallback = true;
            }
        }

        Assert.True(sawRichSurface, "Expected straight-alpha tier=1u standalone surface for rich <Canvas>.");
        Assert.True(sawDirectStrokeRect, "Expected direct-path Rect to read stroke width from P8 (3*2=6px) and mask fill to transparent when FillActive==0.");
        Assert.True(sawDirectStrokeOval, "Expected direct-path Oval to read stroke width from P4 (4*2=8px) and mask fill to transparent when FillActive==0.");
        Assert.True(sawUnallocatedImageFallback, "Expected MustFail07 unallocated ImageHandle fallback (tier=0u, raw P4..P7 UVs).");
        Assert.True(host.Emitter.HasThemeDependentRasterizedCanvas);

        // Frame 2: identical rich <Canvas> hits cache -> 0 re-rasterizations!
        int rastersAfterF1 = backend.CanvasSurfaceRasterizationCount;
        host.Components.MarkComponentDirty(rootId);
        host.RenderFrame();
        Assert.Equal(rastersAfterF1, backend.CanvasSurfaceRasterizationCount);
        Assert.True(host.GetCanvasSurfaceMetrics().TotalCacheHits >= 1);

        // Changing OsTextScale invalidates DrawText hash -> re-rasterizes!
        host.SetAccessibilityPreferences(new AccessibilityPreferences(osTextScale: 1.5f));
        host.RenderFrame();
        Assert.Equal(rastersAfterF1 + 1, backend.CanvasSurfaceRasterizationCount);

        // Theme swap on theme-dependent canvas re-emits with 0 relayouts!
        int layoutsBeforeTheme = host.LayoutPassCount;
        int rastersBeforeTheme = backend.CanvasSurfaceRasterizationCount;
        host.SetThemePalette(ThemePalettes.Light);
        Assert.True(host.RenderFrame());
        Assert.Equal(layoutsBeforeTheme, host.LayoutPassCount);
        Assert.Equal(rastersBeforeTheme + 1, backend.CanvasSurfaceRasterizationCount);

        // Non-theme canvas keeps O(1) UploadThemePalette (0 relayouts, 0 re-rasterizations)!
        comp.UseThemeTokens = false;
        host.Components.MarkComponentDirty(rootId);
        host.RenderFrame();
        Assert.False(host.Emitter.HasThemeDependentRasterizedCanvas);
        int themeUploadsBefore = backend.ThemeOnlyUploadCount;
        int rastersBeforeO1 = backend.CanvasSurfaceRasterizationCount;
        host.SetThemePalette(ThemePalettes.Dark);
        Assert.True(host.RenderFrame());
        Assert.Equal(themeUploadsBefore + 1, backend.ThemeOnlyUploadCount);
        Assert.Equal(rastersBeforeO1, backend.CanvasSurfaceRasterizationCount);
    }

    private sealed class MF4InterleavedAndUnkeyedCanvasComponent : RaviaComponent
    {
        private readonly CanvasPath _pathA = CanvasPath.ParseSvg("M 8 8 L 60 8 L 60 40 Z");

        public ImageHandle ResidentImage { get; set; }
        public int ExtraCanvasCount { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(500f), Height = Dimension.Px(400f), GapRow = 6f }, selfId.Value, 1u);

            // Unkeyed (componentId=0, stableKey=0) sibling #1 with interleaved ImageRect inside Transform + RoundedClip!
            Style cStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(80f) };
            CanvasDrawContext c1 = b.BeginCanvas(in cStyle, out uint n1, out _, out _, componentId: 0u, stableKey: 0u);
            c1.PushTransform(CanvasTransform.Translate(10f, 6f));
            c1.PushClipRoundedRect(0f, 0f, 180f, 68f, 8f);
            c1.FillPath(_pathA, ColorToken.FromHexRgba(0x38BDF8FFu));
            if (ResidentImage.IsValid)
            {
                c1.DrawImageRect(ResidentImage, 20f, 10f, 64f, 48f, 0.25f, 0.25f, 0.5f, 0.5f, cornerRadius: 6f, opacity: 0.75f);
            }

            c1.DrawText(90f, 16f, 80f, 12f, ColorToken.FromHexRgba(0xFFFFFFFFu), "Layer1"u8);
            c1.PopClip();
            c1.PopTransform();
            b.CommitCanvasCommands(n1, c1);
            b.EndCanvas();

            // Unkeyed (0, 0) sibling #2 -> must receive distinct OccurrenceOrdinal without clobbering sibling #1!
            CanvasDrawContext c2 = b.BeginCanvas(in cStyle, out uint n2, out _, out _, componentId: 0u, stableKey: 0u);
            c2.DrawText(8f, 8f, 160f, 14f, ColorToken.FromHexRgba(0xFACC15FFu), "Unkeyed #2"u8);
            b.CommitCanvasCommands(n2, c2);
            b.EndCanvas();

            for (int i = 0; i < ExtraCanvasCount; i++)
            {
                CanvasDrawContext ce = b.BeginCanvas(
                    Style.Default with { Width = Dimension.Px(128f), Height = Dimension.Px(64f) },
                    out uint ne,
                    out _,
                    out _,
                    selfId.Value,
                    (uint)(200 + i));
                ce.DrawText(4f, 4f, 100f, 12f, ColorToken.FromHexRgba(0xE2E8F0FFu), $"Tile {i}");
                b.CommitCanvasCommands(ne, ce);
                b.EndCanvas();
            }

            b.CloseCol();
        }
    }

    [Fact]
    public async Task MustFail04_Canvas2D_InterleavedImageRect_PreambleReplay_UnkeyedIsolation_And16MbVramLru()
    {
        Assert.Equal(16L * 1024 * 1024, WebGpuAtlasOptions.Default.MaxCanvasSurfaceVramBytes);
        Assert.Equal(16, WebGpuAtlasOptions.Default.MaxCanvasSurfaceCount);

        var opts = new WebGpuAtlasOptions { MaxCanvasSurfaceCount = 4, MaxCanvasSurfaceVramBytes = 256L * 1024 };
        using var backend = new MockWebGpuBackend(opts);
        using var host = new RaviaWebGpuHost(backend, atlasOptions: opts);
        Assert.True(await host.InitializeAsync("ravia-canvas", 500f, 400f, 1f));

        // Upload a real resident 64x64 RGBA8 image so interleaved ImageRect resolves through WebGpuImageTable.
        byte[] rgba = new byte[64 * 64 * 4];
        Array.Fill(rgba, (byte)255);
        Assert.True(host.Images.TryStageRawRgba8OnUiThread(rgba, 64u, 64u, out ImageHandle imgHandle));

        var comp = new MF4InterleavedAndUnkeyedCanvasComponent { ResidentImage = imgHandle };
        host.MountRoot(comp);

        // Sibling #1 produced 2 rasterized layers (Layer 0 + Layer 1) + 1 interleaved hardware ImageRect;
        // Sibling #2 produced 1 rasterized layer -> 3 distinct active surfaces (no unkeyed (0,0) clobbering)!
        Assert.Equal(3, host.Emitter.CanvasSurfaceInstanceCount);
        Assert.Equal(3, host.CanvasSurfaces.ActiveSurfaceCount);

        // Verify interleaved hardware ImageRect sits strictly BETWEEN Layer 0 and Layer 1!
        int layer0Idx = -1;
        int interleavedImgIdx = -1;
        int layer1Idx = -1;
        ReadOnlySpan<WebGpuPrimitiveInstance> insts = backend.LastInstances;
        for (int i = 0; i < insts.Length; i++)
        {
            uint kind = insts[i].PackedMeta & 0x0Fu;
            if (kind != WebGpuPrimitiveInstance.KindImage) continue;
            uint tier = (insts[i].PackedMeta >> 24) & 0xFFu;
            if (tier == 1u && layer0Idx < 0) layer0Idx = i;
            else if (tier == 0u && MathF.Abs(insts[i].Param0 - 6f) < 0.01f) interleavedImgIdx = i;
            else if (tier == 1u && interleavedImgIdx >= 0 && layer1Idx < 0) layer1Idx = i;
        }

        Assert.True(layer0Idx >= 0 && interleavedImgIdx > layer0Idx && layer1Idx > interleavedImgIdx,
            $"Expected Layer0 ({layer0Idx}) < ImageRect ({interleavedImgIdx}) < Layer1 ({layer1Idx}).");

        // Verify Layer 1's encoded binary preamble replays PushTransform -> PushClipRoundedRect in exact push order!
        uint layer1TexId = FindStandaloneTextureIdForInstance(host.Emitter.DrawBatches, layer1Idx);
        Assert.NotEqual(0u, layer1TexId);
        Assert.True(backend.TryGetCanvasSurfaceEncodedBytes(layer1TexId, out ReadOnlySpan<byte> layer1Bytes));
        Assert.Equal(WebGpuCanvas2DEncoder.WireVersion, layer1Bytes[0]);
        uint layer1CmdCount = BinaryPrimitives.ReadUInt32LittleEndian(layer1Bytes.Slice(8, 4));
        Assert.Equal(5u, layer1CmdCount); // PushTransform, PushClipRoundedRect, DrawText, PopClip, PopTransform
        Assert.Equal((byte)CanvasOp.PushTransform, layer1Bytes[WebGpuCanvas2DEncoder.HeaderBytes]);
        // PushTransform record = 4B header + 6*4B floats = 28B -> next op at offset 12 + 28 = 40.
        Assert.Equal((byte)CanvasOp.PushClipRoundedRect, layer1Bytes[WebGpuCanvas2DEncoder.HeaderBytes + 28]);

        // Verify LRU eviction across 20 distinct surfaces across frames (strictly respecting count/VRAM & never evicting currentFrame).
        var directCache = new WebGpuCanvasSurfaceCache(backend, opts);
        byte[] dummyCmd = [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        for (uint f = 1; f <= 20; f++)
        {
            Assert.True(directCache.TryResolveOrRasterize(1u, f, 0u, 0, 128u, 128u, 1f, dummyCmd, f, f * 31u, f, out uint texId));
            Assert.True((texId & WebGpuCanvasSurfaceCache.CanvasSurfaceIdMask) != 0);
            Assert.True(directCache.ActiveSurfaceCount <= opts.MaxCanvasSurfaceCount);
            Assert.True(directCache.SurfaceVramBytes <= opts.MaxCanvasSurfaceVramBytes);
        }

        Assert.True(directCache.TotalEvictions > 0, "Expected LRU evictions when exceeding MaxCanvasSurfaceCount / MaxCanvasSurfaceVramBytes.");
    }

    private sealed class MF67LifecycleScene : RaviaComponent
    {
        private readonly ImageSource _imgSrc = ImageSource.FromSvgMarkup("a5b:life-svg", SampleSvg);
        private readonly CanvasPath _path = CanvasPath.ParseSvg("M 4 4 L 80 4 L 40 60 Z");

        public AppLifecycleState LastLifecycleState { get; private set; } = AppLifecycleState.Active;
        public int LifecycleChanges { get; private set; }

        protected override void OnLifecycleChanged(AppLifecycleState state)
        {
            LastLifecycleState = state;
            LifecycleChanges++;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(480f), Height = Dimension.Px(320f), GapRow = 8f }, selfId.Value, 1u);
            b.Text(Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Lifecycle 🚀 日本語"u8, selfId.Value, 2u);
            b.Image(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) }, in _imgSrc, componentId: selfId.Value, stableKey: 3u);
            CanvasDrawContext ctx = b.BeginCanvas(Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(80f) }, out uint cn, out _, out _, selfId.Value, 4u);
            ctx.FillPath(_path, ColorToken.FromTheme(ThemeColorId.Accent));
            b.CommitCanvasCommands(cn, ctx);
            b.EndCanvas();
            b.TextInput(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(34f) }, placeholderUtf8: "Note"u8, componentId: selfId.Value, stableKey: 5u, eventSlotId: 1);
            b.CloseCol();
        }
    }

    [Fact]
    public async Task MustFail06_DeviceLost_Recovery_InvalidatesAllCaches_ClearsRawEvictions_AndRedrawsCleanly()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        host.ImageCache.SynchronousMode = true;
        Assert.True(await host.InitializeAsync("ravia-canvas", 480f, 320f, 1f));

        var scene = new MF67LifecycleScene();
        host.MountRoot(scene);
        Assert.True(host.GlyphCache.EntryCount > 0);
        Assert.True(host.CanvasSurfaces.ActiveSurfaceCount > 0);

        // Trigger GPUDevice.lost
        backend.SimulateDeviceLost("driver-reset");
        Assert.True(host.IsDeviceLost);
        Assert.Equal(1, host.DeviceLostCount);
        Assert.False(host.NeedsFrame);
        Assert.False(host.RenderFrame());
        Assert.Equal(0, host.GlyphCache.EntryCount);
        Assert.Equal(0, host.CanvasSurfaces.ActiveSurfaceCount);

        // Raw backend eviction queue must be empty (zero use-after-reallocate race when slot IDs are reused!).
        Span<uint> rawEvicts = stackalloc uint[16];
        Assert.Equal(0, backend.DrainEvictedImageIds(rawEvicts));

        // Restore device -> rehydrates glyphs, images, and 2D <Canvas> cleanly across 2 frames.
        backend.SimulateDeviceRestored();
        Assert.False(host.IsDeviceLost);
        Assert.Equal(1, host.DeviceRestoredCount);
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame());
        Assert.True(host.GlyphCache.EntryCount > 0);
        Assert.True(host.CanvasSurfaces.ActiveSurfaceCount > 0);
        Assert.True(host.Emitter.ImageInstanceCount >= 1);

        // Re-render Frame 2 -> stable residency, 0 spurious evictions!
        host.Components.MarkComponentDirty(host.Components.RootId);
        Assert.True(host.RenderFrame());
        Assert.Equal(0, backend.DrainEvictedImageIds(rawEvicts));
    }

    [Fact]
    public async Task MustFail07_VisibilityChange_HiddenPurgesVramAndPausesRaf_VisibleRehydrates()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        host.ImageCache.SynchronousMode = true;
        int wakeups = 0;
        host.SetWakeupCallback(() => wakeups++);
        Assert.True(await host.InitializeAsync("ravia-canvas", 480f, 320f, 1f));

        var scene = new MF67LifecycleScene();
        host.MountRoot(scene);

        // Focus TextInput so IME overlay is visible before hiding.
        _ = host.DispatchPointerClick(40f, 190f);
        host.RenderFrame();
        Assert.True(host.GetImeOverlayState().IsVisible);
        Assert.True(host.CanvasSurfaces.ActiveSurfaceCount > 0);

        // Hide tab -> pauses rAF, purges VRAM, hides IME, delivers Background, 0 wakeups while hidden!
        int wakeupsBeforeHide = wakeups;
        backend.SimulateVisibilityChanged(false);
        Assert.True(host.IsPageHidden);
        Assert.False(host.NeedsFrame);
        Assert.False(host.RenderFrame());
        Assert.Equal(AppLifecycleState.Background, scene.LastLifecycleState);
        Assert.Equal(0, host.CanvasSurfaces.ActiveSurfaceCount);
        Assert.Equal(0L, backend.StandaloneImageVramBytes);
        Assert.False(backend.LastImeOverlay.IsVisible);
        Assert.Equal(wakeupsBeforeHide, wakeups);

        // Visible -> delivers Active, wakes loop, rehydrates cleanly without spurious evictions!
        backend.SimulateVisibilityChanged(true);
        Assert.False(host.IsPageHidden);
        Assert.Equal(AppLifecycleState.Active, scene.LastLifecycleState);
        Assert.True(host.NeedsFrame);
        Assert.True(wakeups > wakeupsBeforeHide);
        Assert.True(host.RenderFrame());
        Assert.True(host.CanvasSurfaces.ActiveSurfaceCount > 0);
        Assert.True(host.Emitter.ImageInstanceCount >= 1);
    }

    [Fact]
    public async Task MustFail08_SteadyState_ZeroGc_Interaction_Canvas_Ime_AndPostRecovery()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 960f, 640f, 2f));

        var showcase = new WebGpuInteractiveShowcase();
        ComponentId rootId = host.MountRoot(showcase);
        Assert.True(host.Emitter.CanvasSurfaceInstanceCount >= 1);

        // Exercise a full device.lost -> device.restored cycle BEFORE measuring steady-state GC.
        backend.SimulateDeviceLost("driver-reset");
        backend.SimulateDeviceRestored();
        Assert.True(host.RenderFrame());

        // Warm up pointer move, wheel scroll, cursor resolve, TextInput focus & IME sync, and 5 steady frames.
        _ = host.DispatchPointerMove(120f, 120f);
        _ = host.DispatchWheel(120f, 520f, 0f, 24f, precise: true);
        _ = host.DispatchPointerClick(120f, 290f);
        for (int i = 0; i < 5; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
            _ = host.DispatchPointerMove(120f + (i & 1), 120f);
            _ = host.ResolveCursor(120f, 120f);
            _ = host.GetImeOverlayState();
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            _ = host.DispatchPointerMove(120f + (i & 1), 120f);
            _ = host.DispatchWheel(120f, 520f, 0f, 0f, precise: true);
            _ = host.ResolveCursor(120f, 120f);
            _ = host.GetImeOverlayState();
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Assert.Equal(0L, gcDelta);
    }

    [Fact]
    public void ValueTypes_AndCanvasCacheEdgeCases_CoverOptionsClamping_ImeEpsilon_AndUnmountedPruning()
    {
        var clamped = new WebGpuAtlasOptions
        {
            MaxCanvasSurfaceCount = 999,
            MaxCanvasSurfaceVramBytes = 1024L,
        };
        Assert.Equal(128, clamped.MaxCanvasSurfaceCount);
        Assert.Equal(256L * 1024, clamped.MaxCanvasSurfaceVramBytes);

        var s1 = new WebGpuImeOverlayState(true, false, false, false, false, 1u, 2u, 10f, 20f, 2f, 18f, 0, 0, 14f);
        var s2 = new WebGpuImeOverlayState(true, false, false, false, false, 1u, 2u, 10.3f, 20.2f, 2f, 18f, 0, 0, 14f);
        var s3 = new WebGpuImeOverlayState(true, false, false, false, false, 1u, 2u, 12f, 20f, 2f, 18f, 0, 0, 14f);
        Assert.True(s1.Equals(in s2, caretEpsilon: 0.5f));
        Assert.False(s1.Equals(in s3, caretEpsilon: 0.5f));
        var s1Copy = s1;
        Assert.True(s1 == s1Copy);
        Assert.True(s1 != s3);
        Assert.Equal(s1.GetHashCode(), s1Copy.GetHashCode());

        // Verify binary command count matches wire header.
        using var backend = new MockWebGpuBackend(clamped);
        var cache = new WebGpuCanvasSurfaceCache(backend, clamped);
        byte[] cmd = new byte[12];
        cmd[0] = WebGpuCanvas2DEncoder.WireVersion;
        BinaryPrimitives.WriteUInt32LittleEndian(cmd.AsSpan(8, 4), 0u);
        Assert.True(cache.TryResolveOrRasterize(1u, 1u, 0u, 0, 64u, 64u, 1f, cmd, 11u, 22u, currentFrame: 1u, out uint texId));
        Assert.True(backend.HasResidentCanvasSurface(texId));
        // Same key, changed hash -> updates in place without changing texture ID!
        Assert.True(cache.TryResolveOrRasterize(1u, 1u, 0u, 0, 128u, 64u, 1f, cmd, 33u, 44u, currentFrame: 2u, out uint texId2));
        Assert.Equal(texId, texId2);
        // Prune unvisited releases surfaces from earlier frames.
        Assert.Equal(1, cache.PruneUnvisited(currentFrame: 3u));
        Assert.Equal(0, cache.ActiveSurfaceCount);
        Assert.False(backend.HasResidentCanvasSurface(texId));
    }

    private sealed class InterleavedClipBeforeTransformCanvas : RaviaComponent
    {
        public ImageHandle ResidentImage { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);
            Style cStyle = Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(120f) };
            CanvasDrawContext c = b.BeginCanvas(in cStyle, out uint node, out _, out _, selfId.Value, 2u);
            // PushClipRect BEFORE PushTransform(Translate(100, 0)), then split on DrawImageRect!
            c.PushClipRect(0f, 0f, 50f, 50f);
            c.PushTransform(CanvasTransform.Translate(100f, 0f));
            c.DrawText(2f, 2f, 40f, 12f, ColorToken.FromHexRgba(0xFFFFFFFFu), "L0"u8);
            if (ResidentImage.IsValid)
            {
                c.DrawImageRect(ResidentImage, 4f, 4f, 32f, 32f, 0f, 0f, 1f, 1f, cornerRadius: 5f, opacity: 1f);
            }

            c.DrawText(8f, 8f, 40f, 12f, ColorToken.FromHexRgba(0x38BDF8FFu), "L1"u8);
            c.PopTransform();
            c.PopClip();
            b.CommitCanvasCommands(node, c);
            b.EndCanvas();
            b.CloseCol();
        }
    }

    private sealed class DirectPathLineAndTransformedCanvas : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);

            // 1. Direct-path round-cap Line under identity world -> true WGSL capsule (RadiiOrUv0..3 = thick*0.5, Param0 = 0).
            Style lineCanvas = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) };
            CanvasDrawContext c1 = b.BeginCanvas(in lineCanvas, out uint n1, out _, out _, selfId.Value, 2u);
            c1.DrawLine(10f, 20f, 110f, 20f, 8f, ColorToken.FromHexRgba(0x22C55EFFu), roundCaps: true);
            b.CommitCanvasCommands(n1, c1);
            b.EndCanvas();

            // 2. Direct-path Rect under translated ancestor VisualEffect -> mapped via MapPhysicalRectForGpu.
            var vfx = VisualEffect.Identity with { TranslateX = 40f, TranslateY = 15f };
            Style xformCanvas = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) };
            b.AttachVisualEffect(ref xformCanvas, in vfx);
            CanvasDrawContext c2 = b.BeginCanvas(in xformCanvas, out uint n2, out _, out _, selfId.Value, 3u);
            c2.FillRect(10f, 5f, 50f, 20f, ColorToken.FromHexRgba(0xEF4444FFu));
            b.CommitCanvasCommands(n2, c2);
            b.EndCanvas();

            // 3. Direct-path rotated+scaled PushClipRoundedRect -> unscaled local half-extents (no double-scaling in WGSL).
            var rotScaleVfx = VisualEffect.Identity with { ScaleX = 2f, ScaleY = 2f, RotationRadians = MathF.PI * 0.25f };
            Style rotClipCanvas = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            b.AttachVisualEffect(ref rotClipCanvas, in rotScaleVfx);
            CanvasDrawContext c3 = b.BeginCanvas(in rotClipCanvas, out uint n3, out _, out _, selfId.Value, 4u);
            c3.PushClipRoundedRect(0f, 0f, 60f, 40f, 6f);
            c3.FillRect(0f, 0f, 60f, 40f, ColorToken.FromHexRgba(0x3B82F6FFu));
            c3.PopClip();
            b.CommitCanvasCommands(n3, c3);
            b.EndCanvas();

            b.CloseCol();
        }
    }

    [Fact]
    public async Task Regression_InterleavedClipBeforeTransform_DirectRoundCapLineCapsule_AndTransformedDirectRect()
    {
        // 1. Interleaved PushClipRect BEFORE PushTransform across DrawImageRect split.
        using (var backend = new MockWebGpuBackend())
        using (var host = new RaviaWebGpuHost(backend))
        {
            Assert.True(await host.InitializeAsync("ravia-canvas", 300f, 200f, 1f));
            byte[] rgba = new byte[32 * 32 * 4];
            Array.Fill(rgba, (byte)255);
            Assert.True(host.Images.TryStageRawRgba8OnUiThread(rgba, 32u, 32u, out ImageHandle img));
            host.MountRoot(new InterleavedClipBeforeTransformCanvas { ResidentImage = img });

            ReadOnlySpan<WebGpuPrimitiveInstance> insts = backend.LastInstances;
            int imgIdx = -1;
            int layer1Idx = -1;
            for (int i = 0; i < insts.Length; i++)
            {
                if ((insts[i].PackedMeta & 0x0Fu) != WebGpuPrimitiveInstance.KindImage) continue;
                uint tier = (insts[i].PackedMeta >> 24) & 0xFFu;
                if (tier == 0u && MathF.Abs(insts[i].Param0 - 5f) < 0.01f) imgIdx = i;
                else if (tier == 1u && imgIdx >= 0) { layer1Idx = i; break; }
            }

            Assert.True(imgIdx >= 0 && layer1Idx > imgIdx);
            // ImageRect sits at X = 4 + 100 = 104, while its ClipRect stays at push-time [0..50] (NOT [100..150])!
            Assert.Equal(104f, insts[imgIdx].RectX, 0.5f);
            Assert.Equal(0f, insts[imgIdx].ClipX, 0.5f);
            Assert.Equal(50f, insts[imgIdx].ClipWidth, 0.5f);

            // Layer 1 preamble MUST be PushClipRect (4+16=20B) BEFORE PushTransform (4+24=28B),
            // and closing pops MUST be PopTransform BEFORE PopClip (exact LIFO)!
            uint layer1Tex = FindStandaloneTextureIdForInstance(host.Emitter.DrawBatches, layer1Idx);
            Assert.NotEqual(0u, layer1Tex);
            Assert.True(backend.TryGetCanvasSurfaceEncodedBytes(layer1Tex, out ReadOnlySpan<byte> l1));
            Assert.Equal(5u, BinaryPrimitives.ReadUInt32LittleEndian(l1.Slice(8, 4)));
            Assert.Equal((byte)CanvasOp.PushClipRect, l1[WebGpuCanvas2DEncoder.HeaderBytes]);
            Assert.Equal((byte)CanvasOp.PushTransform, l1[WebGpuCanvas2DEncoder.HeaderBytes + 20]);
            // Last two records are 4-byte headers: PopTransform at length-8, PopClip at length-4!
            Assert.Equal((byte)CanvasOp.PopTransform, l1[^8]);
            Assert.Equal((byte)CanvasOp.PopClip, l1[^4]);
        }

        // 2. Direct-path round-cap Line (true WGSL capsule) & translated direct-path Rect.
        using (var backend = new MockWebGpuBackend())
        using (var host = new RaviaWebGpuHost(backend))
        {
            Assert.True(await host.InitializeAsync("ravia-canvas", 300f, 200f, 1f));
            host.MountRoot(new DirectPathLineAndTransformedCanvas());

            Assert.Equal(0, host.Emitter.CanvasSurfaceInstanceCount);
            Assert.Equal(3, host.Emitter.CanvasCommandInstanceCount);

            // Rotated+scaled (2x, 45deg) PushClipRoundedRect(60x40, r=6) must store unscaled half-extents (30, 20) & r=6!
            Assert.True(host.Emitter.CanvasClipCount >= 1);
            GpuRoundedClip rotClip = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, GpuRoundedClip>(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(
                    System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(in host.Emitter.CanvasClips, 1)))[0];
            Assert.Equal(30f, rotClip.HalfWidth, 0.25f);
            Assert.Equal(20f, rotClip.HalfHeight, 0.25f);
            Assert.Equal(6f, rotClip.RadiusTL, 0.1f);

            bool foundLine = false;
            bool foundRect = false;
            foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
            {
                if (inst.PackedFillColor == 0x22C55EFFu)
                {
                    foundLine = true;
                    Assert.Equal(0f, inst.Param0, 0.001f); // border width MUST be 0!
                    Assert.Equal(4f, inst.RadiiOrUv0, 0.01f);
                    Assert.Equal(4f, inst.RadiiOrUv1, 0.01f);
                    Assert.Equal(4f, inst.RadiiOrUv2, 0.01f);
                    Assert.Equal(4f, inst.RadiiOrUv3, 0.01f);
                    Assert.Equal(108f, inst.RectWidth, 0.1f); // 100 + 8 round-cap extension
                }
                else if (inst.PackedFillColor == 0xEF4444FFu)
                {
                    foundRect = true;
                    // Canvas #2 layout Y = 60, + rect Y = 5, + TranslateY = 15 -> 80; X = 10 + TranslateX = 40 -> 50!
                    Assert.Equal(50f, inst.RectX, 0.5f);
                    Assert.Equal(80f, inst.RectY, 0.5f);
                }
            }

            Assert.True(foundLine, "Expected direct-path round-cap Line instance.");
            Assert.True(foundRect, "Expected direct-path translated Rect instance.");
        }
    }

    private static uint FindStandaloneTextureIdForInstance(ReadOnlySpan<WebGpuDrawBatch> batches, int instanceIndex)
    {
        for (int i = 0; i < batches.Length; i++)
        {
            if (instanceIndex >= batches[i].FirstInstance && instanceIndex < batches[i].FirstInstance + batches[i].InstanceCount)
            {
                return batches[i].StandaloneImageId;
            }
        }

        return 0u;
    }
}
