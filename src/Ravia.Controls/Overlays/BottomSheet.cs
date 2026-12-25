using System.Buffers.Text;
using System.Diagnostics;

namespace Ravia.Controls;

/// <summary>
/// Persistent non-modal multi-detent bottom sheet (e.g., peek / half / full map drawer) docked via
/// <see cref="OverlayPlacement.ViewportBottom"/> with <see cref="StyleFlags.OverlayOccludesPointer"/>
/// and a GPU-only <see cref="VisualEffect"/> vertical translate on the portal root.
/// </summary>
/// <remarks>
/// Because <see cref="HitTester"/> is <see cref="VisualEffect"/> transform-aware, clicks and scroll
/// events above the visible sheet top edge pass straight through to underlying content/maps while
/// the entire visible sheet body occludes pointer hits and scrolls cleanly—with 0 <c>taffy</c>
/// relayouts and 0 B GC during dragging and spring detent snapping.
/// </remarks>
[RaviaStyleTarget("BottomSheet")]
public sealed class BottomSheet : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.BottomSheet;

    private const uint PortalKey = 0x4254_5348u; // 'BTSH'
    private const uint HandleKey = 0x4254_484Eu; // 'BTHN'
    private const uint CycleBtnKey = 0x4254_4359u; // 'BTCY'
    private const uint CloseBtnKey = 0x4254_434Cu; // 'BTCL'
    private const uint HeightSpringKey = 0x4254_5350u; // 'BTSP'
    private const ushort DragSlotId = 1;
    private const ushort CycleDetentSlotId = 2;
    private const ushort CloseSheetSlotId = 3;
    private const float VelocityFlickThresholdPtPerSec = 360f;
    private const float VelocityAlpha = 0.45f;

    private static readonly float[] DefaultDetents = [0.22f, 0.50f, 0.88f];
    private static readonly SpringConfig DetentSpring = new(stiffness: 320f, damping: 32f, mass: 1f, positionEpsilon: 0.25f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;
    private float _settledFullWidth;
    private float _settledFullHeight;
    private float _lastRenderedHeight;
    private bool _springInitialized;
    private bool _isDragging;
    private float _dragStartY;
    private float _dragStartHeight;
    private float _dragCurrentHeight;
    private float _dragLastY;
    private long _dragLastTimestamp;
    private float _dragVelocityY;
    private bool _justReleasedDrag;
    private float _releasedHeight;
    private float _releasedHeightVelocity;

    /// <summary>When <c>false</c>, the sheet is hidden and emits no overlay portal.</summary>
    [Parameter]
    public bool IsVisible { get; set; } = true;

    /// <summary>Zero-GC callback invoked when a <see cref="Dismissible"/> sheet is swiped down past its lowest detent or closed via its close button (supports <c>@bind-IsVisible</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> IsVisibleChanged { get; set; }

    /// <summary>
    /// When <c>true</c>, users can dismiss the sheet by dragging downward past the lowest detent,
    /// flicking down from the lowest detent, or tapping the close button in the handle bar.
    /// Defaults to <c>false</c> (always-docked persistent sheet).
    /// </summary>
    [Parameter]
    public bool Dismissible { get; set; }

    /// <summary>
    /// Normalized viewport height fractions in ascending order (e.g., <c>[0.22f, 0.50f, 0.88f]</c>).
    /// Defaults to peek (<c>0.22</c>), half (<c>0.50</c>), and full (<c>0.88</c>).
    /// </summary>
    [Parameter]
    public ReadOnlyMemory<float> Detents { get; set; }

    /// <summary>Active detent index into <see cref="Detents"/>.</summary>
    [Parameter]
    public int DetentIndex { get; set; }

    /// <summary>Zero-GC callback invoked when drag/snap or accessibility resize selects a new detent (supports <c>@bind-DetentIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> DetentIndexChanged { get; set; }

    /// <summary>Optional header slot rendered beside/below the grab handle.</summary>
    [Parameter]
    public RenderFragment Header { get; set; }

    /// <summary>Sheet body content.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>BottomSheet.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional accessible name for the bottom sheet dialog (default <c>"Bottom sheet"</c>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key attached to the sheet overlay portal.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        if (ControlAccessibilityStyle.UpdatePreferences(ref b, ref _a11y))
        {
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (!IsVisible)
        {
            _isDragging = false;
            _justReleasedDrag = false;
            _springInitialized = false;
            _lastRenderedHeight = 0f;
            return;
        }

        ReadOnlySpan<float> detents = ResolveDetents();
        float maxFraction = GetMaxDetentFraction(detents);
        int clampedIndex = Math.Clamp(DetentIndex, 0, detents.Length - 1);
        float targetFraction = SanitizeDetentFraction(detents[clampedIndex], maxFraction);

        bool heightResized = false;
        if (TryGetSettledLayoutBox(out LayoutBox settledPortal, PortalKey) && settledPortal.Height > 1f)
        {
            _settledFullWidth = settledPortal.Width;
            if (MathF.Abs(settledPortal.Height - _settledFullHeight) > 1f)
            {
                _settledFullHeight = settledPortal.Height;
                heightResized = true;
            }
        }

        float fullHeight = _settledFullHeight > 1f ? _settledFullHeight : 600f * maxFraction;
        float viewportHeightEstimate = fullHeight / maxFraction;
        float targetVisibleHeight = Math.Clamp(viewportHeightEstimate * targetFraction, 48f, fullHeight);

        float currentVisibleHeight;
        if (_isDragging)
        {
            float minDragH = Dismissible ? 0f : 48f;
            currentVisibleHeight = Math.Clamp(_dragCurrentHeight, minDragH, fullHeight);
            b.SetSpringValue(selfId, HeightSpringKey, currentVisibleHeight, in DetentSpring);
        }
        else
        {
            if (!_springInitialized || heightResized)
            {
                b.SetSpringValue(selfId, HeightSpringKey, targetVisibleHeight, in DetentSpring);
                _springInitialized = true;
            }
            else if (_justReleasedDrag)
            {
                _justReleasedDrag = false;
                b.SetSpringValue(selfId, HeightSpringKey, _releasedHeight, in DetentSpring);
                if (MathF.Abs(_releasedHeightVelocity) > 1f)
                {
                    b.SetSpringVelocity(selfId, HeightSpringKey, _releasedHeightVelocity);
                }

                _releasedHeightVelocity = 0f;
            }

            currentVisibleHeight = Math.Clamp(
                b.UseSpring(selfId, HeightSpringKey, targetVisibleHeight, in DetentSpring, out _),
                48f,
                fullHeight);
        }

        _lastRenderedHeight = currentVisibleHeight;
        float translateY = MathF.Max(0f, fullHeight - currentVisibleHeight);
        SafeAreaInsets safe = _viewport.SafeArea;

        Style structuralPortal = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(maxFraction * 100f),
            Direction = FlexDirection.Column,
            GapRow = 8f,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderRadius(new Corners(16f, 16f, 0f, 0f))
            .WithPadding(new Edges(4f, 16f, 12f, 16f))
            .WithShadows(new ShadowLayer(0f, -4f, 20f, 0f, ColorToken.FromTheme(ThemeColorId.Shadow)));

        bool hasTranslate = translateY > 0.1f;
        StyleOverride localStyle = Style;
        Style portalStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralPortal,
            in visualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: !hasTranslate,
            out StyleOverride resolved);
        if (safe.Bottom > 0f)
        {
            portalStyle.Padding = new Edges(
                portalStyle.Padding.Top,
                portalStyle.Padding.Right,
                portalStyle.Padding.Bottom + safe.Bottom,
                portalStyle.Padding.Left);
        }
        bool highContrast = ControlAccessibilityStyle.IsHighContrast(in _a11y);
        ControlAccessibilityStyle.ApplyHighContrastBorder(ref portalStyle, in _a11y);

        if (hasTranslate)
        {
            ControlRootStyleHelper.AttachComposedVisualEffect(ref b, ref portalStyle, in resolved, addTranslateY: translateY);
        }

        // ViewportBottom + occludesPointer: true + VisualEffect on portal root gives exact pass-through
        // above the visible sheet edge and full click/hover/scroll occlusion over the entire sheet body.
        uint portalIdx = b.OpenOverlay(
            in portalStyle,
            OverlayPlacement.ViewportBottom,
            offsetPx: 0,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: true,
            componentId: selfId.Value,
            stableKey: PortalKey,
            interaction: InteractionFlags.None,
            eventSlotId: Dismissible ? CloseSheetSlotId : ElementNode.NoEventSlot);
        ControlRootStyleHelper.ApplyChannels(ref b, portalIdx, in resolved, clearPerSideBorders: highContrast);
        b.RegisterLayoutSettleWaiter(selfId, portalIdx, _settledFullWidth, _settledFullHeight, PortalKey);
        b.SetAccessibilityRole(portalIdx, selfId.Value, PortalKey, AccessibilityRole.Dialog);
        b.SetAccessibilityLabel(
            portalIdx,
            selfId.Value,
            PortalKey,
            !string.IsNullOrEmpty(AriaLabel) ? AriaLabel : "Bottom sheet");
        EmitDetentAccessibilityValue(ref b, portalIdx, selfId.Value, clampedIndex + 1, detents.Length);
        b.SetTestId(portalIdx, selfId.Value, PortalKey, TestId);

        RenderHandleBar(ref b, selfId, clampedIndex, detents.Length);

        Style bodyStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinHeight = Dimension.Px(0f),
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in bodyStyle);
        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
        b.CloseOverlay();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseSheetSlotId && e.Kind is UiEventKind.Click or UiEventKind.Close)
        {
            if (Dismissible)
            {
                _springInitialized = false;
                _isDragging = false;
                _justReleasedDrag = false;
                IsVisibleChanged.Invoke(false);
                StateHasChanged();
            }

            return;
        }

        if (slotId == CycleDetentSlotId && e.Kind == UiEventKind.Click)
        {
            ReadOnlySpan<float> detents = ResolveDetents();
            if (detents.Length > 1)
            {
                int nextIndex = (Math.Clamp(DetentIndex, 0, detents.Length - 1) + 1) % detents.Length;
                DetentIndexChanged.Invoke(nextIndex);
            }

            return;
        }

        if (slotId != DragSlotId)
        {
            return;
        }

        ReadOnlySpan<float> d = ResolveDetents();
        float maxFrac = GetMaxDetentFraction(d);
        float fullH = _settledFullHeight > 1f ? _settledFullHeight : 600f * maxFrac;
        float vpH = fullH / maxFrac;

        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                int curIdx = Math.Clamp(DetentIndex, 0, d.Length - 1);
                float minStartH = Dismissible ? 0f : 48f;
                float detentFallbackH = Math.Clamp(vpH * SanitizeDetentFraction(d[curIdx], maxFrac), 48f, fullH);
                _isDragging = true;
                _dragStartY = e.PointerY;
                _dragLastY = e.PointerY;
                _dragLastTimestamp = Stopwatch.GetTimestamp();
                _dragStartHeight = _lastRenderedHeight > 0f && float.IsFinite(_lastRenderedHeight)
                    ? Math.Clamp(_lastRenderedHeight, minStartH, fullH)
                    : detentFallbackH;
                _dragCurrentHeight = _dragStartHeight;
                _dragVelocityY = 0f;
                StateHasChanged();
                break;

            case UiEventKind.PointerMove:
                if (!_isDragging)
                {
                    return;
                }

                long now = Stopwatch.GetTimestamp();
                double dt = (now - _dragLastTimestamp) / (double)Stopwatch.Frequency;
                float stepDy = e.PointerY - _dragLastY;
                if (dt > 0.004 && dt < 0.25 && double.IsFinite(dt))
                {
                    float instVy = (float)(stepDy / dt);
                    bool reversed = (_dragVelocityY > 0f && instVy < 0f) || (_dragVelocityY < 0f && instVy > 0f);
                    _dragVelocityY = reversed
                        ? instVy
                        : (_dragVelocityY * (1f - VelocityAlpha)) + (instVy * VelocityAlpha);
                }
                else if ((stepDy < 0f && _dragVelocityY > 0f) || (stepDy > 0f && _dragVelocityY < 0f))
                {
                    _dragVelocityY = 0f;
                }

                _dragLastY = e.PointerY;
                _dragLastTimestamp = now;
                // Dragging upward (negative PointerY delta) increases visible sheet height.
                float minDragH = Dismissible ? 0f : 48f;
                _dragCurrentHeight = Math.Clamp(_dragStartHeight - (e.PointerY - _dragStartY), minDragH, fullH);
                StateHasChanged();
                break;

            case UiEventKind.PointerUp:
                if (!_isDragging)
                {
                    return;
                }

                float minReleaseH = Dismissible ? 0f : 48f;
                float finalHeight = Math.Clamp(_dragStartHeight - (e.PointerY - _dragStartY), minReleaseH, fullH);
                float pointerVy = _dragVelocityY;
                _isDragging = false;

                int curDetent = Math.Clamp(DetentIndex, 0, d.Length - 1);
                float lowestDetentH = vpH * GetMinDetentFraction(d, maxFrac);
                bool shouldDismiss = Dismissible &&
                    (finalHeight < lowestDetentH * 0.55f ||
                     (curDetent == 0 && pointerVy >= VelocityFlickThresholdPtPerSec && finalHeight < lowestDetentH * 0.9f));
                if (shouldDismiss)
                {
                    _springInitialized = false;
                    _justReleasedDrag = false;
                    IsVisibleChanged.Invoke(false);
                    StateHasChanged();
                    break;
                }

                _justReleasedDrag = true;
                _releasedHeight = finalHeight;
                _releasedHeightVelocity = -pointerVy;

                int snappedIndex = SelectDetentIndex(d, vpH, maxFrac, finalHeight, pointerVy, curDetent);
                if (snappedIndex != DetentIndex)
                {
                    DetentIndexChanged.Invoke(snappedIndex);
                }

                StateHasChanged();
                break;

            case UiEventKind.KeyDown:
                KeyCode key = (KeyCode)e.KeyCode;
                if (key == KeyCode.Up)
                {
                    int cur = Math.Clamp(DetentIndex, 0, d.Length - 1);
                    if (cur + 1 < d.Length)
                    {
                        DetentIndexChanged.Invoke(cur + 1);
                        StateHasChanged();
                    }
                }
                else if (key == KeyCode.Down)
                {
                    int cur = Math.Clamp(DetentIndex, 0, d.Length - 1);
                    if (cur > 0)
                    {
                        DetentIndexChanged.Invoke(cur - 1);
                        StateHasChanged();
                    }
                    else if (Dismissible)
                    {
                        _springInitialized = false;
                        _isDragging = false;
                        _justReleasedDrag = false;
                        IsVisibleChanged.Invoke(false);
                        StateHasChanged();
                    }
                }
                else if (key == KeyCode.Escape && Dismissible)
                {
                    _springInitialized = false;
                    _isDragging = false;
                    _justReleasedDrag = false;
                    IsVisibleChanged.Invoke(false);
                    StateHasChanged();
                }

                break;

            case UiEventKind.PointerCancel:
                if (!_isDragging)
                {
                    return;
                }

                _isDragging = false;
                _justReleasedDrag = true;
                _releasedHeight = _dragCurrentHeight;
                _releasedHeightVelocity = 0f;
                StateHasChanged();
                break;
        }
    }

    private static void EmitDetentAccessibilityValue(
        scoped ref FrameBuilder b,
        uint portalIdx,
        uint componentId,
        int oneBasedDetent,
        int totalDetents)
    {
        Span<byte> buf = stackalloc byte[32];
        int pos = 0;
        ReadOnlySpan<byte> prefix = "Detent "u8;
        prefix.CopyTo(buf);
        pos += prefix.Length;
        if (!Utf8Formatter.TryFormat(oneBasedDetent, buf[pos..], out int written))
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
        if (!Utf8Formatter.TryFormat(totalDetents, buf[pos..], out written))
        {
            return;
        }

        pos += written;
        b.SetAccessibilityValue(portalIdx, componentId, PortalKey, buf[..pos]);
    }

    private void RenderHandleBar(scoped ref FrameBuilder b, ComponentId selfId, int currentIndex, int detentCount)
    {
        float handleMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        Style barStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(handleMinH),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Stretch,
            GapRow = 4f,
            FlexShrink = 0f,
        };

        uint handleIdx = b.OpenBox(
            in barStyle,
            selfId.Value,
            HandleKey,
            InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
            DragSlotId);
        b.SetAccessibilityLabel(handleIdx, selfId.Value, HandleKey, "Sheet drag handle");

        Style pillRow = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(12f),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
        };
        _ = b.OpenBox(in pillRow);
        Style pill = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(38f),
            Height = Dimension.Px(4f),
            BorderRadius = Corners.All(2f),
            Background = ColorToken.FromTheme(ThemeColorId.BorderStrong),
        };
        _ = b.Box(in pill);
        b.CloseBox();

        Style headerRow = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        _ = b.OpenBox(in headerRow);

        Style headerSlot = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
        };
        _ = b.OpenBox(in headerSlot);
        if (Header.HasValue)
        {
            Header.Invoke(ref b);
        }

        b.CloseBox();

        // Accessible detent-cycle button for VoiceOver/TalkBack and keyboard users.
        if (detentCount > 1)
        {
            float btnSize = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 28f, ControlMetrics.MinTouchTargetPt);
            bool hovered = b.IsHovered(selfId.Value, CycleBtnKey);
            bool focused = b.ShouldShowFocusRing(selfId.Value, CycleBtnKey);
            Style cycleStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(btnSize),
                Height = Dimension.Px(btnSize),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                BorderWidth = focused ? 2f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Flags = StyleFlags.RoleButton,
            };
            uint cycleIdx = b.OpenBox(
                in cycleStyle,
                selfId.Value,
                CycleBtnKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                CycleDetentSlotId);
            b.SetAccessibilityLabel(cycleIdx, selfId.Value, CycleBtnKey, "Resize sheet");

            RaviaIcon icon = currentIndex < detentCount - 1 ? RaviaIcon.ChevronUp : RaviaIcon.ChevronDown;
            Style iconStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(16f),
                Height = Dimension.Px(16f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Icon(in iconStyle, icon);
            b.CloseBox();
        }

        if (Dismissible)
        {
            float btnSize = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 28f, ControlMetrics.MinTouchTargetPt);
            bool hovered = b.IsHovered(selfId.Value, CloseBtnKey);
            bool focused = b.ShouldShowFocusRing(selfId.Value, CloseBtnKey);
            Style closeStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(btnSize),
                Height = Dimension.Px(btnSize),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                BorderWidth = focused ? 2f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Flags = StyleFlags.RoleButton,
            };
            uint closeIdx = b.OpenBox(
                in closeStyle,
                selfId.Value,
                CloseBtnKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                CloseSheetSlotId);
            b.SetAccessibilityLabel(closeIdx, selfId.Value, CloseBtnKey, "Close sheet");

            Style closeIcon = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(16f),
                Height = Dimension.Px(16f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Icon(in closeIcon, RaviaIcon.Close);
            b.CloseBox();
        }

        b.CloseBox();
        b.CloseBox();
    }

    private ReadOnlySpan<float> ResolveDetents() =>
        Detents.Length > 0 ? Detents.Span : DefaultDetents;

    private static float GetMaxDetentFraction(ReadOnlySpan<float> detents)
    {
        float max = 0.25f;
        for (int i = 0; i < detents.Length; i++)
        {
            float v = detents[i];
            if (float.IsFinite(v) && v > max)
            {
                max = v;
            }
        }

        return Math.Clamp(max, 0.25f, 0.96f);
    }

    private static float SanitizeDetentFraction(float raw, float maxFraction) =>
        float.IsFinite(raw) ? Math.Clamp(raw, 0.08f, maxFraction) : Math.Clamp(DefaultDetents[0], 0.08f, maxFraction);

    private static float GetMinDetentFraction(ReadOnlySpan<float> detents, float maxFraction)
    {
        float min = maxFraction;
        for (int i = 0; i < detents.Length; i++)
        {
            float sanitized = SanitizeDetentFraction(detents[i], maxFraction);
            if (sanitized < min)
            {
                min = sanitized;
            }
        }

        return min;
    }

    private static int SelectDetentIndex(
        ReadOnlySpan<float> detents,
        float viewportHeight,
        float maxFraction,
        float currentHeight,
        float pointerVelocityY,
        int currentIndex)
    {
        // Fast upward flick steps up a detent; fast downward flick steps down a detent.
        if (pointerVelocityY <= -VelocityFlickThresholdPtPerSec && currentIndex < detents.Length - 1)
        {
            return currentIndex + 1;
        }

        if (pointerVelocityY >= VelocityFlickThresholdPtPerSec && currentIndex > 0)
        {
            return currentIndex - 1;
        }

        int bestIdx = 0;
        float bestDist = float.MaxValue;
        for (int i = 0; i < detents.Length; i++)
        {
            float detentH = viewportHeight * SanitizeDetentFraction(detents[i], maxFraction);
            float dist = MathF.Abs(currentHeight - detentH);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestIdx = i;
            }
        }

        return bestIdx;
    }
}
