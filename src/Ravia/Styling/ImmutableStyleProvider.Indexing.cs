using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Per-target presence bitmask summarizing which optional selector dimensions exist for a
/// <see cref="StyleTargetId"/> in an <see cref="ImmutableStyleProvider"/> (0 B GC).
/// </summary>
[Flags]
internal enum TargetRuleFeatureFlags : byte
{
    None = 0,
    HasParts = 1 << 0,
    HasScopes = 1 << 1,
    HasVariants = 1 << 2,
    HasScopedVariants = 1 << 3,
}

/// <summary>
/// Compact 12-byte contiguous slice descriptor + condition/breakpoint/feature bitmasks for all rules
/// belonging to one <see cref="StyleTargetId"/> inside <see cref="ImmutableStyleProvider"/>.
/// </summary>
internal readonly struct TargetRuleRange
{
    public readonly int Start;
    public readonly int Length;
    public readonly byte StateMask;
    public readonly byte BreakpointMask;
    public readonly TargetRuleFeatureFlags Features;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TargetRuleRange(int start, int length, byte stateMask, byte breakpointMask, TargetRuleFeatureFlags features)
    {
        Start = start;
        Length = length;
        StateMask = stateMask;
        BreakpointMask = breakpointMask;
        Features = features;
    }

    public bool IsValid => Length > 0;
}

/// <summary>
/// Compact 16-byte contiguous slice descriptor + condition/breakpoint bitmasks + stylesheet declaration
/// order for all entries belonging to one <see cref="StyleClassId"/> inside <see cref="ImmutableStyleProvider"/>.
/// </summary>
internal readonly struct PublicClassRange
{
    public readonly int Start;
    public readonly int Length;
    public readonly int DeclarationOrder;
    public readonly byte StateMask;
    public readonly byte BreakpointMask;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public PublicClassRange(int start, int length, int declarationOrder, byte stateMask, byte breakpointMask)
    {
        Start = start;
        Length = length;
        DeclarationOrder = declarationOrder;
        StateMask = stateMask;
        BreakpointMask = breakpointMask;
    }

    public bool IsValid => Length > 0;
}

public sealed partial class ImmutableStyleProvider
{
    /// <summary>
    /// Looks up the pre-indexed contiguous rule slice and condition/breakpoint/feature bitmasks for
    /// <paramref name="target"/> in a single binary search over unique target IDs (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetTargetRange(StyleTargetId target, out TargetRuleRange range)
    {
        if (!target.IsValid || _targetIds.Length == 0)
        {
            range = default;
            return false;
        }

        int idx = BinarySearchUInt64(_targetIds, target.Value);
        if (idx < 0)
        {
            range = default;
            return false;
        }

        range = _targetRanges[idx];
        return true;
    }

    /// <summary>
    /// Looks up the stylesheet declaration order index for <paramref name="classId"/> (<c>0</c>-based,
    /// matching the order in which public classes were supplied to <see cref="Create"/> and emitted to Web CSS)
    /// so multi-class elements resolve conflicts deterministically across Native, Web, and diagnostics (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetPublicClassDeclarationOrder(StyleClassId classId, out int declarationOrder)
    {
        if (TryGetPublicClassRange(classId, out PublicClassRange range))
        {
            declarationOrder = range.DeclarationOrder;
            return true;
        }

        declarationOrder = int.MaxValue;
        return false;
    }

    /// <summary>
    /// Looks up the pre-indexed contiguous class-rule slice and condition/breakpoint bitmasks for
    /// <paramref name="classId"/> in a single binary search over unique class IDs (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetPublicClassRange(StyleClassId classId, out PublicClassRange range)
    {
        if (!classId.IsValid || _classIds.Length == 0)
        {
            range = default;
            return false;
        }

        int idx = BinarySearchUInt64(_classIds, classId.Value);
        if (idx < 0)
        {
            range = default;
            return false;
        }

        range = _classRanges[idx];
        return true;
    }

