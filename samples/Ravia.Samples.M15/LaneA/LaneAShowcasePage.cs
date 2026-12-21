namespace Ravia.Samples.M15.LaneA;

/// <summary>
/// Interactive Wave 8A + Wave 8B (<c>A8a</c> + <c>A8b</c>) showcase owned by Lane A using strictly
/// public <c>M15</c> APIs in a compact 2-column layout fitting <c>960 × 620</c>: parent-owned
/// <see cref="ElementNode.SimpleEventSlot"/> actions, reorderable <see cref="RenderFragment{TContext}"/>
/// items, <see cref="ErrorBoundary"/> fault/recovery, and <see cref="LaneACanvasMarkerControl"/>
/// dual-canvas interaction (0 B steady-state GC).
/// </summary>
public sealed class LaneAShowcasePage : RaviaComponent
{
    private const uint CardScopeKey = 10u;
    private const uint ItemListScopeKey = 20u;
    private const uint BoundaryContentScopeKey = 44u;
    private const uint BoundaryErrorScopeKey = 88u;
    private const uint CardActionLocalKey = 1u;
    private const uint RecoverActionLocalKey = 4u;
    private const uint ItemActionLocalKey = 5u;
    private const uint ItemEditorLocalKey = 6u;

    /// <summary>Resolved stable key for the parent-owned button inside <c>ShowcaseCard.ChildContent</c>.</summary>
    public static readonly uint CardActionResolvedKey = ResolveScopedKey(CardScopeKey, CardActionLocalKey);

    /// <summary>Stable key for the order-swap button (<c>101 &lt;-&gt; 102</c>).</summary>
    public const uint SwapOrderButtonKey = 2u;

    /// <summary>Stable key for the fault-trigger toggle button.</summary>
    public const uint ToggleFaultButtonKey = 3u;

    /// <summary>Resolved stable key for the parent-owned recover button inside <c>ErrorBoundary.ErrorContent</c>.</summary>
    public static readonly uint RecoverActionResolvedKey = ResolveScopedKey(BoundaryErrorScopeKey, RecoverActionLocalKey);

    /// <summary>Resolved stable key for item <c>101</c>'s parent action button.</summary>
    public static readonly uint Item101ActionResolvedKey = ResolveScopedKey(RaviaKeys.Combine(ItemListScopeKey, 101u), ItemActionLocalKey);

    /// <summary>Resolved stable key for item <c>102</c>'s parent action button.</summary>
    public static readonly uint Item102ActionResolvedKey = ResolveScopedKey(RaviaKeys.Combine(ItemListScopeKey, 102u), ItemActionLocalKey);

    private static readonly RenderFragmentDelegate CardBodyThunk = RenderCardBody;
    private static readonly RenderFragmentDelegate<ShowcaseItem> ItemTemplateThunk = RenderItemRow;
    private static readonly RenderFragmentDelegate FaultBodyThunk = RenderFaultBody;
    private static readonly RenderFragmentDelegate<Exception> FaultFallbackThunk = RenderFaultFallback;

    private readonly ShowcaseItem[] _items = [new(101u, hasEditor: true), new(102u, hasEditor: false)];
    private int _parentCardClicks;
    private int _item101Clicks;
    private int _item102Clicks;
    private bool _simulateFault;
    private int _recoverVersion;

    /// <summary>Total clicks routed to this page from the button authored inside <c>ShowcaseCard.ChildContent</c>.</summary>
    public int ParentCardClicks => _parentCardClicks;

    /// <summary>Total clicks routed to this page for item <c>101</c>.</summary>
    public int Item101Clicks => _item101Clicks;

    /// <summary>Total clicks routed to this page for item <c>102</c>.</summary>
    public int Item102Clicks => _item102Clicks;

    /// <summary>First item identifier currently displayed in the reorderable list.</summary>
    public uint FirstItemId => _items[0].Id;

