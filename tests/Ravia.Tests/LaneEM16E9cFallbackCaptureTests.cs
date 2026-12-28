using Ravia.Samples.M16.Web;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Renders the <c>m16-global-styling</c> view with its generated providers and checks real pixels.
/// Set <c>RAVIA_M16_CAPTURE_DIR</c> to also write the images used in <c>doc/benchmarks/m16.md</c>.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM16E9cFallbackCaptureTests
{
    /// <summary>
    /// Glass without its effect keeps at least alpha 240 of 255 on every native renderer, an engine rule set in A9c and
    /// asserted by <c>LaneAM16StylePerformanceTests</c>. High contrast raises it to 255 on the CPU, while the native GPU
    /// keeps 240 (decision D3).
    /// </summary>
    private const double DegradedBackdropShare = 15.0 / 255.0;

    [Theory]
    [InlineData("Default", false)]
    [InlineData("Glass", false)]
    [InlineData("Compact", false)]
    [InlineData("Default", true)]
    [InlineData("Glass", true)]
    [InlineData("Compact", true)]
    public async Task EachSystem_IsReadableOnGpuAndCpu(string system, bool cpu)
    {
        using RaviaTestHost host = CreateHost(system, cpu, ColorScheme.Dark);
        await host.WaitForSettledAsync();
        RgbaImage image = await host.CaptureScreenshotAsync();
        Save(image, $"{system}-{(cpu ? "cpu" : "gpu")}");
        if (cpu)
        {
            host.AssertNoWgpuInitialized();
            if (system == "Glass")
            {
                await AssertGlassIsSolidAsync(host, image, DegradedBackdropShare);
            }
        }

        host.AssertNoVisualIssues();
    }

    [Fact]
    public async Task Glass_OnCpu_IsSolidAndReadableInTheLightScheme()
    {
        using RaviaTestHost host = CreateHost("Glass", cpu: true, ColorScheme.Light);
        await host.WaitForSettledAsync();
        await AssertGlassIsSolidAsync(host, await host.CaptureScreenshotAsync(), DegradedBackdropShare);
        host.AssertNoWgpuInitialized();
        host.AssertNoVisualIssues();
    }

    /// <summary>Proves that the pixel check above can fail: live glass is translucent.</summary>
    [Fact]
    public async Task SolidCheck_RejectsLiveGlass()
    {
        using RaviaTestHost host = CreateHost("Glass", cpu: false, ColorScheme.Dark);
        await host.WaitForSettledAsync();
        RgbaImage image = await host.CaptureScreenshotAsync();
        _ = await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => AssertGlassIsSolidAsync(host, image, DegradedBackdropShare));
    }

    [Theory]
    [InlineData(false, ColorScheme.Dark)]
    [InlineData(false, ColorScheme.Light)]
    [InlineData(true, ColorScheme.Dark)]
    [InlineData(true, ColorScheme.Light)]
    public async Task Glass_WithReducedTransparency_IsOpaqueAndReadable(bool cpu, ColorScheme scheme)
    {
        using RaviaTestHost host = CreateHost("Glass", cpu, scheme);
        await host.WaitForSettledAsync();
        await AssertLayoutUnchangedAsync(host, new AccessibilityPreferences(prefersReducedTransparency: true, systemColorScheme: ToSystem(scheme)));
        ReducedTransparencyReport report = await host.AssertReducedTransparencyFallbackAsync();
        Assert.True(report.DegradedSurfaceNodeCount > 0, "No glass node was degraded, so the check proved nothing.");
        Save(report.FallbackScreenshot, $"Glass-reduced-transparency-{scheme}-{(cpu ? "cpu" : "gpu")}");
        await AssertGlassIsSolidAsync(host, report.FallbackScreenshot, DegradedBackdropShare);
        if (cpu)
        {
            host.AssertNoWgpuInitialized();
        }
    }

    [Theory]
    [InlineData(false, ColorScheme.Dark)]
    [InlineData(false, ColorScheme.Light)]
    [InlineData(true, ColorScheme.Dark)]
    [InlineData(true, ColorScheme.Light)]
    public async Task Glass_WithHighContrast_IsOpaqueAndReadable(bool cpu, ColorScheme scheme)
    {
        using RaviaTestHost host = CreateHost("Glass", cpu, scheme);
        await host.WaitForSettledAsync();
        await AssertLayoutUnchangedAsync(host, new AccessibilityPreferences(prefersHighContrast: true, systemColorScheme: ToSystem(scheme)));
        RgbaImage image = await host.CaptureScreenshotAsync();
        Save(image, $"Glass-high-contrast-{scheme}-{(cpu ? "cpu" : "gpu")}");

        await AssertGlassIsSolidAsync(host, image, cpu ? 0.0 : DegradedBackdropShare);
        if (cpu)
        {
            host.AssertNoWgpuInitialized();
        }

        host.AssertNoVisualIssues();
    }

    /// <summary>
    /// Theme colors are close to each other, so a pixel on the normal page cannot tell 80 % opacity from 94 %. A black and a
    /// white page can: what differs between them is exactly what shows through.
    /// </summary>
    [Theory]
    [InlineData(true, "none")]
    [InlineData(true, "reduced transparency")]
    [InlineData(true, "high contrast")]
    [InlineData(false, "reduced transparency")]
    [InlineData(false, "high contrast")]
    public async Task GlassFallback_ShowsAtMostTheAllowedShareOfThePage(bool cpu, string preference)
    {
        // Alpha 240 lets exactly 15 of 255 levels through. A fully solid fill looks the same on both pages.
        int allowed = cpu && preference == "high contrast" ? 0 : 15;
        foreach ((string label, int levels) in await MeasureBackdropLevelsAsync(cpu, preference))
        {
            Assert.True(levels <= allowed, $"{label}: {levels} of 255 levels of the page show through, allowed {allowed}.");
        }
    }

    /// <summary>Proves that the measurement above sees translucency: live glass has a 40 % fill.</summary>
    [Fact]
    public async Task LiveGlass_ShowsThePageBehindIt()
    {
        foreach ((string label, int levels) in await MeasureBackdropLevelsAsync(cpu: false, "none"))
        {
            Assert.True(levels > 77, $"{label}: only {levels} of 255 levels of the page show through live glass.");
        }
    }

    private static async Task<List<(string Label, int Levels)>> MeasureBackdropLevelsAsync(bool cpu, string preference)
    {
        string[] labels = ["p:surface", "p:acme-panel"];
        var pixels = new List<(byte R, byte G, byte B, byte A)>();
        foreach (uint page in new[] { 0x000000FFu, 0xFFFFFFFFu })
        {
            using RaviaTestHost host = CreateHost("Glass", cpu, ColorScheme.Dark, ColorToken.FromHexRgba(page));
            await host.WaitForSettledAsync();
            if (preference != "none")
            {
                var preferences = new AccessibilityPreferences(
                    prefersReducedTransparency: preference == "reduced transparency",
                    prefersHighContrast: preference == "high contrast",
                    systemColorScheme: SystemColorScheme.Dark);
                _ = host.SetAccessibilityPreferences(in preferences);
                _ = host.PumpAndSettle();
            }

            RgbaImage image = await host.CaptureScreenshotAsync();
            foreach (string label in labels)
            {
                UiElementRef element = (await host.FindByAriaLabelAsync(label))!;
                pixels.Add(image.ReadPixel(
                    (int)(element.Bounds.X + (element.Bounds.Width * 0.5f)),
                    (int)(element.Bounds.Y + (element.Bounds.Height * 0.5f))));
            }
        }

        var levels = new List<(string, int)>();
        for (int i = 0; i < labels.Length; i++)
        {
            (byte r, byte g, byte b, _) = pixels[i];
            (byte wr, byte wg, byte wb, _) = pixels[i + labels.Length];
            levels.Add((labels[i], Math.Max(Math.Abs(wr - r), Math.Max(Math.Abs(wg - g), Math.Abs(wb - b)))));
        }

        return levels;
    }

    /// <summary>
    /// Glass that loses its effect becomes a nearly solid fill of its own tint, so a fixed white tint hides light text in the
    /// dark scheme. Shipped styles must tint with a theme color, which changes with the scheme.
    /// </summary>
    [Theory]
    [InlineData("templates/Ravia.Templates/content/ravia-styled/RaviaStyledApp/Styles/Glass.ravia.css")]
    [InlineData("src/Ravia.Cli/Commands/StylesTemplates.cs")]
    [InlineData("learn/snippets/Ravia.Learn.Snippets/Styles/Glass.ravia.css")]
    [InlineData("samples/Ravia.Samples.M16/Fixtures/Styles/Glass.ravia.css")]
    [InlineData("samples/Ravia.Samples.M16.Web/Styles/Glass.ravia.css")]
    [InlineData("tests/Ravia.M16.CleanFeed/StyledConsumerApp/Styles/Glass.ravia.css")]
    public void ShippedGlassStyles_TintWithAThemeColor(string relativePath)
    {
        string css = File.ReadAllText(Path.Combine(FindRepositoryRoot(), relativePath));
        Assert.Matches(@"@apply backdrop-glass-md[^;]*\bbg-surface/\d+", css);
        Assert.DoesNotMatch(@"background:\s*#[0-9A-Fa-f]{6}(?!FF)[0-9A-Fa-f]{2}\s*;", css);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("RaviaUi.slnx was not found above the test directory.");
    }

    private static async Task AssertGlassIsSolidAsync(RaviaTestHost host, RgbaImage image, double backdropShare)
    {
        ThemePalette palette = host.Controller.ActivePalette;
        ThemeColorRgba fill = palette.GetColor(ThemeColorId.Surface);
        ThemeColorRgba behind = palette.GetColor(ThemeColorId.AppBackground);
        foreach (string label in new[] { "p:surface", "p:acme-panel" })
        {
            UiElementRef element = (await host.FindByAriaLabelAsync(label))!;
            int x = (int)(element.Bounds.X + (element.Bounds.Width * 0.5f));
            int y = (int)(element.Bounds.Y + (element.Bounds.Height * 0.5f)); // clear of the inner shadow at the edge
            (byte r, byte g, byte b, byte a) = image.ReadPixel(x, y);
            Assert.Equal(255, a);
            AssertMostlyFill(r, fill.R, behind.R, backdropShare, label);
            AssertMostlyFill(g, fill.G, behind.G, backdropShare, label);
            AssertMostlyFill(b, fill.B, behind.B, backdropShare, label);
        }
    }

    /// <summary>Applies the preferences and checks that no box moved or changed size.</summary>
    private static async Task AssertLayoutUnchangedAsync(RaviaTestHost host, AccessibilityPreferences preferences)
    {
        string[] labels = ["p:btn-local", "p:btn-primary", "p:btn-scoped", "p:acme-local", "p:acme-meter", "p:surface", "p:acme-panel", "p:slider"];
        var before = new List<object>();
        foreach (string label in labels)
        {
            before.Add((await host.FindByAriaLabelAsync(label))!.Bounds);
        }

        _ = host.SetAccessibilityPreferences(in preferences);
        _ = host.PumpAndSettle();
        for (int i = 0; i < labels.Length; i++)
        {
            Assert.Equal(before[i], (await host.FindByAriaLabelAsync(labels[i]))!.Bounds);
        }
    }

    private static SystemColorScheme ToSystem(ColorScheme scheme) =>
        scheme == ColorScheme.Dark ? SystemColorScheme.Dark : SystemColorScheme.Light;

    private static void AssertMostlyFill(byte actual, float fill, float behind, double backdropShare, string label)
    {
        double expected = fill * 255.0;
        double tolerance = (Math.Abs(fill - behind) * 255.0 * backdropShare) + 1.5;
        Assert.True(Math.Abs(actual - expected) <= tolerance, $"{label}: channel is {actual}, expected {expected:F0} ± {tolerance:F1}.");
    }

    private static RaviaTestHost CreateHost(string system, bool cpu, ColorScheme scheme, ColorToken? pageColor = null)
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark)
            .UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)
            .UseDesignSystem(DesignSystemId.FromName(system))
            .UseColorScheme(scheme)
            .UseRoot(_ => new OpaquePage { Color = pageColor ?? ColorToken.FromTheme(ThemeColorId.AppBackground) });
        return RaviaTestHost.Create(
            builder,
            cpu ? RaviaTestHostOptions.ForSoftwareOnly(600f, 440f) : RaviaTestHostOptions.ForHardwareOnly(600f, 440f));
    }

    private static void Save(RgbaImage image, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("RAVIA_M16_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            _ = Directory.CreateDirectory(directory);
            image.SavePng(Path.Combine(directory, $"{name}.png"));
        }
    }

    /// <summary>The view as an app shows it: on an opaque, padded page.</summary>
    private sealed class OpaquePage : RaviaComponent
    {
        public ColorToken Color { get; init; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Ravia.Style page = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                Background = Color,
            };
            ComponentId owner = b.OwnerId;
            _ = b.OpenCol(in page, componentId: owner.Value, stableKey: 1u);
            bool mounted = b.TryGetChild(owner, 1u, 1u, out GlobalStylingParityView? view, out ComponentId child);
            if (!mounted)
            {
                view = new GlobalStylingParityView();
                child = b.MountChild(owner, 1u, 1u, view);
            }

            b.RenderChild(view!, child, paramsChanged: !mounted);
            b.CloseCol();
        }
    }
}
