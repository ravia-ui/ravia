namespace Ravia;

/// <summary>Scroll axis configuration for <c>&lt;ScrollView&gt;</c>.</summary>
public enum ScrollDirection : byte
{
    /// <summary>Vertical scrolling only (default).</summary>
    Vertical = 0,

    /// <summary>Horizontal scrolling only.</summary>
    Horizontal = 1,

    /// <summary>Both vertical and horizontal scrolling.</summary>
    Both = 2,
}

/// <summary>Overlay scrollbar visibility policy for <c>&lt;ScrollView&gt;</c>.</summary>
public enum ScrollbarVisibility : byte
{
    /// <summary>Always show overlay scrollbar thumbs whenever content overflows the viewport (default).</summary>
    Always = 0,

    /// <summary>
    /// macOS-style auto-hiding overlay scrollbars: hidden at rest (<c>0.0%</c> idle CPU), shown immediately on
    /// scroll, thumb drag, or thumb hover, held briefly after scrolling finishes, then smoothly faded out.
    /// </summary>
    Auto = 1,

    /// <summary>Never show overlay scrollbar thumbs.</summary>
    Never = 2,
}

/// <summary>Trackpad/touch gesture phase decoded from native OS scroll events.</summary>
public enum ScrollPhase : byte
{
    /// <summary>Non-phased / discrete mouse-wheel scroll delta.</summary>
    None = 0,

    /// <summary>Gesture touch began (cancels any active rubber-band snap-back).</summary>
    Began = 1,

    /// <summary>Active gesture movement.</summary>
    Changed = 2,

    /// <summary>Gesture finger lifted (arms snap-back if overscrolled).</summary>
    Ended = 3,

    /// <summary>Gesture cancelled (arms snap-back if overscrolled).</summary>
    Cancelled = 4,

    /// <summary>OS-driven momentum continuation.</summary>
    MomentumChanged = 5,

    /// <summary>OS-driven momentum completed (arms snap-back if overscrolled).</summary>
    MomentumEnded = 6,
}
