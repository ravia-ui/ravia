namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>
/// Implemented by every <c>M12p</c> parity scenario component so the live Chromium harness can compare
/// deterministic post-interaction state between <c>Ravia.Web</c> and <c>Ravia.WebGpu</c>.
/// </summary>
public interface IParityScenarioComponent
{
    /// <summary>Returns a deterministic, human-readable summary of interactive scenario state.</summary>
    string GetParityStateSummary();
}

/// <summary>Metadata and factory for a canonical <c>M12p</c> side-by-side HTML ↔ WebGPU parity scenario.</summary>
/// <param name="Slug">Canonical kebab-case scenario identifier used by <c>SCENARIO=&lt;name&gt;</c> and <c>?parity=&lt;name&gt;</c>.</param>
/// <param name="Title">Human-readable scenario title.</param>
/// <param name="DefaultWidth">Default logical container width in points.</param>
/// <param name="DefaultHeight">Default logical container height in points.</param>
/// <param name="Factory">Zero-reflection component factory.</param>
/// <param name="Styling">
/// Optional design systems and palettes. A delegate, so the stylesheet library loads only for the scenario that uses it.
/// </param>
public sealed record ParityScenarioDefinition(
    string Slug,
    string Title,
    float DefaultWidth,
    float DefaultHeight,
    Func<RaviaComponent> Factory,
    Func<ParityScenarioStyling>? Styling = null);

/// <summary>Design systems and theme palettes that a parity host must register before it mounts the scenario.</summary>
/// <param name="Providers">Generated style providers.</param>
/// <param name="Light">Light palette, including custom theme colors.</param>
/// <param name="Dark">Dark palette, including custom theme colors.</param>
public sealed record ParityScenarioStyling(IStyleProvider[] Providers, ThemePalette Light, ThemePalette Dark);

/// <summary>
/// Canonical registry of all 9 <c>M12p</c>/<c>M13</c>/<c>M15</c>/<c>M16</c> capability scenario groups shared by headless
/// smoke tests (<c>Ravia.Web.Tests</c>) and live Chromium parity verification (<c>make verify-web-parity</c>).
/// </summary>
public static class ParityScenarioCatalog
{
    private static readonly ParityScenarioDefinition[] s_scenarios =
    [
        new("layout-flex-grid", "Layout, Flexbox, Grid & Responsive", 600f, 680f, static () => new ParityLayoutFlexGridScenario()),
        new("typography-icons-media", "Typography, Icons, Images, SVG & 2D Canvas", 600f, 640f, static () => new ParityTypographyIconsMediaScenario()),
        new("clip-effects-theme", "Clipping, Gradients, Borders, Transforms & O(1) Theme", 600f, 620f, static () => new ParityClipEffectsThemeScenario()),
        new("scroll-virtualize", "ScrollView Physics & Virtualize Windowing", 600f, 560f, static () => new ParityScrollVirtualizeScenario()),
        new("nav-input-overlays", "Buttons, TextInput/TextArea IME, Overlays & SPA Links", 600f, 620f, static () => new ParityNavInputOverlaysScenario()),
        new("controls-rich", "Ravia.Controls, DataGrid, RichTextEditor & A2UiSurface", 600f, 820f, static () => new ParityControlsRichScenario()),
        new("visual-fx-glass-light", "Visual FX, Liquid/Fluted Glass, LightScene & Compute", 600f, 520f, static () => new ParityVisualFxGlassLightScenario()),
        new("m15-authoring-canvas", "M15 1-Arg Render, Fragments & Scoped Canvas", 600f, 560f, static () => new ParityM15AuthoringCanvasScenario()),
        new(
            "m16-global-styling",
            "Default, Glass & Compact Design Systems",
            600f,
            560f,
            static () => new ParityM16GlobalStylingScenario(),
            static () => new ParityScenarioStyling(
                M16.Web.RaviaStyleProviders.CreateAll(),
                M16.Web.RaviaThemeTokens.Light,
                M16.Web.RaviaThemeTokens.Dark)),
    ];

    /// <summary>All 9 canonical parity scenario definitions in deterministic execution order.</summary>
    public static IReadOnlyList<ParityScenarioDefinition> All => s_scenarios;

    /// <summary>Attempts to resolve a scenario definition by its canonical slug (case-insensitive).</summary>
    public static bool TryGet(string? slug, out ParityScenarioDefinition? definition)
    {
        if (!string.IsNullOrWhiteSpace(slug))
        {
            string trimmed = slug.Trim();
            for (int i = 0; i < s_scenarios.Length; i++)
            {
                if (string.Equals(s_scenarios[i].Slug, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    definition = s_scenarios[i];
                    return true;
                }
            }
        }

        definition = null;
        return false;
    }

    /// <summary>Creates a fresh <see cref="RaviaComponent"/> instance for <paramref name="slug"/> when recognized.</summary>
    public static bool TryCreateScenario(string? slug, out RaviaComponent? component)
    {
        if (TryGet(slug, out ParityScenarioDefinition? def) && def is not null)
        {
            component = def.Factory();
            return true;
        }

        component = null;
        return false;
    }
}