    /// <summary>
    /// Applies a matching rule strictly inside <paramref name="range"/> with O(1) condition, breakpoint,
    /// and feature-flag pre-filtering and bounded slice binary search (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryApplyRuleInRange(
        in TargetRuleRange range,
        in StyleRuleLookupKey key,
        ref StyleOverride target,
        ref StyleImpact impact,
        bool isRtl = false)
    {
        uint stateIdx = (uint)key.State;
        uint bpIdx = (uint)key.Breakpoint;
        if (range.Length <= 0 ||
            stateIdx > (uint)StyleConditionBucket.Disabled ||
            bpIdx > (uint)StyleBreakpointBucket.Xl ||
            (range.StateMask & (1 << (int)stateIdx)) == 0 ||
            (range.BreakpointMask & (1 << (int)bpIdx)) == 0)
        {
            return false;
        }

        if (key.Part.IsValid && (range.Features & TargetRuleFeatureFlags.HasParts) == 0)
        {
            return false;
        }

        bool hasScope = key.Scope.IsValid;
        bool hasVariant = key.Variant.IsValid;
        if (hasScope && !hasVariant && (range.Features & TargetRuleFeatureFlags.HasScopes) == 0)
        {
            return false;
        }

        if (hasVariant && !hasScope && (range.Features & TargetRuleFeatureFlags.HasVariants) == 0)
        {
            return false;
        }

        if (hasVariant && hasScope && (range.Features & TargetRuleFeatureFlags.HasScopedVariants) == 0)
        {
            return false;
        }

        int idx = BinarySearchRuleKeyRange(_ruleKeys, range.Start, range.Start + range.Length - 1, in key);
        if (idx < 0)
        {
            return false;
        }

        ref readonly StyleOverride patch = ref GetEffectiveRulePatch(idx, isRtl);
        target = target.HasAny
            ? StyleOverride.Merge(in target, in patch)
            : patch;
        impact |= GetEffectiveRuleImpact(idx, isRtl);
        return true;
    }

    /// <summary>
    /// Applies a matching public class rule strictly inside <paramref name="range"/> with O(1) condition
    /// and breakpoint pre-filtering and bounded slice binary search (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryApplyPublicClassInRange(
        in PublicClassRange range,
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride target,
        ref StyleImpact impact,
        bool isRtl = false)
    {
        uint stateIdx = (uint)state;
        uint bpIdx = (uint)breakpoint;
        if (range.Length <= 0 ||
            stateIdx > (uint)StyleConditionBucket.Disabled ||
            bpIdx > (uint)StyleBreakpointBucket.Xl ||
            (range.StateMask & (1 << (int)stateIdx)) == 0 ||
            (range.BreakpointMask & (1 << (int)bpIdx)) == 0)
        {
            return false;
        }

        var searchKey = new PublicClassKey(classId.Value, (byte)stateIdx, (byte)bpIdx);
        int idx = BinarySearchClassKeyRange(_classKeys, range.Start, range.Start + range.Length - 1, in searchKey);
        if (idx < 0)
        {
            return false;
        }

        ref readonly StyleOverride patch = ref GetEffectiveClassPatch(idx, isRtl);
        target = target.HasAny
            ? StyleOverride.Merge(in target, in patch)
            : patch;
        impact |= GetEffectiveClassImpact(idx, isRtl);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref readonly StyleOverride GetEffectiveRulePatch(int idx, bool isRtl)
    {
        int rtlIdx = isRtl && _ruleRtlIndex is not null ? _ruleRtlIndex[idx] : -1;
        return ref (rtlIdx >= 0 ? ref _rtlRulePatches![rtlIdx] : ref _rulePatches[idx]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private StyleImpact GetEffectiveRuleImpact(int idx, bool isRtl)
    {
        int rtlIdx = isRtl && _ruleRtlIndex is not null ? _ruleRtlIndex[idx] : -1;
        return rtlIdx >= 0 ? _rtlRuleImpacts![rtlIdx] : _ruleImpacts[idx];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref readonly StyleOverride GetEffectiveClassPatch(int idx, bool isRtl)
    {
        int rtlIdx = isRtl && _classRtlIndex is not null ? _classRtlIndex[idx] : -1;
        return ref (rtlIdx >= 0 ? ref _rtlClassPatches![rtlIdx] : ref _classPatches[idx]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private StyleImpact GetEffectiveClassImpact(int idx, bool isRtl)
    {
        int rtlIdx = isRtl && _classRtlIndex is not null ? _classRtlIndex[idx] : -1;
        return rtlIdx >= 0 ? _rtlClassImpacts![rtlIdx] : _classImpacts[idx];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int BinarySearchRuleKeyRange(StyleRuleLookupKey[] keys, int lo, int hi, in StyleRuleLookupKey key)
    {
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int cmp = CompareRuleKey(in keys[mid], in key);
            if (cmp == 0)
            {
                return mid;
            }

            if (cmp < 0)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int BinarySearchClassKeyRange(PublicClassKey[] keys, int lo, int hi, in PublicClassKey key)
    {
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int cmp = CompareClassKey(in keys[mid], in key);
            if (cmp == 0)
            {
                return mid;
            }

            if (cmp < 0)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return -1;
    }

    // Deterministic O(n log n) in-place HeapSort over index arrays so 552 B StyleOverride entries are never swapped during sorting.
    private static void SortRuleKeyIndices(int[] order, StyleRuleLookupKey[] keys)
    {
        int n = order.Length;
        for (int i = (n >> 1) - 1; i >= 0; i--)
        {
            SiftDownRuleKeys(order, keys, i, n);
        }

        for (int end = n - 1; end > 0; end--)
        {
            (order[0], order[end]) = (order[end], order[0]);
            SiftDownRuleKeys(order, keys, 0, end);
        }
    }

    private static void SiftDownRuleKeys(int[] order, StyleRuleLookupKey[] keys, int root, int count)
    {
        while (true)
        {
            int left = (root << 1) + 1;
            if (left >= count)
            {
                break;
            }

            int largest = root;
            if (CompareRuleKey(in keys[order[left]], in keys[order[largest]]) > 0)
            {
                largest = left;
            }

            int right = left + 1;
            if (right < count && CompareRuleKey(in keys[order[right]], in keys[order[largest]]) > 0)
            {
                largest = right;
            }

            if (largest == root)
            {
                break;
            }

            (order[root], order[largest]) = (order[largest], order[root]);
            root = largest;
        }
    }

    private static void SortClassKeyIndices(int[] order, PublicClassKey[] keys)
    {
        int n = order.Length;
        for (int i = (n >> 1) - 1; i >= 0; i--)
        {
            SiftDownClassKeys(order, keys, i, n);
        }

        for (int end = n - 1; end > 0; end--)
        {
            (order[0], order[end]) = (order[end], order[0]);
            SiftDownClassKeys(order, keys, 0, end);
        }
    }

    private static void SiftDownClassKeys(int[] order, PublicClassKey[] keys, int root, int count)
    {
        while (true)
        {
            int left = (root << 1) + 1;
            if (left >= count)
            {
                break;
            }

            int largest = root;
            if (CompareClassKey(in keys[order[left]], in keys[order[largest]]) > 0)
            {
                largest = left;
            }

            int right = left + 1;
            if (right < count && CompareClassKey(in keys[order[right]], in keys[order[largest]]) > 0)
            {
                largest = right;
            }

            if (largest == root)
            {
                break;
            }

            (order[root], order[largest]) = (order[largest], order[root]);
            root = largest;
        }
    }

    private static void NormalizePublicClassDeclarationOrders(PublicClassRange[] ranges, int count)
    {
        if (count <= 0)
        {
            return;
        }

        int[] rankOrder = new int[count];
        for (int i = 0; i < count; i++)
        {
            rankOrder[i] = i;
        }

        for (int i = (count >> 1) - 1; i >= 0; i--)
        {
            SiftDownDeclOrder(rankOrder, ranges, i, count);
        }

        for (int end = count - 1; end > 0; end--)
        {
            (rankOrder[0], rankOrder[end]) = (rankOrder[end], rankOrder[0]);
            SiftDownDeclOrder(rankOrder, ranges, 0, end);
        }

        for (int rank = 0; rank < count; rank++)
        {
            int idx = rankOrder[rank];
            PublicClassRange cur = ranges[idx];
            ranges[idx] = new PublicClassRange(cur.Start, cur.Length, rank, cur.StateMask, cur.BreakpointMask);
        }
    }

    private static void SiftDownDeclOrder(int[] order, PublicClassRange[] ranges, int root, int count)
    {
        while (true)
        {
            int left = (root << 1) + 1;
            if (left >= count)
            {
                break;
            }

            int largest = root;
            if (ranges[order[left]].DeclarationOrder > ranges[order[largest]].DeclarationOrder)
            {
                largest = left;
            }

            int right = left + 1;
            if (right < count && ranges[order[right]].DeclarationOrder > ranges[order[largest]].DeclarationOrder)
            {
                largest = right;
            }

            if (largest == root)
            {
                break;
            }

            (order[root], order[largest]) = (order[largest], order[root]);
            root = largest;
        }
    }

    private static void BuildRuleRtlOverrides(
        StyleRuleLookupKey[] ruleKeys,
        ReadOnlySpan<StyleRuleEntry> rtlOverrides,
        ref StyleImpact combinedImpact,
        out int[]? ruleRtlIndex,
        out StyleOverride[]? rtlPatches,
        out StyleImpact[]? rtlImpacts)
    {
        if (rtlOverrides.IsEmpty)
        {
            ruleRtlIndex = null;
            rtlPatches = null;
            rtlImpacts = null;
            return;
        }

        ruleRtlIndex = new int[ruleKeys.Length];
        Array.Fill(ruleRtlIndex, -1);
        rtlPatches = new StyleOverride[rtlOverrides.Length];
        rtlImpacts = new StyleImpact[rtlOverrides.Length];

        for (int i = 0; i < rtlOverrides.Length; i++)
        {
            ref readonly StyleRuleEntry entry = ref rtlOverrides[i];
            StyleRuleLookupKey key = entry.Key;
            if (!key.Target.IsValid)
            {
                throw new ArgumentException($"RTL rule override at index {i} has an invalid StyleTargetId.None.", nameof(rtlOverrides));
            }

            ValidateConditionBucket(key.State, nameof(rtlOverrides));
            ValidateBreakpointBucket(key.Breakpoint, nameof(rtlOverrides));

            int idx = BinarySearchRuleKey(ruleKeys, in key);
            if (idx < 0)
            {
                throw new ArgumentException($"RTL rule override at index {i} does not match any entry in rules.", nameof(rtlOverrides));
            }

            if (ruleRtlIndex[idx] >= 0)
            {
                throw new ArgumentException("Duplicate StyleRuleLookupKey found in rtlRuleOverrides.", nameof(rtlOverrides));
            }

            ruleRtlIndex[idx] = i;
            rtlPatches[i] = entry.Patch;
            rtlImpacts[i] = entry.Impact;
            combinedImpact |= entry.Impact;
        }
    }

    private static void BuildClassRtlOverrides(
        PublicClassKey[] classKeys,
        ReadOnlySpan<StylePublicClassEntry> rtlOverrides,
        ref StyleImpact combinedImpact,
        out int[]? classRtlIndex,
        out StyleOverride[]? rtlPatches,
        out StyleImpact[]? rtlImpacts)
    {
        if (rtlOverrides.IsEmpty)
        {
            classRtlIndex = null;
            rtlPatches = null;
            rtlImpacts = null;
            return;
        }

        classRtlIndex = new int[classKeys.Length];
        Array.Fill(classRtlIndex, -1);
        rtlPatches = new StyleOverride[rtlOverrides.Length];
        rtlImpacts = new StyleImpact[rtlOverrides.Length];

        for (int i = 0; i < rtlOverrides.Length; i++)
        {
            ref readonly StylePublicClassEntry entry = ref rtlOverrides[i];
            if (!entry.ClassId.IsValid)
            {
                throw new ArgumentException($"RTL public class override at index {i} has an invalid StyleClassId.None.", nameof(rtlOverrides));
            }

            ValidateConditionBucket(entry.State, nameof(rtlOverrides));
            ValidateBreakpointBucket(entry.Breakpoint, nameof(rtlOverrides));

            var searchKey = new PublicClassKey(entry.ClassId.Value, (byte)entry.State, (byte)entry.Breakpoint);
            int idx = BinarySearchClassKey(classKeys, in searchKey);
            if (idx < 0)
            {
                throw new ArgumentException($"RTL public class override at index {i} does not match any entry in publicClasses.", nameof(rtlOverrides));
            }

            if (classRtlIndex[idx] >= 0)
            {
                throw new ArgumentException("Duplicate public class key found in rtlPublicClassOverrides.", nameof(rtlOverrides));
            }

            classRtlIndex[idx] = i;
            rtlPatches[i] = entry.Patch;
            rtlImpacts[i] = entry.Impact;
            combinedImpact |= entry.Impact;
        }
    }
}
