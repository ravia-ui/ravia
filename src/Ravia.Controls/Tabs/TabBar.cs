using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Horizontal tab bar supporting <see cref="TabBarVariant.Underline"/> and <see cref="TabBarVariant.Pill"/>
/// styles, optional horizontal <see cref="Scrollable"/> overflow with content-space GPU spring indicator
/// (<see cref="ScrollStateTable.ComputeContentSpaceBounds"/>), live <see cref="IndicatorProgress"/> finger-swipe
/// tracking, WCAG-safe badges, keyboard (<c>Left</c>/<c>Right</c>/<c>Home</c>/<c>End</c>) with RTL mirroring,
/// and <see cref="AccessibilityRole.TabList"/> / <see cref="AccessibilityRole.Tab"/> semantics (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("TabBar")]
public sealed class TabBar : RaviaComponent
{
    private static readonly StyleOverride s_underlineVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    private static readonly StyleOverride s_pillVisualDefaults = StyleOverride.Empty
        .WithPadding(new Edges(PillPadPt, PillPadPt, PillPadPt, PillPadPt))
        .WithBorderRadius(Corners.All(10f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.TabBar;

    private const uint TrackKey = 0x5441_4254u; // 'TABT'
    private const uint ScrollKey = 0x5441_4253u; // 'TABS'
    private const uint IndXSpringKey = 0x5441_4258u; // 'TABX'
    private const uint IndWSpringKey = 0x5441_4257u; // 'TABW'
    private const uint TabKeySalt = 0x5441_4249u; // 'TABI'
    private const ushort TabSlotId = 1;
    private const float PillPadPt = 3f;

    private static readonly SpringConfig IndicatorSpring = new(stiffness: 380f, damping: 32f, mass: 1f, positionEpsilon: 0.25f);

    private readonly RaviaScrollController _scrollController = new();
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private float _settledTrackX;
    private float _settledTrackW;
    private float _settledTrackH;
    private float[] _tabX = new float[16];
    private float[] _tabW = new float[16];
    private float[] _tabBoxW = new float[16];
    private float[] _tabBoxH = new float[16];
    private bool[] _tabSettled = new bool[16];
    private bool _springInitialized;
    private bool _lastIsRtl;
    private int _lastScrolledIndex = -1;

    /// <summary>Ordered tab items displayed in this bar.</summary>
    [Parameter]
    public IReadOnlyList<TabItem>? Items { get; set; }

    /// <summary>Zero-based active tab index.</summary>
    [Parameter]
    public int SelectedIndex { get; set; }

    /// <summary>Zero-GC callback invoked when the active tab index changes (supports <c>@bind-SelectedIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> SelectedIndexChanged { get; set; }

    /// <summary>Optional active tab identifier matched against <see cref="TabItem.Id"/>.</summary>
    [Parameter]
    public string? SelectedId { get; set; }

    /// <summary>Zero-GC callback invoked when the active tab identifier changes (supports <c>@bind-SelectedId</c>).</summary>
    [Parameter]
    public RaviaCallback<string?> SelectedIdChanged { get; set; }

    /// <summary>Visual indicator style (default <see cref="TabBarVariant.Underline"/>).</summary>
    [Parameter]
    public TabBarVariant Variant { get; set; } = TabBarVariant.Underline;

    /// <summary>When <c>true</c>, wraps the tab strip in a horizontal scroll container and auto-scrolls the active tab into view.</summary>
    [Parameter]
    public bool Scrollable { get; set; }

    /// <summary>Optional live fractional tab index (<c>[0, Items.Count - 1]</c>) tracking a <see cref="TabView"/> swipe 1:1.</summary>
    [Parameter]
    public float? IndicatorProgress { get; set; }

    /// <summary>Optional custom tab header chip template invoked per <see cref="TabItem"/>.</summary>
    [Parameter]
    public RenderFragment<TabItem>? HeaderTemplate { get; set; }

    /// <summary>When <c>true</c>, disables all tabs.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the tab list.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>TabBar.variant</c> rules (distinct from domain <see cref="Variant"/>).</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Internal isolation flag set when mounted privately inside composite controls (e.g., <see cref="Tabs"/>).</summary>
    internal bool SuppressGlobalTargetStyle { get; set; }

    /// <summary>Last resolved GPU indicator X coordinate in track or scroll-content space (for diagnostics/tests).</summary>
    public float IndicatorX { get; private set; }

    /// <summary>Last resolved GPU indicator width in logical points.</summary>
    public float IndicatorWidth { get; private set; }

    /// <summary>Optional internal link wired by <see cref="Tabs"/> for 0 B live swipe progress.</summary>
    internal TabSwipeLink? SwipeLink { get; set; }

    internal void NotifySwipeProgressChanged() => StateHasChanged();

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
        SwipeLink?.AttachTabBar(this);
        _lastIsRtl = b.IsRtl;

        IReadOnlyList<TabItem>? items = Items;
        int count = items?.Count ?? 0;
        EnsureTabBuffers(count);

        int activeIndex = ResolveSelectedIndex(items);
        if (Scrollable && activeIndex >= 0 && activeIndex != _lastScrolledIndex)
        {
            _lastScrolledIndex = activeIndex;
            _scrollController.EnsureKeyVisible(PackTabKey(activeIndex), marginPx: 16f);
        }

        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 40f, ControlMetrics.MinTouchTargetPt);
        float minTabW = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 48f, ControlMetrics.MinTouchTargetPt);
        bool isPill = Variant == TabBarVariant.Pill;

