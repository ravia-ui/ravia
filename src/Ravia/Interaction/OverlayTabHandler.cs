namespace Ravia;

/// <summary>
/// Opt-in seam implemented by a <see cref="RaviaComponent"/> that owns a focus-trapped overlay
/// (<see cref="StyleFlags.OverlayPortal"/> | <see cref="StyleFlags.OverlayFocusTrap"/>) and wants to handle
/// <c>Tab</c>/<c>Shift+Tab</c> itself (for example an inline cell editor that commits and moves to the next cell)
/// instead of the default in-trap focus cycling. Components that do not implement it keep the default behavior.
/// </summary>
public interface IOverlayTabHandler
{
    /// <summary>
    /// Called when <c>Tab</c> is pressed while the topmost focus-trapped overlay is owned by this component.
    /// Return <c>true</c> to consume the key; <c>false</c> falls back to the default in-trap focus cycling.
    /// </summary>
    /// <param name="overlayStableKey">Stable key of the topmost trapped overlay node.</param>
    /// <param name="modifiers">Modifier keys held (<see cref="KeyModifiers.Shift"/> for reverse traversal).</param>
    bool TryHandleOverlayTab(uint overlayStableKey, KeyModifiers modifiers);
}