    /// <summary>True while the simulated fragment fault is active.</summary>
    public bool IsFaultActive => _simulateFault;

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed on the page body.</summary>
    public ComponentId LastPageOwner { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed inside the child card fragment.</summary>
    public ComponentId LastCardFragmentOwner { get; private set; }

    /// <summary>Last <c>scopeKey</c> observed inside the child card fragment.</summary>
    public uint LastCardFragmentScope { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed inside item <c>101</c>'s template.</summary>
    public ComponentId LastItem101Owner { get; private set; }

    /// <summary>Last <c>scopeKey</c> observed inside item <c>101</c>'s template.</summary>
    public uint LastItem101Scope { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> restored to the child card after fragment invocation.</summary>
    public ComponentId LastCardOwnerAfterFragment { get; private set; }

    /// <summary>Mounted <see cref="ComponentId"/> of item <c>101</c>'s inner stateful editor.</summary>
    public ComponentId LastItem101EditorId { get; private set; }

    /// <summary>Mounted <see cref="ComponentId"/> of the Wave 8B dual-canvas control.</summary>
    public ComponentId LastCanvasControlId { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        LastPageOwner = b.OwnerId;
        Style rootStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Padding = Edges.All(12f),
            GapRow = 8f,
            BorderRadius = Corners.All(12f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        _ = b.OpenCol(in rootStyle, b.OwnerId.Value, 100u);
        try
        {
            _ = b.Text(HeadingStyle(), "Lane A (A8a + A8b) — Ownership, Fragments & Scoped Interactive Canvas"u8);

            Style columnsStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                GapColumn = 12f,
                AlignItems = AlignItems.FlexStart,
            };
            _ = b.OpenRow(in columnsStyle, b.OwnerId.Value, 102u);
            try
            {
                Style leftColStyle = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    FlexGrow = 1f,
                    FlexBasis = Dimension.Px(0f),
                    GapRow = 6f,
                };
                _ = b.OpenCol(in leftColStyle, b.OwnerId.Value, 103u);
                try
                {
                    if (!b.TryGetChild(selfId, 1u, 1u, out ShowcaseCard? card, out ComponentId cardId))
                    {
                        card = new ShowcaseCard();
                        cardId = b.MountChild(selfId, 1u, 1u, card);
                    }

                    card.ChildContent = new RenderFragment(this, selfId, CardBodyThunk, CardScopeKey);
                    b.RenderChild(card, cardId, paramsChanged: false, forceRender: true);
                    LastCardOwnerAfterFragment = card.LastOwnerAfterFragment;

                    Style rowStyle = Style.Default with { Direction = FlexDirection.Row, GapColumn = 8f, AlignItems = AlignItems.Center };
                    _ = b.OpenRow(in rowStyle, b.OwnerId.Value, 101u);
                    try
                    {
                        EmitButton(ref b, b.OwnerId, SwapOrderButtonKey, "Swap Order (101 <-> 102)"u8, ColorToken.FromRgba(29, 78, 216, 255));
                        EmitButton(ref b, b.OwnerId, ToggleFaultButtonKey, _simulateFault ? "Fault Armed (Recover Below)"u8 : "Trigger Fragment Fault"u8, ColorToken.FromRgba(185, 28, 28, 255));
                    }
                    finally { b.CloseRow(); }

                    if (!b.TryGetChild(selfId, 2u, 1u, out ShowcaseItemList? list, out ComponentId listId))
                    {
                        list = new ShowcaseItemList();
                        listId = b.MountChild(selfId, 2u, 1u, list);
                    }

                    list.Items = _items;
                    list.ItemTemplate = new RenderFragment<ShowcaseItem>(this, selfId, ItemTemplateThunk, ItemListScopeKey);
                    b.RenderChild(list, listId, paramsChanged: false, forceRender: true);

                    if (!b.TryGetChild(selfId, 3u, 1u, out ErrorBoundary? boundary, out ComponentId boundaryId))
                    {
                        boundary = new ErrorBoundary();
                        boundaryId = b.MountChild(selfId, 3u, 1u, boundary);
                    }

                    bool boundaryParamsChanged = boundary.RecoverKey != _recoverVersion;
                    boundary.RecoverKey = _recoverVersion;
                    boundary.ChildContent = new RenderFragment(this, selfId, FaultBodyThunk, BoundaryContentScopeKey);
                    boundary.ErrorContent = new RenderFragment<Exception>(this, selfId, FaultFallbackThunk, BoundaryErrorScopeKey);
                    b.RenderChild(boundary, boundaryId, paramsChanged: boundaryParamsChanged, forceRender: true);
                }
                finally { b.CloseCol(); }

                Style rightColStyle = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Px(376f),
                    FlexShrink = 0f,
                };
                _ = b.OpenCol(in rightColStyle, b.OwnerId.Value, 104u);
                try
                {
                    if (!b.TryGetChild(selfId, 4u, 1u, out LaneACanvasMarkerControl? canvasControl, out ComponentId canvasControlId))
                    {
                        canvasControl = new LaneACanvasMarkerControl();
                        canvasControlId = b.MountChild(selfId, 4u, 1u, canvasControl);
                    }

                    LastCanvasControlId = canvasControlId;
                    b.RenderChild(canvasControl, canvasControlId, paramsChanged: false, forceRender: true);
                }
                finally { b.CloseCol(); }
            }
            finally { b.CloseRow(); }

            _ = b.Text(SubtleStyle(), $"Trace: Page={LastPageOwner.Value} -> CardFrag=({LastCardFragmentOwner.Value}, scope={LastCardFragmentScope}) -> CardRestored={LastCardOwnerAfterFragment.Value} | Item101=({LastItem101Owner.Value}, scope={LastItem101Scope})");
        }
        finally { b.CloseCol(); }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        if (e.StableKey == CardActionResolvedKey) _parentCardClicks++;
        else if (e.StableKey == SwapOrderButtonKey) (_items[0], _items[1]) = (_items[1], _items[0]);
        else if (e.StableKey == ToggleFaultButtonKey) _simulateFault = true;
        else if (e.StableKey == RecoverActionResolvedKey) { _simulateFault = false; _recoverVersion++; }
        else if (e.StableKey == Item101ActionResolvedKey) _item101Clicks++;
        else if (e.StableKey == Item102ActionResolvedKey) _item102Clicks++;
        else return;
        StateHasChanged();
    }

    private static void RenderCardBody(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey)
    {
        var page = (LaneAShowcasePage)ownerObj;
        page.LastCardFragmentOwner = fb.OwnerId;
        page.LastCardFragmentScope = scopeKey;
        _ = fb.Text(SubtleStyle(), $"Parent fragment inside Card: OwnerId={fb.OwnerId.Value}, scopeKey={scopeKey}, clicks={page._parentCardClicks}");
        EmitButton(ref fb, fb.OwnerId, ResolveScopedKey(scopeKey, CardActionLocalKey), "Parent-Owned Save Inside Card"u8, ColorToken.FromRgba(15, 118, 110, 255));
    }

    private static void RenderItemRow(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey, in ShowcaseItem item)
    {
        var page = (LaneAShowcasePage)ownerObj;
        if (item.Id == 101u)
        {
            page.LastItem101Owner = fb.OwnerId;
            page.LastItem101Scope = scopeKey;
        }

        Style itemRowStyle = BorderedRowStyle(ThemeColorId.BorderSubtle);
        _ = fb.OpenRow(in itemRowStyle, fb.OwnerId.Value, ResolveScopedKey(scopeKey, 10u));
        try
        {
            int clicks = item.Id == 101u ? page._item101Clicks : page._item102Clicks;
            _ = fb.Text(SubtleStyle(), $"Item #{item.Id} (Owner={fb.OwnerId.Value}, scope={scopeKey}, clicks={clicks})");
            EmitButton(ref fb, fb.OwnerId, ResolveScopedKey(scopeKey, ItemActionLocalKey), "Parent Action"u8, ColorToken.FromRgba(37, 99, 235, 255));
            if (item.HasEditor)
            {
                uint editorKey = ResolveScopedKey(scopeKey, ItemEditorLocalKey);
                if (!fb.TryGetChild(fb.OwnerId, 40u, editorKey, out InlineItemEditor? editor, out ComponentId editorId))
                {
                    editor = new InlineItemEditor();
                    editorId = fb.MountChild(fb.OwnerId, 40u, editorKey, editor);
                }

                page.LastItem101EditorId = editorId;
                fb.RenderChild(editor, editorId, paramsChanged: false, forceRender: false);
            }
        }
        finally { fb.CloseRow(); }
    }

    private static void RenderFaultBody(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey)
    {
        if (((LaneAShowcasePage)ownerObj)._simulateFault) throw new InvalidOperationException("Simulated Lane A fragment fault");
        _ = fb.Text(SubtleStyle(), $"ErrorBoundary healthy (Owner={fb.OwnerId.Value}, scopeKey={scopeKey})");
    }

    private static void RenderFaultFallback(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey, in Exception ex)
    {
        Style fallbackStyle = BorderedRowStyle(ThemeColorId.Danger);
        _ = fb.OpenRow(in fallbackStyle, fb.OwnerId.Value, ResolveScopedKey(scopeKey, 1u));
        try
        {
            _ = fb.Text(SubtleStyle(), $"Caught in parent ErrorContent (Owner={fb.OwnerId.Value}, scope={scopeKey})");
            EmitButton(ref fb, fb.OwnerId, ResolveScopedKey(scopeKey, RecoverActionLocalKey), "Recover Boundary"u8, ColorToken.FromRgba(21, 128, 61, 255));
        }
        finally { fb.CloseRow(); }
    }

    private static uint ResolveScopedKey(uint scopeKey, uint localKey) =>
        scopeKey == 0u ? localKey : RaviaKeys.Combine(scopeKey, localKey);

    private static void EmitButton(scoped ref FrameBuilder b, ComponentId owner, uint resolvedKey, ReadOnlySpan<byte> labelUtf8, ColorToken bg)
    {
        Style btnStyle = FrameBuilder.ButtonDefaultStyle with
        {
            Padding = new Edges(4f, 10f, 4f, 10f),
            MinHeight = Dimension.Px(28f),
            BorderRadius = Corners.All(6f),
            Background = bg,
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenButton(in btnStyle, owner.Value, resolvedKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable, ElementNode.SimpleEventSlot);
        try
        {
            Style labelStyle = Style.Default with { FontSize = 12f, FontWeight = 600, TextColor = ColorToken.FromRgba(255, 255, 255, 255) };
            _ = b.Text(in labelStyle, labelUtf8);
        }
        finally { b.CloseButton(); }
    }

    private static Style BorderedRowStyle(ThemeColorId border) => Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        GapColumn = 8f,
        Padding = Edges.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(border),
        BorderRadius = Corners.All(8f),
    };

    private static Style HeadingStyle() => Style.Default with { FontSize = 14f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };

    private static Style SubtleStyle() => Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };

