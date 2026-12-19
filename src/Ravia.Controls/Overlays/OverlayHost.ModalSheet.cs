using System.Diagnostics;

namespace Ravia.Controls;

public sealed partial class OverlayHost
{
    private const uint CompactSheetSpringKeySalt = 0x5348_5350u; // 'SHSP'
    private const float CompactSheetDismissFraction = 0.35f;
    private const float CompactSheetDismissVelocityPtPerSec = 480f;
    private const float CompactSheetVelocityAlpha = 0.45f;

    private static readonly SpringConfig CompactSheetSpring = new(stiffness: 320f, damping: 32f, mass: 1f, positionEpsilon: 0.25f);

    private uint _draggingSheetEntryId;
    private float _dragStartY;
    private float _dragLastY;
    private long _dragLastTimestamp;
    private float _dragOffsetY;
    private float _dragVelocityY;
    private bool _sheetDragJustReleased;
    private float _releasedSheetVelocityY;
    private uint _releasedSheetEntryId;

    private void ResetSheetDragState()
    {
        _draggingSheetEntryId = 0u;
        _dragOffsetY = 0f;
        _dragVelocityY = 0f;
        _sheetDragJustReleased = false;
        _releasedSheetVelocityY = 0f;
        _releasedSheetEntryId = 0u;
    }

    private void RenderCompactSheetPanel(scoped ref FrameBuilder b, ComponentId selfId, OverlayEntry entry, bool isClosing)
    {
        float fraction = float.IsFinite(entry.SheetOptions.CompactHeightFraction)
            ? Math.Clamp(entry.SheetOptions.CompactHeightFraction, 0.25f, 0.92f)
            : 0.65f;
        float sheetHeight = MathF.Max(180f, _cachedHostHeight * fraction);
        uint springKey = RaviaKeys.Combine(CompactSheetSpringKeySalt, entry.Id);
        uint handleKey = RaviaKeys.Combine(SheetDragKeySalt, entry.Id);

        if (_draggingSheetEntryId == entry.Id && isClosing)
        {
            // Programmatic close while dragging: hand off cleanly to exit spring.
            _draggingSheetEntryId = 0u;
            _releasedSheetEntryId = entry.Id;
            _releasedSheetVelocityY = 0f;
            _sheetDragJustReleased = true;
        }

        float translateY;
        if (_draggingSheetEntryId == entry.Id)
        {
            translateY = _dragOffsetY;
            b.SetSpringValue(selfId, springKey, translateY, in CompactSheetSpring);
        }
        else
        {
            if (_sheetDragJustReleased && _releasedSheetEntryId == entry.Id)
            {
                _sheetDragJustReleased = false;
                b.SetSpringValue(selfId, springKey, _dragOffsetY, in CompactSheetSpring);
                if (MathF.Abs(_releasedSheetVelocityY) > 1f)
                {
                    b.SetSpringVelocity(selfId, springKey, _releasedSheetVelocityY);
                }

                _dragOffsetY = 0f;
                _releasedSheetVelocityY = 0f;
            }

            float targetY = isClosing ? sheetHeight : 0f;
            translateY = MathF.Max(0f, b.UseSpring(selfId, springKey, targetY, in CompactSheetSpring, out _));
        }

        SafeAreaInsets safe = _viewport.SafeArea;
        Style panelStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(sheetHeight),
            MaxHeight = Dimension.Percent(92f),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = new Corners(16f, 16f, 0f, 0f),
            Padding = new Edges(8f, 20f, 16f + safe.Bottom, 20f),
            GapRow = 10f,
            ShadowBlur = 24f,
            ShadowOffsetY = -4f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        ControlAccessibilityStyle.ApplyHighContrastBorder(ref panelStyle, in _a11y);

        if (translateY > 0.1f)
        {
            var fx = new VisualEffect(0f, translateY, 1f, 1f, 1f);
            b.AttachVisualEffect(ref panelStyle, in fx);
        }

        uint panelKey = RaviaKeys.Combine(PanelKeySalt, entry.Id);
        uint panelIdx = b.OpenBox(in panelStyle, selfId.Value, panelKey);
        b.SetAccessibilityRole(panelIdx, selfId.Value, panelKey, AccessibilityRole.Dialog);
        b.SetAccessibilityLabel(
            panelIdx,
            selfId.Value,
            panelKey,
            !string.IsNullOrEmpty(entry.Title) ? entry.Title : "Dialog");
        b.SetAccessibilityState(
            panelIdx,
            selfId.Value,
            panelKey,
            isClosing ? AccessibilityStates.None : AccessibilityStates.Modal);

        if (entry.SheetOptions.ShowDragHandle && entry.Dismissible)
        {
            float handleH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 28f, ControlMetrics.MinTouchTargetPt);
            Style handleArea = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(handleH),
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
            };
            uint handleIdx = b.OpenBox(
                in handleArea,
                selfId.Value,
                handleKey,
                InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Hoverable,
                SheetDragSlotId);
            b.SetAccessibilityLabel(handleIdx, selfId.Value, handleKey, "Drag sheet handle to dismiss");

