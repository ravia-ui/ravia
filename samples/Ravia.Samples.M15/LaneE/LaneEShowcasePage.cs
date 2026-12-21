namespace Ravia.Samples.M15.LaneE;

/// <summary>Isolated Wave 8 showcase page owned by Lane E (<c>E8a</c> / <c>E8b</c>).</summary>
public sealed class LaneEShowcasePage : RaviaComponent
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
        _ = b.Text(Style.Default with { FontSize = 14f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Lane E — Diagnostics, Benchmarks, Learn & Consumer Close-Out"u8);
        _ = b.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) }, "Reserved pre-wave slot for E8a (diagnostics/benchmarks) and E8b (templates/packaging/gates)."u8);
        b.CloseCol();
    }
}
