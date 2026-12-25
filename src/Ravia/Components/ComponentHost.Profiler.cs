namespace Ravia;

/// <summary>
/// Categorizes why a mounted child component missed ping-pong subtree memoization and executed
/// its full <see cref="RaviaComponent.Render"/> method during a frame.
/// </summary>
public enum MemoizationMissReason : byte
{
    /// <summary>No memoization miss recorded.</summary>
    None = 0,

    /// <summary>Component rendered for the first time after mounting.</summary>
    FirstRender = 1,

    /// <summary>Component state was explicitly invalidated via <c>StateHasChanged</c> or <c>MarkComponentDirty</c>.</summary>
    DirtyState = 2,

    /// <summary>Parent passed modified parameter values (<c>paramsChanged == true</c>).</summary>
    PropsChanged = 3,

    /// <summary>Active theme palette or high-contrast/color-scheme appearance changed.</summary>
    ThemeEpoch = 4,

    /// <summary>Localization culture or reading/layout text direction (<c>LTR</c>/<c>RTL</c>) changed.</summary>
    LocaleEpoch = 5,

    /// <summary>Viewport dimensions, responsive breakpoint, or safe-area insets changed.</summary>
    ViewportEpoch = 6,

    /// <summary>Parent explicitly forced a re-render (<c>forceRender == true</c>).</summary>
    ParentForced = 7,

    /// <summary>A mounted descendant component was dirty, preventing parent subtree copy.</summary>
    DirtyDescendant = 8,

    /// <summary>An ancestor <c>[CascadingParameter]</c> value consumed by this subtree changed.</summary>
    CascadingChanged = 9,

    /// <summary>Previous ping-pong half-arena slice was unavailable or evicted (e.g., frame skipped or arena truncated).</summary>
    ArenaEvicted = 10,

    /// <summary>Active design-system provider or style rebuild epoch invalidated this style-dependent subtree.</summary>
    StyleVersion = 11,

    /// <summary>Visual placement <see cref="StyleScopeChain"/> surrounding this subtree changed.</summary>
    StyleScope = 12,
}

/// <summary>
/// Zero-GC value-type telemetry entry recorded in <see cref="ComponentHost"/>'s bounded ring buffer
/// whenever a child component misses ping-pong memoization while diagnostics profiling is attached.
/// </summary>
public readonly struct MemoizationMissRecord
{
    /// <summary>Monotonic 1-based sequence number across the lifetime of the host.</summary>
    public readonly long Sequence;

    /// <summary>Host frame counter (<see cref="ComponentHost.CurrentFrame"/>) on which the miss occurred.</summary>
    public readonly uint FrameNumber;

    /// <summary>Identifier of the child component that missed memoization.</summary>
    public readonly ComponentId ComponentId;

    /// <summary>Identifier of the immediate parent component, or <see cref="ComponentId.None"/>.</summary>
    public readonly ComponentId ParentComponentId;

    /// <summary>Runtime CLR <see cref="Type"/> of the child component (formatted lazily only when queried via RPC).</summary>
    public readonly Type? ComponentType;

    /// <summary>Root cause explaining why the child re-rendered instead of copying its previous arena slice.</summary>
    public readonly MemoizationMissReason Reason;

    /// <summary>Number of arena <see cref="ElementNode"/> entries emitted by the child render.</summary>
    public readonly uint NodeCount;

    /// <summary>Creates a <see cref="MemoizationMissRecord"/>.</summary>
    public MemoizationMissRecord(
        long sequence,
        uint frameNumber,
        ComponentId componentId,
        ComponentId parentComponentId,
        Type? componentType,
        MemoizationMissReason reason,
        uint nodeCount)
    {
        Sequence = sequence;
        FrameNumber = frameNumber;
        ComponentId = componentId;
        ParentComponentId = parentComponentId;
        ComponentType = componentType;
        Reason = reason;
        NodeCount = nodeCount;
    }
}

