namespace Ravia;

/// <summary>
/// Zero-GC keyboard shortcut chord descriptor supporting platform-adaptive primary modifiers
/// (<c>Cmd</c> on Apple platforms, <c>Ctrl</c> elsewhere), repeat filtering, and text-input deferral.
/// </summary>
public readonly struct ShortcutChord : IEquatable<ShortcutChord>
{
    /// <summary>Target virtual key code.</summary>
    public readonly KeyCode Key;

    /// <summary>Explicit required modifier keys (excluding <see cref="UsePrimaryModifier"/>).</summary>
    public readonly KeyModifiers Modifiers;

    /// <summary>When <c>true</c>, requires the platform primary modifier (<c>Meta</c> on macOS/iOS, <c>Control</c> elsewhere).</summary>
    public readonly bool UsePrimaryModifier;

    /// <summary>When <c>true</c>, OS key-repeat events also trigger this shortcut (defaults to <c>false</c>).</summary>
    public readonly bool IncludeRepeats;

    /// <summary>When <c>true</c>, fires even while a <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c> holds keyboard focus (defaults to <c>false</c>).</summary>
    public readonly bool AllowInTextInput;

    /// <summary>Creates a <see cref="ShortcutChord"/>.</summary>
    public ShortcutChord(
        KeyCode key,
        KeyModifiers modifiers = KeyModifiers.None,
        bool usePrimaryModifier = false,
        bool includeRepeats = false,
        bool allowInTextInput = false)
    {
        Key = key;
        Modifiers = modifiers;
        UsePrimaryModifier = usePrimaryModifier;
        IncludeRepeats = includeRepeats;
        AllowInTextInput = allowInTextInput;
    }

    /// <summary>Creates a chord bound to a bare key with optional modifiers.</summary>
    public static ShortcutChord Of(
        KeyCode key,
        KeyModifiers modifiers = KeyModifiers.None,
        bool includeRepeats = false,
        bool allowInTextInput = false) =>
        new(key, modifiers, usePrimaryModifier: false, includeRepeats, allowInTextInput);

    /// <summary>Creates a chord bound to the platform primary modifier (<c>Cmd</c> on Apple, <c>Ctrl</c> elsewhere) + <paramref name="key"/>.</summary>
    public static ShortcutChord Primary(
        KeyCode key,
        KeyModifiers extraModifiers = KeyModifiers.None,
        bool includeRepeats = false,
        bool allowInTextInput = false) =>
        new(key, extraModifiers, usePrimaryModifier: true, includeRepeats, allowInTextInput);

    /// <summary>Creates a chord bound to Primary + Shift + <paramref name="key"/> (e.g., Redo <c>Cmd/Ctrl+Shift+Z</c>).</summary>
    public static ShortcutChord PrimaryShift(
        KeyCode key,
        bool includeRepeats = false,
        bool allowInTextInput = false) =>
        new(key, KeyModifiers.Shift, usePrimaryModifier: true, includeRepeats, allowInTextInput);

    /// <summary>Default platform primary modifier for the current OS.</summary>
    public static KeyModifiers DefaultPlatformPrimaryModifier =>
        OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Returns <c>true</c> when this chord matches the incoming key event.</summary>
    public bool Matches(
        KeyCode key,
        KeyModifiers actualModifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier)
    {
        if (key != Key || key == KeyCode.Unknown)
        {
            return false;
        }

        if (isRepeat && !IncludeRepeats)
        {
            return false;
        }

        if (isTextInputFocused && !AllowInTextInput)
        {
            return false;
        }

        KeyModifiers expected = UsePrimaryModifier ? (Modifiers | primaryModifier) : Modifiers;
        return actualModifiers == expected;
    }

    /// <inheritdoc />
    public bool Equals(ShortcutChord other) =>
        Key == other.Key &&
        Modifiers == other.Modifiers &&
        UsePrimaryModifier == other.UsePrimaryModifier &&
        IncludeRepeats == other.IncludeRepeats &&
        AllowInTextInput == other.AllowInTextInput;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShortcutChord other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Modifiers, UsePrimaryModifier, IncludeRepeats, AllowInTextInput);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ShortcutChord left, ShortcutChord right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ShortcutChord left, ShortcutChord right) => !left.Equals(right);
}

