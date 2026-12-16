using System.Text;

namespace Ravia;

/// <summary>
/// Read-only snapshot of explicit per-node accessibility and testing metadata queried on demand
/// by assistive tech or <c>Ravia.Testing</c> without requiring <c>InternalsVisibleTo</c>.
/// </summary>
/// <param name="TestId">Explicit <c>TestId</c> string assigned to the node, or <c>null</c>.</param>
/// <param name="Label">Explicit <c>AriaLabel</c> or <c>&lt;Image Alt&gt;</c> text, or <c>null</c>.</param>
/// <param name="Placeholder">Decoded <c>&lt;TextInput&gt;</c> / <c>&lt;TextArea&gt;</c> placeholder text, or <c>null</c>.</param>
/// <param name="HasRoleOverride"><c>true</c> when an explicit semantic <see cref="AccessibilityRole"/> override was recorded.</param>
/// <param name="RoleOverride">Explicit semantic <see cref="AccessibilityRole"/> override when <paramref name="HasRoleOverride"/> is <c>true</c>.</param>
/// <param name="Value">Decoded explicit semantic value text (e.g., <c>"On"</c>, <c>"72%"</c>), or <c>null</c>.</param>
public readonly record struct NodeMetadataSnapshot(
    string? TestId,
    string? Label,
    string? Placeholder,
    bool HasRoleOverride,
    AccessibilityRole RoleOverride,
    string? Value);

/// <summary>
/// Flat, zero-GC per-node accessibility and testing metadata table owned by <see cref="ComponentHost"/>.
/// Stores explicit <c>TestId</c>, <c>AriaLabel</c>, <c>&lt;Image Alt&gt;</c>, and <c>&lt;TextInput Placeholder&gt;</c>
/// UTF-8 byte buffers without managed heap allocations on steady-state frames when assistive tech is inactive.
/// </summary>
public sealed partial class AccessibilityMetadataTable
{
    private const int InitialCapacity = 32;

    internal struct MetadataSlot
    {
        public bool Active;
        public bool IsExplicitKey;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public string? TestId;
        public string? Label;
        public byte[]? PlaceholderUtf8;
        public int PlaceholderUtf8Length;
        public bool HasRoleOverride;
        public AccessibilityRole RoleOverride;
        public byte[]? ValueUtf8;
        public int ValueUtf8Length;
        public uint VisitedFrame;
    }

    private MetadataSlot[] _slots = Array.Empty<MetadataSlot>();
    private int _count;

    /// <summary>Number of active metadata entries tracked in the current frame.</summary>
    public int Count => _count;

    /// <summary>
    /// Records or clears an explicit accessibility label (<c>AriaLabel</c> or <c>&lt;Image Alt&gt;</c>)
    /// for <paramref name="nodeIndex"/> with 0 B steady-state GC allocation.
    /// </summary>
    internal void SetLabel(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        string? label,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        if (string.IsNullOrEmpty(label))
        {
            if (_count == 0)
            {
                return;
            }

            int existing = FindExisting(ownerId, isExplicitKey, effectiveKey);
            if (existing >= 0)
            {
                _slots[existing].Label = null;
            }

            return;
        }

        int idx = FindOrAllocate(ownerId, isExplicitKey, effectiveKey);
        ref MetadataSlot slot = ref _slots[idx];
        slot.NodeIndex = nodeIndex;
        if (!ReferenceEquals(slot.Label, label))
        {
            slot.Label = label;
        }

        slot.VisitedFrame = currentFrame;
    }

    /// <summary>
    /// Records or clears an explicit <c>TestId</c> lookup key for <paramref name="nodeIndex"/>
    /// with 0 B steady-state GC allocation.
    /// </summary>
    internal void SetTestId(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        string? testId,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        if (string.IsNullOrEmpty(testId))
        {
            if (_count == 0)
            {
                return;
            }

            int existing = FindExisting(ownerId, isExplicitKey, effectiveKey);
            if (existing >= 0)
            {
                _slots[existing].TestId = null;
            }

            return;
        }

        int idx = FindOrAllocate(ownerId, isExplicitKey, effectiveKey);
        ref MetadataSlot slot = ref _slots[idx];
        slot.NodeIndex = nodeIndex;
        if (!ReferenceEquals(slot.TestId, testId) && !string.Equals(slot.TestId, testId, StringComparison.Ordinal))
        {
            slot.TestId = testId;
        }

        slot.VisitedFrame = currentFrame;
    }

