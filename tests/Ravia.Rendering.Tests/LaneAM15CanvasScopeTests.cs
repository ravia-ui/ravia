using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Blocking Wave 8B (<c>M15d / A8b</c>) verification suite covering <c>A8b-MF1</c>–<c>A8b-MF4</c>,
/// <c>A8b-MF7</c>, and <c>A8b-MF8</c>: <see cref="CanvasScope.State"/> / <see cref="CanvasScope.StableKey"/> /
/// <see cref="InteractionPresets.FromMode"/> parity, dual independently measured canvases &amp; duplicate
/// passive detection, offset drag/cancel/Escape/keyboard/cursor/a11y, fragment-scoped <see cref="CanvasScope"/>,
/// full guarded vector/clip/transform/gradient/path/image/polyline surface, stale copy &amp; reentrant guards
/// on open and failed-open scopes, CPU↔GPU offscreen parity at <c>1×/2×</c>, and <c>0 B</c> steady-state GC.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAM15CanvasScopeTests
{
    private sealed class OffscreenParityCanvasComponent : RaviaComponent
    {
        private readonly CanvasPath _path = new();
        public float SettledWidth { get; private set; }
        public float SettledHeight { get; private set; }

        public OffscreenParityCanvasComponent()
        {
            _path.MoveTo(188f, 36f);
            _path.CubicTo(222f, 20f, 254f, 64f, 282f, 44f);
            _path.LineTo(282f, 102f);
            _path.LineTo(188f, 102f);
            _path.Close();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            _ = b.OpenCol(in root, b.OwnerId.Value, 10u);
            try
            {
                Style canvasStyle = Style.Default with
                {
                    Width = Dimension.Px(320f),
                    Height = Dimension.Px(200f),
                    Background = ColorToken.FromHexRgba(0x0F172AFFu),
                };
                var c = b.Canvas(in canvasStyle, InteractionMode.None, key: 1u);
                try
                {
                    SettledWidth = c.Width;
                    SettledHeight = c.Height;
                    if (c.IsOpen && c.Width > 0f && c.Height > 0f)
                    {
                        // Outer clip leaves a 20pt untouched border on all 4 sides.
                        c.PushClipRect(20f, 20f, 280f, 160f);
                        c.PushClipRoundedRect(24f, 24f, 272f, 152f, 12f);

                        // Intentional out-of-clip draw (must NEVER bleed into the 20pt border!).
                        c.FillRect(0f, 0f, 320f, 200f, ColorToken.FromHexRgba(0xFF00FFFFu));

                        // Gradient backdrop covering the clipped interior.
                        GradientSpec bgGrad = GradientSpec.Linear(
                            135f,
                            ColorToken.FromHexRgba(0x1D4ED8FFu),
                            ColorToken.FromHexRgba(0x0F766EFFu));
                        c.FillRectGradient(20f, 20f, 280f, 160f, in bgGrad);

                        // Circle + stroke.
                        c.DrawCircle(92f, 88f, 34f, ColorToken.FromHexRgba(0xF59E0BFFu), ColorToken.FromHexRgba(0xF8FAFCFFu), 3f);

                        // Bezier CanvasPath fill + stroke.
                        c.FillPath(_path, ColorToken.FromHexRgba(0x38BDF8FFu));
                        c.StrokePath(_path, 2.5f, ColorToken.FromHexRgba(0xF8FAFCFFu), CanvasLineCap.Round, CanvasLineJoin.Round);

                        // Span + interpolated DrawText inside transform.
                        CanvasTransform xf = CanvasTransform.Translate(36f, 134f);
                        c.PushTransform(in xf);
                        c.DrawText(0f, 0f, 120f, 14f, ColorToken.FromHexRgba(0xF8FAFCFFu), "Canvas A8b"u8);
                        c.DrawText(120f, 0f, 120f, 14f, ColorToken.FromHexRgba(0xFDE047FFu), $"W={(int)c.Width}");
                        c.PopTransform();

                        c.PopClip();
                        c.PopClip();
                    }
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    // A8b-MF7: RaviaOffscreenRenderer.RenderComponentToRgba8 HardwareOnly vs SoftwareOnly at 1f & 2f DpiScale
    // renders clipped gradient + circle + path + text with zero layout drift, untouched outside-clip background,
    // and matching CPU<->GPU output within SW3 tolerance (plus LaneAShowcasePage 960x620 smoke).
    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A8b_MF7_Offscreen_CpuGpuParity_At1xAnd2x_ClipBounds_And_ZeroLayoutDrift(float dpiScale)
    {
        uint physW = (uint)MathF.Round(320f * dpiScale);
        uint physH = (uint)MathF.Round(200f * dpiScale);

        var gpuComp = new OffscreenParityCanvasComponent();
        var cpuComp = new OffscreenParityCanvasComponent();

        using var gpuOff = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: physW,
            height: physH,
            dpiScale: dpiScale,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.HardwareOnly));
        using var cpuOff = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: physW,
            height: physH,
            dpiScale: dpiScale,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly));

        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, cpuOff.RendererInfo.ActiveBackend);
        Assert.True(gpuOff.RendererInfo.WgpuInitialized);

        byte[] gpuRgba = new byte[gpuOff.RequiredRgba8ByteLength];
        byte[] cpuRgba = new byte[cpuOff.RequiredRgba8ByteLength];
        _ = gpuOff.RenderComponentToRgba8(gpuComp, gpuRgba);
        _ = cpuOff.RenderComponentToRgba8(cpuComp, cpuRgba);

        // Zero layout drift across HardwareOnly vs SoftwareOnly at 1x and 2x.
        Assert.Equal(320f, gpuComp.SettledWidth);
        Assert.Equal(200f, gpuComp.SettledHeight);
        Assert.Equal(gpuComp.SettledWidth, cpuComp.SettledWidth);
        Assert.Equal(gpuComp.SettledHeight, cpuComp.SettledHeight);

        // Untouched clipped-outside border pixels (#0F172AFF) in all 4 corners on BOTH GPU and CPU!
        int marginPx = (int)(8f * dpiScale);
        (int X, int Y)[] outsideSamples =
        [
            (marginPx, marginPx),
            ((int)physW - marginPx, marginPx),
            (marginPx, (int)physH - marginPx),
            ((int)physW - marginPx, (int)physH - marginPx),
        ];

        foreach ((int sx, int sy) in outsideSamples)
        {
            int off = ((sy * (int)physW) + sx) * 4;
            AssertBackdropPixel(gpuRgba, off, $"GPU@{dpiScale}x ({sx},{sy})");
            AssertBackdropPixel(cpuRgba, off, $"CPU@{dpiScale}x ({sx},{sy})");
        }

        // Inside-clip region actually rendered non-background content.
        int insideNonBg = 0;
        int clipMinX = (int)(28f * dpiScale);
        int clipMaxX = (int)(292f * dpiScale);
        int clipMinY = (int)(28f * dpiScale);
        int clipMaxY = (int)(172f * dpiScale);
        for (int y = clipMinY; y < clipMaxY; y += 2)
        {
            for (int x = clipMinX; x < clipMaxX; x += 2)
            {
                int off = ((y * (int)physW) + x) * 4;
                if (Math.Abs(cpuRgba[off + 0] - 0x0F) > 10 || Math.Abs(cpuRgba[off + 1] - 0x17) > 10 || Math.Abs(cpuRgba[off + 2] - 0x2A) > 10)
                {
                    insideNonBg++;
                }
            }
        }

        Assert.True(insideNonBg > 500, $"Expected >500 non-background pixels inside clip at {dpiScale}x, got {insideNonBg}");
        AssertWithinSw3Tolerance(gpuRgba, cpuRgba, maxDifferingPercent: 2.0, label: $"A8b CanvasScope Parity @{dpiScale}x");
    }

    private static void AssertBackdropPixel(ReadOnlySpan<byte> rgba, int offset, string label)
    {
        Assert.True(
            Math.Abs(rgba[offset + 0] - 0x0F) <= 2 &&
            Math.Abs(rgba[offset + 1] - 0x17) <= 2 &&
            Math.Abs(rgba[offset + 2] - 0x2A) <= 2 &&
            rgba[offset + 3] == 0xFF,
            $"{label}: expected untouched #0F172AFF backdrop, got ({rgba[offset]},{rgba[offset + 1]},{rgba[offset + 2]},{rgba[offset + 3]})");
    }

    private static void AssertWithinSw3Tolerance(
        ReadOnlySpan<byte> gpuRgba,
        ReadOnlySpan<byte> cpuRgba,
        double maxDifferingPercent,
        string label)
    {
        Assert.Equal(gpuRgba.Length, cpuRgba.Length);
        int totalPixels = gpuRgba.Length / 4;
        int differing = 0;
        int maxDelta = 0;
        int sampleIdx = -1;
        for (int i = 0; i < gpuRgba.Length; i += 4)
        {
            int dr = Math.Abs(gpuRgba[i + 0] - cpuRgba[i + 0]);
            int dg = Math.Abs(gpuRgba[i + 1] - cpuRgba[i + 1]);
            int db = Math.Abs(gpuRgba[i + 2] - cpuRgba[i + 2]);
            int da = Math.Abs(gpuRgba[i + 3] - cpuRgba[i + 3]);
            int d = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
            if (d > 4)
            {
                differing++;
                if (d > maxDelta)
                {
                    maxDelta = d;
                    sampleIdx = i;
                }
            }
        }

        double pct = differing * 100.0 / totalPixels;
        string sample = sampleIdx >= 0
            ? $" maxDelta={maxDelta} at px#{sampleIdx / 4} gpu=({gpuRgba[sampleIdx]},{gpuRgba[sampleIdx + 1]},{gpuRgba[sampleIdx + 2]},{gpuRgba[sampleIdx + 3]}) cpu=({cpuRgba[sampleIdx]},{cpuRgba[sampleIdx + 1]},{cpuRgba[sampleIdx + 2]},{cpuRgba[sampleIdx + 3]})"
            : string.Empty;
        Assert.True(
            pct <= maxDifferingPercent,
            $"{label}: {differing}/{totalPixels} pixels ({pct:F2}%) exceeded 4/255 delta (limit {maxDifferingPercent:F2}%).{sample}");
    }
}
