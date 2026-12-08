using Ravia.Bridge;

namespace Ravia;

public sealed unsafe partial class FrameArena
{
    /// <summary>Maximum number of <see cref="NodeEffectExt"/> entries per half-arena (<c>512 × 32 B = 16,384 B</c>).</summary>
    public const int MaxNodeEffects = 512;

    /// <summary>Maximum number of <see cref="ExtraShadow"/> entries per half-arena (<c>512 × 24 B = 12,288 B</c>).</summary>
    public const int MaxExtraShadows = 512;

    /// <summary>Byte offset of 1-based <c>ushort[MaxNodes]</c> <see cref="NodeEffectExt"/> indices (<c>1,658,368</c>, 64 B aligned).</summary>
    public const int NodeEffectIndicesSectionOffset = CanvasPointsSectionOffset + CanvasPointsSectionBytes;

    /// <summary>Reserved byte span of <see cref="NodeEffectExt"/> lookup indices (<c>4096 × 2 B = 8,192 B</c>, 64 B aligned).</summary>
    public const int NodeEffectIndicesSectionBytes = MaxNodes * sizeof(ushort);

    /// <summary>Byte offset of <see cref="NodeEffectExt"/> side-table storage (<c>1,666,560</c>, 64 B aligned).</summary>
    public const int NodeEffectsSectionOffset = NodeEffectIndicesSectionOffset + NodeEffectIndicesSectionBytes;

    /// <summary>Reserved byte span of <see cref="NodeEffectExt"/> storage (<c>512 × 32 B = 16,384 B</c>, 64 B aligned).</summary>
    public const int NodeEffectsSectionBytes = MaxNodeEffects * 32;

    /// <summary>Byte offset of <see cref="ExtraShadow"/> side-table storage (<c>1,682,944</c>, 64 B aligned).</summary>
    public const int ExtraShadowsSectionOffset = NodeEffectsSectionOffset + NodeEffectsSectionBytes;

    /// <summary>Reserved byte span of <see cref="ExtraShadow"/> storage (<c>512 × 24 B = 12,288 B</c>, 64 B aligned).</summary>
    public const int ExtraShadowsSectionBytes = MaxExtraShadows * 24;

    private uint _nodeEffectCount;
    private uint _extraShadowCount;
    private uint _previousNodeEffectCount;
    private uint _previousExtraShadowCount;
    private ulong[] _activeEffectHasRingBits = new ulong[MaxNodeEffects / 64];
    private ulong[] _previousEffectHasRingBits = new ulong[MaxNodeEffects / 64];
    private AccessibilityPreferences _accessibilityPreferences = AccessibilityPreferences.Default;
    private DisplayFeatureRect _displayFeature;
    private bool _hasDisplayFeature;

    /// <summary>Number of populated <see cref="NodeEffectExt"/> entries in the active frame.</summary>
    public uint NodeEffectCount => _nodeEffectCount;

    /// <summary>Number of populated <see cref="ExtraShadow"/> entries in the active frame.</summary>
    public uint ExtraShadowCount => _extraShadowCount;

    /// <summary>Number of <see cref="NodeEffectExt"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousNodeEffectCount => _previousNodeEffectCount;

    /// <summary>Number of <see cref="ExtraShadow"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousExtraShadowCount => _previousExtraShadowCount;

    /// <summary>Active OS accessibility and system appearance preferences for this frame.</summary>
    public ref readonly AccessibilityPreferences AccessibilityPreferences => ref _accessibilityPreferences;

    /// <summary>Updates <see cref="AccessibilityPreferences"/> and syncs <see cref="OsTextScale"/> (0 B GC).</summary>
    public void SetAccessibilityPreferences(in AccessibilityPreferences preferences)
    {
        _accessibilityPreferences = preferences;
        _osTextScale = preferences.OsTextScale;
    }

    /// <summary>True when a primary separating foldable display feature (<c>Fold</c>/<c>Hinge</c>) is active.</summary>
    public bool HasDisplayFeature => _hasDisplayFeature;

