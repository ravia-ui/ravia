namespace Ravia.Host;

/// <summary>
/// On-demand accessibility seam between a native platform host (e.g., macOS <c>NSAccessibility</c>)
/// and <see cref="FrameLoopController"/>. Tree materialization is invoked strictly when assistive
/// technology queries the window (<c>0 B</c> GC and <c>0%</c> CPU when inactive).
/// </summary>
public interface IAccessibilityHostTarget
{
    /// <summary>Monotonic version incremented whenever layout, focus, or text-input state mutates.</summary>
    uint AccessibilityVersion { get; }

    /// <summary>Materializes an on-demand <see cref="AccessibilityTree"/> snapshot of the current laid-out frame.</summary>
    AccessibilityTree BuildAccessibilityTree();

    /// <summary>Performs an accessibility press (<c>accessibilityPerformPress</c>) on the specified node.</summary>
    bool PerformAccessibilityPress(uint componentId, uint stableKey, ushort eventSlotId);

    /// <summary>Performs an accessibility range increment or decrement on an adjustable node (e.g., <c>&lt;Slider&gt;</c>).</summary>
    bool PerformAccessibilityAdjust(uint componentId, uint stableKey, ushort eventSlotId, bool increment) => false;

    /// <summary>Moves keyboard/accessibility focus to the specified node (or clears focus when <c>0</c>).</summary>
    bool PerformAccessibilityFocus(uint componentId, uint stableKey);

    /// <summary>Replaces the text value of a writable <c>&lt;TextInput&gt;</c> via accessibility.</summary>
    bool PerformAccessibilitySetValue(uint componentId, uint stableKey, string value);

    /// <summary>Updates the UTF-16 caret/selection range of a <c>&lt;TextInput&gt;</c> via accessibility.</summary>
    bool PerformAccessibilitySetSelectedTextRange(uint componentId, uint stableKey, int locationUtf16, int lengthUtf16);

    /// <summary>
    /// Attaches an optional notification observer called strictly after assistive technology activates
    /// (<c>null</c> while inactive for zero overhead).
    /// </summary>
    void SetAccessibilityNotificationHandler(Action<AccessibilityNotificationKind>? handler);
}
