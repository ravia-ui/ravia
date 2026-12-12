namespace Ravia;

/// <summary>
/// Pure classification helpers for Accessibility v2 roles, leaf vs. container descent,
/// label collection, and <see cref="AccessibilityStates.Disabled"/> action stripping.
/// </summary>
public static class AccessibilityRoleStates
{
    /// <summary>
    /// Returns <c>true</c> when <paramref name="role"/> projects as a leaf semantic node
    /// (<c>descendChildren = false</c>) so assistive technology announces the combined label once
    /// without duplicate child text announcements.
    /// <see cref="AccessibilityRole.Heading"/> and <see cref="AccessibilityRole.Link"/> project as leaf nodes,
    /// whereas <see cref="AccessibilityRole.Dialog"/>, <see cref="AccessibilityRole.Table"/>,
    /// <see cref="AccessibilityRole.TableRow"/>, and <see cref="AccessibilityRole.TableCell"/> remain containers.
    /// </summary>
    public static bool IsLeafSemanticRole(AccessibilityRole role) => role is
        AccessibilityRole.TextInput or
        AccessibilityRole.SecureTextInput or
        AccessibilityRole.Button or
        AccessibilityRole.CheckBox or
        AccessibilityRole.Switch or
        AccessibilityRole.ComboBox or
        AccessibilityRole.Tab or
        AccessibilityRole.Slider or
        AccessibilityRole.ProgressBar or
        AccessibilityRole.Status or
        AccessibilityRole.Heading or
        AccessibilityRole.Link;

    /// <summary>
    /// Returns <c>true</c> when <paramref name="role"/> collects descendant text as its accessible name
    /// when no explicit <c>AriaLabel</c> is provided.
    /// </summary>
    public static bool CollectsDescendantTextLabel(AccessibilityRole role) => role is
        AccessibilityRole.Button or
        AccessibilityRole.CheckBox or
        AccessibilityRole.Switch or
        AccessibilityRole.ComboBox or
        AccessibilityRole.Tab or
        AccessibilityRole.Slider or
        AccessibilityRole.ProgressBar or
        AccessibilityRole.Status or
        AccessibilityRole.Heading or
        AccessibilityRole.Link;

    /// <summary>
    /// Returns <c>true</c> when <paramref name="role"/> supports <see cref="AccessibilityActions.Press"/>
    /// when paired with <see cref="InteractionFlags.Clickable"/>.
    /// </summary>
    public static bool SupportsPressAction(AccessibilityRole role, ushort eventSlotId) =>
        role == AccessibilityRole.Button ||
        (role is AccessibilityRole.CheckBox or
            AccessibilityRole.Switch or
            AccessibilityRole.ComboBox or
            AccessibilityRole.Tab or
            AccessibilityRole.Link &&
         eventSlotId != ElementNode.NoEventSlot);

    /// <summary>
    /// Strips all interactive actions when <see cref="AccessibilityStates.Disabled"/> is set so disabled
    /// controls never advertise press, focus, adjust, or set-value actions to VoiceOver/TalkBack.
    /// </summary>
    public static AccessibilityActions ApplyStateRestrictions(
        AccessibilityActions actions,
        AccessibilityStates states) =>
        (states & AccessibilityStates.Disabled) != 0
            ? AccessibilityActions.None
            : actions;

    /// <summary>Clamps an explicit heading level into the valid <c>1..6</c> ARIA/VoiceOver range when role is <see cref="AccessibilityRole.Heading"/>.</summary>
    public static byte NormalizeHeadingLevel(AccessibilityRole role, byte requestedLevel)
    {
        if (role != AccessibilityRole.Heading)
        {
            return 0;
        }

        if (requestedLevel == 0)
        {
            return 1;
        }

        return requestedLevel > 6 ? (byte)6 : requestedLevel;
    }
}
