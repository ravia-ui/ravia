namespace Ravia.Samples.M16.LaneE;

/// <summary>Isolated Lane E (<c>E9a</c>/<c>E9b</c>/<c>E9c</c>) showcase placeholder owned by Lane E starting in Wave <c>9C</c>.</summary>
public sealed class LaneEShowcasePage : RaviaComponent
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Ravia.Style style = Ravia.Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in style, "Lane E (E9a/E9b/E9c) — Effective style inspector, token adoption & certification"u8, stableKey: 1u);
    }
}
