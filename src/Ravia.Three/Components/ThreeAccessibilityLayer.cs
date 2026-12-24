namespace Ravia.Three.Components;

/// <summary>
/// One invisible button per labeled, clickable object (plan m10d F3b-4 H7–H9). It is emitted before the 3D view, so the view
/// stays on top for the mouse and touch, while Tab and screen readers reach the buttons.
/// </summary>
internal sealed class ThreeAccessibilityLayer(ThreeState state) : RaviaComponent
{
    private const ushort ClickSlot = 1;
    private const string FallbackLabel = "3D view";

    // The button a mouse or touch was just released on at (0, 0).
    private uint _released;

    /// <summary>What focus rests on after its mesh is gone: the canvas's own label.</summary>
    internal string? CanvasLabel { get; set; }

    internal static uint Key(uint sequence) => 0x8000_0000u | sequence;

    internal void Refresh() => StateHasChanged();

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        if (state.Overlay is not { } registry) return;
        ComponentId selfId = b.OwnerId;
        InteractionSnapshot snapshot = b.Interaction;
        uint focused = snapshot.FocusedComponentId == selfId.Value ? snapshot.FocusedStableKey : 0;
        for (int i = 0; i < registry.ProxyCount; i++)
        {
            ref OverlayRegistry.ProxySlot slot = ref registry.Proxies[registry.ProxyOrder[i]];
            slot.Drawn = slot.Visible;
            slot.DrawnArea = slot.Area;
            if (!slot.Visible) continue;
            uint key = Key(slot.Sequence);
            if (key == focused) focused = 0;
            Style style = Cover(slot.Area);
            Emit(ref b, in style, selfId, key, InteractionFlags.Clickable | InteractionFlags.Focusable, ClickSlot, slot.Label, AccessibilityRole.Button);
        }

        if (focused != 0)
        {
            // The focused mesh was removed or left the view: keep its key on the whole view, without an action, until
            // focus moves on. Otherwise the keyboard user would be thrown back to the start of the page.
            Style style = Cover(new OverlayRegistry.Bounds(0, 0, state.Size.X, state.Size.Y));
            Emit(ref b, in style, selfId, focused, InteractionFlags.Focusable, ElementNode.NoEventSlot,
                string.IsNullOrEmpty(CanvasLabel) ? FallbackLabel : CanvasLabel, AccessibilityRole.Group);
        }
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        // A mouse or touch click gets here only when too many boxes overlap for the view to receive it; which mesh is under the
        // pointer is then unknown. Clicks from the keyboard and from assistive technology have no position. One at (0, 0) has
        // none either, but the release it belongs to always comes right before it. A release without a node has no click.
        uint released = _released;
        _released = e is { Kind: UiEventKind.PointerUp, PointerX: 0, PointerY: 0, NodeIndex: not ElementNode.NoneIndex }
            ? e.StableKey : 0;
        if (slotId == ClickSlot && e is { Kind: UiEventKind.Click, PointerX: 0, PointerY: 0 } && e.StableKey != released &&
            state.Overlay?.FindProxy(e.StableKey) is { } target)
        {
            _ = state.Input?.DispatchKeyboardClick(target, (KeyModifiers)e.Modifiers);
        }
    }

    /// <summary>An absolute box over a rectangle of the view.</summary>
    internal static Style Cover(in OverlayRegistry.Bounds area) => Ravia.Style.Default with
    {
        Position = PositionMode.Absolute,
        Inset = new Edges(area.Top, float.NaN, float.NaN, area.Left),
        Width = Dimension.Px(area.Right - area.Left),
        Height = Dimension.Px(area.Bottom - area.Top),
        FlexShrink = 0,
    };

    private static void Emit(scoped ref FrameBuilder b, in Style style, ComponentId selfId, uint key, InteractionFlags flags, ushort slot,
        string label, AccessibilityRole role)
    {
        uint node = b.OpenBox(in style, selfId.Value, key, flags, slot);
        if (node != ElementNode.NoneIndex)
        {
            b.SetAccessibilityLabel(node, selfId.Value, key, label);
            b.SetAccessibilityRole(node, selfId.Value, key, role);
            // A click may hit nothing inside the rectangle, so the button must not show a hand through the view.
            _ = b.TryAttachCursorStyle(node, CursorStyle.Default);
        }

        b.CloseBox();
    }
}
