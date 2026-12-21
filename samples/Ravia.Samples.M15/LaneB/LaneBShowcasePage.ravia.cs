namespace Ravia.Samples.M15.LaneB;

/// <summary>Immutable item rendered in the Wave 8A/8B keyed loop and generic child fragment showcase.</summary>
/// <param name="Id">Stable positive identifier used for <c>@key</c> and keyed event dispatch.</param>
/// <param name="Label">Display label rendered on the showcase button.</param>
public readonly record struct LaneBShowcaseItem(int Id, string Label);

/// <summary>Value-type cascading placement marker proving M16 Probe #2 under Web and native fallback.</summary>
/// <param name="zoneId">Distinct zone identifier pushed by each <see cref="LaneBPlacementCard"/> insertion site.</param>
public readonly struct LaneBPlacementMarker(uint zoneId) : IEquatable<LaneBPlacementMarker>
{
    /// <summary>Distinct zone identifier for the active placement site.</summary>
    public readonly uint ZoneId = zoneId;

    /// <inheritdoc />
    public bool Equals(LaneBPlacementMarker other) => ZoneId == other.ZoneId;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is LaneBPlacementMarker other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (int)ZoneId;
}

/// <summary>Non-friend leaf component displaying the nearest cascaded <see cref="LaneBPlacementMarker"/>.</summary>
public sealed class LaneBPlacementReadout : RaviaComponent
{
    /// <summary>Nearest cascaded <see cref="LaneBPlacementMarker"/> read during render.</summary>
    [CascadingParameter]
    public LaneBPlacementMarker Marker { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out LaneBPlacementMarker next) && !Marker.Equals(next))
        {
            Marker = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        Style textStyle = Style.Default with
        {
            FontSize = 11f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
        };
        _ = b.Text(in textStyle, $"Zone #{Marker.ZoneId}");
    }
}

/// <summary>
/// Non-friend Wave 8B placement card pushing a value-type <see cref="LaneBPlacementMarker"/>,
/// emitting an owner-scoped <see cref="FrameBuilder.Button(ReadOnlySpan{byte}, uint)"/>,
/// invoking a forwarded <see cref="ChildContent"/> fragment, and painting a compact scoped
/// <see cref="FrameBuilder.Canvas(in Style, InteractionMode, uint)"/> swatch.
/// </summary>
public sealed class LaneBPlacementCard : RaviaComponent
{
    private const uint ActionButtonKey = 1u;
    private const uint SwatchCanvasKey = 2u;

    /// <summary>Distinct zone identifier cascaded to <see cref="ChildContent"/>.</summary>
    [Parameter]
    public uint ZoneId { get; set; }

    /// <summary>Card heading displayed above the forwarded slot.</summary>
    [Parameter]
    public string Title { get; set; } = string.Empty;

    /// <summary>Forwarded parent fragment evaluated inside this card's cascading marker scope.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Number of clicks handled by this card's owner-scoped button.</summary>
    public int CardClicks { get; private set; }

    /// <summary>Number of clicks handled by this card's interactive canvas swatch.</summary>
    public int CanvasClicks { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        Style cardStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            MinWidth = Dimension.Px(0f),
            Padding = Edges.All(10f),
            GapRow = 6f,
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        _ = b.OpenCol(in cardStyle);
        try
        {
            Style headerStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.SpaceBetween,
                GapColumn = 8f,
            };
            _ = b.OpenRow(in headerStyle);
            try
            {
                Style titleStyle = Style.Default with
                {
                    FontSize = 12f,
                    FontWeight = 700,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                _ = b.Text(in titleStyle, $"{Title} (Z{ZoneId})");
                _ = b.Button($"Card ({CardClicks})", key: ActionButtonKey);
            }
            finally
            {
                b.CloseRow();
            }

            var marker = new LaneBPlacementMarker(ZoneId);
            using (b.PushCascadingValue(b.OwnerId, callSiteId: 1u, stableKey: 1u, in marker))
            {
                ChildContent.Invoke(ref b);
            }

            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(140f),
                Height = Dimension.Px(32f),
                BorderRadius = Corners.All(6f),
            };
            CanvasScope canvas = b.Canvas(in canvasStyle, InteractionMode.Click, key: SwatchCanvasKey);
            try
            {
                float w = canvas.Width > 0f ? canvas.Width : 140f;
                float h = canvas.Height > 0f ? canvas.Height : 32f;
                ColorToken bg = (CanvasClicks & 1) == 0
                    ? ColorToken.FromRgba(30, 64, 175, 255)
                    : ColorToken.FromRgba(4, 120, 87, 255);
                canvas.FillRect(0f, 0f, w, h, bg, radius: 6f);
                canvas.FillRect(6f, 6f, MathF.Min(28f + (CanvasClicks * 6f), w - 12f), h - 12f, ColorToken.FromRgba(255, 255, 255, 210), radius: 3f);
            }
            finally
            {
                canvas.Dispose();
            }
        }
        finally
        {
            b.CloseCol();
        }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == ActionButtonKey)
        {
            CardClicks++;
            StateHasChanged();
        }
        else if (e.StableKey == SwatchCanvasKey)
        {
            CanvasClicks++;
            StateHasChanged();
        }
    }
}

