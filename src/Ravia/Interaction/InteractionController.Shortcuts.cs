namespace Ravia;

public sealed partial class InteractionController
{
    private KeyModifiers _platformPrimaryModifier = OperatingSystem.IsMacOS()
        ? KeyModifiers.Meta
        : KeyModifiers.Control;

    /// <summary>
    /// Platform primary shortcut modifier (<see cref="KeyModifiers.Meta"/> on macOS, <see cref="KeyModifiers.Control"/>
    /// on Windows/Linux/Android; overrideable in tests via <c>RaviaTestHostOptions.PlatformPrimaryModifier</c>).
    /// </summary>
    public KeyModifiers PlatformPrimaryModifier
    {
        get => _platformPrimaryModifier;
        set => _platformPrimaryModifier = value == KeyModifiers.None ? KeyModifiers.Control : value;
    }

    /// <summary>
    /// Handles a keyboard key release, updating <see cref="ComponentHost.HeldModifiers"/> and dispatching
    /// <see cref="UiEventKind.KeyUp"/> to the currently focused <see cref="InteractionFlags.KeyInput"/> node (0 B GC).
    /// </summary>
    public bool HandleKeyUp(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        bool changed = host.SetHeldModifiers(modifiers);
        if (_snapshot.FocusedComponentId == 0 || _snapshot.FocusedStableKey == 0)
        {
            return changed;
        }

        if (!HitTester.TryFindNodeByKey(
                arena.ActiveNodes,
                arena.RootNodeIndex,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey,
                out HitTestMatch focusedNode))
        {
            return changed;
        }

        if ((focusedNode.Flags & InteractionFlags.KeyInput) != 0 && focusedNode.EventSlotId != 0)
        {
            changed |= host.DispatchEvent(
                new ComponentId(focusedNode.ComponentId),
                focusedNode.EventSlotId,
                new UiEvent(
                    UiEventKind.KeyUp,
                    keyCode: (ushort)key,
                    modifiers: (byte)modifiers,
                    nodeIndex: focusedNode.NodeIndex,
                    stableKey: focusedNode.StableKey));
        }

        return changed;
    }

    /// <summary>
    /// Updates live held keyboard modifiers (e.g., macOS <c>NSEventTypeFlagsChanged</c>) and notifies
    /// mounted <see cref="IModifierObserver"/>s without triggering full-tree re-renders (0 B GC).
    /// </summary>
    public bool HandleModifiersChanged(ComponentHost host, KeyModifiers modifiers)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.SetHeldModifiers(modifiers);
    }

    /// <summary>
    /// Read-only peek checking whether any active non-suppressed <c>&lt;ShortcutScope&gt;</c> matches
    /// (<paramref name="key"/>, <paramref name="modifiers"/>) so desktop hosts (e.g. macOS <c>mainMenu</c>)
    /// can let active scopes take precedence before OS menu-bar equivalents (0 B GC).
    /// </summary>
    public bool HasMatchingShortcut(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (host.ShortcutScopes.Count == 0)
        {
            return false;
        }

        uint focusTrapNode = ResolveActiveFocusTrapNode(arena);
        bool isTextInput = IsTextInputFocused(host);
        return host.ShortcutScopes.HasMatchingShortcut(
            arena,
            host,
            key,
            modifiers,
            isRepeat,
            isTextInput,
            _platformPrimaryModifier,
            focusTrapNode);
    }

    private bool TryDispatchShortcut(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused)
    {
        if (host.ShortcutScopes.Count == 0)
        {
            return false;
        }

        uint focusTrapNode = ResolveActiveFocusTrapNode(arena);
        return host.ShortcutScopes.TryDispatch(
            arena,
            host,
            key,
            modifiers,
            isRepeat,
            isTextInputFocused,
            _platformPrimaryModifier,
            focusTrapNode);
    }

    private static uint ResolveActiveFocusTrapNode(FrameArena arena)
    {
        if (arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(
                arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out HitTestMatch trap))
        {
            return trap.NodeIndex;
        }

        return ElementNode.NoneIndex;
    }
}
