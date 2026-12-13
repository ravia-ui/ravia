using System.Runtime.CompilerServices;

namespace Ravia.Host;

/// <summary>Which side currently owns an in-progress pointer drag.</summary>
internal enum OverlayCapture : byte
{
    None = 0,
    Ravia = 1,
    Web = 2,
}

/// <summary>Destination of a routed event or the current cursor owner.</summary>
internal enum OverlayTarget : byte
{
    Ravia = 0,
    Web = 1,
}

/// <summary>Focus side effects the host must perform for a routed event.</summary>
[Flags]
internal enum OverlayFocusAction : byte
{
    None = 0,
    FocusRaviaView = 1,
    FocusWeb = 2,
    BlurRaviaText = 4,
}

/// <summary>How a key event must be delivered.</summary>
internal enum OverlayKeyRoute : byte
{
    None = 0,
    Ravia = 1,
    WebSendEvent = 2,
    WebEditAction = 3,
    Quit = 4,
}

/// <summary>Kind of AppKit input event fed to <see cref="OverlayInputRouter.Decide"/>.</summary>
internal enum OverlayInputKind : byte
{
    Down = 0,
    Up = 1,
    Move = 2,
    Drag = 3,
    Scroll = 4,
    Key = 5,
    FlagsChanged = 6,
}

/// <summary>Mutable router state owned by the host backend.</summary>
internal struct OverlayRouterState
{
    public OverlayCapture Capture;
    public bool HoverInWeb;
    public bool WebHasKeyFocus;
}

/// <summary>One routed input event (logical, top-left coordinates).</summary>
internal readonly struct OverlayInputEvent
{
    public readonly OverlayInputKind Kind;
    public readonly float X;
    public readonly float Y;

    /// <summary>Mouse buttons still held <b>after</b> this event (bit 0 primary, bit 1 secondary).</summary>
    public readonly byte Buttons;

    public readonly bool FirstResponderInOverlay;
    public readonly bool IsCmdEditShortcut;
    public readonly bool IsQuit;
    public readonly bool RaviaTextFocused;

    public OverlayInputEvent(
        OverlayInputKind kind,
        float x = 0f,
        float y = 0f,
        byte buttons = 0,
        bool firstResponderInOverlay = false,
        bool isCmdEditShortcut = false,
        bool isQuit = false,
        bool raviaTextFocused = false)
    {
        Kind = kind;
        X = x;
        Y = y;
        Buttons = buttons;
        FirstResponderInOverlay = firstResponderInOverlay;
        IsCmdEditShortcut = isCmdEditShortcut;
        IsQuit = isQuit;
        RaviaTextFocused = raviaTextFocused;
    }
}

/// <summary>Routing decision returned by <see cref="OverlayInputRouter.Decide"/>.</summary>
internal readonly struct OverlayRoute
{
    public readonly OverlayTarget Target;
    public readonly bool EmitRaviaLeave;
    public readonly OverlayTarget CursorOwner;
    public readonly OverlayFocusAction FocusAction;
    public readonly OverlayKeyRoute KeyRoute;

    public OverlayRoute(
        OverlayTarget target,
        bool emitRaviaLeave,
        OverlayTarget cursorOwner,
        OverlayFocusAction focusAction,
        OverlayKeyRoute keyRoute)
    {
        Target = target;
        EmitRaviaLeave = emitRaviaLeave;
        CursorOwner = cursorOwner;
        FocusAction = focusAction;
        KeyRoute = keyRoute;
    }
}

[InlineArray(NativeOverlayOcclusion.MaxEntries)]
internal struct OverlayRectBuffer8
{
    private OverlayRect _element0;
}

[InlineArray(NativeOverlayOcclusion.MaxEntries)]
internal struct OverlayMaskBuffer8
{
    private ushort _element0;
}

[InlineArray(NativeOverlayOcclusion.MaxBlockers)]
internal struct OverlayRectBuffer16
{
    private OverlayRect _element0;
}