/// <summary>
/// Non-friend generic child component exercising <see cref="RenderFragment{TContext}"/> invocation
/// with stable caller-supplied item keys and <c>0 B</c> steady-state GC.
/// </summary>
/// <typeparam name="T">Item type forwarded into <see cref="ItemTemplate"/>.</typeparam>
public sealed class LaneBTaggedList<T> : RaviaComponent
{
    /// <summary>Ordered collection of items rendered via <see cref="ItemTemplate"/>.</summary>
    [Parameter]
    public IReadOnlyList<T>? Items { get; set; }

    /// <summary>Optional stable key selector returning a non-zero per-item key for <see cref="RenderFragment{TContext}.Invoke"/>.</summary>
    [Parameter]
    public Func<T, uint>? KeySelector { get; set; }

    /// <summary>Templated fragment invoked once per item in <see cref="Items"/>.</summary>
    [Parameter]
    public RenderFragment<T> ItemTemplate { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        Style rowStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            GapColumn = 8f,
            GapRow = 8f,
            AlignItems = AlignItems.Center,
        };
        _ = b.OpenRow(in rowStyle);
        IReadOnlyList<T>? items = Items;
        Func<T, uint>? keySelector = KeySelector;
        if (items is not null && ItemTemplate.HasValue)
        {
            for (int i = 0; i < items.Count; i++)
            {
                T item = items[i];
                uint itemKey = keySelector is not null ? keySelector(item) : (uint)(i + 1);
                ItemTemplate.Invoke(ref b, in item, itemKey);
            }
        }

        b.CloseRow();
    }
}

/// <summary>
/// Interactive Wave 8A/8B (<c>B8a</c>/<c>B8b</c>) showcase demonstrating generated markup <c>OnClick</c>,
/// keyed <c>@foreach</c> loops with keyed lambdas, generic <see cref="RenderFragment{TContext}"/>
/// children with stable item keys, <see cref="ElementNode.SimpleEventSlot"/> forwarding into
/// <see cref="RaviaComponent.OnEvent"/>, cascading <see cref="LaneBPlacementMarker"/> slots, and scoped <c>Canvas</c>.
/// </summary>
public partial class LaneBShowcasePage
{
    /// <summary>Disjoint high key salt (<c>'SIMP'</c>) for the handwritten <see cref="ElementNode.SimpleEventSlot"/> button.</summary>
    public const uint SimpleButtonKey = 0x5349_4D50u;

    private static readonly RenderFragmentDelegate s_renderSimpleSlot = RenderSimpleSlotButton;
    private static readonly Func<LaneBShowcaseItem, uint> s_itemKeySelector = static item => (uint)item.Id;

    private readonly LaneBShowcaseItem[] _items =
    [
        new LaneBShowcaseItem(101, "Alpha"),
        new LaneBShowcaseItem(202, "Beta"),
        new LaneBShowcaseItem(303, "Gamma"),
    ];

    /// <summary>Number of clicks handled via the compiler-generated <c>OnClick</c> slot.</summary>
    public int MarkupClicks { get; private set; }

    /// <summary>Number of clicks handled via <see cref="ElementNode.SimpleEventSlot"/> and <see cref="OnEvent"/>.</summary>
    public int SimpleClicks { get; private set; }

    /// <summary>Most recently selected item identifier from the keyed <c>@foreach</c> loop.</summary>
    public int SelectedItemId { get; private set; } = 101;

    /// <summary>Number of clicks handled from the generic <see cref="LaneBTaggedList{T}"/> child template.</summary>
    public int GenericClicks { get; private set; }

    /// <summary>Static zero-GC <see cref="RenderFragment"/> emitting an <see cref="ElementNode.SimpleEventSlot"/> button.</summary>
    [Parameter]
    public RenderFragment SimpleSlotFragment
    {
        get => new(this, Id, s_renderSimpleSlot);
        set { _ = value; }
    }

    private static void RenderSimpleSlotButton(
        object owner,
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint scopeKey)
    {
        var page = (LaneBShowcasePage)owner;
        uint key = scopeKey == 0u ? SimpleButtonKey : RaviaKeys.Combine(scopeKey, SimpleButtonKey);
        Style btnStyle = FrameBuilder.ButtonDefaultStyle with
        {
            Padding = Edges.Symmetric(6f, 12f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
            FontSize = 12f,
        };
        Style labelStyle = Style.Default with
        {
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
            FontSize = 12f,
        };
        _ = b.OpenButton(
            in btnStyle,
            ownerId.Value,
            key,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
            ElementNode.SimpleEventSlot);
        _ = b.Text(in labelStyle, $"Simple OnEvent ({page.SimpleClicks})");
        b.CloseButton();
    }

    private void HandleMarkupClick()
    {
        MarkupClicks++;
        StateHasChanged();
    }

    private void SelectItem(int itemId)
    {
        SelectedItemId = itemId;
        StateHasChanged();
    }

    private void SelectGenericItem(int itemId)
    {
        SelectedItemId = itemId;
        GenericClicks++;
        StateHasChanged();
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click)
        {
            SimpleClicks++;
            StateHasChanged();
        }
    }
}
