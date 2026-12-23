namespace Ravia.Samples.M16.LaneA;

/// <summary>Isolated Lane A (<c>A9a</c>/<c>A9b</c>/<c>A9c</c>) showcase placeholder owned by Lane A starting in Wave <c>9A</c>.</summary>
public sealed class LaneAShowcasePage : RaviaComponent
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Ravia.Style style = Ravia.Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in style, "Lane A (A9a/A9b/A9c) — Typed style runtime, invalidation & performance showcase"u8, stableKey: 1u);
    }
}
