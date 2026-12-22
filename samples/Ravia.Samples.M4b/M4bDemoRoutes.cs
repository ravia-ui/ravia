using Ravia.Navigation;

namespace Ravia.Samples.M4b;

/// <summary>Composable reflection-free route module for the M4b showcase app.</summary>
public sealed class DemoRouteModule : IRouteModule
{
    /// <summary>Creates the canonical top-level <see cref="ShellBranch"/> array shared by desktop app startup and previews.</summary>
    public static ShellBranch[] CreateBranches() =>
    [
        new ShellBranch("feed", "/"),
        new ShellBranch("spots", "/spots"),
        new ShellBranch("controls", "/controls"),
        new ShellBranch("di-l10n", "/di-l10n"),
        new ShellBranch("typography", "/typography"),
        new ShellBranch("studio", "/studio"),
        new ShellBranch("canvas", "/canvas"),
        new ShellBranch("grid", "/grid"),
        new ShellBranch("maps", "/maps"),
        new ShellBranch("a2ui", "/a2ui"),
        new ShellBranch("richtext", "/richtext"),
        new ShellBranch("visual-polish", "/visual-polish"),
        new ShellBranch("text-error", "/text-error"),
        new ShellBranch("l10n", "/l10n"),
        new ShellBranch("generics-rtl", "/generics-rtl"),
        new ShellBranch("slivers-controls", "/slivers-controls"),
        new ShellBranch("pickers-trees-menus", "/pickers-trees-menus"),
        new ShellBranch("lists-viewers-grid", "/lists-viewers-grid"),
        new ShellBranch("typed-routes", "/typed-routes"),
        new ShellBranch("links", "/links-and-universal-links"),
        new ShellBranch("fx-gallery", "/fx-gallery"),
        new ShellBranch("light-lab", "/light-lab"),
    ];

    /// <inheritdoc />
    public void RegisterRoutes(RouteRegistry registry)
    {
        registry
            .Map("/", static _ => new DemoFeedPage(), new RouteOptions(BranchId: "feed"))
            .Map("/items/{id}", static p => new DemoDetailPage { ItemId = p.GetString("id", "0") },
                new RouteOptions(ParentPath: "/", BranchId: "feed"))
            .Map("/items/{id}/edit", static p => new M4bItemEditPage { ItemId = p.GetString("id", "0") },
                new RouteOptions(ParentPath: "/items/{id}", BranchId: "feed"))
            .Map("/spots", static _ => new M4bSpotsPage(), new RouteOptions(BranchId: "spots"))
            .Map("/controls", static _ => new ControlsShowcaseView(), new RouteOptions(BranchId: "controls"))
            .Map("/di-l10n", static (_, sp) => new M4eDiLocalizationPage(
                    RaviaServiceLookup.GetRequired<IAppInfoService>(sp, typeof(M4eDiLocalizationPage)),
                    RaviaServiceLookup.GetRequired<IScopedAuditTracker>(sp, typeof(M4eDiLocalizationPage))),
                new RouteOptions(BranchId: "di-l10n"))
            .Map("/typography", static _ => new M5a1TypographyPage(), new RouteOptions(BranchId: "typography"))
            .Map("/studio", static _ => new M5a2StudioVisualsPage(), new RouteOptions(BranchId: "studio"))
            .Map("/canvas", static _ => new M5b1CanvasGesturesPage(), new RouteOptions(BranchId: "canvas"))
            .Map("/grid", static _ => new M5b2DataGridFlipPage(), new RouteOptions(BranchId: "grid"))
            .Map("/maps", static _ => new M5c1MapsPage(), new RouteOptions(BranchId: "maps"))
            .Map("/a2ui", static _ => new M5dA2UiPage(), new RouteOptions(BranchId: "a2ui"))
            .Map("/richtext", static _ => new M6a2RichTextPage(), new RouteOptions(BranchId: "richtext"))
            .Map("/visual-polish", static _ => new M6c1aVisualPolishPage(), new RouteOptions(BranchId: "visual-polish"))
            .Map("/text-error", static _ => new M6d1TextAndErrorPage(), new RouteOptions(BranchId: "text-error"))
            .Map("/l10n", static _ => new M7b1LocalizationPage(), new RouteOptions(BranchId: "l10n"))
            .Map("/generics-rtl", static _ => new M7b2GenericsRtlPage(), new RouteOptions(BranchId: "generics-rtl"))
            .Map("/slivers-controls", static _ => new M8a1SliversAndControlsPage(), new RouteOptions(BranchId: "slivers-controls"))
            .Map("/pickers-trees-menus", static _ => new M8a2aPickersTreesMenusPage(), new RouteOptions(BranchId: "pickers-trees-menus"))
            .Map("/lists-viewers-grid", static _ => new M8a2bInteractiveListsGridPage(), new RouteOptions(BranchId: "lists-viewers-grid"));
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
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style root = Style.Default with
        {
            FlexGrow = 1f,
            Direction = FlexDirection.Column,
            Padding = new Edges(24f, 24f, 24f, 24f),
            GapRow = 12f,
        };
        _ = b.OpenBox(in root);

        Style title = Style.Default with { FontSize = 20f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in title, "M4b Navigation, Guards, Overlays & Controls"u8);

        Style sub = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in sub, "Push a nested drill-in route with ICanDeactivate leave guards, or switch to Spots (right-click context menu) and Controls."u8);

        Style btn = Style.Default with
        {
            MinHeight = Dimension.Px(40f),
            Padding = new Edges(10f, 16f, 10f, 16f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(in btn, selfId.Value, PushBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, PushSlotId);
        Style btnText = Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText) };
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

/// <summary>Parameterized detail route pushed onto <see cref="NavHost"/> with edit drill-in.</summary>
public sealed class DemoDetailPage : RaviaComponent
{
    private const uint EditBtnKey = 0x4444_4544u;
    private const uint BackBtnKey = 0x4444_424Bu;
    private const ushort EditSlotId = 1;
    private const ushort BackSlotId = 2;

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
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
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

        Style row = Style.Default with
        {
            Direction = FlexDirection.Row,
            GapColumn = 8f,
        };
        _ = b.OpenBox(in row);

        Style editBtn = Style.Default with
        {
            MinHeight = Dimension.Px(40f),
            Padding = new Edges(10f, 16f, 10f, 16f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(in editBtn, selfId.Value, EditBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, EditSlotId);
        Style editText = Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in editText, "Edit (Leave Guard)"u8);
        b.CloseBox();

        Style backBtn = Style.Default with
        {
            MinHeight = Dimension.Px(40f),
            Padding = new Edges(10f, 16f, 10f, 16f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(in backBtn, selfId.Value, BackBtnKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple, BackSlotId);
        Style backText = Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in backText, "Back"u8);
        b.CloseBox();

        b.CloseBox();
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == EditSlotId && e.Kind == UiEventKind.Click)
        {
            _navigator?.Push($"/items/{ItemId}/edit");
        }
        else if (slotId == BackSlotId && e.Kind == UiEventKind.Click)
        {
            _navigator?.NavigateBack();
        }
    }
}