/// <summary>Per-frame snapshot of visible overlay clip rects and Ravia blocker rects (fixed capacity, 0 B GC).</summary>
internal struct OverlayInputSnapshot
{
    public OverlayRectBuffer8 Overlays;
    public OverlayMaskBuffer8 OverlayBlockerMasks;
    public byte OccludedMask;
    public int OverlayCount;
    public OverlayRectBuffer16 Blockers;
    public int BlockerCount;
    public int RelevantBlockerMask;

    /// <summary>True when at least one Ravia blocker is drawn above at least one overlay.</summary>
    public readonly bool HasRelevantBlocker => RelevantBlockerMask != 0 || OccludedMask != 0;

    public void Clear()
    {
        OverlayCount = 0;
        BlockerCount = 0;
        OccludedMask = 0;
        RelevantBlockerMask = 0;
    }

    /// <summary>Appends a visible overlay clip rect; returns <c>false</c> at capacity.</summary>
    public bool TryAddOverlay(in OverlayRect rect, ushort blockerMask, bool occluded)
    {
        if (OverlayCount >= NativeOverlayOcclusion.MaxEntries)
        {
            return false;
        }

        Overlays[OverlayCount] = rect;
        OverlayBlockerMasks[OverlayCount] = blockerMask;
        if (occluded)
        {
            OccludedMask |= (byte)(1 << OverlayCount);
        }

        OverlayCount++;
        return true;
    }

    /// <summary>Appends a blocker rect; returns <c>false</c> at capacity.</summary>
    public bool TryAddBlocker(in OverlayRect rect)
    {
        if (BlockerCount >= NativeOverlayOcclusion.MaxBlockers)
        {
            return false;
        }

        Blockers[BlockerCount++] = rect;
        return true;
    }
}

/// <summary>
/// Pure, allocation-free macOS input router deciding whether an AppKit event belongs to Ravia or to an interactive
/// native overlay (D11): topmost Ravia blockers win, drags stay with the side that started them, hover hands the cursor
/// to WebKit with a single synthesized Ravia leave, and key focus follows clicks without stealing mid-selection.
/// </summary>
internal static class OverlayInputRouter
{
    public static OverlayRoute Decide(ref OverlayRouterState state, in OverlayInputSnapshot snap, OverlayInputEvent ev)
    {
        switch (ev.Kind)
        {
            case OverlayInputKind.Key:
            case OverlayInputKind.FlagsChanged:
                return DecideKey(ref state, in snap, ev);
            case OverlayInputKind.Down:
                return DecideDown(ref state, in snap, ev);
            case OverlayInputKind.Up:
                return DecideUp(ref state, in snap, ev);
            case OverlayInputKind.Scroll:
                {
                    bool web = HitWeb(in snap, ev.X, ev.Y) >= 0;
                    return new OverlayRoute(
                        web ? OverlayTarget.Web : OverlayTarget.Ravia,
                        emitRaviaLeave: false,
                        CursorOf(in state),
                        OverlayFocusAction.None,
                        OverlayKeyRoute.None);
                }

            default:
                return DecideMove(ref state, in snap, ev);
        }
    }

    /// <summary>
    /// Clears transient pointer-drag capture and tracked button state (used on <c>MouseMoved</c>, window resign-key,
    /// and overlay detach so a swallowed <c>*MouseUp</c> never leaves input permanently captured).
    /// </summary>
    public static void ResetTransientCapture(ref OverlayRouterState state, ref byte heldButtons)
    {
        heldButtons = 0;
        state.Capture = OverlayCapture.None;
    }

    /// <summary>
    /// Clears all transient router state (capture, hover, and web key focus), used on window resign-key or when the
    /// last interactive overlay is detached.
    /// </summary>
    public static void ResetAllState(ref OverlayRouterState state, ref byte heldButtons)
    {
        heldButtons = 0;
        state.Capture = OverlayCapture.None;
        state.HoverInWeb = false;
        state.WebHasKeyFocus = false;
    }

