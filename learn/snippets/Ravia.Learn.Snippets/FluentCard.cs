namespace Ravia.Learn.Snippets;

public sealed class FluentCard : RaviaComponent
{
    private bool _expanded;

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        #region SpringAndFluent
        float width = UseSpring(ref b, key: 1u, target: _expanded ? 320f : 180f, SpringConfig.Snappy, out _);

        Style cardStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Px(width),
            Padding = Edges.All(16f),
            GapRow = 8f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(12f),
        };

        Style buttonStyle = Style.Default with
        {
            Padding = new Edges(8f, 12f, 8f, 12f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
            BorderRadius = Corners.All(6f),
        };

        Style textStyle = Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        FluentFrameBuilder ui = b.Fluent(selfId);
        using (ui.ScopeCol(in cardStyle, stableKey: 10u))
        {
            ui.Text(in textStyle, "Fluent FrameBuilder"u8, stableKey: 11u);
            using (ui.ScopeButton(in buttonStyle, stableKey: 12u, eventSlotId: 1))
            {
                ui.Text(in textStyle, _expanded ? "Collapse"u8 : "Expand"u8, stableKey: 13u);
            }
        }
        #endregion
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == 1 && e.Kind == UiEventKind.Click)
        {
            _expanded = !_expanded;
            StateHasChanged();
        }
    }
}