/// <summary>Zero-GC handler interface for window- or route-scoped keyboard shortcuts.</summary>
public interface IShortcutHandler
{
    /// <summary>Attempts to handle a key-down chord, returning <c>true</c> when consumed.</summary>
    bool TryHandleShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier);

    /// <summary>Returns <c>true</c> if <paramref name="key"/> + <paramref name="modifiers"/> matches an enabled binding without invoking it (0 B GC).</summary>
    bool HasMatchingShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier) => false;
}

/// <summary>Zero-GC observer notified when live held keyboard modifiers change (e.g., holding <c>Alt</c> to suspend snapping).</summary>
public interface IModifierObserver
{
    /// <summary>Invoked on the UI thread when <paramref name="heldModifiers"/> transitions.</summary>
    void OnHeldModifiersChanged(KeyModifiers heldModifiers);
}

/// <summary>
/// Reusable flat-array <see cref="IShortcutHandler"/> mapping <see cref="ShortcutChord"/>s to
/// actions with 0 B GC during dispatch.
/// </summary>
public sealed class ShortcutMap : IShortcutHandler
{
    private struct Binding
    {
        public ShortcutChord Chord;
        public Action? Action;
        public Func<bool>? ConditionalAction;
    }

    private Binding[] _bindings = new Binding[8];
    private int _count;

    /// <summary>Number of registered bindings.</summary>
    public int Count => _count;

    /// <summary>Binds <paramref name="chord"/> to an unconditional <paramref name="action"/> (replaces existing identical chord).</summary>
    public ShortcutMap Bind(ShortcutChord chord, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        for (int i = 0; i < _count; i++)
        {
            if (_bindings[i].Chord == chord)
            {
                _bindings[i].Action = action;
                _bindings[i].ConditionalAction = null;
                return this;
            }
        }

        EnsureCapacity();
        _bindings[_count++] = new Binding { Chord = chord, Action = action };
        return this;
    }

    /// <summary>Binds <paramref name="chord"/> to a conditional handler returning <c>true</c> if consumed.</summary>
    public ShortcutMap Bind(ShortcutChord chord, Func<bool> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        for (int i = 0; i < _count; i++)
        {
            if (_bindings[i].Chord == chord)
            {
                _bindings[i].Action = null;
                _bindings[i].ConditionalAction = handler;
                return this;
            }
        }

        EnsureCapacity();
        _bindings[_count++] = new Binding { Chord = chord, ConditionalAction = handler };
        return this;
    }

    /// <summary>Removes all bindings.</summary>
    public void Clear()
    {
        Array.Clear(_bindings, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public bool HasMatchingShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_bindings[i].Chord.Matches(key, modifiers, isRepeat, isTextInputFocused, primaryModifier))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public bool TryHandleShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier)
    {
        for (int i = 0; i < _count; i++)
        {
            ref readonly Binding b = ref _bindings[i];
            if (!b.Chord.Matches(key, modifiers, isRepeat, isTextInputFocused, primaryModifier))
            {
                continue;
            }

            if (b.ConditionalAction is not null)
            {
                if (b.ConditionalAction())
                {
                    return true;
                }
            }
            else if (b.Action is not null)
            {
                b.Action();
                return true;
            }
        }

        return false;
    }

    private void EnsureCapacity()
    {
        if (_count == _bindings.Length)
        {
            Array.Resize(ref _bindings, _bindings.Length * 2);
        }
    }
}

/// <summary>
/// Frame-pruned, memoization-aware LIFO registry of <c>&lt;ShortcutScope&gt;</c> handlers honoring
/// route/tab suppression and modal <see cref="StyleFlags.OverlayFocusTrap"/> boundaries.
/// </summary>
public sealed class ShortcutScopeTable
{
    internal struct Entry
    {
        public bool InUse;
        public uint ComponentId;
        public uint StableKey;
        public uint NodeIndex;
        public IShortcutHandler Handler;
        public uint LastVisitedFrame;
        public uint Order;
    }