    /// <summary>
    /// Reconciles pre-existing held button bits on <c>*MouseDown</c> before OR-ing <paramref name="buttonBit"/>:
    /// if <paramref name="buttonBit"/> was already set (indicating a swallowed prior <c>*MouseUp</c>) or other
    /// pre-existing bits are no longer physically pressed in <paramref name="pressedButtonsMask"/>, clears stale bits
    /// and resets <see cref="OverlayRouterState.Capture"/> without breaking synthetic <c>NSEvent</c> drags where
    /// <paramref name="pressedButtonsMask"/> is <c>0</c>.
    /// </summary>
    public static void ReconcileBeforeMouseDown(
        ref OverlayRouterState state,
        ref byte heldButtons,
        byte buttonBit,
        ulong pressedButtonsMask)
    {
        bool buttonWasStale = (heldButtons & buttonBit) != 0;
        byte otherPreExisting = (byte)(heldButtons & ~buttonBit);
        byte physicalMask = (byte)(pressedButtonsMask & 0x3UL);
        byte reconciledOther = (byte)(otherPreExisting & physicalMask);
        if (buttonWasStale || reconciledOther != otherPreExisting)
        {
            heldButtons = reconciledOther;
            if (heldButtons == 0 || buttonWasStale)
            {
                state.Capture = OverlayCapture.None;
            }
        }

        heldButtons |= buttonBit;
    }

    /// <summary>
    /// Called when a new snapshot is installed: a relevant blocker appearing while the web owns key focus moves focus
    /// back to Ravia exactly once.
    /// </summary>
    public static OverlayFocusAction OnSnapshotChanged(ref OverlayRouterState state, in OverlayInputSnapshot snap)
    {
        bool focusedOverlayGone = snap.OverlayCount == 0;
        if (state.WebHasKeyFocus && (snap.HasRelevantBlocker || focusedOverlayGone))
        {
            state.WebHasKeyFocus = false;
            return OverlayFocusAction.FocusRaviaView;
        }

        return OverlayFocusAction.None;
    }

    /// <summary>Returns the index of the unoccluded overlay hit at (<paramref name="x"/>, <paramref name="y"/>) not covered by one of its blockers, else <c>-1</c>.</summary>
    public static int HitWeb(in OverlayInputSnapshot snap, float x, float y)
    {
        for (int i = snap.OverlayCount - 1; i >= 0; i--)
        {
            if ((snap.OccludedMask & (1 << i)) != 0 || !snap.Overlays[i].Contains(x, y))
            {
                continue;
            }

            int mask = snap.OverlayBlockerMasks[i];
            bool blocked = false;
            for (int j = 0; j < snap.BlockerCount && mask != 0; j++)
            {
                if ((mask & (1 << j)) != 0 && snap.Blockers[j].Contains(x, y))
                {
                    blocked = true;
                    break;
                }
            }

            if (!blocked)
            {
                return i;
            }
        }

        return -1;
    }

    private static OverlayRoute DecideKey(ref OverlayRouterState state, in OverlayInputSnapshot snap, OverlayInputEvent ev)
    {
        bool webKeys = ev.FirstResponderInOverlay && !snap.HasRelevantBlocker && snap.OverlayCount > 0;
        state.WebHasKeyFocus = webKeys;
        if (!webKeys)
        {
            return new OverlayRoute(OverlayTarget.Ravia, false, CursorOf(in state), OverlayFocusAction.None, OverlayKeyRoute.Ravia);
        }

        OverlayKeyRoute route = ev.Kind == OverlayInputKind.FlagsChanged
            ? OverlayKeyRoute.WebSendEvent
            : ev.IsQuit
                ? OverlayKeyRoute.Quit
                : ev.IsCmdEditShortcut ? OverlayKeyRoute.WebEditAction : OverlayKeyRoute.WebSendEvent;
        return new OverlayRoute(OverlayTarget.Web, false, CursorOf(in state), OverlayFocusAction.None, route);
    }

