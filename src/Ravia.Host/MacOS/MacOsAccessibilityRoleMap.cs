namespace Ravia.Host.MacOS;

/// <summary>
/// Pure mapping helpers translating <see cref="AccessibilityRole"/> values to macOS AppKit
/// <c>NSAccessibility</c> roles, subroles, and title/label/value projection rules.
/// </summary>
internal static class MacOsAccessibilityRoleMap
{
    internal static string MapAxRole(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button => "AXButton",
        AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput => "AXTextField",
        AccessibilityRole.StaticText or AccessibilityRole.Status => "AXStaticText",
        AccessibilityRole.Image => "AXImage",
        AccessibilityRole.ScrollArea => "AXScrollArea",
        AccessibilityRole.Popover => "AXPopover",
        AccessibilityRole.Tooltip => "AXHelpTag",
        AccessibilityRole.CheckBox or AccessibilityRole.Switch => "AXCheckBox",
        AccessibilityRole.Slider => "AXSlider",
        AccessibilityRole.ProgressBar => "AXProgressIndicator",
        AccessibilityRole.ComboBox => "AXPopUpButton",
        AccessibilityRole.TabList => "AXTabGroup",
        AccessibilityRole.Tab => "AXRadioButton",
        AccessibilityRole.SpinButton => "AXIncrementor",
        _ => "AXGroup",
    };

    internal static string? MapAxSubrole(AccessibilityRole role) => role switch
    {
        AccessibilityRole.SecureTextInput => "AXSecureTextField",
        AccessibilityRole.Switch => "AXSwitch",
        _ => null,
    };

    internal static bool UsesTitleAttribute(AccessibilityRole role) =>
        role is AccessibilityRole.Button or
            AccessibilityRole.Popover or
            AccessibilityRole.Group or
            AccessibilityRole.CheckBox or
            AccessibilityRole.Switch or
            AccessibilityRole.Tab;

    internal static bool SuppressesLabelAttribute(AccessibilityRole role, string? value = null) =>
        UsesTitleAttribute(role) ||
        role == AccessibilityRole.StaticText ||
        (role == AccessibilityRole.Status && string.IsNullOrEmpty(value));
}
