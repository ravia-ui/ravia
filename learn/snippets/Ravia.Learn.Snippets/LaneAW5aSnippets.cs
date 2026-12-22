using Ravia.Bridge;
using Ravia.Web.Bridges;
using Ravia.WebGpu;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked documentation snippets for Lane A5a (M12a.1 WebGPU Atlas, Images, and Layout).</summary>
public static class LaneAW5aSnippets
{
    public sealed class AtlasHeroCard : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };

            b.OpenCol(in root, selfId.Value, 1u);
            Style title = Style.Default with
            {
                FontSize = 20f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            b.Text(in title, "Ravia WebGPU Atlas 🚀"u8, selfId.Value, 2u);
            b.CloseCol();
        }
    }

    public static async Task ConfigureBoundedWebGpuHostAsync()
    {
        var atlasOptions = new WebGpuAtlasOptions
        {
            InitialGlyphAtlasDimension = 1024,
            MaxGlyphAtlasDimension = 2048,
            InitialColorEmojiAtlasDimension = 512,
            MaxColorEmojiAtlasDimension = 1024,
            ImageShelfDimension = 2048,
            MaxStandaloneImageVramBytes = 48L * 1024L * 1024L,
            MaxStandaloneImageCount = 64,
        };

        var interop = new InMemoryBrowserInteropBridge();
        using var bridgeServices = new RaviaBridgeServices();
        bridgeServices.RegisterBrowserBridges(interop);

        using var backend = new MockWebGpuBackend(atlasOptions);
        using var host = new RaviaWebGpuHost(backend, bridgeServices, atlasOptions: atlasOptions);

        _ = host.RegisterFontFamily("Inter", "\"Inter\", system-ui, sans-serif");
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedTransparency: true));

        await host.InitializeAsync("ravia-canvas", width: 1280f, height: 720f, dpiScale: 2f);
        host.MountRoot<AtlasHeroCard>();
        _ = host.GetAtlasMetrics();
    }
}
