namespace Ravia.Samples.M15.LaneA;

/// <summary>Isolated Wave 8 showcase page owned by Lane A (<c>A8a</c> / <c>A8b</c>).</summary>
public sealed class LaneAShowcasePage : RaviaComponent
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
        _ = b.Text(Style.Default with { FontSize = 14f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, "Lane A — Mounted Ownership, Fragments & CanvasScope"u8);
        _ = b.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) }, "Reserved pre-wave slot for A8a (ownership/memoization) and A8b (full CanvasScope)."u8);
        b.CloseCol();
    }
}
