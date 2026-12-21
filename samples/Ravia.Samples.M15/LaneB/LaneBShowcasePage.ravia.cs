namespace Ravia.Samples.M15.LaneB;

/// <summary>Immutable item rendered in the Wave 8A keyed loop and generic child fragment showcase.</summary>
/// <param name="Id">Stable positive identifier used for <c>@key</c> and keyed event dispatch.</param>
/// <param name="Label">Display label rendered on the showcase button.</param>
public readonly record struct LaneBShowcaseItem(int Id, string Label);

/// <summary>
/// Non-friend generic child component exercising <see cref="RenderFragment{TContext}"/> invocation
/// with explicit per-item key salts and <c>0 B</c> steady-state GC.
/// </summary>
/// <typeparam name="T">Item type forwarded into <see cref="ItemTemplate"/>.</typeparam>
public sealed class LaneBTaggedList<T> : RaviaComponent
{
    /// <summary>Ordered collection of items rendered via <see cref="ItemTemplate"/>.</summary>
    [Parameter]
    public IReadOnlyList<T>? Items { get; set; }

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
        if (items is not null && ItemTemplate.HasValue)
        {
            for (int i = 0; i < items.Count; i++)
            {
                T item = items[i];
                ItemTemplate.Invoke(ref b, in item, (uint)(i + 1));
            }
        }

        b.CloseRow();
    }
}

/// <summary>
/// Interactive Wave 8A (<c>B8a</c>) showcase demonstrating generated markup <c>OnClick</c>,
/// keyed <c>@foreach</c> loops with keyed lambdas, generic <see cref="RenderFragment{TContext}"/>
/// children, and <see cref="ElementNode.SimpleEventSlot"/> forwarding into <see cref="RaviaComponent.OnEvent"/>.
/// </summary>
public partial class LaneBShowcasePage
{
    /// <summary>Disjoint high key salt (<c>'SIMP'</c>) for the handwritten <see cref="ElementNode.SimpleEventSlot"/> button.</summary>
    public const uint SimpleButtonKey = 0x5349_4D50u;

    private static readonly RenderFragmentDelegate s_renderSimpleSlot = RenderSimpleSlotButton;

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
