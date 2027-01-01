using Ravia.Testing;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCW5bRichTextAndA2UiAriaTests</c> cases, used by more than one suite.</summary>
internal static class LaneCW5bRichTextAndA2UiAriaTestsSupport
{
    internal static AccessibilityNode[] BuildA11yNodes<T>(RaviaTestHost<T> host) where T : RaviaComponent
    {
        InteractionSnapshot snap = default;
        return AccessibilityTreeBuilder.Build(host.Arena, host.ComponentHost, in snap).Nodes.ToArray();
    }

    internal static bool FocusNode<T>(RaviaTestHost<T> host, uint componentId, uint stableKey) where T : RaviaComponent =>
        host.Controller.PerformAccessibilityFocus(componentId, stableKey);

    internal static bool SendKeyDown<T>(RaviaTestHost<T> host, KeyCode key, KeyModifiers modifiers = KeyModifiers.None) where T : RaviaComponent =>
        host.Controller.HandleKeyDown(key, modifiers);
}
