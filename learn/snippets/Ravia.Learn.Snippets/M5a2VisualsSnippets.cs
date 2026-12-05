using Ravia.Gpu;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets demonstrating M5a.2 gradients, focal crops, SvgImage, and RaviaOffscreenRenderer.</summary>
public static class M5a2VisualsSnippets
{
    public static void RenderGradientAndCroppedImage(
        ref FrameBuilder b,
        in ImageSource photoSource,
        ComponentId selfId)
    {
        Style card = Style.Default with
        {
            Width = Dimension.Px(320f),
            BorderRadius = Corners.All(16f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        uint cardNode = b.OpenBox(in card, selfId.Value, 200u);
        GradientSpec grad = GradientSpec.Linear(
            135f,
            ColorToken.FromTheme(ThemeColorId.Accent, alphaScale: 204),
            ColorToken.FromTheme(ThemeColorId.Transparent));
        b.AttachNodeVisuals(cardNode, customAspectRatio: 21f / 9f, hasCustomAspectRatio: true, in grad, hasGradient: true);

        Style imgStyle = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
        ImageCrop crop = ImageCrop.FromAlignment(alignX: 0.4f, alignY: -0.2f, zoom: 1.6f);
        _ = b.Image(in imgStyle, in photoSource, in crop, ImageFit.Cover, default, selfId.Value, 201u);

        b.CloseBox();
    }

    public static StyleOverride BuildRotatedGradientOverride() =>
        StyleOverride.Empty
            .WithAspectRatio(16f / 10f)
            .WithRotationDegrees(15f)
            .WithScale(-1f, 1f)
            .WithGradient(GradientSpec.Radial(
                ColorToken.FromHexRgba(0x3B82F6FFu),
                ColorToken.FromHexRgba(0xEC489900u)));

    public static void ExportOffscreenPng(RaviaComponent page, string outputPath)
    {
        using RaviaOffscreenRenderer renderer = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 1200, height: 630, dpiScale: 2f, theme: ThemePalettes.Dark));
        using RaviaEncodedImage png = renderer.RenderComponentToPng(page);
        png.SaveToFile(outputPath);
    }
}