            Style pill = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(38f),
                Height = Dimension.Px(4f),
                BorderRadius = Corners.All(2f),
                Background = ColorToken.FromTheme(ThemeColorId.BorderStrong),
            };
            _ = b.Box(in pill);
            b.CloseBox();
        }

        if (!string.IsNullOrEmpty(entry.Title))
        {
            RenderModalHeader(ref b, selfId, entry, entry.Title, showCloseButton: entry.Dismissible);
        }

        entry.RenderModalContent(ref b, selfId, ModalContentCallSiteId);
        b.CloseBox();
    }

    private void HandleCompactSheetDragEvent(in UiEvent e)
    {
        OverlayEntry? entry = FindModalBySheetDragKey(e.StableKey);
        if (entry is null || entry.IsClosing || !entry.Dismissible)
        {
            if (e.Kind == UiEventKind.PointerUp || e.Kind == UiEventKind.PointerCancel)
            {
                _draggingSheetEntryId = 0u;
            }

            return;
        }

        float fraction = float.IsFinite(entry.SheetOptions.CompactHeightFraction)
            ? Math.Clamp(entry.SheetOptions.CompactHeightFraction, 0.25f, 0.92f)
            : 0.65f;
        float sheetHeight = MathF.Max(180f, _cachedHostHeight * fraction);

        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                _draggingSheetEntryId = entry.Id;
                _dragStartY = e.PointerY;
                _dragLastY = e.PointerY;
                _dragLastTimestamp = Stopwatch.GetTimestamp();
                _dragOffsetY = 0f;
                _dragVelocityY = 0f;
                StateHasChanged();
                break;

            case UiEventKind.PointerMove:
                if (_draggingSheetEntryId != entry.Id)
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
                        : (_dragVelocityY * (1f - CompactSheetVelocityAlpha)) + (instVy * CompactSheetVelocityAlpha);
                }
                else if (stepDy < 0f && _dragVelocityY > 0f)
                {
                    _dragVelocityY = 0f;
                }

                _dragLastY = e.PointerY;
                _dragLastTimestamp = now;
                _dragOffsetY = MathF.Max(0f, e.PointerY - _dragStartY);
                StateHasChanged();
                break;

            case UiEventKind.PointerUp:
                if (_draggingSheetEntryId != entry.Id)
                {
                    return;
                }

                float finalOffset = MathF.Max(0f, e.PointerY - _dragStartY);
                float finalVy = _dragVelocityY;
                _draggingSheetEntryId = 0u;
                _dragOffsetY = finalOffset;
                _releasedSheetVelocityY = finalVy;
                _releasedSheetEntryId = entry.Id;
                _sheetDragJustReleased = true;

                if (finalOffset >= sheetHeight * CompactSheetDismissFraction ||
                    finalVy >= CompactSheetDismissVelocityPtPerSec)
                {
                    entry.Cancel();
                }
                else
                {
                    StateHasChanged();
                }

                break;

            case UiEventKind.PointerCancel:
                if (_draggingSheetEntryId != entry.Id)
                {
                    return;
                }

                _draggingSheetEntryId = 0u;
                _releasedSheetEntryId = entry.Id;
                _releasedSheetVelocityY = 0f;
                _sheetDragJustReleased = true;
                StateHasChanged();
                break;
        }
    }

    private OverlayEntry? FindModalBySheetDragKey(uint stableKey)
    {
        for (int i = 0; i < _modalCount; i++)
        {
            if (RaviaKeys.Combine(SheetDragKeySalt, _modalScratch[i].Entry.Id) == stableKey)
            {
                return _modalScratch[i].Entry;
            }
        }

        return null;
    }
}
