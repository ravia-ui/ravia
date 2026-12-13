namespace Ravia.Controls;

/// <summary>Logical (RTL-aware) edge of a <see cref="SwipeableRow"/>.</summary>
public enum SwipeEdge : byte
{
    /// <summary>Logical start edge (left in LTR, right in RTL); revealed by dragging toward the end.</summary>
    Leading = 0,

    /// <summary>Logical end edge (right in LTR, left in RTL); revealed by dragging toward the start.</summary>
    Trailing = 1,
}

/// <summary>Edges of a <see cref="SwipeableRow"/> that dismiss the row on a full swipe or fling.</summary>
[Flags]
public enum SwipeDismissEdges : byte
{
    /// <summary>Full swipes never dismiss; the row snaps open or closed.</summary>
    None = 0,

    /// <summary>A full swipe revealing the leading edge dismisses the row.</summary>
    Leading = 1,

    /// <summary>A full swipe revealing the trailing edge dismisses the row.</summary>
    Trailing = 2,

    /// <summary>Both edges dismiss.</summary>
    Both = Leading | Trailing,
}

/// <summary>Which action tray of a <see cref="SwipeableRow"/> is revealed.</summary>
public enum SwipeRevealState : byte
{
    /// <summary>The row is closed.</summary>
    Closed = 0,

    /// <summary>The leading action tray is open.</summary>
    Leading = 1,

    /// <summary>The trailing action tray is open.</summary>
    Trailing = 2,
}

/// <summary>Visual tone of a <see cref="SwipeAction"/> (WCAG AA literal color pairs).</summary>
public enum SwipeActionTone : byte
{
    /// <summary>Badge-colored neutral action.</summary>
    Neutral = 0,

    /// <summary>Primary blue (<c>#1D4ED8</c> on white text) action.</summary>
    Primary = 1,

    /// <summary>Destructive red (<c>#B91C1C</c> on white text) action.</summary>
    Destructive = 2,
}

/// <summary>One action button revealed by a <see cref="SwipeableRow"/> swipe.</summary>
/// <param name="Id">Stable action identifier reported by <see cref="SwipeActionEvent.ActionId"/>.</param>
/// <param name="Label">Visible and accessible action label.</param>
/// <param name="Icon">Optional leading icon.</param>
/// <param name="Tone">Color tone.</param>
public readonly record struct SwipeAction(string Id, string Label, RaviaIcon Icon = RaviaIcon.None, SwipeActionTone Tone = SwipeActionTone.Neutral);

/// <summary>Discrete action notification raised by <see cref="SwipeableRow.OnAction"/>.</summary>
/// <param name="ActionId">The activated <see cref="SwipeAction.Id"/>.</param>
/// <param name="Edge">Edge whose tray contained the action.</param>
public readonly record struct SwipeActionEvent(string ActionId, SwipeEdge Edge);

/// <summary>Allowed logical swipe directions of a <see cref="Dismissible"/>.</summary>
[Flags]
public enum DismissDirection : byte
{
    /// <summary>Drag from the logical start toward the logical end (reveals the leading <see cref="Dismissible.Background"/>).</summary>
    StartToEnd = 1,

    /// <summary>Drag from the logical end toward the logical start (reveals <see cref="Dismissible.SecondaryBackground"/> when set).</summary>
    EndToStart = 2,

    /// <summary>Both directions.</summary>
    Horizontal = StartToEnd | EndToStart,
}