    private readonly struct ShowcaseItem(uint id, bool hasEditor)
    {
        public readonly uint Id = id;
        public readonly bool HasEditor = hasEditor;
    }

    private sealed class ShowcaseCard : RaviaComponent
    {
        private const uint HeaderKey = 1u;
        private const uint FooterKey = 2u;
        private int _headerClicks;
        private int _footerClicks;

        public RenderFragment ChildContent { get; set; }
        public ComponentId LastOwnerAfterFragment { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style cardStyle = Style.Default with { Direction = FlexDirection.Column, Padding = Edges.All(8f), GapRow = 6f, BorderWidth = 1f, BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle), BorderRadius = Corners.All(10f) };
            _ = b.OpenCol(in cardStyle, b.OwnerId.Value, 10u);
            try
            {
                _ = b.Text(SubtleStyle(), $"Card Header (CardOwner={b.OwnerId.Value}, header={_headerClicks}, footer={_footerClicks})");
                EmitButton(ref b, b.OwnerId, HeaderKey, "Card Header Action"u8, ColorToken.FromRgba(51, 65, 85, 255));
                ChildContent.Invoke(ref b);
                LastOwnerAfterFragment = b.OwnerId;
                EmitButton(ref b, b.OwnerId, FooterKey, "Card Footer Action"u8, ColorToken.FromRgba(71, 85, 105, 255));
            }
            finally { b.CloseCol(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click) return;
            if (e.StableKey == HeaderKey) { _headerClicks++; StateHasChanged(); }
            else if (e.StableKey == FooterKey) { _footerClicks++; StateHasChanged(); }
        }
    }

