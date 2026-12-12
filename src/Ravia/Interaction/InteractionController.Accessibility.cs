using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ravia;

public sealed partial class InteractionController
{
    /// <summary>
    /// Performs an accessibility press (<c>accessibilityPerformPress</c>) on the target node,
    /// firing <see cref="UiEventKind.Click"/> cleanly on the UI thread.
    /// </summary>
    public bool TryPerformAccessibilityPress(
        FrameArena arena,
        ComponentHost host,
        uint componentId,
        uint stableKey,
        ushort eventSlotId)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);
        if (componentId == 0 || stableKey == 0)
        {
            return false;
        }

        if (!HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, componentId, stableKey, out HitTestMatch target))
        {
            return false;
        }

        if ((target.Flags & InteractionFlags.Clickable) == 0 ||
            host.AccessibilityMetadata.IsNodeDisabled(target.NodeIndex))
        {
            return false;
        }

        ushort resolvedSlot = target.EventSlotId != ElementNode.NoEventSlot ? target.EventSlotId : eventSlotId;
        if (resolvedSlot == ElementNode.NoEventSlot)
        {
            return false;
        }

        return host.DispatchEvent(
            new ComponentId(componentId),
            resolvedSlot,
            new UiEvent(
                UiEventKind.Click,
                nodeIndex: target.NodeIndex,
                stableKey: stableKey));
    }

    /// <summary>
    /// Performs an accessibility range increment or decrement (<c>accessibilityIncrement</c> /
    /// <c>accessibilityDecrement</c> / TalkBack <c>SeekBar</c> scroll) on the target node by dispatching
    /// <see cref="KeyCode.Right"/> or <see cref="KeyCode.Left"/> with 0 B GC.
    /// </summary>
    public bool TryPerformAccessibilityAdjust(
        FrameArena arena,
        ComponentHost host,
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        bool increment)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);
        if (componentId == 0 || stableKey == 0)
        {
            return false;
        }

        if (!HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, componentId, stableKey, out HitTestMatch target))
        {
            return false;
        }

        if ((target.Flags & InteractionFlags.KeyInput) == 0 ||
            host.AccessibilityMetadata.IsNodeDisabled(target.NodeIndex))
        {
            return false;
        }

        ushort resolvedSlot = target.EventSlotId != ElementNode.NoEventSlot ? target.EventSlotId : eventSlotId;
        if (resolvedSlot == ElementNode.NoEventSlot)
        {
            return false;
        }

        KeyCode key = increment ? KeyCode.Right : KeyCode.Left;
        return host.DispatchEvent(
            new ComponentId(componentId),
            resolvedSlot,
            new UiEvent(
                UiEventKind.KeyDown,
                nodeIndex: target.NodeIndex,
                stableKey: stableKey,
                keyCode: (ushort)key));
    }

    /// <summary>
    /// Moves keyboard/accessibility focus programmatically to (<paramref name="componentId"/>, <paramref name="stableKey"/>),
    /// or clears focus when <paramref name="componentId"/> is <c>0</c>.
    /// </summary>
    public bool TryPerformAccessibilityFocus(
        FrameArena arena,
        ComponentHost host,
        uint componentId,
        uint stableKey)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (componentId == 0 || stableKey == 0)
        {
            return ApplyFocusTarget(host, 0u, 0u, ElementNode.NoEventSlot, ElementNode.NoneIndex, KeyModifiers.None);
        }

        if (!HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, componentId, stableKey, out HitTestMatch target))
        {
            return false;
        }

        if ((target.Flags & InteractionFlags.Focusable) == 0 ||
            host.AccessibilityMetadata.IsNodeDisabled(target.NodeIndex))
        {
            return false;
        }

        _ = ApplyFocusTarget(
            host,
            target.ComponentId,
            target.StableKey,
            target.EventSlotId,
            target.NodeIndex,
            KeyModifiers.None,
            isKeyboardFocus: true);
        return true;
    }

    /// <summary>
    /// Replaces the text value of a writable <c>&lt;TextInput&gt;</c> via accessibility
    /// (<c>setAccessibilityValue:</c>), dispatching <see cref="UiEventKind.Input"/> and <see cref="UiEventKind.Change"/>.
    /// </summary>
    public bool TryPerformAccessibilitySetValue(
        FrameArena arena,
        ComponentHost host,
        uint componentId,
        uint stableKey,
        string value)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(value);

        if (componentId == 0 || stableKey == 0 ||
            !HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, componentId, stableKey, out _))
        {
            return false;
        }

        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(componentId, stableKey);
        if (slot is null || slot.IsReadOnly)
        {
            return false;
        }

        int maxBytes = Encoding.UTF8.GetByteCount(value);
        byte[] rented = maxBytes > 0 ? ArrayPool<byte>.Shared.Rent(maxBytes) : Array.Empty<byte>();
        int written = 0;
        try
        {
            written = maxBytes > 0 ? Encoding.UTF8.GetBytes(value, rented) : 0;
            if (!host.TextInputStates.SetTextUtf8(slot.OwnerId, slot.StableKey, rented.AsSpan(0, written), host))
            {
                return false;
            }
        }
        finally
        {
            if (rented.Length > 0)
            {
                if (slot.IsPassword && written > 0)
                {
                    ZeroSensitiveBuffer(rented.AsSpan(0, written));
                }

                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
        DispatchTextInputEvent(host, slot, UiEventKind.Input, KeyCode.Unknown, KeyModifiers.None);
        DispatchTextInputEvent(host, slot, UiEventKind.Change, KeyCode.Unknown, KeyModifiers.None);
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static void ZeroSensitiveBuffer(Span<byte> buffer) => buffer.Clear();

    /// <summary>
    /// Updates the UTF-16 caret/selection range of a <c>&lt;TextInput&gt;</c> via accessibility
    /// (<c>setAccessibilitySelectedTextRange:</c>).
    /// </summary>
    public bool TryPerformAccessibilitySetSelectedRange(
        FrameArena arena,
        ComponentHost host,
        uint componentId,
        uint stableKey,
        int locationUtf16,
        int lengthUtf16)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);
        if (componentId == 0 || stableKey == 0 ||
            !HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, componentId, stableKey, out _))
        {
            return false;
        }

        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(componentId, stableKey);
        if (slot is null)
        {
            return false;
        }

        int clampedLoc = Math.Max(0, locationUtf16);
        int clampedLen = Math.Max(0, lengthUtf16);
        int endIndex = (int)Math.Min((long)clampedLoc + clampedLen, int.MaxValue);
        int startByte;
        int endByte;
        if (slot.IsPassword)
        {
            startByte = slot.Buffer.ScalarIndexToByteOffset(clampedLoc);
            endByte = slot.Buffer.ScalarIndexToByteOffset(endIndex);
        }
        else
        {
            ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
            startByte = TextInputBuffer.Utf16IndexToUtf8Byte(utf8, clampedLoc);
            endByte = TextInputBuffer.Utf16IndexToUtf8Byte(utf8, endIndex);
        }

        slot.Buffer.SetSelectionBytes(startByte, endByte);
        TextInputStateTable.EnsureCaretVisible(slot, host.TextMetrics);
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }
}
