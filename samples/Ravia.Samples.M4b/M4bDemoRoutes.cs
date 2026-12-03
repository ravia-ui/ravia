using Ravia.Navigation;

namespace Ravia.Samples.M4b;

/// <summary>Composable reflection-free route module for the M4b.2a showcase app.</summary>
public sealed class DemoRouteModule : IRouteModule
{
    /// <inheritdoc />
    public void RegisterRoutes(RouteRegistry registry)
    {
        registry
            .Map("/", static _ => new DemoFeedPage())
            .Map("/items/{id}", static p => new DemoDetailPage { ItemId = p.GetString("id", "0") });
    }
}

/// <summary>Root explore route demonstrating cascaded <see cref="INavigator"/> push navigation.</summary>
public sealed class DemoFeedPage : RaviaComponent
{
    private const uint PushBtnKey = 0x4446_5053u;
    private const ushort PushSlotId = 1;

    private INavigator? _navigator;

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out INavigator? next) && !ReferenceEquals(_navigator, next))
        {
            _navigator = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style root = Style.Default with
        {
            FlexGrow = 1f,
            Direction = FlexDirection.Column,
            Padding = new Edges(24f, 24f, 24f, 24f),
            GapRow = 12f,
        };
        _ = b.OpenBox(in root);

        Style title = Style.Default with { FontSize = 20f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in title, "M4b.2a Navigation & Adaptive Overlays"u8);

        Style sub = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in sub, "Push a parameterized route or switch to Spots for SplitView, Menu, Adaptive Sheets, and ScrollView hooks."u8);

        Style btn = Style.Default with
        {
            MinHeight = Dimension.Px(40f),
            Padding = new Edges(10f, 16f, 10f, 16f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(in btn, selfId.Value, PushBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, PushSlotId);
        Style btnText = Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in btnText, "Open Item #42"u8);
        b.CloseBox();

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == PushSlotId && e.Kind == UiEventKind.Click)
        {
            _navigator?.Push("/items/42");
        }
    }
}

/// <summary>Parameterized detail route pushed onto <see cref="NavHost"/>.</summary>
public sealed class DemoDetailPage : RaviaComponent
{
    private const uint BackBtnKey = 0x4444_424Bu;
    private const ushort BackSlotId = 1;

    private INavigator? _navigator;

    /// <summary>Route parameter extracted from <c>/items/{id}</c>.</summary>
    [Parameter]
    public string ItemId { get; set; } = "0";

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out INavigator? next) && !ReferenceEquals(_navigator, next))
        {
            _navigator = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style root = Style.Default with
        {
            FlexGrow = 1f,
            Direction = FlexDirection.Column,
            Padding = new Edges(24f, 24f, 24f, 24f),
            GapRow = 12f,
        };
        _ = b.OpenBox(in root);

        Style title = Style.Default with { FontSize = 20f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in title, $"Item Detail #{ItemId}");

        Style btn = Style.Default with
        {
            MinHeight = Dimension.Px(40f),
            Padding = new Edges(10f, 16f, 10f, 16f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(in btn, selfId.Value, BackBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, BackSlotId);
        Style btnText = Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in btnText, "Back"u8);
        b.CloseBox();

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == BackSlotId && e.Kind == UiEventKind.Click)
        {
            _navigator?.Pop();
        }
    }
}