    private sealed class ShowcaseItemList : RaviaComponent
    {
        public ShowcaseItem[] Items { get; set; } = [];
        public RenderFragment<ShowcaseItem> ItemTemplate { get; set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style listStyle = Style.Default with { Direction = FlexDirection.Column, GapRow = 6f };
            _ = b.OpenCol(in listStyle, b.OwnerId.Value, 1u);
            try
            {
                ShowcaseItem[] items = Items;
                for (int i = 0; i < items.Length; i++) ItemTemplate.Invoke(ref b, in items[i], itemKey: items[i].Id);
            }
            finally { b.CloseCol(); }
        }
    }

    private sealed class InlineItemEditor : RaviaComponent
    {
        private const uint IncrementKey = 1u;
        private int _draftCount;

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style editorStyle = Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 6f };
            _ = b.OpenRow(in editorStyle, b.OwnerId.Value, 10u);
            try
            {
                _ = b.Text(SubtleStyle(), $"Editor(Owner={b.OwnerId.Value}, draft={_draftCount})");
                EmitButton(ref b, b.OwnerId, IncrementKey, "+1 Draft"u8, ColorToken.FromRgba(124, 58, 237, 255));
            }
            finally { b.CloseRow(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == IncrementKey) { _draftCount++; StateHasChanged(); }
        }
    }
}
