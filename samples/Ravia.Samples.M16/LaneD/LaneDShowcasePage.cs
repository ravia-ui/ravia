namespace Ravia.Samples.M16.LaneD;

/// <summary>Isolated Lane D (<c>D9a</c>/<c>D9b</c>) showcase placeholder owned by Lane D starting in Wave <c>9B</c>.</summary>
public sealed class LaneDShowcasePage : RaviaComponent
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Ravia.Style style = Ravia.Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in style, "Lane D (D9a/D9b) — Live appearance switching & platform appearance"u8, stableKey: 1u);
    }
}
