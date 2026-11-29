namespace Ravia;

/// <summary>
/// Built-in high-contrast perceptual sRGB themes for O(1) GPU palette swaps.
/// </summary>
public static class ThemePalettes
{
    /// <summary>High-contrast dark theme palette.</summary>
    public static ThemePalette Dark => CreateDark();

    /// <summary>High-contrast light theme palette.</summary>
    public static ThemePalette Light => CreateLight();

    private static ThemePalette CreateDark()
    {
        var p = new ThemePalette();
        p.SetColor(ThemeColorId.Transparent, ThemeColorRgba.FromHexRgba(0x00000000));
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x0F1117FF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0x181C26FF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0x1E2433FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0x2D3548FF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0x475569FF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0xF8FAFCFF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0x94A3B8FF));
        p.SetColor(ThemeColorId.TextMuted, ThemeColorRgba.FromHexRgba(0x64748BFF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x38BDF8FF));
        p.SetColor(ThemeColorId.AccentMuted, ThemeColorRgba.FromHexRgba(0x0EA5E928));
        p.SetColor(ThemeColorId.StatusSuccess, ThemeColorRgba.FromHexRgba(0x34D399FF));
        p.SetColor(ThemeColorId.Shadow, ThemeColorRgba.FromHexRgba(0x00000088));
        p.SetColor(ThemeColorId.BadgeBackground, ThemeColorRgba.FromHexRgba(0x132A3AFF));
        p.SetColor(ThemeColorId.BadgeBorder, ThemeColorRgba.FromHexRgba(0x38BDF866));
        p.SetColor(ThemeColorId.BadgeText, ThemeColorRgba.FromHexRgba(0x7DD3FCFF));
        p.SetColor(ThemeColorId.AccentHover, ThemeColorRgba.FromHexRgba(0x7DD3FCFF));
        p.SetColor(ThemeColorId.AccentPressed, ThemeColorRgba.FromHexRgba(0x0284C7FF));
        p.SetColor(ThemeColorId.SurfaceHover, ThemeColorRgba.FromHexRgba(0x262E40FF));
        p.SetColor(ThemeColorId.FocusRing, ThemeColorRgba.FromHexRgba(0x38BDF8CC));
        p.SetColor(ThemeColorId.Danger, ThemeColorRgba.FromHexRgba(0xF87171FF));
        p.SetColor(ThemeColorId.Warning, ThemeColorRgba.FromHexRgba(0xFBBF24FF));
        p.SetColor(ThemeColorId.Selection, ThemeColorRgba.FromHexRgba(0x38BDF855));
        p.SetColor(ThemeColorId.ScrollbarThumb, ThemeColorRgba.FromHexRgba(0x94A3B866));
        return p;
    }

    private static ThemePalette CreateLight()
    {
        var p = new ThemePalette();
        p.SetColor(ThemeColorId.Transparent, ThemeColorRgba.FromHexRgba(0x00000000));
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xF1F5F9FF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0xE2E8F0FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0xCBD5E1FF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0x94A3B8FF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0x0F172AFF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0x475569FF));
        p.SetColor(ThemeColorId.TextMuted, ThemeColorRgba.FromHexRgba(0x64748BFF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x0284C7FF));
        p.SetColor(ThemeColorId.AccentMuted, ThemeColorRgba.FromHexRgba(0x0284C71F));
        p.SetColor(ThemeColorId.StatusSuccess, ThemeColorRgba.FromHexRgba(0x059669FF));
        p.SetColor(ThemeColorId.Shadow, ThemeColorRgba.FromHexRgba(0x0F172A2B));
        p.SetColor(ThemeColorId.BadgeBackground, ThemeColorRgba.FromHexRgba(0xE0F2FEFF));
        p.SetColor(ThemeColorId.BadgeBorder, ThemeColorRgba.FromHexRgba(0x0284C766));
        p.SetColor(ThemeColorId.BadgeText, ThemeColorRgba.FromHexRgba(0x0369A1FF));
        p.SetColor(ThemeColorId.AccentHover, ThemeColorRgba.FromHexRgba(0x0369A1FF));
        p.SetColor(ThemeColorId.AccentPressed, ThemeColorRgba.FromHexRgba(0x075985FF));
        p.SetColor(ThemeColorId.SurfaceHover, ThemeColorRgba.FromHexRgba(0xCBD5E1FF));
        p.SetColor(ThemeColorId.FocusRing, ThemeColorRgba.FromHexRgba(0x0284C7CC));
        p.SetColor(ThemeColorId.Danger, ThemeColorRgba.FromHexRgba(0xDC2626FF));
        p.SetColor(ThemeColorId.Warning, ThemeColorRgba.FromHexRgba(0xD97706FF));
        p.SetColor(ThemeColorId.Selection, ThemeColorRgba.FromHexRgba(0x0284C744));
        p.SetColor(ThemeColorId.ScrollbarThumb, ThemeColorRgba.FromHexRgba(0x64748B66));
        return p;
    }
}
