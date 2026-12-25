using System.Buffers.Text;

namespace Ravia.Controls;

/// <summary>
/// Horizontally swipeable paged viewport rendering a virtualized 3-slide window (<c>[i-1, i, i+1]</c>)
/// with GPU-only <see cref="VisualEffect"/> horizontal translation (<c>0</c> <c>taffy</c> relayouts),
/// <see cref="IHorizontalPanHandler"/> touch/pointer drag with velocity-handoff spring snapping
/// (coexisting cleanly with enclosing vertical <c>&lt;ScrollView&gt;</c> containers), horizontal wheel
/// paging, and keyboard <c>Left</c>/<c>Right</c>/<c>Home</c>/<c>End</c> navigation (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("PagerView")]
public sealed class PagerView : RaviaComponent, IHorizontalPanHandler
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.PagerView;

    private const uint ViewportKey = 0x5047_5256u; // 'PGRV'
    private const uint OffsetSpringKey = 0x5047_5350u; // 'PGSP'
    private const ushort ViewportSlotId = 1;
    private const float FlickVelocityThresholdPtPerSec = 320f;
    private const float EdgeResistanceFactor = 0.35f;
    private const float WheelStepThresholdPt = 48f;

    private static readonly SpringConfig SnapSpring = new(stiffness: 340f, damping: 32f, mass: 1f, positionEpsilon: 0.25f);

    private float _settledWidth;
    private float _settledHeight;
    private bool _isDragging;
    private float _dragOffsetPx;
    private bool _hasPendingKick;
    private float _kickFromPx;
    private float _kickVelocityPx;
    private bool _springInitialized;
    private int _lastRenderedPageIndex = -1;
    private float _wheelAccumX;

    /// <summary>Total number of pages.</summary>
    [Parameter]
    public int PageCount { get; set; }

    /// <summary>Zero-based index of the currently active page.</summary>
    [Parameter]
    public int PageIndex { get; set; }

    /// <summary>Zero-GC callback invoked when swiping, wheeling, or pressing arrows selects a new page (supports <c>@bind-PageIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> PageIndexChanged { get; set; }

    /// <summary>Templated slide builder invoked with the zero-based page index by <c>in</c> reference (0 B GC).</summary>
    [Parameter]
    public RenderFragment<int> PageTemplate { get; set; }

    /// <summary>When <c>true</c>, swiping past the first or last page wraps continuously around.</summary>
    [Parameter]
    public bool Loop { get; set; }

    /// <summary>When <c>true</c> (default), enables horizontal pointer/touch swipe gestures.</summary>
    [Parameter]
    public bool SwipeEnabled { get; set; } = true;

    /// <summary>Optional horizontal gap in logical points between adjacent pages (default <c>0</c>).</summary>
    [Parameter]
    public float PageSpacing { get; set; }

    /// <summary>Optional explicit accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>PagerView.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Internal isolation flag set when mounted privately inside composite controls (e.g., <see cref="Carousel"/>).</summary>
    internal bool SuppressGlobalTargetStyle { get; set; }

    /// <summary>True while a horizontal swipe gesture is actively dragging this pager.</summary>
    public bool IsDragging => _isDragging;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        RegisterHorizontalPanHandler(this);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        UnregisterHorizontalPanHandler(this);
    }

    /// <inheritdoc />
    public bool CanBeginHorizontalPan(FrameArena arena, float logicalX, float logicalY) =>
        SwipeEnabled &&
        PageCount > 1 &&
        Id.IsValid &&
        HitTester.IsPointInsideClippedNode(arena, Id.Value, ViewportKey, logicalX, logicalY);

    /// <inheritdoc />
    public void OnHorizontalPanUpdate(float deltaX, float velocityX)
    {
        _ = velocityX;
        if (!SwipeEnabled || PageCount <= 1 || !float.IsFinite(deltaX))
        {
            return;
        }

        int clampedIdx = NormalizeIndex(PageIndex, PageCount, Loop);
        float adjusted = deltaX;
        if (!Loop && ((clampedIdx == 0 && deltaX > 0f) || (clampedIdx == PageCount - 1 && deltaX < 0f)))
        {
            adjusted = deltaX * EdgeResistanceFactor;
        }

        _wheelAccumX = 0f;
        _isDragging = true;
        _dragOffsetPx = adjusted;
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

        int count = PageCount;
        int current = NormalizeIndex(PageIndex, count, Loop);
        float effectiveDrag = _dragOffsetPx;
        _dragOffsetPx = 0f;

        int step = 0;
        if (!cancelled && count > 1)
        {
            bool flickNext = velocityX <= -FlickVelocityThresholdPtPerSec && effectiveDrag < 0f;
            bool flickPrev = velocityX >= FlickVelocityThresholdPtPerSec && effectiveDrag > 0f;
            if (flickNext || effectiveDrag < -(width * 0.25f))
            {
                step = +1;
            }
            else if (flickPrev || effectiveDrag > (width * 0.25f))
            {
                step = -1;
            }
        }

        int target = current;
        if (step != 0)
        {
            if (Loop)
            {
                target = (current + step + count) % count;
            }
            else
            {
                target = Math.Clamp(current + step, 0, count - 1);
            }
        }

        if (target != current && PageIndexChanged.HasValue)
        {
            // Shift spring start so the newly active slide begins at the exact released visual position.
            _kickFromPx = effectiveDrag + (step * stride);
            _kickVelocityPx = float.IsFinite(velocityX) ? velocityX : 0f;
            _hasPendingKick = true;
            _lastRenderedPageIndex = target;
            PageIndexChanged.Invoke(target);
        }
        else
        {
            _kickFromPx = effectiveDrag;
            _kickVelocityPx = cancelled ? 0f : (float.IsFinite(velocityX) ? velocityX : 0f);
            _hasPendingKick = true;
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (TryGetSettledLayoutBox(out LayoutBox settled, ViewportKey) && settled.Width > 1f)
        {
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        int count = Math.Max(0, PageCount);
        int activeIndex = count > 0 ? NormalizeIndex(PageIndex, count, Loop) : 0;
        float width = _settledWidth > 1f ? _settledWidth : 0f;
        float spacing = float.IsFinite(PageSpacing) && PageSpacing > 0f ? PageSpacing : 0f;
        float stride = width + spacing;

        // Detect external PageIndex jumps (e.g. dot or arrow clicks) to launch a smooth spring glide.
        if (_lastRenderedPageIndex >= 0 &&
            _lastRenderedPageIndex != activeIndex &&
            !_hasPendingKick &&
            !_isDragging &&
            count > 1 &&
            stride > 1f)
        {
            int delta = ComputeShortestDelta(_lastRenderedPageIndex, activeIndex, count, Loop);
            _kickFromPx = delta * stride;
            _kickVelocityPx = 0f;
            _hasPendingKick = true;
        }

        _lastRenderedPageIndex = activeIndex;

        float currentOffsetPx;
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

            currentOffsetPx = b.UseSpring(selfId, OffsetSpringKey, 0f, in SnapSpring, out _);
        }

        InteractionState vpInteraction = b.GetInteraction(ViewportKey);
        bool focused = vpInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in vpInteraction) & ~StyleConditionFlags.Active;
        Style structuralVp = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(120f),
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
            conditions,
            suppressGlobalRules: SuppressGlobalTargetStyle,
            attachVisualEffect: true,
            out StyleOverride resolved);
        if (focused)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref vpStyle, minWidth: 2f);
        }

        InteractionFlags flags = InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Scrollable | InteractionFlags.Hoverable;
        uint vpIdx = b.OpenBox(in vpStyle, selfId.Value, ViewportKey, flags, ViewportSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, vpIdx, in resolved, clearPerSideBorders: focused);
        b.RegisterLayoutSettleWaiter(selfId, vpIdx, _settledWidth, _settledHeight, ViewportKey);
        b.SetAccessibilityRole(vpIdx, selfId.Value, ViewportKey, AccessibilityRole.Group);
        EmitPageAccessibilityValue(ref b, vpIdx, selfId.Value, count > 0 ? activeIndex + 1 : 0, count);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(vpIdx, selfId.Value, ViewportKey, AriaLabel);
        }

        b.SetTestId(vpIdx, selfId.Value, ViewportKey, TestId);

        if (count > 0 && PageTemplate.HasValue)
        {
            if (count == 1)
            {
                RenderSlideSlot(ref b, pageIdx: 0, slotOffset: 0, stride, currentOffsetPx);
            }
            else if (count == 2 && Loop)
            {
                // Avoid duplicate itemKey / duplicate child mount by rendering only the single directional neighbor.
                int neighborSlot = currentOffsetPx >= 0f ? -1 : +1;
                int neighborPage = (activeIndex + 1) % 2;
                RenderSlideSlot(ref b, neighborPage, neighborSlot, stride, currentOffsetPx);
                RenderSlideSlot(ref b, activeIndex, slotOffset: 0, stride, currentOffsetPx);
            }
            else
            {
                for (int slotOffset = -1; slotOffset <= 1; slotOffset++)
                {
                    int candidate = activeIndex + slotOffset;
                    if (Loop)
                    {
                        candidate = (candidate + count) % count;
                    }
                    else if (candidate < 0 || candidate >= count)
                    {
                        continue;
                    }

                    RenderSlideSlot(ref b, candidate, slotOffset, stride, currentOffsetPx);
                }
            }
        }

        b.CloseBox();
    }

    private static void EmitPageAccessibilityValue(
        scoped ref FrameBuilder b,
        uint vpIdx,
        uint componentId,
        int oneBasedPage,
        int totalPages)
    {
        Span<byte> buf = stackalloc byte[32];
        int pos = 0;
        ReadOnlySpan<byte> prefix = "Page "u8;
        prefix.CopyTo(buf);
        pos += prefix.Length;
        if (!Utf8Formatter.TryFormat(oneBasedPage, buf[pos..], out int written))
        {
            return;
        }

        pos += written;
        ReadOnlySpan<byte> sep = " of "u8;
        if (pos + sep.Length > buf.Length)
        {
            return;
        }

        sep.CopyTo(buf[pos..]);
        pos += sep.Length;
        if (!Utf8Formatter.TryFormat(totalPages, buf[pos..], out written))
        {
            return;
        }

        pos += written;
        b.SetAccessibilityValue(vpIdx, componentId, ViewportKey, buf[..pos]);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != ViewportSlotId || PageCount <= 1)
        {
            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (key == KeyCode.Right)
            {
                StepPage(+1);
            }
            else if (key == KeyCode.Left)
            {
                StepPage(-1);
            }
            else if (key == KeyCode.Home)
            {
                NavigateTo(0);
            }
            else if (key == KeyCode.End)
            {
                NavigateTo(PageCount - 1);
            }

            return;
        }

        if (e.Kind == UiEventKind.Scroll && SwipeEnabled)
        {
            if (MathF.Abs(e.ScrollDeltaY) >= MathF.Abs(e.ScrollDeltaX))
            {
                _wheelAccumX = 0f;
                return;
            }

            _wheelAccumX += e.ScrollDeltaX;
            if (_wheelAccumX <= -WheelStepThresholdPt)
            {
                _wheelAccumX = 0f;
                StepPage(+1);
            }
            else if (_wheelAccumX >= WheelStepThresholdPt)
            {
                _wheelAccumX = 0f;
                StepPage(-1);
            }
        }
    }

    private void RenderSlideSlot(
        scoped ref FrameBuilder b,
        int pageIdx,
        int slotOffset,
        float stride,
        float currentOffsetPx)
    {
        float translateX = (slotOffset * stride) + currentOffsetPx;
        Style slideStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
        };
        if (MathF.Abs(translateX) > 0.01f)
        {
            var fx = new VisualEffect(translateX, 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref slideStyle, in fx);
        }

        _ = b.OpenBox(in slideStyle);
        PageTemplate.Invoke(ref b, in pageIdx, itemKey: (uint)(pageIdx + 1));
        b.CloseBox();
    }

    private void StepPage(int delta)
    {
        int count = PageCount;
        int current = NormalizeIndex(PageIndex, count, Loop);
        int next = Loop
            ? (current + delta + count) % count
            : Math.Clamp(current + delta, 0, count - 1);
        NavigateTo(next);
    }

    private void NavigateTo(int target)
    {
        int count = PageCount;
        if (count <= 0) return;
        int clamped = NormalizeIndex(target, count, Loop);
        if (clamped != PageIndex)
        {
            PageIndexChanged.Invoke(clamped);
        }
    }

    private static int NormalizeIndex(int index, int count, bool loop)
    {
        if (count <= 0) return 0;
        if (loop)
        {
            int mod = index % count;
            return mod < 0 ? mod + count : mod;
        }

        return Math.Clamp(index, 0, count - 1);
    }

    private static int ComputeShortestDelta(int from, int to, int count, bool loop)
    {
        int raw = to - from;
        if (loop && count > 2)
        {
            if (raw > count / 2) return raw - count;
            if (raw < -(count / 2)) return raw + count;
        }

        return Math.Clamp(raw, -1, 1);
    }
}