    /// <summary>
    /// Records or clears a UTF-8 placeholder slice for a <c>&lt;TextInput&gt;</c> node into a reusable per-slot
    /// byte buffer (0 B GC on steady-state frames; decoded to <see cref="string"/> strictly on demand
    /// when an <see cref="AccessibilityTree"/> is materialized).
    /// </summary>
    internal void SetPlaceholderUtf8(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        ReadOnlySpan<byte> placeholderUtf8,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        if (placeholderUtf8.IsEmpty)
        {
            if (_count == 0)
            {
                return;
            }

            int existing = FindExisting(ownerId, isExplicitKey, effectiveKey);
            if (existing >= 0)
            {
                _slots[existing].PlaceholderUtf8Length = 0;
            }

            return;
        }

        int idx = FindOrAllocate(ownerId, isExplicitKey, effectiveKey);
        ref MetadataSlot slot = ref _slots[idx];
        slot.NodeIndex = nodeIndex;
        slot.VisitedFrame = currentFrame;

        if (slot.PlaceholderUtf8 is not null &&
            slot.PlaceholderUtf8Length == placeholderUtf8.Length &&
            slot.PlaceholderUtf8.AsSpan(0, slot.PlaceholderUtf8Length).SequenceEqual(placeholderUtf8))
        {
            return;
        }

        if (slot.PlaceholderUtf8 is null || slot.PlaceholderUtf8.Length < placeholderUtf8.Length)
        {
            int nextCap = Math.Max(placeholderUtf8.Length, 64);
            slot.PlaceholderUtf8 = new byte[nextCap];
        }

        placeholderUtf8.CopyTo(slot.PlaceholderUtf8);
        slot.PlaceholderUtf8Length = placeholderUtf8.Length;
    }

    /// <summary>
    /// Records an explicit semantic <see cref="AccessibilityRole"/> override for <paramref name="nodeIndex"/>
    /// with 0 B steady-state GC allocation.
    /// </summary>
    internal void SetRole(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        AccessibilityRole role,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        int idx = FindOrAllocate(ownerId, isExplicitKey, effectiveKey);
        ref MetadataSlot slot = ref _slots[idx];
        slot.NodeIndex = nodeIndex;
        slot.HasRoleOverride = true;
        slot.RoleOverride = role;
        slot.VisitedFrame = currentFrame;
    }

    /// <summary>
    /// Records or clears an explicit UTF-8 accessibility state value (e.g., <c>"On"</c>, <c>"72%"</c>,
    /// <c>"Checked"</c>) into a reusable per-slot byte buffer (0 B steady-state GC).
    /// </summary>
    internal void SetValueUtf8(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        ReadOnlySpan<byte> valueUtf8,
        uint currentFrame)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        ResolveKey(ownerId, stableKey, nodeIndex, out bool isExplicitKey, out uint effectiveKey);
        if (valueUtf8.IsEmpty)
        {
            if (_count == 0)
            {
                return;
            }

            int existing = FindExisting(ownerId, isExplicitKey, effectiveKey);
            if (existing >= 0)
            {
                _slots[existing].ValueUtf8Length = 0;
            }

            return;
        }

        int idx = FindOrAllocate(ownerId, isExplicitKey, effectiveKey);
        ref MetadataSlot slot = ref _slots[idx];
        slot.NodeIndex = nodeIndex;
        slot.VisitedFrame = currentFrame;

        if (slot.ValueUtf8 is not null &&
            slot.ValueUtf8Length == valueUtf8.Length &&
            slot.ValueUtf8.AsSpan(0, slot.ValueUtf8Length).SequenceEqual(valueUtf8))
        {
            return;
        }

        if (slot.ValueUtf8 is null || slot.ValueUtf8.Length < valueUtf8.Length)
        {
            int nextCap = Math.Max(valueUtf8.Length, 64);
            slot.ValueUtf8 = new byte[nextCap];
        }

