namespace Ravia.Controls;

/// <summary>
/// Section container inside <see cref="CustomScrollView"/> supporting optional sticky header pinning
/// (<see cref="Sticky"/> = <c>true</c>). Registers its settled content-space bounds with the enclosing
/// <see cref="SliverScrollCoordinator"/> every frame (stamping <c>VisitedFrame = currentFrame</c>) and
/// replaces its in-flow header with an empty <see cref="HeaderHeight"/> spacer while hoisted into the
/// sticky band so interactive headers are never duplicated or overlapped (0 B steady-state GC).
/// </summary>
/// <remarks>
/// The enclosing <see cref="SliverScrollCoordinator"/> prunes sections whose <c>VisitedFrame</c> differs from the
/// current frame, so every mounted section must re-register on each <see cref="CustomScrollView"/> render.
/// Razor-generated <c>.ravia</c> call sites automatically pass <c>forceRender: true</c>; direct C# callers rendering
/// <see cref="SliverSection"/> via <see cref="FrameBuilder.RenderChild"/> MUST also pass <c>forceRender: true</c> so
/// non-scroll re-renders (e.g. <c>IsRefreshing</c> toggles or header hover) never evict a clean, memoized section.
/// </remarks>
[RaviaStyleTarget("SliverSection")]
public sealed class SliverSection : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SliverSection;

    private const uint SectionRootKey = 0x534C_5343u; // 'SLSC'

    private SliverScrollContext _scrollContext;
    private SliverScrollCoordinator? _coordinator;
    private float _settledWidth;
    private float _settledHeight;
    private uint _registeredKey;

    /// <summary>When <c>true</c> (default), pins <see cref="Header"/> below the collapsed app bar while scrolling through this section.</summary>
    [Parameter]
    public bool Sticky { get; set; } = true;

    /// <summary>Logical height of the section header in points (default <c>40 pt</c>).</summary>
    [Parameter]
    public float HeaderHeight { get; set; } = 40f;

    /// <summary>Section header fragment rendered in-flow or hoisted into the sticky band when pinned.</summary>
    [Parameter]
    public RenderFragment Header { get; set; }

    /// <summary>Primary section body (e.g. <see cref="SliverList{TItem}"/>, <see cref="VirtualizeGrid{TItem}"/>, or regular content).</summary>
    [Parameter]
    public RenderFragment Body { get; set; }

    /// <summary>Implicit body fallback used when <see cref="Body"/> is not specified.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out SliverScrollContext nextCtx) && !_scrollContext.Equals(nextCtx))
        {
            _scrollContext = nextCtx;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out SliverScrollCoordinator? nextCoord) && !ReferenceEquals(_coordinator, nextCoord))
        {
            _coordinator = nextCoord;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float safeHeaderH = float.IsFinite(HeaderHeight) && HeaderHeight > 0f ? HeaderHeight : 0f;
        uint sectionKey = RaviaKeys.Combine(selfId.Value, SectionRootKey);
        _registeredKey = sectionKey;

        float measuredStartY = float.NaN;
        float measuredEndY = float.NaN;
        if (TryGetSettledLayoutBox(out LayoutBox settledBox, SectionRootKey))
        {
            _settledWidth = settledBox.Width;
            _settledHeight = settledBox.Height;
            if (_scrollContext.ScrollSlotIndex >= 0 &&
                b.TryComputeSettledContentSpaceBounds(
                    _scrollContext.ScrollSlotIndex,
                    in settledBox,
                    out _,
                    out float contentY,
                    out _,
                    out float height))
            {
                measuredStartY = MathF.Max(0f, contentY);
                measuredEndY = measuredStartY + height;
            }
        }

        bool isHoisted = false;
        if (_coordinator is not null)
        {
            var reg = new SliverSectionRegistration(
                sectionKey,
                selfId,
                Header,
                safeHeaderH,
                Sticky,
                measuredStartY,
                measuredEndY);
            isHoisted = _coordinator.RegisterSection(in reg, _scrollContext.ActivePinnedSectionKey);
            if (safeHeaderH > 0f)
            {
                _ = _coordinator.AdvanceEstimatedCursor(safeHeaderH);
            }
        }

        Style structuralBase = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            FlexShrink = 0f,
        };
        StyleOverride visualDefaults = StyleOverride.None;
        Style sectionStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBase,
            in visualDefaults,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedRoot);

        uint sectionIdx = b.OpenBox(in sectionStyle, selfId.Value, SectionRootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, sectionIdx, in resolvedRoot);
        b.RegisterLayoutSettleWaiter(selfId, sectionIdx, _settledWidth, _settledHeight, SectionRootKey);
        b.SetTestId(sectionIdx, selfId.Value, SectionRootKey, TestId);

        if (Header.HasValue && safeHeaderH > 0f)
        {
            Style headerSlotStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(safeHeaderH),
                Direction = FlexDirection.Column,
                FlexShrink = 0f,
                Overflow = OverflowMode.Clip,
                OverflowY = OverflowAxis.Clip,
            };
            _ = b.OpenBox(in headerSlotStyle);
            if (!isHoisted)
            {
                Header.Invoke(ref b);
            }

            b.CloseBox();
        }

        if (Body.HasValue)
        {
            Body.Invoke(ref b);
        }
        else if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        if (_registeredKey != 0u)
        {
            _coordinator?.UnregisterSection(_registeredKey);
            _registeredKey = 0u;
        }
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
    }
}