    private Entry[] _entries = new Entry[8];
    private int _activeCount;
    private uint _orderCounter;

    /// <summary>Number of active shortcut scopes.</summary>
    public int Count => _activeCount;

    /// <summary>Registers or refreshes a <c>&lt;ShortcutScope&gt;</c> for the current render frame.</summary>
    public void Register(
        uint componentId,
        uint stableKey,
        uint nodeIndex,
        IShortcutHandler handler,
        uint currentFrame)
    {
        if (componentId == 0 || stableKey == 0 || handler is null)
        {
            return;
        }

        uint nextOrder = ++_orderCounter;
        int freeIdx = -1;
        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse)
            {
                if (e.ComponentId == componentId && e.StableKey == stableKey)
                {
                    e.NodeIndex = nodeIndex;
                    e.Handler = handler;
                    e.LastVisitedFrame = currentFrame;
                    e.Order = nextOrder;
                    return;
                }
            }
            else if (freeIdx < 0)
            {
                freeIdx = i;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _entries.Length;
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[freeIdx] = new Entry
        {
            InUse = true,
            ComponentId = componentId,
            StableKey = stableKey,
            NodeIndex = nodeIndex,
            Handler = handler,
            LastVisitedFrame = currentFrame,
            Order = nextOrder,
        };
        _activeCount++;
    }

