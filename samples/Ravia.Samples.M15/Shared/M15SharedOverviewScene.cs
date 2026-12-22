namespace Ravia.Samples.M15.Shared;

/// <summary>
/// Shared non-friend <c>M15</c> overview page exercising the public <c>M15.0</c> authoring contracts:
/// <see cref="FrameBuilder.OwnerId"/>, <see cref="ElementNode.SimpleEventSlot"/> → <see cref="RaviaComponent.OnEvent(in UiEvent)"/>,
/// <see cref="FrameBuilder.RemainingCanvasBudget"/>, <see cref="CanvasDrawContext.RemainingBudget"/>,
/// and <see cref="CanvasDrawContext.IsOpen"/> (0 B steady-state GC).
/// </summary>
public sealed class M15SharedOverviewScene : RaviaComponent
{
    /// <summary>Component-local stable key for the simple-event increment button.</summary>
    public const uint IncrementKey = 1u;

    /// <summary>Component-local stable key for the raw budget preview canvas.</summary>
    public const uint PreviewCanvasKey = 2u;

    private int _clickCount;

    /// <summary>Total clicks routed through <see cref="ElementNode.SimpleEventSlot"/> to <see cref="OnEvent(in UiEvent)"/>.</summary>
    public int ClickCount => _clickCount;

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed during <see cref="Render"/>.</summary>
    public ComponentId LastObservedOwner { get; private set; }

    /// <summary>Remaining canvas budget observed immediately before opening the preview canvas.</summary>
    public CanvasBudget LastPreCanvasBudget { get; private set; }

    /// <summary>Remaining canvas budget observed immediately after drawing 1 rectangle inside the preview canvas.</summary>
    public CanvasBudget LastPostDrawBudget { get; private set; }

    /// <summary>True when the preview <see cref="CanvasDrawContext"/> reported <see cref="CanvasDrawContext.IsOpen"/>.</summary>
    public bool LastCanvasWasOpen { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        LastObservedOwner = b.OwnerId;

        Style cardStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 12f,
            Padding = Edges.All(16f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(12f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        _ = b.OpenCol(in cardStyle, selfId.Value, 100u);
        try
        {
            Style headingStyle = Style.Default with
            {
                FontSize = 15f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in headingStyle, "M15.0 Pre-Wave Sync Overview (Non-Friend Consumer)"u8);

            Style infoStyle = Style.Default with
            {
                FontSize = 12f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Text(in infoStyle, $"OwnerId={LastObservedOwner.Value} · OnEvent clicks={_clickCount}");

            Style btnStyle = FrameBuilder.ButtonDefaultStyle with
            {
                Padding = new Edges(8f, 14f, 8f, 14f),
                MinHeight = Dimension.Px(36f),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromRgba(29, 78, 216, 255),
                Flags = StyleFlags.RoleButton,
            };
            _ = b.OpenButton(
                in btnStyle,
                selfId.Value,
                IncrementKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            try
            {
                Style btnLabel = Style.Default with
                {
                    FontSize = 12f,
                    FontWeight = 600,
                    TextColor = ColorToken.FromRgba(255, 255, 255, 255),
                };
                _ = b.Text(in btnLabel, $"Increment via OnEvent ({_clickCount})");
            }
            finally
            {
                b.CloseButton();
            }

            LastPreCanvasBudget = b.RemainingCanvasBudget;
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(48f),
                BorderRadius = Corners.All(8f),
            };
            CanvasDrawContext ctx = b.BeginCanvas(
                in canvasStyle,
                out uint canvasNode,
                out float w,
                out float h,
                selfId.Value,
                PreviewCanvasKey);
            LastCanvasWasOpen = ctx.IsOpen;
            if (ctx.IsOpen && ctx.RemainingBudget.CanFit(commands: 1u))
            {
                ctx.FillRect(0f, 0f, w, h, ColorToken.FromRgba(37, 99, 235, 255), radius: 6f);
            }

            LastPostDrawBudget = ctx.RemainingBudget;
            b.CommitCanvasCommands(canvasNode, ctx);
            b.EndCanvas();

            _ = b.Text(
                in infoStyle,
                $"CanvasBudget remaining: cmd={LastPostDrawBudget.RemainingCommands} pts={LastPostDrawBudget.RemainingPoints} grad={LastPostDrawBudget.RemainingGradients} utf8={LastPostDrawBudget.RemainingUtf8Bytes}");
        }
        finally
        {
            b.CloseCol();
        }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click && e.StableKey == IncrementKey)
        {
            _clickCount++;
            StateHasChanged();
        }
    }
}
