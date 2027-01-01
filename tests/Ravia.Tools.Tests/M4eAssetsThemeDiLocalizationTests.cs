using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tools.Tests;

public sealed class M4eAssetsThemeDiLocalizationTests
{
    [Fact]
    public void ColorToken_AndDiagnosticsPatchParser_SupportThemeOpacityAndCustomSlots()
    {
        ColorToken fullAccent = ColorToken.FromTheme(ThemeColorId.Accent);
        ColorToken canonical255 = ColorToken.FromTheme(ThemeColorId.Accent, 255);
        Assert.Equal(fullAccent, canonical255);
        Assert.False(fullAccent.HasThemeAlphaScale);

        ColorToken halfAccent = ColorToken.FromThemeOpacity(ThemeColorId.Accent, 50);
        Assert.True(halfAccent.HasThemeAlphaScale);
        Assert.True(halfAccent.IsVisible);
        Assert.InRange(halfAccent.ThemeAlphaMultiplier, 0.49f, 0.51f);

        ColorToken zeroAccent = ColorToken.FromThemeOpacity(ThemeColorId.Accent, 0);
        Assert.False(zeroAccent.IsVisible);

        ThemePalette palette = ThemePalettes.Dark;
        palette.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0xFF0000FFu));
        palette.SetColor(24, ThemeColorRgba.FromHexRgba(0x00FF80FFu));

        ThemeColorRgba resolvedHalf = palette.Resolve(halfAccent);
        Assert.InRange(resolvedHalf.A, 0.49f, 0.51f);
        Assert.Equal(1f, resolvedHalf.R, 3);

        ColorToken custom50 = ColorToken.FromThemeSlotOpacity(24, 50);
        ThemeColorRgba resolvedCustom = palette.Resolve(custom50);
        Assert.InRange(resolvedCustom.A, 0.49f, 0.51f);
        Assert.Equal(1f, resolvedCustom.G, 3);

        // Ravia.Diagnostics live style patch parity for /opacity tokens.
        bool ok = TailwindStylePatchParser.TryParse(
            new StyleOverridePatch { TailwindClasses = "bg-accent/50 border-[#1E293B]/50 text-badge/25" },
            out StyleOverride patch,
            out string? error);
        Assert.True(ok, error);
        Assert.Equal(halfAccent, patch.Values.Background);
        Assert.Equal(ColorToken.FromHexRgba(0x1E293B80u), patch.Values.BorderColor);
        Assert.Equal(ColorToken.FromThemeOpacity(ThemeColorId.BadgeText, 25), patch.Values.TextColor);
    }
}