        if (!Scrollable && TryGetSettledLayoutBox(out LayoutBox settledTrack, TrackKey) && settledTrack.Width > 1f)
        {
            _settledTrackX = settledTrack.X;
            _settledTrackW = settledTrack.Width;
            _settledTrackH = settledTrack.Height;
        }

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Stretch,
            FlexShrink = 0f,
        };
        ref readonly StyleOverride visualDefaults = ref (isPill ? ref s_pillVisualDefaults : ref s_underlineVisualDefaults);
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            in visualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            Disabled ? StyleConditionFlags.Disabled : StyleConditionFlags.None,
            suppressGlobalRules: SuppressGlobalTargetStyle,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);
        ControlRootStyleHelper.EnforceTouchMinSize(ref rootStyle, _viewport.InputModality, enforceMinHeight: true);

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref rootStyle, in resolved);
        }

        uint rootIdx;
        int scrollSlotIdx = -1;
        if (Scrollable)
        {
            rootIdx = b.OpenScrollView(
                in rootStyle,
                ScrollDirection.Horizontal,
                showScrollbar: false,
                selfId.Value,
                ScrollKey,
                InteractionFlags.None,
                ElementNode.NoEventSlot,
                scrollToEndKey: 0,
                enablePullToRefresh: false,
                isRefreshing: false,
                pullToRefreshThreshold: ScrollStateTable.DefaultPullToRefreshThresholdPx,
                hasEndReachedHandler: false,
                endReachedThreshold: ScrollStateTable.DefaultEndReachedThresholdPx,
                controller: _scrollController,
                scrollbarVisibility: ScrollbarVisibility.Never);
            _ = b.TryGetEnclosingScrollMetrics(out scrollSlotIdx, out _, out _, out _, out _, out _);
        }
        else
        {
            rootIdx = b.OpenBox(in rootStyle, selfId.Value, TrackKey);
            b.RegisterLayoutSettleWaiter(selfId, rootIdx, _settledTrackW, _settledTrackH, TrackKey);
        }

        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);

        uint a11yKey = Scrollable ? ScrollKey : TrackKey;
        b.SetAccessibilityRole(rootIdx, selfId.Value, a11yKey, AccessibilityRole.TabList);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, a11yKey, AriaLabel);
        }

        b.SetTestId(rootIdx, selfId.Value, a11yKey, TestId);

        float trackBorder = float.IsFinite(rootStyle.BorderWidth) && rootStyle.BorderWidth > 0f ? rootStyle.BorderWidth : 0f;
        float padTop = float.IsFinite(rootStyle.Padding.Top) && rootStyle.Padding.Top >= 0f ? rootStyle.Padding.Top : 0f;
        float padBottom = float.IsFinite(rootStyle.Padding.Bottom) && rootStyle.Padding.Bottom >= 0f ? rootStyle.Padding.Bottom : 0f;
        float padLeft = float.IsFinite(rootStyle.Padding.Left) && rootStyle.Padding.Left >= 0f ? rootStyle.Padding.Left : 0f;

        // Collect settled coordinates for every tab (in true scroll content-space when Scrollable == true).
        for (int i = 0; i < count; i++)
        {
            uint tKey = PackTabKey(i);
            if (TryGetSettledLayoutBox(out LayoutBox tabBox, tKey) && tabBox.Width > 1f)
            {
                _tabBoxW[i] = tabBox.Width;
                _tabBoxH[i] = tabBox.Height;
                if (Scrollable && scrollSlotIdx >= 0 &&
                    b.TryComputeSettledContentSpaceBounds(scrollSlotIdx, in tabBox, out float contentX, out _, out float w, out _))
                {
                    _tabX[i] = MathF.Max(0f, contentX);
                    _tabW[i] = w;
                    _tabSettled[i] = true;
                }
                else if (!Scrollable)
                {
                    _tabX[i] = MathF.Max(0f, tabBox.X - _settledTrackX - trackBorder);
                    _tabW[i] = tabBox.Width;
                    _tabSettled[i] = true;
                }
            }
        }

        float? liveProgress = IndicatorProgress ?? SwipeLink?.LiveProgress;
        bool hasIndicatorGeometry = ResolveIndicatorTarget(
            count,
            activeIndex,
            liveProgress,
            out float targetX,
            out float targetW);

        if (isPill && hasIndicatorGeometry)
        {
            EmitIndicator(ref b, selfId, isPill: true, liveProgress.HasValue, targetX, targetW, padLeft, padTop, padBottom);
        }

        Span<byte> badgeBuf = stackalloc byte[16];
        for (int i = 0; i < count; i++)
        {
            TabItem item = items![i];
            uint tKey = PackTabKey(i);
            bool isSelected = i == activeIndex;
            bool tabDisabled = Disabled || item.IsDisabled;
            bool hovered = !tabDisabled && !isSelected && b.IsHovered(selfId.Value, tKey);
            bool focused = !tabDisabled && b.ShouldShowFocusRing(selfId.Value, tKey);

            Style tabStyle = global::Ravia.Style.Default with
            {
                FlexGrow = Scrollable ? 0f : 1f,
                FlexShrink = Scrollable ? 0f : 1f,
                FlexBasis = Scrollable ? Dimension.Auto : Dimension.Px(0f),
                MinWidth = Dimension.Px(minTabW),
                MinHeight = Dimension.Px(MathF.Max(0f, minH - (isPill ? padTop + padBottom : 0f))),
                Direction = FlexDirection.Row,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                GapColumn = 6f,
                Padding = new Edges(6f, 12f, 6f, 12f),
                BorderRadius = isPill ? Corners.All(7f) : Corners.Zero,
                Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                BorderWidth = focused ? 1.5f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            };

            if (tabDisabled && !Disabled)
            {
                var tabDimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
                b.AttachVisualEffect(ref tabStyle, in tabDimFx);
            }

            InteractionFlags flags = tabDisabled
                ? InteractionFlags.None
                : InteractionFlags.Clickable |
                  InteractionFlags.Hoverable |
                  InteractionFlags.Focusable |
                  InteractionFlags.KeyInput |
                  InteractionFlags.Ripple;

            uint tabIdx = b.OpenBox(
                in tabStyle,
                selfId.Value,
                tKey,
                flags,
                tabDisabled ? ElementNode.NoEventSlot : TabSlotId);
            b.RegisterLayoutSettleWaiter(selfId, tabIdx, _tabBoxW[i], _tabBoxH[i], tKey);
            b.SetAccessibilityRole(tabIdx, selfId.Value, tKey, AccessibilityRole.Tab);
            b.SetAccessibilityValue(tabIdx, selfId.Value, tKey, isSelected ? "Selected"u8 : ReadOnlySpan<byte>.Empty);
            AccessibilityStates tabStates = AccessibilityStates.None;
            if (isSelected)
            {
                tabStates |= AccessibilityStates.Selected;
            }

            if (tabDisabled)
            {
                tabStates |= AccessibilityStates.Disabled;
            }

            b.SetAccessibilityState(tabIdx, selfId.Value, tKey, tabStates);

            if (HeaderTemplate.HasValue)
            {
                HeaderTemplate.Value.Invoke(ref b, in item, itemKey: (uint)(i + 1));
            }
            else
            {
                ColorToken fg = tabDisabled
                    ? ColorToken.FromTheme(ThemeColorId.TextSecondary)
                    : isSelected
                        ? ColorToken.FromTheme(ThemeColorId.TextPrimary)
                        : ColorToken.FromTheme(ThemeColorId.TextSecondary);

                if (item.Icon.HasValue)
                {
                    Style iconStyle = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Px(14f),
                        Height = Dimension.Px(14f),
                        TextColor = fg,
                        FlexShrink = 0f,
                    };
                    _ = b.Icon(in iconStyle, item.Icon.Value);
                }

                Style labelStyle = global::Ravia.Style.Default with
                {
                    FontSize = 13f,
                    FontWeight = isSelected ? (ushort)600 : (ushort)500,
                    TextColor = fg,
                    Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                };
                _ = b.Text(in labelStyle, $"{item.Label}");

                if (item.BadgeCount.HasValue || !string.IsNullOrEmpty(item.BadgeText))
                {
                    Style badgeBox = global::Ravia.Style.Default with
                    {
                        Padding = new Edges(1f, 6f, 1f, 6f),
                        BorderRadius = Corners.All(999f),
                        Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
                        BorderWidth = 1f,
                        BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
                        FlexShrink = 0f,
                    };
                    _ = b.OpenBox(in badgeBox);
                    Style badgeTxt = global::Ravia.Style.Default with
                    {
                        FontSize = 11f,
                        FontWeight = 600,
                        TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
                        Flags = StyleFlags.TextNoWrap,
                    };
                    if (item.BadgeCount.HasValue &&
                        item.BadgeCount.Value.TryFormat(badgeBuf, out int written, default, CultureInfo.InvariantCulture))
                    {
                        _ = b.Text(in badgeTxt, badgeBuf[..written]);
                    }
                    else if (!string.IsNullOrEmpty(item.BadgeText))
                    {
                        _ = b.Text(in badgeTxt, $"{item.BadgeText}");
                    }

                    b.CloseBox();
                }
            }

            b.CloseBox();
        }

        if (!isPill && hasIndicatorGeometry)
        {
            EmitIndicator(ref b, selfId, isPill: false, liveProgress.HasValue, targetX, targetW, padLeft, padTop, padBottom);
        }

        if (Scrollable)
        {
            b.CloseScrollView();
        }
        else
        {
            b.CloseBox();
        }
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != TabSlotId)
        {
            return;
        }

        IReadOnlyList<TabItem>? items = Items;
        if (items is null || items.Count == 0)
        {
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            int idx = UnpackTabIndex(e.StableKey);
            if ((uint)idx < (uint)items.Count && !items[idx].IsDisabled)
            {
                SelectIndex(items, idx);
            }

            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            int cur = ResolveSelectedIndex(items);
            KeyCode key = (KeyCode)e.KeyCode;
            int rightDelta = _lastIsRtl ? -1 : +1;
            if (key == KeyCode.Right)
            {
                SelectNextEnabled(items, cur, rightDelta);
            }
            else if (key == KeyCode.Left)
            {
                SelectNextEnabled(items, cur, -rightDelta);
            }
            else if (key == KeyCode.Home)
            {
                SelectEdgeEnabled(items, fromEnd: false);
            }
            else if (key == KeyCode.End)
            {
                SelectEdgeEnabled(items, fromEnd: true);
            }
        }
    }

    private void EmitIndicator(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        bool isPill,
        bool isLiveSwipe,
        float targetX,
        float targetW,
        float padLeft,
        float padTop,
        float padBottom)
    {
        float indX;
        float indW;
        if (isLiveSwipe)
        {
            indX = targetX;
            indW = targetW;
            b.SetSpringValue(selfId, IndXSpringKey, indX, in IndicatorSpring);
            b.SetSpringValue(selfId, IndWSpringKey, indW, in IndicatorSpring);
            _springInitialized = true;
        }
        else
        {
            if (!_springInitialized)
            {
                b.SetSpringValue(selfId, IndXSpringKey, targetX, in IndicatorSpring);
                b.SetSpringValue(selfId, IndWSpringKey, targetW, in IndicatorSpring);
                _springInitialized = true;
            }

            indX = b.UseSpring(selfId, IndXSpringKey, targetX, in IndicatorSpring, out _);
            indW = b.UseSpring(selfId, IndWSpringKey, targetW, in IndicatorSpring, out _);
        }

        IndicatorX = indX;
        IndicatorWidth = MathF.Max(1f, indW);

        Style indStyle = isPill
            ? global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(padTop, float.NaN, padBottom, 0f),
                Width = Dimension.Px(IndicatorWidth),
                BorderRadius = Corners.All(7f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                ShadowBlur = 5f,
                ShadowOffsetY = 1f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            }
            : global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(float.NaN, float.NaN, 0f, 0f),
                Width = Dimension.Px(IndicatorWidth),
                Height = Dimension.Px(2.5f),
                BorderRadius = Corners.All(2f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };

        float visualX = isPill && !Scrollable ? MathF.Max(padLeft, indX) : indX;
        if (MathF.Abs(visualX) > 0.01f)
        {
            var fx = new VisualEffect(visualX, 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref indStyle, in fx);
        }

        _ = b.Box(in indStyle);
    }

    private bool ResolveIndicatorTarget(
        int count,
        int activeIndex,
        float? liveProgress,
        out float targetX,
        out float targetW)
    {
        targetX = 0f;
        targetW = 0f;
        if (count <= 0 || activeIndex < 0)
        {
            return false;
        }

        if (liveProgress.HasValue && float.IsFinite(liveProgress.Value))
        {
            float p = Math.Clamp(liveProgress.Value, 0f, count - 1);
            int lo = (int)MathF.Floor(p);
            int hi = Math.Min(count - 1, lo + 1);
            float frac = p - lo;
            if (_tabSettled[lo] && _tabSettled[hi])
            {
                targetX = _tabX[lo] + ((_tabX[hi] - _tabX[lo]) * frac);
                targetW = _tabW[lo] + ((_tabW[hi] - _tabW[lo]) * frac);
                return targetW > 1f;
            }
        }

        if (_tabSettled[activeIndex])
        {
            targetX = _tabX[activeIndex];
            targetW = _tabW[activeIndex];
            return targetW > 1f;
        }

        return false;
    }

    private int ResolveSelectedIndex(IReadOnlyList<TabItem>? items)
    {
        if (items is null || items.Count == 0)
        {
            return -1;
        }

        if (SelectedId is not null || SelectedIdChanged.HasValue)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Id, SelectedId, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        return Math.Clamp(SelectedIndex, 0, items.Count - 1);
    }

    private void SelectIndex(IReadOnlyList<TabItem> items, int index)
    {
        int prev = ResolveSelectedIndex(items);
        if (index == prev && string.Equals(SelectedId, items[index].Id, StringComparison.Ordinal))
        {
            return;
        }

        if (SelectedIndexChanged.HasValue && index != SelectedIndex)
        {
            SelectedIndexChanged.Invoke(index);
        }

        if (SelectedIdChanged.HasValue)
        {
            SelectedIdChanged.Invoke(items[index].Id);
        }
    }

    private void SelectNextEnabled(IReadOnlyList<TabItem> items, int start, int delta)
    {
        int count = items.Count;
        int cursor = start;
        for (int step = 0; step < count; step++)
        {
            cursor = (cursor + delta + count) % count;
            if (!items[cursor].IsDisabled)
            {
                SelectIndex(items, cursor);
                return;
            }
        }
    }

    private void SelectEdgeEnabled(IReadOnlyList<TabItem> items, bool fromEnd)
    {
        int start = fromEnd ? items.Count - 1 : 0;
        int end = fromEnd ? -1 : items.Count;
        int step = fromEnd ? -1 : +1;
        for (int i = start; i != end; i += step)
        {
            if (!items[i].IsDisabled)
            {
                SelectIndex(items, i);
                return;
            }
        }
    }

    private void EnsureTabBuffers(int count)
    {
        if (count <= _tabX.Length)
        {
            return;
        }

        int nextLen = Math.Max(count, _tabX.Length * 2);
        Array.Resize(ref _tabX, nextLen);
        Array.Resize(ref _tabW, nextLen);
        Array.Resize(ref _tabBoxW, nextLen);
        Array.Resize(ref _tabBoxH, nextLen);
        Array.Resize(ref _tabSettled, nextLen);
    }

    private static uint PackTabKey(int index) => TabKeySalt ^ (uint)(index + 1);

    private static int UnpackTabIndex(uint stableKey) => (int)(stableKey ^ TabKeySalt) - 1;
}