/// <summary>
/// Convenience styled section header for <see cref="SliverSection.Header"/> displaying a bold title,
/// optional WCAG-compliant count badge, and optional trailing slot (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("SliverHeader")]
public sealed class SliverHeader : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SliverHeader;

    private const uint SectionTitleKey = 0x5348_544Cu; // 'SHTL'

    /// <summary>Section header title.</summary>
    [Parameter]
    public string? Title { get; set; }

    /// <summary>Optional compact count or status badge displayed beside <see cref="Title"/>.</summary>
    [Parameter]
    public string? Badge { get; set; }

    /// <summary>Optional trailing content slot (e.g. a filter or sort button).</summary>
    [Parameter]
    public RenderFragment Trailing { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style structuralBase = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithPadding(new Edges(4f, 12f, 4f, 12f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));
        Style rowStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBase,
            in visualDefaults,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedRoot);

        uint rowIdx = b.OpenBox(in rowStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, rowIdx, in resolvedRoot);

        Style leftRow = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenBox(in leftRow);

        if (!string.IsNullOrEmpty(Title))
        {
            Style titleStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            uint titleIdx = b.Text(in titleStyle, $"{Title}", selfId.Value, SectionTitleKey);
            b.SetAccessibilityRole(titleIdx, selfId.Value, SectionTitleKey, AccessibilityRole.Heading);
            b.SetAccessibilityState(titleIdx, selfId.Value, SectionTitleKey, AccessibilityStates.None, headingLevel: 2);
            b.SetAccessibilityLabel(titleIdx, selfId.Value, SectionTitleKey, Title);
        }

        if (!string.IsNullOrEmpty(Badge))
        {
            Style badgeBox = global::Ravia.Style.Default with
            {
                Padding = new Edges(2f, 8f, 2f, 8f),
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
            _ = b.Text(in badgeTxt, $"{Badge}");
            b.CloseBox();
        }

        b.CloseBox();

        if (Trailing.HasValue)
        {
            Style trailWrap = global::Ravia.Style.Default with
            {
                FlexShrink = 0f,
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 6f,
            };
            _ = b.OpenBox(in trailWrap);
            Trailing.Invoke(ref b);
            b.CloseBox();
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
    }
}

/// <summary>
/// Non-virtualized sliver adapter for placing arbitrary content blocks inside <see cref="CustomScrollView"/>
/// while advancing the Frame-0 estimated layout cursor in <see cref="SliverScrollCoordinator"/> (0 B GC).
/// </summary>
[RaviaStyleTarget("SliverBox")]
public sealed class SliverBox : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SliverBox;

    private const uint BoxKey = 0x534C_4258u; // 'SLBX'

    private SliverScrollCoordinator? _coordinator;
    private float _settledWidth;
    private float _settledHeight;

    /// <summary>Optional Frame-0 estimated height in logical points for downstream lazy sliver sections.</summary>
    [Parameter]
    public float EstimatedHeight { get; set; }

    /// <summary>Content rendered inside this sliver block.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out SliverScrollCoordinator? next) && !ReferenceEquals(_coordinator, next))
        {
            _coordinator = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (TryGetSettledLayoutBox(out LayoutBox settled, BoxKey))
        {
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        float cursorExtent = _settledHeight > 0f
            ? _settledHeight
            : (float.IsFinite(EstimatedHeight) && EstimatedHeight > 0f ? EstimatedHeight : 0f);
        if (cursorExtent > 0f)
        {
            _ = _coordinator?.AdvanceEstimatedCursor(cursorExtent);
        }

        Style structuralBase = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            FlexShrink = 0f,
        };
        StyleOverride visualDefaults = StyleOverride.None;
        Style boxStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBase,
            in visualDefaults,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedRoot);

        uint idx = b.OpenBox(in boxStyle, selfId.Value, BoxKey);
        ControlRootStyleHelper.ApplyChannels(ref b, idx, in resolvedRoot);
        b.RegisterLayoutSettleWaiter(selfId, idx, _settledWidth, _settledHeight, BoxKey);
        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
    }
}