public sealed partial class ComponentHost
{
    /// <summary>Fixed capacity of the bounded zero-GC memoization-miss ring buffer.</summary>
    public const int MemoizationMissRingCapacity = 256;

    private uint _themeEpoch = 1u;
    private bool _isMemoProfilingEnabled;
    private MemoizationMissRecord[]? _memoMissRing;
    private int _memoMissWriteIndex;
    private int _memoMissCount;
    private long _memoMissNextSequence;
    private int _frameMemoHitCount;
    private int _frameMemoMissCount;
    private long _totalMemoMissCount;

    /// <summary>Monotonic theme-change epoch incremented on palette or appearance transitions.</summary>
    public uint ThemeEpoch => _themeEpoch;

    /// <summary>Number of child subtrees served from ping-pong memoization on the most recent root render.</summary>
    public int LastFrameMemoHitCount => _frameMemoHitCount;

    /// <summary>Number of child subtrees that missed ping-pong memoization on the most recent root render (excluding synthetic attach sweeps).</summary>
    public int LastFrameMemoMissCount => _frameMemoMissCount;

    /// <summary>Cumulative number of profiled memoization misses since host start or last <see cref="ResetMemoProfilingCounters"/>.</summary>
    public long TotalMemoMissCount => _totalMemoMissCount;

    /// <summary>
    /// Increments the monotonic theme epoch so subsequent re-renders triggered by theme swaps or
    /// high-contrast appearance changes attribute memoization misses to <see cref="MemoizationMissReason.ThemeEpoch"/> (0 B GC).
    /// </summary>
    public void NotifyThemeChanged()
    {
        unchecked
        {
            _themeEpoch++;
            if (_themeEpoch == 0u)
            {
                _themeEpoch = 1u;
            }
        }
    }

    /// <summary>
    /// Copies buffered <see cref="MemoizationMissRecord"/> entries with <see cref="MemoizationMissRecord.Sequence"/>
    /// strictly greater than <paramref name="sinceSequence"/> in chronological order into <paramref name="destination"/> (0 B GC).
    /// </summary>
    public int CopyMemoMissRecords(
        Span<MemoizationMissRecord> destination,
        long sinceSequence,
        out long latestSequence)
    {
        latestSequence = _memoMissNextSequence;
        if (destination.IsEmpty || _memoMissRing is null || _memoMissCount == 0)
        {
            return 0;
        }

        int cap = _memoMissRing.Length;
        int oldestIndex = (_memoMissWriteIndex - _memoMissCount + cap) % cap;
        int matchingCount = 0;

        for (int i = 0; i < _memoMissCount; i++)
        {
            int idx = (oldestIndex + i) % cap;
            if (_memoMissRing[idx].Sequence > sinceSequence)
            {
                matchingCount++;
            }
        }

        if (matchingCount == 0)
        {
            return 0;
        }

        int skip = matchingCount > destination.Length ? matchingCount - destination.Length : 0;
        int copied = 0;
        for (int i = 0; i < _memoMissCount && copied < destination.Length; i++)
        {
            int idx = (oldestIndex + i) % cap;
            ref readonly MemoizationMissRecord rec = ref _memoMissRing[idx];
            if (rec.Sequence <= sinceSequence)
            {
                continue;
            }

            if (skip > 0)
            {
                skip--;
                continue;
            }

            destination[copied++] = rec;
        }

        return copied;
    }

    /// <summary>Clears buffered memoization-miss records and resets per-frame/total miss counters (0 B GC).</summary>
    public void ResetMemoProfilingCounters()
    {
        if (_memoMissRing is not null)
        {
            Array.Clear(_memoMissRing, 0, _memoMissRing.Length);
        }

        _memoMissWriteIndex = 0;
        _memoMissCount = 0;
        _frameMemoHitCount = 0;
        _frameMemoMissCount = 0;
        _totalMemoMissCount = 0;
    }

