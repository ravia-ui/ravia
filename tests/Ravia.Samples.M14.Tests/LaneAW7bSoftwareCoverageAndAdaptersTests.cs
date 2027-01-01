using Ravia.Gpu;
using Ravia.Samples.M14.A;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW7bSoftwareCoverageAndAdaptersTests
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
                Padding = Edges.All(8f),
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

    private sealed class Full14OpCanvasScene : RaviaComponent
    {
        private readonly ImageHandle _imageHandle;
        private readonly CanvasPath _bezierPath;

        private static readonly CanvasPoint[] PolylineOpen =
        [
            new(14f, 150f),
            new(54f, 134f),
            new(96f, 156f),
            new(136f, 138f),
        ];

        private static readonly CanvasPoint[] PolylineClosed =
        [
            new(152f, 132f),
            new(192f, 132f),
            new(172f, 164f),
        ];

        private static readonly GradientSpec LinearGrad = GradientSpec.Linear(
            degrees: 135f,
            ColorToken.FromHexRgba(0x1D4ED8FFu),
            ColorToken.FromHexRgba(0x7C3AEDFFu));

        private static readonly GradientSpec StrokeGrad = GradientSpec.Linear(
            degrees: 90f,
            ColorToken.FromHexRgba(0x38BDF8FFu),
            ColorToken.FromHexRgba(0x22C55EFFu));

        public Full14OpCanvasScene(ImageHandle imageHandle)
        {
            _imageHandle = imageHandle;
            _bezierPath = new CanvasPath();
            _bezierPath.MoveTo(212f, 22f);
            _bezierPath.CubicTo(248f, 4f, 276f, 52f, 304f, 26f);
            _bezierPath.LineTo(304f, 76f);
            _bezierPath.LineTo(212f, 76f);
            _bezierPath.Close();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint nodeIdx, out _, out _, selfId.Value, 2u);

            ctx.PushClipRect(4f, 4f, 312f, 192f);
            ctx.PushClipRoundedRect(6f, 6f, 308f, 188f, 10f);

            ctx.FillRoundedRectGradient(
                14f,
                14f,
                92f,
                42f,
                Corners.All(8f),
                in LinearGrad,
                stroke: ColorToken.FromHexRgba(0xE2E8F0FFu),
                strokeWidth: 2f);

            ctx.DrawOval(
                122f,
                14f,
                68f,
                48f,
                fill: ColorToken.FromHexRgba(0xDC2626FFu),
                stroke: ColorToken.FromHexRgba(0xFDE047FFu),
                strokeWidth: 6f);

            ctx.DrawLine(14f, 72f, 106f, 72f, strokeWidth: 3f, color: ColorToken.FromHexRgba(0x38BDF8FFu), roundCaps: true);
            ctx.DrawDashedLine(
                14f,
                86f,
                106f,
                86f,
                strokeWidth: 3f,
                dashLength: 8f,
                gapLength: 4f,
                phase: 0f,
                color: ColorToken.FromHexRgba(0x22C55EFFu),
                roundCaps: true,
                haloColor: ColorToken.FromHexRgba(0x000000B0u),
                haloWidth: 1.5f);
            ctx.DrawDashedRect(
                14f,
                98f,
                92f,
                26f,
                radius: 6f,
                strokeWidth: 2f,
                dashLength: 6f,
                gapLength: 3f,
                phase: 0f,
                color: ColorToken.FromHexRgba(0xFACC15FFu),
                haloColor: ColorToken.FromHexRgba(0x00000090u));

            ctx.DrawPolyline(PolylineOpen, strokeWidth: 2.5f, color: ColorToken.FromHexRgba(0xF472B6FFu), roundCapsAndJoins: true);
            ctx.DrawPolyline(PolylineClosed, strokeWidth: 2f, color: ColorToken.FromHexRgba(0xA78BFAFFu), roundCapsAndJoins: true, closed: true);

            ctx.DrawPath(
                _bezierPath,
                fill: ColorToken.FromHexRgba(0x06B6D4FFu),
                stroke: ColorToken.FromHexRgba(0xF8FAFCFFu),
                strokeWidth: 3f,
                fillRule: CanvasFillRule.EvenOdd,
                cap: CanvasLineCap.Round,
                join: CanvasLineJoin.Round,
                opacity: 0.65f,
                blendMode: CanvasBlendMode.SrcOver);

            ctx.StrokePath(
                _bezierPath,
                strokeWidth: 2f,
                in StrokeGrad,
                cap: CanvasLineCap.Round,
                join: CanvasLineJoin.Round,
                blendMode: CanvasBlendMode.Screen);

            ctx.FillRect(122f, 76f, 36f, 36f, ColorToken.FromHexRgba(0x94A3B8FFu));
            ctx.FillRect(130f, 84f, 28f, 28f, ColorToken.FromHexRgba(0x38BDF8FFu), blendMode: CanvasBlendMode.Multiply);
            ctx.FillRect(166f, 76f, 28f, 28f, ColorToken.FromHexRgba(0x402060FFu), blendMode: CanvasBlendMode.Plus);

            if (_imageHandle.IsValid)
            {
                ctx.DrawImageRect(
                    _imageHandle,
                    dstX: 212f,
                    dstY: 92f,
                    dstWidth: 44f,
                    dstHeight: 44f,
                    cornerRadius: 6f,
                    opacity: 0.9f);
            }

            CanvasTransform xf = CanvasTransform.Translate(212f, 148f);
            ctx.PushTransform(in xf);
            ctx.DrawText(0f, 0f, 96f, fontSizePx: 13f, color: ColorToken.FromHexRgba(0xF8FAFCFFu), text: "Canvas 14"u8);
            ctx.PopTransform();

            ctx.PushClipRect(400f, 400f, 20f, 20f);
            ctx.FillRect(0f, 0f, 320f, 200f, ColorToken.FromHexRgba(0xFF00FFFFu));
            ctx.PopClip();

            ctx.PopClip();
            ctx.PopClip();
            b.CommitCanvasCommands(nodeIdx, ctx);
            b.EndCanvas();

            b.CloseCol();
        }
    }

    // Must-Fail #7: 0 B steady-state managed GC on <Canvas>+BiDi CPU loop & TryCreateWithReport + LaneAShowcasePage 960x620 SoftwareOnly.
    [Fact]
    public async Task LaneAW7b_MustFail7_ZeroGcSteadyState_AndShowcaseZeroWgpuInit()
    {
        // A. 0 B steady-state GC on 2D <Canvas> CPU RenderFrame + AcquireFrameLease + CopyRgba8Straight.
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        var swOpts = new RaviaSoftwareRendererOptions { Width = 320u, Height = 200u, PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul };
        using var sw = new RaviaSoftwareRenderer(in swOpts);
        byte[] copyBuf = new byte[sw.RequiredRgba8ByteLength];
        ThemePalette dark = ThemePalettes.Dark;
        var canvasScene = new Full14OpCanvasScene(default);
        var selfId = new ComponentId(1, 1);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            FrameBuilder b = arena.BeginFrame(320f, 200f, 1f);
            b.RenderOwned(canvasScene, selfId);
            if (sw.RenderFrame(context, arena, in dark, out _) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Canvas CPU render failed.");
            }

            if (sw.AcquireFrameLease(out RaviaCpuPixelLease lease) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Lease acquire failed.");
            }

            using (lease)
            {
                if (!lease.View.IsValid)
                {
                    throw new InvalidOperationException("Invalid lease view.");
                }
            }

            if (sw.CopyRgba8Straight(copyBuf, out _, out _) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("CopyRgba8Straight failed.");
            }
        }, warmupIterations: 3, measuredIterations: 20, label: "LaneAW7b Canvas CPU render/lease/copy zero-GC");

        // B. 0 B managed GC on TryCreateWithReport failure report path.
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
            RaviaStatus status = RaviaHeadlessRenderer.TryCreateWithReport(
                64u,
                64u,
                RaviaSurfaceFlags.ForceSystemSoftwareAdapter,
                attempts,
                out RaviaGpuSelectionReport report,
                out RaviaHeadlessRenderer? renderer);
            if (status != RaviaStatus.Unsupported || renderer is not null || report.AttemptCount != 1u)
            {
                throw new InvalidOperationException("Unexpected ForceSystemSoftwareAdapter probe result.");
            }
        }, warmupIterations: 2, measuredIterations: 10, label: "LaneAW7b TryCreateWithReport zero-GC");

        // C. LaneAShowcasePage under SoftwareOnly (960x620): VisualLinter-clean, 0 idle, 0 wgpu init until button click.
        using RaviaTestHost host = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });

        Assert.False(host.RendererInfo.WgpuInitialized);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, host.RendererInfo.ActiveBackend);
        host.AssertNoVisualIssues();
        await host.WaitForSettledAsync();
        host.AssertIdleZeroRenders();

        Assert.NotNull(await host.FindByKeyAsync("lane-a-status"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-badge"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-w7b-canvas"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-bidi-richtext"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-probe-btn"));

        UiElementRef? probeBefore = await host.FindByKeyAsync("lane-a-probe-readout");
        Assert.NotNull(probeBefore);
        Assert.Contains("Not probed", probeBefore.Text ?? string.Empty, StringComparison.Ordinal);

        // Explicit button click invokes TryCreateWithReport and updates readout.
        await host.TapAsync(UiTarget.ByKey("lane-a-probe-btn"));
        UiElementRef? probeAfter = await host.FindByKeyAsync("lane-a-probe-readout");
        Assert.NotNull(probeAfter);
        Assert.Contains("Default=Ok", probeAfter.Text ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("SysSW=Unsupported", probeAfter.Text ?? string.Empty, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-a-fit-toggle"));
        await host.TapAsync(UiTarget.ByKey("lane-a-capture-btn"));
        UiElementRef? snap = await host.FindByKeyAsync("lane-a-snapshot-readout");
        Assert.NotNull(snap);
        Assert.Contains("Gen=1", snap.Text ?? string.Empty, StringComparison.Ordinal);
    }

    // Must-Fail #8: O(1) Light<->Dark theme swap triggers clean full CPU redraw & GPU showcase non-regression.
    [Fact]
    public async Task LaneAW7b_MustFail8_ThemeSwapFullRedraw_AndGpuShowcaseNonRegression()
    {
        using RaviaTestHost cpuHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });
        cpuHost.SetTheme(ThemePalettes.Light);
        RgbaImage lightShot = await cpuHost.CaptureScreenshotAsync();
        cpuHost.SetTheme(ThemePalettes.Dark);
        RgbaImage darkShot = await cpuHost.CaptureScreenshotAsync();

        int changed = 0;
        for (int i = 0; i < lightShot.Pixels.Length; i += 4)
        {
            if (Math.Abs(lightShot.Pixels[i] - darkShot.Pixels[i]) > 16)
            {
                changed++;
            }
        }

        Assert.True(changed > 100_000, $"Expected O(1) Light->Dark theme swap to redraw >100k pixels, got {changed}");

        // GPU non-regression smoke on LaneAShowcasePage.
        using RaviaTestHost gpuHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            EnableGpuRendering = true,
            RendererMode = RaviaRendererMode.HardwareOnly,
        });
        Assert.True(gpuHost.RendererInfo.WgpuInitialized);
        gpuHost.AssertNoVisualIssues();
        RgbaImage gpuShot = await gpuHost.CaptureScreenshotAsync();
        Assert.Equal(960, gpuShot.Width);
        Assert.Equal(620, gpuShot.Height);
    }
}
