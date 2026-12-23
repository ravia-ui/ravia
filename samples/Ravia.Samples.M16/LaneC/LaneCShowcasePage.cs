namespace Ravia.Samples.M16.LaneC;

/// <summary>Isolated Lane C (<c>C9a</c>/<c>C9b</c>/<c>C9c</c>) showcase placeholder owned by Lane C starting in Wave <c>9A</c>.</summary>
public sealed class LaneCShowcasePage : RaviaComponent
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Ravia.Style style = Ravia.Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in style, "Lane C (C9a/C9b/C9c) — Control inventory, adoption & composite parts"u8, stableKey: 1u);
    }
}