    private void EnableMemoProfiling(bool enabled)
    {
        _isMemoProfilingEnabled = enabled;
        if (enabled && _memoMissRing is null)
        {
            _memoMissRing = new MemoizationMissRecord[MemoizationMissRingCapacity];
        }
    }

    private void RecordMemoMissZeroGc(
        ComponentId childId,
        ComponentId parentId,
        Type? componentType,
        MemoizationMissReason reason,
        uint nodeCount)
    {
        _frameMemoMissCount++;
        _totalMemoMissCount++;
        if (_memoMissRing is null)
        {
            return;
        }

        long seq = ++_memoMissNextSequence;
        _memoMissRing[_memoMissWriteIndex] = new MemoizationMissRecord(
            seq,
            _currentFrame,
            childId,
            parentId,
            componentType,
            reason,
            nodeCount);
        _memoMissWriteIndex = (_memoMissWriteIndex + 1) % _memoMissRing.Length;
        if (_memoMissCount < _memoMissRing.Length)
        {
            _memoMissCount++;
        }
    }

    private MemoizationMissReason ClassifyMemoizationMiss(
        in ComponentEntry entry,
        scoped ref FrameBuilder builder,
        bool paramsChanged,
        bool forceRender)
    {
        if (!entry.IsInitialized)
        {
            return MemoizationMissReason.FirstRender;
        }

        if (forceRender)
        {
            return MemoizationMissReason.ParentForced;
        }

        if (entry.IsDirty)
        {
            if (entry.IsStyleDirty)
            {
                return MemoizationMissReason.StyleVersion;
            }

            return entry.CachedThemeEpoch != _themeEpoch
                ? MemoizationMissReason.ThemeEpoch
                : MemoizationMissReason.DirtyState;
        }

        if (paramsChanged)
        {
            return MemoizationMissReason.PropsChanged;
        }

        if (entry.HasDirtyDescendant)
        {
            return MemoizationMissReason.DirtyDescendant;
        }

        if (entry.CachedArenaGeneration == 0)
        {
            return MemoizationMissReason.ArenaEvicted;
        }

        if (IsEntryStyleSensitive(in entry) &&
            entry.CachedStyleRebuildEpoch != _styleRebuildEpoch)
        {
            return MemoizationMissReason.StyleVersion;
        }

        if (IsEntryScopeSensitive(in entry) &&
            !builder._state.MatchesActiveStyleScopeChain(in entry.CachedStyleScopeChain))
        {
            return MemoizationMissReason.StyleScope;
        }

        if (((entry.ReadsLocalization || entry.DescendantReadsLocalization) && entry.CachedCultureEpoch != _cultureEpoch) ||
            entry.CachedScopedDirection != builder.ScopedDirection ||
            ((entry.ReadsDirection || entry.DescendantReadsDirection) && entry.CachedEffectiveRtl != builder.IsRtlRaw))
        {
            return MemoizationMissReason.LocaleEpoch;
        }

        if (builder.Arena is not null &&
            (entry.CachedSafeAreaEpoch != builder.Arena.SafeAreaEpoch ||
             ((entry.ReadsViewportSize || entry.DescendantReadsViewportSize) && entry.CachedViewportEpoch != builder.Arena.ViewportEpoch) ||
             ((entry.ReadsBreakpoint || entry.DescendantReadsBreakpoint) && entry.CachedBreakpointEpoch != builder.Arena.BreakpointEpoch)))
        {
            return MemoizationMissReason.ViewportEpoch;
        }

        ulong cascadingMask = entry.CascadingMask | entry.DescendantCascadingMask;
        if (cascadingMask != 0UL &&
            entry.CachedCascadingFingerprint != _cascadingContext.ComputeFingerprint(cascadingMask))
        {
            return entry.CachedThemeEpoch != _themeEpoch
                ? MemoizationMissReason.ThemeEpoch
                : MemoizationMissReason.CascadingChanged;
        }

        return MemoizationMissReason.ArenaEvicted;
    }
}
