namespace Ravia;

/// <summary>
/// A window that can capture the mouse: the cursor disappears and stays where it is, and movement arrives as distances.
/// Internal until more than one host implements it. Main thread only.
/// </summary>
internal interface IRelativePointer
{
    /// <summary>Whether this window can capture the mouse at all.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Captures the mouse for <paramref name="target"/>. False when the window is not in use, the user did nothing in it
    /// just now, or something else holds the mouse.
    /// </summary>
    bool TryLock(IRelativePointerTarget target);

    /// <summary>Gives the mouse back if <paramref name="target"/> holds it. Does not call <see cref="IRelativePointerTarget.Lost"/>.</summary>
    void Release(IRelativePointerTarget target);
}

/// <summary>Receives a captured mouse.</summary>
internal interface IRelativePointerTarget
{
    /// <summary>The mouse moved, in points; positive Y is towards the user.</summary>
    void Move(float dx, float dy);

    /// <summary>A button that was pressed during the capture went down or up.</summary>
    void Button(bool secondary, bool down, KeyModifiers modifiers);

    /// <summary>The window ended the capture: Escape, another window or program, closing.</summary>
    void Lost();
}

public sealed partial class ComponentHost
{
    /// <summary>The window this host's components are shown in, when it can capture the mouse.</summary>
    internal IRelativePointer? RelativePointer { get; set; }
}
