namespace Ravia.Samples.M15.LaneC;

/// <summary>Isolated Wave 8 showcase page owned by Lane C (<c>C8a</c> / <c>C8b</c>).</summary>
public sealed class LaneCShowcasePage : RaviaComponent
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
        _ = b.Text(Style.Default with { FontSize = 14f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Lane C — Interaction Queries, Simple Buttons & Control Pilots"u8);
        _ = b.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) }, "Reserved pre-wave slot for C8a (GetInteraction/Button) and C8b (Slider/NumericField pilots)."u8);
        b.CloseCol();
    }
}
