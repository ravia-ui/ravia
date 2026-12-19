namespace Ravia.Controls;

/// <summary>
/// Internal zero-GC accessibility styling helpers shared across <c>Ravia.Controls</c> to honor
/// <see cref="AccessibilityPreferences.PrefersHighContrast"/>,
/// <see cref="AccessibilityPreferences.InvertColors"/>, and
/// <see cref="AccessibilityPreferences.PrefersReducedTransparency"/> without altering normal-contrast
/// CPU/GPU border parity.
/// </summary>
internal static class ControlAccessibilityStyle
{
    private const byte NormalScrimAlpha = 0x88;
    private const byte HighContrastScrimAlpha = 0xCC;

    /// <summary>
    /// Reads cascaded <see cref="AccessibilityPreferences"/> from <paramref name="b"/> and updates
    /// <paramref name="current"/> when changed (0 B GC).
    /// </summary>
    internal static bool UpdatePreferences(scoped ref FrameBuilder b, ref AccessibilityPreferences current)
    {
        AccessibilityPreferences next = b.TryReadCascadingValue(name: null, out AccessibilityPreferences cascaded)
            ? cascaded
            : AccessibilityPreferences.Default;
        if (!current.Equals(next))
        {
            current = next;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> when high-contrast chrome reinforcement is requested
    /// (<see cref="AccessibilityPreferences.PrefersHighContrast"/> or <see cref="AccessibilityPreferences.InvertColors"/>).
    /// </summary>
    internal static bool IsHighContrast(in AccessibilityPreferences prefs) =>
        prefs.PrefersHighContrast || prefs.InvertColors;

    /// <summary>
    /// Resolves a modal or drawer backdrop scrim color, deepening translucency from <c>0x88</c> to
    /// <c>0xCC</c> under <see cref="AccessibilityPreferences.PrefersReducedTransparency"/> or high contrast (0 B GC).
    /// </summary>
    internal static ColorToken ResolveModalScrim(in AccessibilityPreferences prefs, float opacityScale = 1f)
    {
        float scale = float.IsFinite(opacityScale) ? Math.Clamp(opacityScale, 0f, 1f) : 1f;
        byte baseAlpha = prefs.PrefersReducedTransparency || IsHighContrast(in prefs)
            ? HighContrastScrimAlpha
            : NormalScrimAlpha;
        byte scaledAlpha = scale >= 0.9999f
            ? baseAlpha
            : (byte)Math.Clamp((int)MathF.Round(baseAlpha * scale), 0, 255);
        return ColorToken.FromRgba(0, 0, 0, scaledAlpha);
    }

    /// <summary>
    /// Reinforces <paramref name="style"/> with a <c>&gt;= 2 pt</c> <see cref="ThemeColorId.BorderStrong"/>
    /// border strictly under high-contrast preferences, leaving normal-contrast borders untouched for
    /// CPU↔GPU pixel parity (0 B GC).
    /// </summary>
    internal static void ApplyHighContrastBorder(
        ref Style style,
        in AccessibilityPreferences prefs,
        float baseWidth = 1f)
    {
        if (!IsHighContrast(in prefs))
        {
            return;
        }

        float minWidth = MathF.Max(float.IsFinite(baseWidth) ? baseWidth : 1f, 2f);
        style.BorderWidth = MathF.Max(style.BorderWidth, minWidth);
        style.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong);
    }
}
