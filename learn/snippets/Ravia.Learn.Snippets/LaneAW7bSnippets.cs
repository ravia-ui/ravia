using Ravia.Gpu;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Ravia Learn snippets for Wave 7B (<c>A7b</c> / <c>M14a.2</c>): bounded
/// multi-adapter GPU probing, <see cref="RaviaOffscreenRenderer"/> <c>Auto</c> fallback to built-in
/// CPU rendering, and 2D <c>&lt;Canvas&gt;</c> CPU snapshot capture.
/// </summary>
public static class LaneAW7bSnippets
{
    private sealed class SampleCanvasCard : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(140f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(120f),
                Overflow = OverflowMode.Clip,
                BorderRadius = Corners.All(8f),
            };
            CanvasDrawContext canvas = b.BeginCanvas(in canvasStyle, out uint canvasNode, out _, out _, selfId.Value, 2u);
            canvas.FillRect(0f, 0f, 220f, 120f, ColorToken.FromHexRgba(0x0F172AFFu));
            canvas.DrawOval(
                18f,
                18f,
                84f,
                84f,
                fill: ColorToken.FromHexRgba(0x2563EBFFu),
                stroke: ColorToken.FromHexRgba(0x93C5FDFFu),
                strokeWidth: 3f);
            canvas.DrawDashedLine(
                114f,
                32f,
                204f,
                32f,
                strokeWidth: 2.5f,
                dashLength: 8f,
                gapLength: 4f,
                phase: 0f,
                color: ColorToken.FromHexRgba(0x22C55EFFu));
            canvas.DrawText(
                114f,
                60f,
                96f,
                fontSizePx: 13f,
                color: ColorToken.FromHexRgba(0xF8FAFCFFu),
                text: "CPU 2D Canvas"u8);
            b.CommitCanvasCommands(canvasNode, canvas);
            b.EndCanvas();

            b.CloseCol();
        }
    }

    #region w7b-adapter-probe-report
    public static (RaviaStatus Status, RaviaGpuSelectionReport Report, uint AttemptCount) ProbeHeadlessGpuAdapters()
    {
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaStatus status = RaviaHeadlessRenderer.TryCreateWithReport(
            width: 128u,
            height: 128u,
            flags: RaviaSurfaceFlags.None,
            attemptsOut: attempts,
            out RaviaGpuSelectionReport report,
            out RaviaHeadlessRenderer? renderer);
        using (renderer)
        {
            return (status, report, report.AttemptCount);
        }
    }
    #endregion

    #region w7b-offscreen-auto-fallback
    public static (RaviaRendererBackendKind Backend, byte[] PngBytes) RenderOffscreenWithAutoFallback()
    {
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 240u,
            height: 140u,
            dpiScale: 1f,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.Auto,
            forceSystemSoftwareAdapter: true));

        using RaviaEncodedImage png = offscreen.RenderComponentToPng(new SampleCanvasCard());
        return (offscreen.RendererInfo.ActiveBackend, png.AsSpan().ToArray());
    }
    #endregion

    #region w7b-canvas-cpu-capture
    public static async Task<RgbaImage> CaptureCanvasOnBuiltInCpuAsync()
    {
        using RaviaTestHost host = RaviaTestHost.Create(new SampleCanvasCard(), new RaviaTestHostOptions
        {
            LogicalWidth = 240f,
            LogicalHeight = 140f,
            DpiScale = 1f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });

        return await host.CaptureScreenshotAsync();
    }
    #endregion
}
