namespace Ravia.Samples.M16.LaneB;

/// <summary>Isolated Lane B (<c>B9a</c>–<c>B9e</c>) showcase placeholder owned by Lane B starting in Wave <c>9A</c>.</summary>
public sealed class LaneBShowcasePage : RaviaComponent
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Ravia.Style style = Ravia.Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in style, "Lane B (B9a–B9e) — Stylesheet parser, generated providers, variants, Web cascade & reload"u8, stableKey: 1u);
    }
}
