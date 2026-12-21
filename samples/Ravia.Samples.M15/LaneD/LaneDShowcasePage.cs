namespace Ravia.Samples.M15.LaneD;

/// <summary>Isolated Wave 8 showcase page owned by Lane D (<c>D8a</c>).</summary>
public sealed class LaneDShowcasePage : RaviaComponent
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style style = Style.Default with
        {
            Direction = FlexDirection.Column,
            Padding = Edges.All(16f),
            GapRow = 6f,
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        _ = b.OpenCol(in style, selfId.Value, 1u);
        _ = b.Text(Style.Default with { FontSize = 14f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Lane D — Hosts, Multi-Window, Camera Adapter & Mobile Checks"u8);
        _ = b.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) }, "Reserved pre-wave slot for D8a host and device verification."u8);
        b.CloseCol();
    }
}