    /// <summary>Returns <c>true</c> if any active non-suppressed scope matches the chord without invoking it (0 B GC).</summary>
    internal bool HasMatchingShortcut(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier,
        uint activeFocusTrapOverlayNode)
    {
        if (_activeCount == 0)
        {
            return false;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref readonly Entry entry = ref _entries[i];
            if (!entry.InUse || host.IsComponentInteractionSuppressed(new ComponentId(entry.ComponentId)))
            {
                continue;
            }

            if (activeFocusTrapOverlayNode != ElementNode.NoneIndex &&
                !IsNodeInsideSubtree(arena, activeFocusTrapOverlayNode, entry.NodeIndex))
            {
                continue;
            }

            if (entry.Handler.HasMatchingShortcut(key, modifiers, isRepeat, isTextInputFocused, primaryModifier))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Dispatches a key-down chord across active non-suppressed scopes in LIFO order (0 B GC).</summary>
    internal bool TryDispatch(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier,
        uint activeFocusTrapOverlayNode)
    {
        if (_activeCount == 0)
        {
            return false;
        }

        // Dispatch in descending `(NodeIndex, Order)` (LIFO by pre-order tree depth, immune to parent/child
        // memoization order inversion) with zero allocations.
        uint ceilingNode = uint.MaxValue;
        uint ceilingOrder = uint.MaxValue;
        for (int iter = 0; iter < _activeCount; iter++)
        {
            int bestIdx = -1;
            uint bestNode = 0;
            uint bestOrder = 0;
            for (int i = 0; i < _entries.Length; i++)
            {
                ref readonly Entry e = ref _entries[i];
                if (!e.InUse)
                {
                    continue;
                }

                uint rankNode = e.NodeIndex == ElementNode.NoneIndex ? 0u : (e.NodeIndex + 1u);
                bool belowCeiling = rankNode < ceilingNode || (rankNode == ceilingNode && e.Order < ceilingOrder);
                if (!belowCeiling)
                {
                    continue;
                }

                if (bestIdx < 0 || rankNode > bestNode || (rankNode == bestNode && e.Order > bestOrder))
                {
                    bestNode = rankNode;
                    bestOrder = e.Order;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0)
            {
                break;
            }

            ceilingNode = bestNode;
            ceilingOrder = bestOrder;
            Entry entry = _entries[bestIdx];
            if (host.IsComponentInteractionSuppressed(new ComponentId(entry.ComponentId)))
            {
                continue;
            }

            if (activeFocusTrapOverlayNode != ElementNode.NoneIndex &&
                !IsNodeInsideSubtree(arena, activeFocusTrapOverlayNode, entry.NodeIndex))
            {
                continue;
            }

            if (entry.Handler.TryHandleShortcut(key, modifiers, isRepeat, isTextInputFocused, primaryModifier))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Rebases node indices and refreshes frame stamps for a clean memoized component.</summary>
    public void RebaseForComponent(uint componentId, long nodeDelta, uint currentFrame)
    {
        if (_activeCount == 0 || componentId == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (!e.InUse || e.ComponentId != componentId)
            {
                continue;
            }

            if (e.NodeIndex != ElementNode.NoneIndex)
            {
                long rebased = (long)e.NodeIndex + nodeDelta;
                e.NodeIndex = rebased >= 0 ? (uint)rebased : ElementNode.NoneIndex;
            }

            e.LastVisitedFrame = currentFrame;
        }
    }

    /// <summary>Prunes scopes not visited during <paramref name="currentFrame"/>.</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        if (_activeCount == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse && e.LastVisitedFrame != currentFrame)
            {
                e = default;
                _activeCount--;
            }
        }
    }

    /// <summary>Releases all scopes owned by an unmounted component.</summary>
    public void ReleaseForComponent(uint componentId)
    {
        if (_activeCount == 0 || componentId == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse && e.ComponentId == componentId)
            {
                e = default;
                _activeCount--;
            }
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_activeCount == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _entries.Length; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.InUse &&
                e.LastVisitedFrame == currentFrame &&
                e.NodeIndex != ElementNode.NoneIndex &&
                e.NodeIndex >= minNodeIndex)
            {
                e = default;
                _activeCount--;
            }
        }
    }

    /// <summary>Clears all scopes.</summary>
    public void Clear()
    {
        Array.Clear(_entries);
        _activeCount = 0;
        _orderCounter = 0;
    }

    private static bool IsNodeInsideSubtree(FrameArena arena, uint rootIdx, uint targetIdx)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        if (rootIdx >= (uint)nodes.Length || targetIdx >= (uint)nodes.Length)
        {
            return false;
        }

        if (rootIdx == targetIdx)
        {
            return true;
        }

        Span<uint> stack = stackalloc uint[FrameBuilder.MaxDepth + 2];
        int sp = 0;
        stack[sp++] = rootIdx;
        while (sp > 0)
        {
            uint cur = stack[--sp];
            uint child = nodes[(int)cur].FirstChildIndex;
            while (child != ElementNode.NoneIndex && child < (uint)nodes.Length)
            {
                if (child == targetIdx)
                {
                    return true;
                }

                if (nodes[(int)child].FirstChildIndex != ElementNode.NoneIndex && sp < stack.Length)
                {
                    stack[sp++] = child;
                }

                child = nodes[(int)child].NextSiblingIndex;
            }
        }

        return false;
    }
}

internal sealed class ModifierObserverStack
{
    private struct Entry
    {
        public ComponentId OwnerId;
        public IModifierObserver Observer;
    }

    private Entry[] _entries = new Entry[8];
    private int _count;

    public bool HasObservers => _count > 0;

    public void Register(ComponentId ownerId, IModifierObserver observer)
    {
        if (!ownerId.IsValid || observer is null)
        {
            return;
        }

        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Observer, observer))
            {
                return;
            }
        }

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = new Entry { OwnerId = ownerId, Observer = observer };
    }

    public void Unregister(ComponentId ownerId, IModifierObserver observer)
    {
        if (observer is null || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Observer, observer))
            {
                RemoveAt(i);
                return;
            }
        }
    }

    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (!ownerId.IsValid || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                RemoveAt(i);
            }
        }
    }

    public void Notify(KeyModifiers heldModifiers)
    {
        for (int i = 0; i < _count; i++)
        {
            _entries[i].Observer.OnHeldModifiersChanged(heldModifiers);
        }
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    private void RemoveAt(int index)
    {
        for (int i = index; i < _count - 1; i++)
        {
            _entries[i] = _entries[i + 1];
        }

        _entries[--_count] = default;
    }
}