    private static OverlayRoute DecideDown(ref OverlayRouterState state, in OverlayInputSnapshot snap, OverlayInputEvent ev)
    {
        if (state.Capture == OverlayCapture.Web)
        {
            return new OverlayRoute(OverlayTarget.Web, false, OverlayTarget.Web, OverlayFocusAction.None, OverlayKeyRoute.None);
        }

        if (state.Capture == OverlayCapture.Ravia)
        {
            return new OverlayRoute(OverlayTarget.Ravia, false, OverlayTarget.Ravia, OverlayFocusAction.None, OverlayKeyRoute.None);
        }

        if (HitWeb(in snap, ev.X, ev.Y) >= 0)
        {
            state.Capture = OverlayCapture.Web;
            state.WebHasKeyFocus = true;
            bool leave = !state.HoverInWeb;
            state.HoverInWeb = true;
            OverlayFocusAction focus = OverlayFocusAction.FocusWeb;
            if (ev.RaviaTextFocused)
            {
                focus |= OverlayFocusAction.BlurRaviaText;
            }

            return new OverlayRoute(OverlayTarget.Web, leave, OverlayTarget.Web, focus, OverlayKeyRoute.None);
        }

        state.Capture = OverlayCapture.Ravia;
        state.WebHasKeyFocus = false;
        state.HoverInWeb = false;
        return new OverlayRoute(OverlayTarget.Ravia, false, OverlayTarget.Ravia, OverlayFocusAction.FocusRaviaView, OverlayKeyRoute.None);
    }

    private static OverlayRoute DecideUp(ref OverlayRouterState state, in OverlayInputSnapshot snap, OverlayInputEvent ev)
    {
        OverlayCapture capture = state.Capture;
        if (capture == OverlayCapture.None)
        {
            bool web = HitWeb(in snap, ev.X, ev.Y) >= 0;
            return new OverlayRoute(web ? OverlayTarget.Web : OverlayTarget.Ravia, false, CursorOf(in state), OverlayFocusAction.None, OverlayKeyRoute.None);
        }

        OverlayTarget target = capture == OverlayCapture.Web ? OverlayTarget.Web : OverlayTarget.Ravia;
        if (ev.Buttons != 0)
        {
            return new OverlayRoute(target, false, target, OverlayFocusAction.None, OverlayKeyRoute.None);
        }

        state.Capture = OverlayCapture.None;
        bool inWeb = HitWeb(in snap, ev.X, ev.Y) >= 0;
        bool leave = inWeb && !state.HoverInWeb;
        state.HoverInWeb = inWeb;
        return new OverlayRoute(target, leave, inWeb ? OverlayTarget.Web : OverlayTarget.Ravia, OverlayFocusAction.None, OverlayKeyRoute.None);
    }

    private static OverlayRoute DecideMove(ref OverlayRouterState state, in OverlayInputSnapshot snap, OverlayInputEvent ev)
    {
        if (state.Capture == OverlayCapture.Ravia)
        {
            return new OverlayRoute(OverlayTarget.Ravia, false, OverlayTarget.Ravia, OverlayFocusAction.None, OverlayKeyRoute.None);
        }

        if (state.Capture == OverlayCapture.Web)
        {
            return new OverlayRoute(OverlayTarget.Web, false, OverlayTarget.Web, OverlayFocusAction.None, OverlayKeyRoute.None);
        }

        if (HitWeb(in snap, ev.X, ev.Y) >= 0)
        {
            bool leave = !state.HoverInWeb;
            state.HoverInWeb = true;
            return new OverlayRoute(OverlayTarget.Web, leave, OverlayTarget.Web, OverlayFocusAction.None, OverlayKeyRoute.None);
        }

        state.HoverInWeb = false;
        return new OverlayRoute(OverlayTarget.Ravia, false, OverlayTarget.Ravia, OverlayFocusAction.None, OverlayKeyRoute.None);
    }

    private static OverlayTarget CursorOf(in OverlayRouterState state) =>
        state.Capture == OverlayCapture.Web || (state.Capture == OverlayCapture.None && state.HoverInWeb)
            ? OverlayTarget.Web
            : OverlayTarget.Ravia;
}