        valueUtf8.CopyTo(slot.ValueUtf8);
        slot.ValueUtf8Length = valueUtf8.Length;
    }

    /// <summary>
    /// Looks up the explicit <c>TestId</c> recorded for <paramref name="nodeIndex"/> with 0 B GC.
    /// Returns <c>true</c> only when an active, non-null <c>TestId</c> is attached to <paramref name="nodeIndex"/>.
    /// </summary>
    public bool TryGetTestIdForNode(uint nodeIndex, out string? testId)
    {
        if (_count == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            testId = null;
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly MetadataSlot slot = ref _slots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex && slot.TestId is not null)
            {
                testId = slot.TestId;
                return true;
            }
        }

        testId = null;
        return false;
    }

    /// <summary>
    /// Looks up the complete explicit accessibility and testing metadata recorded for <paramref name="nodeIndex"/>.
    /// Lazily decodes UTF-8 placeholder/value buffers strictly on demand (never called on steady-state render frames).
    /// </summary>
    public bool TryGetNodeMetadata(uint nodeIndex, out NodeMetadataSnapshot snapshot)
    {
        if (_count == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            snapshot = default;
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly MetadataSlot slot = ref _slots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex)
            {
                string? testId = slot.TestId;
                string? label = slot.Label;
                string? placeholder = slot.PlaceholderUtf8 is not null && slot.PlaceholderUtf8Length > 0
                    ? Encoding.UTF8.GetString(slot.PlaceholderUtf8, 0, slot.PlaceholderUtf8Length)
                    : null;
                bool hasRoleOverride = slot.HasRoleOverride;
                AccessibilityRole roleOverride = slot.RoleOverride;
                string? value = slot.ValueUtf8 is not null && slot.ValueUtf8Length > 0
                    ? Encoding.UTF8.GetString(slot.ValueUtf8, 0, slot.ValueUtf8Length)
                    : null;
                if (testId is not null || label is not null || placeholder is not null || hasRoleOverride || value is not null)
                {
                    snapshot = new NodeMetadataSnapshot(testId, label, placeholder, hasRoleOverride, roleOverride, value);
                    return true;
                }

                snapshot = default;
                return false;
            }
        }

        snapshot = default;
        return false;
    }

    /// <summary>
    /// Zero-GC raw metadata lookup returning the explicit label, role override, and raw UTF-8 value slice
    /// without allocating managed strings. Used by hot-path frame translators (<c>WebFrameArenaTranslator</c>).
    /// </summary>
    internal bool TryGetRawMetadataForNode(
        uint nodeIndex,
        out string? label,
        out bool hasRoleOverride,
        out AccessibilityRole roleOverride,
        out ReadOnlySpan<byte> valueUtf8)
    {
        if (_count == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            label = null;
            hasRoleOverride = false;
            roleOverride = default;
            valueUtf8 = ReadOnlySpan<byte>.Empty;
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly MetadataSlot slot = ref _slots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex)
            {
                label = slot.Label;
                hasRoleOverride = slot.HasRoleOverride;
                roleOverride = slot.RoleOverride;
                valueUtf8 = slot.ValueUtf8 is not null && slot.ValueUtf8Length > 0
                    ? slot.ValueUtf8.AsSpan(0, slot.ValueUtf8Length)
                    : ReadOnlySpan<byte>.Empty;
                return label is not null || hasRoleOverride || !valueUtf8.IsEmpty;
            }
        }

        label = null;
        hasRoleOverride = false;
        roleOverride = default;
        valueUtf8 = ReadOnlySpan<byte>.Empty;
        return false;
    }

    /// <summary>
    /// Looks up explicit label, placeholder, role override, and lazily decoded state value for <paramref name="nodeIndex"/>.
    /// Called strictly inside on-demand <see cref="AccessibilityTreeBuilder.Build"/>.
    /// </summary>
    internal bool TryGetFullMetadataForNode(
        uint nodeIndex,
        out string? label,
        out string? placeholder,
        out bool hasRoleOverride,
        out AccessibilityRole roleOverride,
        out string? value)
    {
        if (_count == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            label = null;
            placeholder = null;
            hasRoleOverride = false;
            roleOverride = default;
            value = null;
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly MetadataSlot slot = ref _slots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex)
            {
                label = slot.Label;
                placeholder = slot.PlaceholderUtf8 is not null && slot.PlaceholderUtf8Length > 0
                    ? Encoding.UTF8.GetString(slot.PlaceholderUtf8, 0, slot.PlaceholderUtf8Length)
                    : null;
                hasRoleOverride = slot.HasRoleOverride;
                roleOverride = slot.RoleOverride;
                value = slot.ValueUtf8 is not null && slot.ValueUtf8Length > 0
                    ? Encoding.UTF8.GetString(slot.ValueUtf8, 0, slot.ValueUtf8Length)
                    : null;
                return label is not null || placeholder is not null || hasRoleOverride || value is not null;
            }
        }

        label = null;
        placeholder = null;
        hasRoleOverride = false;
        roleOverride = default;
        value = null;
        return false;
    }

    /// <summary>
    /// Looks up explicit label and lazily decoded placeholder for <paramref name="nodeIndex"/>.
    /// Called strictly inside on-demand <see cref="AccessibilityTreeBuilder.Build"/>.
    /// </summary>
    internal bool TryGetMetadataForNode(
        uint nodeIndex,
        out string? label,
        out string? placeholder)
    {
        if (_count == 0 || nodeIndex == ElementNode.NoneIndex)
        {
            label = null;
            placeholder = null;
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly MetadataSlot slot = ref _slots[i];
            if (slot.Active && slot.NodeIndex == nodeIndex)
            {
                label = slot.Label;
                placeholder = slot.PlaceholderUtf8 is not null && slot.PlaceholderUtf8Length > 0
                    ? Encoding.UTF8.GetString(slot.PlaceholderUtf8, 0, slot.PlaceholderUtf8Length)
                    : null;
                return label is not null || placeholder is not null;
            }
        }

        label = null;
        placeholder = null;
        return false;
    }

    /// <summary>Rebases tracked node indices when a clean memoized component subtree is copied into the active half-arena.</summary>
    public void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        RebaseM8c1ForComponent(ownerId, nodeDelta, currentFrame);
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref MetadataSlot slot = ref _slots[i];
            if (!slot.Active || slot.OwnerId != ownerId)
            {
                continue;
            }

            slot.VisitedFrame = currentFrame;
            if (slot.NodeIndex != ElementNode.NoneIndex)
            {
                long next = slot.NodeIndex + nodeDelta;
                slot.NodeIndex = next >= 0 && next < FrameArena.MaxNodes ? (uint)next : ElementNode.NoneIndex;
            }
        }
    }

    /// <summary>Prunes entries not visited during <paramref name="currentFrame"/>.</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        PruneM8c1Unvisited(currentFrame);
        if (_count == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].VisitedFrame != currentFrame)
            {
                _slots[i] = default;
                _count--;
            }
        }
    }

    /// <summary>Releases all entries owned by an unmounted component.</summary>
    public void ReleaseForComponent(ComponentId ownerId)
    {
        ReleaseM8c1ForComponent(ownerId);
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId == ownerId)
            {
                _slots[i] = default;
                _count--;
            }
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        RollbackM8c1NodesFrom(minNodeIndex, currentFrame);
        if (_count == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active &&
                _slots[i].VisitedFrame == currentFrame &&
                _slots[i].NodeIndex != ElementNode.NoneIndex &&
                _slots[i].NodeIndex >= minNodeIndex)
            {
                _slots[i] = default;
                _count--;
            }
        }
    }

    /// <summary>Clears all entries.</summary>
    public void Clear()
    {
        ClearM8c1();
        Array.Clear(_slots);
        _count = 0;
    }

    partial void RebaseM8c1ForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame);
    partial void PruneM8c1Unvisited(uint currentFrame);
    partial void ReleaseM8c1ForComponent(ComponentId ownerId);
    partial void RollbackM8c1NodesFrom(uint minNodeIndex, uint currentFrame);
    partial void ClearM8c1();

    private static void ResolveKey(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        out bool isExplicitKey,
        out uint effectiveKey)
    {
        if (ownerId.IsValid && stableKey != 0)
        {
            isExplicitKey = true;
            effectiveKey = stableKey;
        }
        else
        {
            isExplicitKey = false;
            effectiveKey = unchecked(nodeIndex + 1u);
        }
    }

    private int FindExisting(ComponentId ownerId, bool isExplicitKey, uint stableKey)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active &&
                _slots[i].IsExplicitKey == isExplicitKey &&
                _slots[i].OwnerId == ownerId &&
                _slots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindOrAllocate(ComponentId ownerId, bool isExplicitKey, uint stableKey)
    {
        int freeIdx = -1;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active)
            {
                if (_slots[i].IsExplicitKey == isExplicitKey &&
                    _slots[i].OwnerId == ownerId &&
                    _slots[i].StableKey == stableKey)
                {
                    return i;
                }
            }
            else if (freeIdx < 0)
            {
                freeIdx = i;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _slots.Length;
            int nextCap = _slots.Length == 0 ? InitialCapacity : _slots.Length * 2;
            Array.Resize(ref _slots, nextCap);
        }

        _slots[freeIdx] = new MetadataSlot
        {
            Active = true,
            IsExplicitKey = isExplicitKey,
            OwnerId = ownerId,
            StableKey = stableKey,
            NodeIndex = ElementNode.NoneIndex,
        };
        _count++;
        return freeIdx;
    }
}
