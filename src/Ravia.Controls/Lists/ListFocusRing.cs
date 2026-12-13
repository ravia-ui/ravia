namespace Ravia.Controls;

/// <summary>
/// Layout-neutral focus ring for list rows: an absolutely positioned bordered overlay drawn last inside the row,
/// so focusing a row never changes its measured height (keeps virtualized extents and swipe collapse stable).
/// </summary>
internal static class ListFocusRing
{
    public static void Render(scoped ref FrameBuilder b)
    {
        Style ring = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            BorderWidth = 2f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing),
        };
        _ = b.Box(in ring);
    }
}
