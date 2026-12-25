namespace Ravia.Controls;

/// <summary>
/// Rich swipeable media carousel composing <see cref="PagerView"/> with clickable page indicator dots
/// and <see cref="InputModality"/>-aware previous/next chevron buttons (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Carousel")]
public sealed class Carousel : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Carousel;

    private const uint PagerCallSiteId = 1u;
    private const uint RootKey = 0x4352_5254u; // 'CRRT'
    private const uint DotStripKey = 0x4352_4453u; // 'CRDS'
    private const uint PrevBtnKey = 0x4352_5350u; // 'CRSP'
    private const uint NextBtnKey = 0x4352_534Eu; // 'CRSN'
    private const uint DotKeySalt = 0x4352_4454u; // 'CRDT'
    private const ushort PrevSlotId = 1;
    private const ushort NextSlotId = 2;
    private const ushort DotSlotId = 3;
    private const int MaxVisibleDots = 12;

    private static readonly RaviaCallbackDelegate<int> s_onPageChangedThunk = static (owner, idx) =>
        ((Carousel)owner).OnPagerIndexChanged(idx);

    private readonly RaviaCallback<int> _pagerChangedCallback;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);

    /// <summary>Creates a <see cref="Carousel"/> component.</summary>
    public Carousel()
    {
        _pagerChangedCallback = new RaviaCallback<int>(this, s_onPageChangedThunk);
    }

    /// <summary>Total number of items/slides.</summary>
    [Parameter]
    public int ItemCount { get; set; }

    /// <summary>Zero-based index of the currently visible slide.</summary>
    [Parameter]
    public int ActiveIndex { get; set; }

    /// <summary>Zero-GC callback invoked when the active slide index changes (supports <c>@bind-ActiveIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> ActiveIndexChanged { get; set; }

    /// <summary>Templated slide builder invoked with the zero-based item index by <c>in</c> reference (0 B GC).</summary>
    [Parameter]
    public RenderFragment<int> ItemTemplate { get; set; }

    /// <summary>When <c>true</c>, swiping or stepping past the ends wraps continuously around.</summary>
    [Parameter]
    public bool Loop { get; set; }

    /// <summary>When <c>true</c> (default), enables horizontal swipe gestures.</summary>
    [Parameter]
    public bool SwipeEnabled { get; set; } = true;

    /// <summary>When <c>true</c> (default), renders clickable indicator dots below the viewport.</summary>
    [Parameter]
    public bool ShowIndicators { get; set; } = true;

    /// <summary>When <c>true</c> (default), displays previous/next overlay chevron buttons under pointer input.</summary>
    [Parameter]
    public bool ShowArrows { get; set; } = true;

    /// <summary>When <c>true</c>, shows prev/next overlay chevron buttons even under <see cref="InputModality.Touch"/>.</summary>
    [Parameter]
    public bool AlwaysShowArrows { get; set; }

    /// <summary>Optional horizontal spacing in logical points between adjacent slides (default <c>0</c>).</summary>
    [Parameter]
    public float PageSpacing { get; set; }

    /// <summary>Optional explicit accessibility label forwarded to the underlying <see cref="PagerView"/>.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key forwarded to the underlying <see cref="PagerView"/>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Carousel.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        int count = Math.Max(0, ItemCount);
        int active = count > 0 ? Math.Clamp(ActiveIndex, 0, count - 1) : 0;

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 8f,
        };
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);
        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.Group);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }

        // Stage wrapper holding PagerView and optional overlay arrows.
        Style stageStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinHeight = Dimension.Px(120f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in stageStyle);

        if (!b.TryGetChild(selfId, PagerCallSiteId, 0u, out PagerView? pager, out ComponentId pagerId))
        {
            pager = new PagerView { SuppressGlobalTargetStyle = true };
            pagerId = b.MountChild(selfId, PagerCallSiteId, 0u, pager);
        }

        StyleOverride fillPager = StyleOverride.Empty.WithFlexGrow(1f).WithHeight(Dimension.Percent(100f));
        bool changed = false;
        if (pager.PageCount != count) { pager.PageCount = count; changed = true; }
        if (pager.PageIndex != active) { pager.PageIndex = active; changed = true; }
        if (pager.PageIndexChanged != _pagerChangedCallback) { pager.PageIndexChanged = _pagerChangedCallback; changed = true; }
        if (pager.PageTemplate != ItemTemplate) { pager.PageTemplate = ItemTemplate; changed = true; }
        if (pager.Loop != Loop) { pager.Loop = Loop; changed = true; }
        if (pager.SwipeEnabled != SwipeEnabled) { pager.SwipeEnabled = SwipeEnabled; changed = true; }
        if (MathF.Abs(pager.PageSpacing - PageSpacing) > 1e-4f) { pager.PageSpacing = PageSpacing; changed = true; }
        if (pager.Unstyled != Unstyled) { pager.Unstyled = Unstyled; changed = true; }
        if (!string.Equals(pager.AriaLabel, AriaLabel, StringComparison.Ordinal)) { pager.AriaLabel = AriaLabel; changed = true; }
        if (!string.Equals(pager.TestId, TestId, StringComparison.Ordinal)) { pager.TestId = TestId; changed = true; }
        if (!pager.Style.Equals(fillPager)) { pager.Style = fillPager; changed = true; }
        pager.SuppressGlobalTargetStyle = true;

        b.RenderChild(pager, pagerId, paramsChanged: changed, forceRender: ItemTemplate.HasValue);

        bool renderArrows = ShowArrows && count > 1 && (AlwaysShowArrows || _viewport.InputModality != InputModality.Touch);
        if (renderArrows)
        {
            bool canPrev = Loop || active > 0;
            bool canNext = Loop || active < count - 1;
            if (canPrev)
            {
                RenderArrowButton(ref b, selfId, PrevBtnKey, PrevSlotId, RaviaIcon.ChevronLeft, "Previous slide", isLeft: true);
            }

            if (canNext)
            {
                RenderArrowButton(ref b, selfId, NextBtnKey, NextSlotId, RaviaIcon.ChevronRight, "Next slide", isLeft: false);
            }
        }

        b.CloseBox(); // stage

        if (ShowIndicators && count > 1)
        {
            int dotCount = Math.Min(count, MaxVisibleDots);
            int windowStart = count > dotCount
                ? Math.Clamp(active - (dotCount / 2), 0, count - dotCount)
                : 0;
            Style dotsRow = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                GapColumn = 6f,
                FlexShrink = 0f,
            };
            uint stripIdx = b.OpenBox(in dotsRow, selfId.Value, DotStripKey);
            b.SetAccessibilityRole(stripIdx, selfId.Value, DotStripKey, AccessibilityRole.TabList);
            b.SetAccessibilityLabel(stripIdx, selfId.Value, DotStripKey, "Slides");
            b.SetFocusScope(stripIdx, selfId.Value, DotStripKey, FocusScopeMode.Directional2D | FocusScopeMode.Wrap);

            for (int i = 0; i < dotCount; i++)
            {
                int pageIndex = windowStart + i;
                uint dotKey = DotKeySalt ^ (uint)(pageIndex + 1);
                bool isActive = pageIndex == active;
                float hitDim = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 18f, ControlMetrics.MinTouchTargetPt);
                Style dotHit = global::Ravia.Style.Default with
                {
                    MinWidth = Dimension.Px(hitDim),
                    MinHeight = Dimension.Px(hitDim),
                    JustifyContent = JustifyContent.Center,
                    AlignItems = AlignItems.Center,
                    Flags = StyleFlags.RoleButton,
                };
                uint hitIdx = b.OpenBox(
                    in dotHit,
                    selfId.Value,
                    dotKey,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                    DotSlotId);
                b.SetAccessibilityRole(hitIdx, selfId.Value, dotKey, AccessibilityRole.Tab);
                b.SetAccessibilityLabel(hitIdx, selfId.Value, dotKey, isActive ? "Current slide" : "Go to slide");
                b.SetAccessibilityState(hitIdx, selfId.Value, dotKey, isActive ? AccessibilityStates.Selected : AccessibilityStates.None);

                Style pill = global::Ravia.Style.Default with
                {
                    Width = Dimension.Px(isActive ? 18f : 7f),
                    Height = Dimension.Px(7f),
                    BorderRadius = Corners.All(3.5f),
                    Background = ColorToken.FromTheme(isActive ? ThemeColorId.Accent : ThemeColorId.BorderStrong),
                };
                _ = b.Box(in pill);
                b.CloseBox();
            }

            b.CloseBox();
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click || ItemCount <= 1)
        {
            return;
        }

        int count = ItemCount;
        int active = Math.Clamp(ActiveIndex, 0, count - 1);

        if (slotId == PrevSlotId)
        {
            int next = Loop ? (active - 1 + count) % count : Math.Max(0, active - 1);
            if (next != ActiveIndex) ActiveIndexChanged.Invoke(next);
            return;
        }

        if (slotId == NextSlotId)
        {
            int next = Loop ? (active + 1) % count : Math.Min(count - 1, active + 1);
            if (next != ActiveIndex) ActiveIndexChanged.Invoke(next);
            return;
        }

        if (slotId == DotSlotId)
        {
            int idx = (int)(e.StableKey ^ DotKeySalt) - 1;
            if ((uint)idx < (uint)count && idx != ActiveIndex)
            {
                ActiveIndexChanged.Invoke(idx);
            }
        }
    }

    private void OnPagerIndexChanged(int nextIndex)
    {
        if (nextIndex != ActiveIndex)
        {
            ActiveIndexChanged.Invoke(nextIndex);
        }
    }

    private void RenderArrowButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ushort slotId,
        RaviaIcon icon,
        string ariaLabel,
        bool isLeft)
    {
        float size = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        bool hovered = b.IsHovered(selfId.Value, key);
        bool focused = b.ShouldShowFocusRing(selfId.Value, key);

        Style btnStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = isLeft
                ? new Edges(float.NaN, float.NaN, 12f, 10f)
                : new Edges(float.NaN, 10f, 12f, float.NaN),
            Width = Dimension.Px(size),
            Height = Dimension.Px(size),
            BorderRadius = Corners.All(size * 0.5f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.SurfaceElevated),
            BorderWidth = focused ? 2f : 1f,
            BorderColor = ColorToken.FromTheme(focused ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            ShadowBlur = 8f,
            ShadowOffsetY = 2f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            Flags = StyleFlags.RoleButton,
        };
        uint btnIdx = b.OpenBox(
            in btnStyle,
            selfId.Value,
            key,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            slotId);
        b.SetAccessibilityLabel(btnIdx, selfId.Value, key, ariaLabel);

        Style iconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Icon(in iconStyle, icon);
        b.CloseBox();
    }
}
