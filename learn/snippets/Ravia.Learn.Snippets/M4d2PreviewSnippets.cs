using Ravia.Testing;

namespace Ravia.Learn.Snippets;

public static class M4d2PreviewSnippets
{
    [RaviaPreview(Name = "ProfileCardPreview", Group = "Cards", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateProfileCardPreview() => new M4cTestingExample();

    public static async Task RenderPreviewsInProcessAsync(string outputDirectory, CancellationToken ct = default)
    {
        PreviewRunManifest manifest = await RaviaPreviewRunner.RenderRegisteredAsync(
            new PreviewRunOptions
            {
                OutputDirectory = outputDirectory,
                ViewportsOverride = [PreviewViewportSpec.Phone, PreviewViewportSpec.Desktop],
                ThemesOverride = [RaviaThemeMode.Light, RaviaThemeMode.Dark],
                EmitRedlines = true,
                RunVisualLinter = true,
            },
            ct);

        _ = (manifest.TotalArtifacts, manifest.TotalLintViolations, manifest.TotalErrors);
    }
}
