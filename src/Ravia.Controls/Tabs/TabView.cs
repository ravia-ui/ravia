namespace Ravia.Controls;

/// <summary>
/// Horizontally swipeable tab content viewport implementing <see cref="IHorizontalPanHandler"/>
/// (coexisting cleanly inside vertical <see cref="CustomScrollView"/> / <c>&lt;ScrollView&gt;</c> containers
/// via directional slop arbitration), RTL swipe mirroring, disabled-tab skipping, live swipe progress reporting,
/// and <see cref="StyleFlags.DisplayNone"/> keep-alive at rest so inactive tab children preserve scroll/form
/// state at 0 B steady-state GC without leaking into <c>Tab</c> focus or <c>VisualLinter</c>.
/// </summary>
[RaviaStyleTarget("TabView")]
public sealed class TabView : RaviaComponent, IHorizontalPanHandler
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.TabView;

    private const uint ViewportKey = 0x5442_5650u; // 'TBVP'
    private const uint OffsetSpringKey = 0x5442_5350u; // 'TBSP'
    private const float FlickVelocityThresholdPtPerSec = 320f;
    private const float EdgeResistanceFactor = 0.35f;
    private const int FullKeepAliveThreshold = 8;

    private static readonly SpringConfig SnapSpring = new(stiffness: 340f, damping: 32f, mass: 1f, positionEpsilon: 0.25f);

    private float _settledWidth;
    private float _settledHeight;
    private bool _isDragging;
    private float _dragOffsetPx;
    private bool _hasPendingKick;
    private float _kickFromPx;
    private float _kickVelocityPx;
    private bool _springInitialized;
    private int _lastRenderedIndex = -1;
    private bool _lastIsRtl;
    private ulong _visitedMask;

    /// <summary>Optional tab item list (controls count, disabled skipping, and <see cref="TabTemplate"/> context).</summary>
    [Parameter]
    public IReadOnlyList<TabItem>? Items { get; set; }

    /// <summary>Fallback page count used when <see cref="Items"/> is <c>null</c>.</summary>
    [Parameter]
    public int PageCount { get; set; }

    /// <summary>Zero-based active tab index.</summary>
    [Parameter]
    public int SelectedIndex { get; set; }

    /// <summary>Zero-GC callback invoked when swiping or keyboard navigation selects a new tab (supports <c>@bind-SelectedIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> SelectedIndexChanged { get; set; }

    /// <summary>Templated tab body builder invoked with the <see cref="TabItem"/> by <c>in</c> reference (0 B GC).</summary>
    [Parameter]
    public RenderFragment<TabItem>? TabTemplate { get; set; }

    /// <summary>Optional index-based tab body builder used when <see cref="TabTemplate"/> is unset.</summary>
    [Parameter]
    public RenderFragment<int>? PageTemplate { get; set; }

    /// <summary>When <c>true</c> (default), enables horizontal pointer/touch swipe gestures.</summary>
    [Parameter]
    public bool SwipeEnabled { get; set; } = true;

    /// <summary>Optional horizontal spacing between adjacent slides in logical points (default <c>0</c>).</summary>
    [Parameter]
    public float PageSpacing { get; set; }

    /// <summary>Optional zero-GC callback invoked with continuous swipe progress (<c>[0, Count - 1]</c>) during dragging.</summary>
    [Parameter]
    public RaviaCallback<float> SwipeProgressChanged { get; set; }

    /// <summary>Optional explicit accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>TabView.variant</c> rules.</summary>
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

    /// <summary>True while a horizontal swipe gesture is actively dragging this tab view.</summary>
    public bool IsDragging => _isDragging;

    /// <summary>Optional internal link wired by <see cref="Tabs"/> for 0 B live indicator tracking.</summary>
    internal TabSwipeLink? SwipeLink { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        RegisterHorizontalPanHandler(this);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        UnregisterHorizontalPanHandler(this);
        SwipeLink?.UpdateProgress(null);
    }

    /// <inheritdoc />
    public bool CanBeginHorizontalPan(FrameArena arena, float logicalX, float logicalY) =>
        SwipeEnabled &&
        ResolveCount() > 1 &&
        Id.IsValid &&
        HitTester.IsPointInsideClippedNode(arena, Id.Value, ViewportKey, logicalX, logicalY);

    /// <inheritdoc />
    public void OnHorizontalPanUpdate(float deltaX, float velocityX)
    {
        _ = velocityX;
        int count = ResolveCount();
        if (!SwipeEnabled || count <= 1 || !float.IsFinite(deltaX))
        {
            return;
        }

        int current = Math.Clamp(SelectedIndex, 0, count - 1);
        int dirSign = _lastIsRtl ? -1 : +1;
        // In LTR, deltaX < 0 advances toward next (+1); in RTL, deltaX > 0 advances toward next (+1).
        bool towardNext = (-dirSign * deltaX) > 0f;
        int neighbor = FindAdjacentEnabled(current, towardNext ? +1 : -1, count);
        float adjusted = neighbor < 0 ? deltaX * EdgeResistanceFactor : deltaX;

        _isDragging = true;
        _dragOffsetPx = adjusted;

        PublishLiveProgress(current, count, adjusted);
        StateHasChanged();
    }

    /// <inheritdoc />
    public void OnHorizontalPanEnd(float deltaX, float velocityX, bool cancelled)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        float width = _settledWidth > 1f ? _settledWidth : 320f;
        float spacing = float.IsFinite(PageSpacing) && PageSpacing > 0f ? PageSpacing : 0f;
        float stride = width + spacing;

        int count = ResolveCount();
        int current = Math.Clamp(SelectedIndex, 0, Math.Max(0, count - 1));
        float effectiveDrag = _dragOffsetPx;
        _dragOffsetPx = 0f;

        int dirSign = _lastIsRtl ? -1 : +1;
        // Signed gesture displacement & velocity in logical progression direction (+ = toward next tab).
        float logicalDrag = -dirSign * effectiveDrag;
        float logicalVel = -dirSign * (float.IsFinite(velocityX) ? velocityX : 0f);

        int stepDir = 0;
        if (!cancelled && count > 1)
        {
            bool flickNext = logicalVel >= FlickVelocityThresholdPtPerSec && logicalDrag > 0f;
            bool flickPrev = logicalVel <= -FlickVelocityThresholdPtPerSec && logicalDrag < 0f;
            if (flickNext || logicalDrag > (width * 0.25f))
            {
                stepDir = +1;
            }
            else if (flickPrev || logicalDrag < -(width * 0.25f))
            {
                stepDir = -1;
            }
        }

        int target = stepDir != 0 ? FindAdjacentEnabled(current, stepDir, count) : -1;
        if (target >= 0 && target != current && SelectedIndexChanged.HasValue)
        {
            _kickFromPx = effectiveDrag + (stepDir * dirSign * stride);
            _kickVelocityPx = float.IsFinite(velocityX) ? velocityX : 0f;
            _hasPendingKick = true;
            _lastRenderedIndex = target;
            SwipeLink?.UpdateProgress(null);
            SelectedIndexChanged.Invoke(target);
        }
        else
        {
            _kickFromPx = effectiveDrag;
            _kickVelocityPx = cancelled ? 0f : (float.IsFinite(velocityX) ? velocityX : 0f);
            _hasPendingKick = true;
            SwipeLink?.UpdateProgress(null);
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        _lastIsRtl = b.IsRtl;
        if (TryGetSettledLayoutBox(out LayoutBox settled, ViewportKey) && settled.Width > 1f)
        {
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        int count = ResolveCount();
        int activeIndex = count > 0 ? Math.Clamp(SelectedIndex, 0, count - 1) : 0;
        if (count > 0 && activeIndex < 64)
        {
            _visitedMask |= 1UL << activeIndex;
        }

        float width = _settledWidth > 1f ? _settledWidth : 0f;
        float spacing = float.IsFinite(PageSpacing) && PageSpacing > 0f ? PageSpacing : 0f;
        float stride = width + spacing;
        int dirSign = _lastIsRtl ? -1 : +1;

        if (_lastRenderedIndex >= 0 &&
            _lastRenderedIndex != activeIndex &&
            !_hasPendingKick &&
            !_isDragging &&
            count > 1 &&
            stride > 1f)
        {
            int deltaDir = activeIndex > _lastRenderedIndex ? +1 : -1;
            _kickFromPx = deltaDir * dirSign * stride;
            _kickVelocityPx = 0f;
            _hasPendingKick = true;
        }

        _lastRenderedIndex = activeIndex;

        float currentOffsetPx;
        bool isSpringActive = false;
        if (_isDragging)
        {
            currentOffsetPx = _dragOffsetPx;
            b.SetSpringValue(selfId, OffsetSpringKey, currentOffsetPx, in SnapSpring);
            _springInitialized = true;
        }
        else
        {
            if (_hasPendingKick)
            {
                _hasPendingKick = false;
                b.KickSpring(selfId, OffsetSpringKey, _kickFromPx, 0f, _kickVelocityPx, in SnapSpring);
                _springInitialized = true;
            }
            else if (!_springInitialized)
            {
                b.SetSpringValue(selfId, OffsetSpringKey, 0f, in SnapSpring);
                _springInitialized = true;
            }

            currentOffsetPx = b.UseSpring(selfId, OffsetSpringKey, 0f, in SnapSpring, out isSpringActive);
        }

        bool inMotion = _isDragging || isSpringActive || MathF.Abs(currentOffsetPx) > 0.25f;

        Style structuralVp = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        StyleOverride localStyle = Style;
        Style vpStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralVp,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: SuppressGlobalTargetStyle,
            attachVisualEffect: true,
            out StyleOverride resolved);

        uint vpIdx = b.OpenBox(
            in vpStyle,
            selfId.Value,
            ViewportKey,
            InteractionFlags.None,
            ElementNode.NoEventSlot);
        ControlRootStyleHelper.ApplyChannels(ref b, vpIdx, in resolved);
        b.RegisterLayoutSettleWaiter(selfId, vpIdx, _settledWidth, _settledHeight, ViewportKey);
        b.SetAccessibilityRole(vpIdx, selfId.Value, ViewportKey, AccessibilityRole.Group);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(vpIdx, selfId.Value, ViewportKey, AriaLabel);
        }

        b.SetTestId(vpIdx, selfId.Value, ViewportKey, TestId);

        if (count > 0 && (TabTemplate.HasValue || PageTemplate.HasValue))
        {
            int prevEnabled = FindAdjacentEnabled(activeIndex, -1, count);
            int nextEnabled = FindAdjacentEnabled(activeIndex, +1, count);

            if (count <= FullKeepAliveThreshold)
            {
                for (int i = 0; i < count; i++)
                {
                    bool isActive = i == activeIndex;
                    bool isPrev = i == prevEnabled;
                    bool isNext = i == nextEnabled;
                    bool isVisited = i < 64 && (_visitedMask & (1UL << i)) != 0UL;

                    if (isActive)
                    {
                        RenderSlide(ref b, i, isActive: true, visible: true, translateX: inMotion ? currentOffsetPx : 0f);
                    }
                    else if (inMotion && isPrev)
                    {
                        RenderSlide(ref b, i, isActive: false, visible: true, translateX: (-dirSign * stride) + currentOffsetPx);
                    }
                    else if (inMotion && isNext)
                    {
                        RenderSlide(ref b, i, isActive: false, visible: true, translateX: (dirSign * stride) + currentOffsetPx);
                    }
                    else if (isVisited || isPrev || isNext)
                    {
                        // Kept alive under StyleFlags.DisplayNone at rest: preserves child state at 0 B GC
                        // and excludes inactive tabs from FocusNavigator, HitTester, and VisualLinter.
                        RenderSlide(ref b, i, isActive: false, visible: false, translateX: 0f);
                    }
                }
            }
            else
            {
                if (prevEnabled >= 0)
                {
                    RenderSlide(ref b, prevEnabled, isActive: false, visible: inMotion, translateX: (-dirSign * stride) + currentOffsetPx);
                }

                RenderSlide(ref b, activeIndex, isActive: true, visible: true, translateX: inMotion ? currentOffsetPx : 0f);

                if (nextEnabled >= 0)
                {
                    RenderSlide(ref b, nextEnabled, isActive: false, visible: inMotion, translateX: (dirSign * stride) + currentOffsetPx);
                }
            }
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    private void RenderSlide(
        scoped ref FrameBuilder b,
        int index,
        bool isActive,
        bool visible,
        float translateX)
    {
        Style slideStyle = isActive
            ? global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                FlexGrow = 1f,
                FlexShrink = 1f,
                MinHeight = Dimension.Px(0f),
                Direction = FlexDirection.Column,
            }
            : global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = Edges.Zero,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Flags = visible ? StyleFlags.None : StyleFlags.DisplayNone,
            };

        if (visible && MathF.Abs(translateX) > 0.01f)
        {
            var fx = new VisualEffect(translateX, 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref slideStyle, in fx);
        }

        _ = b.OpenBox(in slideStyle);
        if (TabTemplate.HasValue && Items is { } items && (uint)index < (uint)items.Count)
        {
            TabItem item = items[index];
            TabTemplate.Value.Invoke(ref b, in item, itemKey: (uint)(index + 1));
        }
        else if (PageTemplate.HasValue)
        {
            PageTemplate.Value.Invoke(ref b, in index, itemKey: (uint)(index + 1));
        }

        b.CloseBox();
    }

    private void PublishLiveProgress(int current, int count, float dragOffsetPx)
    {
        float width = _settledWidth > 1f ? _settledWidth : 320f;
        float spacing = float.IsFinite(PageSpacing) && PageSpacing > 0f ? PageSpacing : 0f;
        float stride = MathF.Max(1f, width + spacing);
        int dirSign = _lastIsRtl ? -1 : +1;
        float norm = Math.Clamp((-dirSign * dragOffsetPx) / stride, -1f, 1f);

        float progress = current;
        if (norm > 0f)
        {
            int next = FindAdjacentEnabled(current, +1, count);
            if (next >= 0)
            {
                progress = current + ((next - current) * norm);
            }
        }
        else if (norm < 0f)
        {
            int prev = FindAdjacentEnabled(current, -1, count);
            if (prev >= 0)
            {
                progress = current + ((current - prev) * norm);
            }
        }

        SwipeLink?.UpdateProgress(progress);
        if (SwipeProgressChanged.HasValue)
        {
            SwipeProgressChanged.Invoke(progress);
        }
    }

    private int ResolveCount() => Items is { } list ? list.Count : Math.Max(0, PageCount);

    private int FindAdjacentEnabled(int from, int stepDir, int count)
    {
        IReadOnlyList<TabItem>? items = Items;
        int cursor = from + stepDir;
        while (cursor >= 0 && cursor < count)
        {
            if (items is null || !items[cursor].IsDisabled)
            {
                return cursor;
            }

            cursor += stepDir;
        }

        return -1;
    }
}
