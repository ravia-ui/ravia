namespace Ravia.Samples.M3a;

/// <summary>
/// Lightweight zero-GC child component illustrating ping-pong memoization hits vs.
/// <see cref="MemoizationMissReason.PropsChanged"/> / <see cref="MemoizationMissReason.DirtyState"/> attribution.
/// </summary>
public sealed class ProfilerMemoChild : RaviaComponent
{
    private static Style CardStyle() => Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        GapColumn = 6f,
        Padding = new Edges(4f, 10f, 4f, 10f),
        BorderRadius = Corners.All(8f),
        BorderWidth = 1f,
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
    };

    private static Style LabelStyle() => Style.Default with
    {
        FontSize = 11f,
        LineHeight = 14f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        Flags = StyleFlags.TextNoWrap,
    };

    /// <summary>Parameter incremented by the parent to intentionally trigger a <c>PropsChanged</c> memoization miss.</summary>
    [Parameter]
    public int Generation { get; set; }

    /// <summary>Number of times <see cref="Render"/> executed on this child instance.</summary>
    public int RenderCount { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId self = b.OwnerId;
        RenderCount++;
        uint cid = self.Value;
        Style card = CardStyle();
        Style label = LabelStyle();
        _ = b.OpenRow(in card, cid, stableKey: 1u);
        _ = b.Text(in label, $"MemoChild gen={Generation} renders={RenderCount}", cid, stableKey: 2u);
        b.CloseRow();
    }
}
