using Ravia.Gpu;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Ravia Learn snippets for Wave 7A (<c>A7a</c> / <c>M14a.1</c>): built-in
/// <c>tiny-skia</c> CPU software renderer capability query, zero-<c>wgpu</c> headless capture,
/// and CPU-only zero-LOH offscreen PNG export.
/// </summary>
public static class LaneAW7aSnippets
{
    private sealed class SampleSoftwareCard : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(160f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderRadius = Corners.All(12f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);
            Style title = Style.Default with
            {
                FontSize = 16f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in title, "Ravia CPU Renderer"u8, selfId.Value, 2u);
            b.CloseCol();
        }
    }

    #region w7a-software-capability-query
    public static bool IsBuiltInSoftwareRendererAvailable()
    {
        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        return caps.IsSoftwareCompiled
            && caps.MaxCpuWidth >= 960u
            && caps.MaxCpuBufferMiB >= 128u;
    }
    #endregion

    #region w7a-software-headless-capture
    public static async Task<RgbaImage> CaptureSoftwareOnlySceneAsync()
    {
        using RaviaTestHost host = RaviaTestHost.Create(new SampleSoftwareCard(), new RaviaTestHostOptions
        {
            LogicalWidth = 320f,
            LogicalHeight = 160f,
            DpiScale = 1f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });

        // host.RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu
        // host.RendererInfo.WgpuInitialized == false
        return await host.CaptureScreenshotAsync();
    }
    #endregion

    #region w7a-offscreen-software-export
    public static byte[] ExportComponentToPngOnCpu()
    {
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 320u,
            height: 160u,
            dpiScale: 1f,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly));

        using RaviaEncodedImage png = offscreen.RenderComponentToPng(new SampleSoftwareCard());
        return png.AsSpan().ToArray();
    }
    #endregion
}
