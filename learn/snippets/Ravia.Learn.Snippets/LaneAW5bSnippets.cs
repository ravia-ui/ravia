using Ravia.WebGpu;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked documentation snippets for Lane A5b (<c>M12a.2</c>):
/// <c>RaviaWebGpuHost</c> 2D <c>&lt;Canvas&gt;</c> vector cache, shared <c>InteractionController</c>,
/// hidden browser IME &amp; clipboard dispatch, and <c>device.lost</c> / <c>visibilitychange</c> lifecycle recovery.
/// </summary>
public static class LaneAW5bSnippets
{
    public sealed class InteractiveVectorCanvasCard : RaviaComponent
    {
        private readonly CanvasPath _curve = CreateCurve();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(360f),
                Height = Dimension.Px(160f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderRadius = Corners.All(12f),
            };
            CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint canvasNode, out _, out _, selfId.Value, 2u);
            GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.FromHexRgba(0x7C3AEDFFu));
            ctx.FillPath(_curve, in grad);
            ctx.DrawText(16f, 16f, 240f, 14f, ColorToken.FromTheme(ThemeColorId.TextPrimary), "WebGPU 2D Canvas"u8);
            b.CommitCanvasCommands(canvasNode, ctx);
            b.EndCanvas();

            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(360f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            b.TextInput(in inputStyle, placeholderUtf8: "Type or compose..."u8, componentId: selfId.Value, stableKey: 3u, eventSlotId: 1);
            b.CloseCol();
        }

        private static CanvasPath CreateCurve()
        {
            var p = new CanvasPath();
            p.MoveTo(16f, 120f);
            p.CubicTo(90f, 24f, 240f, 140f, 340f, 44f);
            p.LineTo(340f, 140f);
            p.LineTo(16f, 140f);
            p.Close();
            return p;
        }
    }

    public static async Task RunInteractiveWebGpuHostAsync()
    {
        var atlasOptions = new WebGpuAtlasOptions
        {
            MaxCanvasSurfaceCount = 16,
            MaxCanvasSurfaceVramBytes = 16L * 1024 * 1024,
        };

        using var backend = new MockWebGpuBackend(atlasOptions);
        using var host = new RaviaWebGpuHost(backend, atlasOptions: atlasOptions);
        await host.InitializeAsync("ravia-webgpu-canvas", width: 960f, height: 640f, dpiScale: 2f);
        host.MountRoot<InteractiveVectorCanvasCard>();

        // Shared InteractionController + IME + Clipboard dispatch (0 B steady-state GC):
        _ = host.DispatchPointerMove(120f, 96f);
        _ = host.DispatchWheel(120f, 96f, 0f, 48f, precise: true);
        _ = host.DispatchPointerDown(120f, 204f);
        _ = host.DispatchPointerUp(120f, 204f);
        _ = host.DispatchTextInput("a"u8);
        _ = host.DispatchImeSetMarkedText("にほん"u8, selectedLocationUtf16: 3, selectedLengthUtf16: 0);
        _ = host.DispatchImeCommitText("日本"u8);

        Span<byte> clip = stackalloc byte[256];
        _ = host.TryCopyFocusedSelectionUtf8(clip, out _);
        _ = host.TryCutFocusedSelectionUtf8(clip, out _);
        _ = host.RenderFrame();

        // Lifecycle recovery & background VRAM purge:
        host.NotifyVisibilityChanged(isVisible: false);
        host.NotifyVisibilityChanged(isVisible: true);
        host.NotifyDeviceLost("driver-reset");
        host.NotifyDeviceRestored();
        _ = host.GetCanvasSurfaceMetrics();
    }
}
