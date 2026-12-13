namespace Ravia.Controls;

/// <summary>Main axis of a two-pane <see cref="SplitView"/>.</summary>
public enum SplitOrientation : byte
{
    /// <summary>Master beside Detail (Master at the logical start; mirrored under RTL).</summary>
    Horizontal = 0,

    /// <summary>Master above Detail (two-pane layouts only; Compact keeps the master/detail slide).</summary>
    Vertical = 1,
}