    /// <summary>Active primary separating foldable display feature rect (meaningful when <see cref="HasDisplayFeature"/> is true).</summary>
    public DisplayFeatureRect DisplayFeature => _displayFeature;

    /// <summary>
    /// Updates the active primary foldable display feature retained across <c>BeginFrame</c> and
    /// pre-present settle passes (0 B GC).
    /// </summary>
    public void SetDisplayFeature(bool hasDisplayFeature, DisplayFeatureRect displayFeature)
    {
        _hasDisplayFeature = hasDisplayFeature && displayFeature.IsValid;
        _displayFeature = _hasDisplayFeature ? displayFeature : default;
        if (_generation != 0)
        {
            _viewportInfo = ViewportInfo.Create(
                _logicalWidth,
                _logicalHeight,
                _dpiScale,
                in _safeArea,
                _inputModality,
                _hasDisplayFeature,
                _displayFeature);
        }
    }

    /// <summary>Read-only span over active <see cref="NodeEffectExt"/> entries.</summary>
    public ReadOnlySpan<NodeEffectExt> ActiveNodeEffects
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<NodeEffectExt>(GetActiveNodeEffectsPointer(), (int)_nodeEffectCount);
        }
    }

    /// <summary>Read-only span over active <see cref="ExtraShadow"/> entries.</summary>
    public ReadOnlySpan<ExtraShadow> ActiveExtraShadows
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<ExtraShadow>(GetActiveExtraShadowsPointer(), (int)_extraShadowCount);
        }
    }

    internal void SwapAndResetEffectRingBits()
    {
        (_previousEffectHasRingBits, _activeEffectHasRingBits) = (_activeEffectHasRingBits, _previousEffectHasRingBits);
        Array.Clear(_activeEffectHasRingBits);
    }

    internal bool GetActiveEffectHasRing(ushort oneBasedSlot)
    {
        int idx = oneBasedSlot - 1;
        return (uint)idx < MaxNodeEffects && (_activeEffectHasRingBits[idx >> 6] & (1UL << (idx & 63))) != 0UL;
    }

    internal bool GetPreviousEffectHasRing(ushort oneBasedSlot)
    {
        int idx = oneBasedSlot - 1;
        return (uint)idx < MaxNodeEffects && (_previousEffectHasRingBits[idx >> 6] & (1UL << (idx & 63))) != 0UL;
    }

    internal void SetActiveEffectHasRing(ushort oneBasedSlot, bool hasRing)
    {
        int idx = oneBasedSlot - 1;
        if ((uint)idx >= MaxNodeEffects)
        {
            return;
        }

        ulong bit = 1UL << (idx & 63);
        if (hasRing)
        {
            _activeEffectHasRingBits[idx >> 6] |= bit;
        }
        else
        {
            _activeEffectHasRingBits[idx >> 6] &= ~bit;
        }
    }

    /// <summary>Reads the optional <see cref="NodeEffectExt"/> attached to <paramref name="nodeIndex"/> (<c>O(1)</c>, 0 B GC).</summary>
    public bool TryGetNodeEffect(uint nodeIndex, out NodeEffectExt effect)
    {
        ThrowIfDisposed();
        if (nodeIndex >= _nodeCount)
        {
            effect = NodeEffectExt.Default;
            return false;
        }

        ushort oneBased = GetActiveNodeEffectIndicesPointer()[nodeIndex];
        if (oneBased == 0 || oneBased > _nodeEffectCount)
        {
            effect = NodeEffectExt.Default;
            return false;
        }

        effect = GetActiveNodeEffectsPointer()[oneBased - 1];
        return true;
    }

    /// <summary>
    /// Sets the GPU-only <see cref="NodeEffectFlags.HeroOverlay"/> bit on <paramref name="nodeIndex"/>
    /// post-layout without modifying <see cref="StyleFlags.OverlayPortal"/> (0 B GC, 0 relayouts),
    /// returning prior state for deterministic <see cref="RestoreHeroOverlayFlag"/> rollback.
    /// </summary>
    internal bool TrySetHeroOverlayFlag(
        uint nodeIndex,
        out ushort prevEffectIndex,
        out NodeEffectFlags prevFlags,
        out bool allocatedNewSlot)
    {
        ThrowIfDisposed();
        prevEffectIndex = 0;
        prevFlags = NodeEffectFlags.None;
        allocatedNewSlot = false;
        if (nodeIndex >= _nodeCount)
        {
            return false;
        }

        ushort* indices = GetActiveNodeEffectIndicesPointer();
        NodeEffectExt* effects = GetActiveNodeEffectsPointer();
        ushort existing = indices[nodeIndex];
        prevEffectIndex = existing;
        if (existing != 0 && existing <= _nodeEffectCount)
        {
            prevFlags = effects[existing - 1].Flags;
            effects[existing - 1].Flags = prevFlags | NodeEffectFlags.HeroOverlay;
            return true;
        }

        if (_nodeEffectCount >= MaxNodeEffects)
        {
            return false;
        }

        NodeEffectExt created = NodeEffectExt.Default;
        created.Flags = NodeEffectFlags.HeroOverlay;
        effects[_nodeEffectCount] = created;
        _nodeEffectCount++;
        indices[nodeIndex] = (ushort)_nodeEffectCount;
        allocatedNewSlot = true;
        return true;
    }

    /// <summary>Restores the pre-flight Hero GPU-only overlay state on <paramref name="nodeIndex"/> (0 B GC).</summary>
    internal void RestoreHeroOverlayFlag(
        uint nodeIndex,
        ushort prevEffectIndex,
        NodeEffectFlags prevFlags,
        bool allocatedNewSlot)
    {
        if (_disposed || nodeIndex >= _nodeCount)
        {
            return;
        }

        ushort* indices = GetActiveNodeEffectIndicesPointer();
        NodeEffectExt* effects = GetActiveNodeEffectsPointer();
        ushort current = indices[nodeIndex];
        if (allocatedNewSlot)
        {
            indices[nodeIndex] = 0;
            if (current != 0 && current == _nodeEffectCount)
            {
                _nodeEffectCount--;
            }
            else if (current != 0 && current <= _nodeEffectCount)
            {
                effects[current - 1] = NodeEffectExt.Default;
            }
        }
        else if (prevEffectIndex != 0 && prevEffectIndex <= _nodeEffectCount)
        {
            effects[prevEffectIndex - 1].Flags = prevFlags;
            indices[nodeIndex] = prevEffectIndex;
        }
    }

    internal ushort* GetActiveNodeEffectIndicesPointer() => (ushort*)(GetActiveHalfBase() + NodeEffectIndicesSectionOffset);
    internal ushort* GetPreviousNodeEffectIndicesPointer() => (ushort*)(GetPreviousHalfBase() + NodeEffectIndicesSectionOffset);
    internal NodeEffectExt* GetActiveNodeEffectsPointer() => (NodeEffectExt*)(GetActiveHalfBase() + NodeEffectsSectionOffset);
    internal NodeEffectExt* GetPreviousNodeEffectsPointer() => (NodeEffectExt*)(GetPreviousHalfBase() + NodeEffectsSectionOffset);
    internal ExtraShadow* GetActiveExtraShadowsPointer() => (ExtraShadow*)(GetActiveHalfBase() + ExtraShadowsSectionOffset);
    internal ExtraShadow* GetPreviousExtraShadowsPointer() => (ExtraShadow*)(GetPreviousHalfBase() + ExtraShadowsSectionOffset);

    internal void SyncM6cCounts(uint nodeEffectCount, uint extraShadowCount)
    {
        _nodeEffectCount = nodeEffectCount;
        _extraShadowCount = extraShadowCount;
    }
}
