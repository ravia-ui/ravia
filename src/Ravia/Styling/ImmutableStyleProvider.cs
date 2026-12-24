using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Construction entry pairing a <see cref="StyleRuleLookupKey"/> with its typed <see cref="StyleOverride"/>
/// patch and preclassified <see cref="StyleImpact"/> for <see cref="ImmutableStyleProvider.Create"/>.
/// </summary>
public readonly struct StyleRuleEntry
{
    /// <summary>Lookup key identifying the target, optional part, scope, variant, state, and breakpoint.</summary>
    public readonly StyleRuleLookupKey Key;

    /// <summary>Typed style override patch applied when <see cref="Key"/> matches.</summary>
    public readonly StyleOverride Patch;

    /// <summary>Invalidation impact reported when this rule applies.</summary>
    public readonly StyleImpact Impact;

    /// <summary>Creates a <see cref="StyleRuleEntry"/> with an explicit <paramref name="impact"/>.</summary>
    public StyleRuleEntry(StyleRuleLookupKey key, in StyleOverride patch, StyleImpact impact)
    {
        Key = key;
        Patch = patch;
        Impact = impact;
    }

    /// <summary>
    /// Creates a <see cref="StyleRuleEntry"/> whose <see cref="Impact"/> is automatically classified
    /// via <see cref="StyleImpactClassifier.Classify(in StyleOverride)"/>.
    /// </summary>
    public StyleRuleEntry(StyleRuleLookupKey key, in StyleOverride patch)
    {
        Key = key;
        Patch = patch;
        Impact = StyleImpactClassifier.Classify(in patch);
    }
}

/// <summary>
/// Construction entry pairing a public stylesheet class (<see cref="StyleClassId"/>, <see cref="StyleConditionBucket"/>,
/// <see cref="StyleBreakpointBucket"/>) with its typed <see cref="StyleOverride"/> patch and <see cref="StyleImpact"/>.
/// </summary>
public readonly struct StylePublicClassEntry
{
    /// <summary>Public stylesheet class identifier (e.g., <c>StyleClassId.FromName("surface")</c>).</summary>
    public readonly StyleClassId ClassId;

    /// <summary>Interactive condition bucket matched by this class rule.</summary>
    public readonly StyleConditionBucket State;

    /// <summary>Responsive breakpoint bucket matched by this class rule.</summary>
    public readonly StyleBreakpointBucket Breakpoint;

    /// <summary>Typed style override patch applied when the class rule matches.</summary>
    public readonly StyleOverride Patch;

    /// <summary>Invalidation impact reported when this class rule applies.</summary>
    public readonly StyleImpact Impact;

    /// <summary>Creates a <see cref="StylePublicClassEntry"/> with an explicit <paramref name="impact"/>.</summary>
    public StylePublicClassEntry(
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        in StyleOverride patch,
        StyleImpact impact)
    {
        ClassId = classId;
        State = state;
        Breakpoint = breakpoint;
        Patch = patch;
        Impact = impact;
    }

    /// <summary>
    /// Creates a <see cref="StylePublicClassEntry"/> whose <see cref="Impact"/> is automatically classified
    /// via <see cref="StyleImpactClassifier.Classify(in StyleOverride)"/>.
    /// </summary>
    public StylePublicClassEntry(
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        in StyleOverride patch)
    {
        ClassId = classId;
        State = state;
        Breakpoint = breakpoint;
        Patch = patch;
        Impact = StyleImpactClassifier.Classify(in patch);
    }
}

/// <summary>
/// Cold opt-in debug metadata entry pairing a <see cref="StyleRuleLookupKey"/> with source origin details
/// for <see cref="StyleResolver"/> and the Effective Style Inspector.
/// </summary>
public readonly record struct StyleRuleDebugEntry(StyleRuleLookupKey Key, StyleRuleDebugInfo Info);

/// <summary>
/// Cold opt-in debug metadata entry pairing a public stylesheet class slot with source origin details
/// for <see cref="ImmutableStyleProvider.TryGetPublicClassDebugMetadata"/> and <see cref="StyleResolver"/>.
/// </summary>
public readonly record struct StylePublicClassDebugEntry(
    StyleClassId ClassId,
    StyleConditionBucket State,
    StyleBreakpointBucket Breakpoint,
    StyleRuleDebugInfo Info);

/// <summary>
/// Reflection-free, immutable Structure-of-Arrays (SoA) <see cref="IStyleProvider"/> backed by sorted
/// parallel key/patch/impact arrays and inline <c>in</c>-ref binary search (0 B GC, zero boxing).
/// </summary>
/// <remarks>
/// Separating compact lookup keys from <see cref="StyleOverride"/> payloads minimizes CPU cache-line
/// footprint on probe misses, while optional cold debug tables are omitted (zero allocation) unless supplied.
/// </remarks>
public sealed class ImmutableStyleProvider : IStyleProvider
{
    private readonly struct PublicClassKey
    {
        public readonly ulong ClassIdValue;
        public readonly byte State;
        public readonly byte Breakpoint;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public PublicClassKey(ulong classIdValue, byte state, byte breakpoint)
        {
            ClassIdValue = classIdValue;
            State = state;
            Breakpoint = breakpoint;
        }
    }

    /// <summary>Shared empty <see cref="ImmutableStyleProvider"/> containing zero rules, classes, or debug entries.</summary>
    public static ImmutableStyleProvider Empty { get; } = new(
        id: DesignSystemId.Default,
        name: "Empty",
        version: 1u,
        ruleKeys: [],
        rulePatches: [],
        ruleImpacts: [],
        targetIds: [],
        classKeys: [],
        classPatches: [],
        classImpacts: [],
        classIds: [],
        debugKeys: null,
        debugInfos: null,
        classDebugKeys: null,
        classDebugInfos: null,
        lightPaletteOverride: null,
        darkPaletteOverride: null,
        combinedRuleImpact: StyleImpact.None);

    private readonly DesignSystemId _id;
    private readonly string _name;
    private readonly uint _version;
    private readonly StyleRuleLookupKey[] _ruleKeys;
    private readonly StyleOverride[] _rulePatches;
    private readonly StyleImpact[] _ruleImpacts;
    private readonly ulong[] _targetIds;
    private readonly PublicClassKey[] _classKeys;
    private readonly StyleOverride[] _classPatches;
    private readonly StyleImpact[] _classImpacts;
    private readonly ulong[] _classIds;
    private readonly StyleRuleLookupKey[]? _debugKeys;
    private readonly StyleRuleDebugInfo[]? _debugInfos;
    private readonly PublicClassKey[]? _classDebugKeys;
    private readonly StyleRuleDebugInfo[]? _classDebugInfos;
    private readonly ThemePalette? _lightPaletteOverride;
    private readonly ThemePalette? _darkPaletteOverride;
    private readonly StyleImpact _combinedRuleImpact;

    private ImmutableStyleProvider(
        DesignSystemId id,
        string name,
        uint version,
        StyleRuleLookupKey[] ruleKeys,
        StyleOverride[] rulePatches,
        StyleImpact[] ruleImpacts,
        ulong[] targetIds,
        PublicClassKey[] classKeys,
        StyleOverride[] classPatches,
        StyleImpact[] classImpacts,
        ulong[] classIds,
        StyleRuleLookupKey[]? debugKeys,
        StyleRuleDebugInfo[]? debugInfos,
        PublicClassKey[]? classDebugKeys,
        StyleRuleDebugInfo[]? classDebugInfos,
        ThemePalette? lightPaletteOverride,
        ThemePalette? darkPaletteOverride,
        StyleImpact combinedRuleImpact)
    {
        _id = id;
        _name = name;
        _version = version;
        _ruleKeys = ruleKeys;
        _rulePatches = rulePatches;
        _ruleImpacts = ruleImpacts;
        _targetIds = targetIds;
        _classKeys = classKeys;
        _classPatches = classPatches;
        _classImpacts = classImpacts;
        _classIds = classIds;
        _debugKeys = debugKeys;
        _debugInfos = debugInfos;
        _classDebugKeys = classDebugKeys;
        _classDebugInfos = classDebugInfos;
        _lightPaletteOverride = lightPaletteOverride;
        _darkPaletteOverride = darkPaletteOverride;
        _combinedRuleImpact = combinedRuleImpact;
    }

    /// <inheritdoc />
    public DesignSystemId Id => _id;

    /// <inheritdoc />
    public string Name => _name;

    /// <inheritdoc />
    public uint Version => _version;

    /// <summary>Total number of compiled target/part/scope/variant rules stored in this provider.</summary>
    public int RuleCount => _ruleKeys.Length;

    /// <summary>Total number of compiled public stylesheet class rules stored in this provider.</summary>
    public int PublicClassCount => _classKeys.Length;

    /// <summary>True when optional cold debug origin metadata tables were attached at creation time.</summary>
    public bool HasDebugMetadata => _debugKeys is not null || _classDebugKeys is not null;

    /// <inheritdoc />
    public ThemePalette? LightPaletteOverride => _lightPaletteOverride;

    /// <inheritdoc />
    public ThemePalette? DarkPaletteOverride => _darkPaletteOverride;

    /// <summary>Bitwise union of all rule and public-class <see cref="StyleImpact"/> flags in this provider.</summary>
    internal StyleImpact CombinedRuleImpact => _combinedRuleImpact;

    /// <summary>
    /// Validates, sorts, and builds an immutable SoA <see cref="ImmutableStyleProvider"/> (called once at
    /// startup or Hot Reload; never per frame).
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="id"/> is <see cref="DesignSystemId.None"/>, <paramref name="name"/> is
    /// empty/whitespace, <paramref name="version"/> is <c>0</c>, any rule/class/debug entry has an invalid
    /// target/class ID or out-of-range enum bucket, or duplicate keys exist.
    /// </exception>
    public static ImmutableStyleProvider Create(
        DesignSystemId id,
        string name,
        uint version = 1u,
        ReadOnlySpan<StyleRuleEntry> rules = default,
        ReadOnlySpan<StylePublicClassEntry> publicClasses = default,
        ReadOnlySpan<StyleRuleDebugEntry> debugEntries = default,
        ReadOnlySpan<StylePublicClassDebugEntry> publicClassDebugEntries = default,
        ThemePalette? lightPaletteOverride = null,
        ThemePalette? darkPaletteOverride = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Design system name must not be empty or whitespace.", nameof(name));
        }

        if (!id.IsValid)
        {
            throw new ArgumentException("DesignSystemId must be non-zero.", nameof(id));
        }

        if (version == 0u)
        {
            throw new ArgumentException("Provider version must be greater than zero.", nameof(version));
        }

        StyleImpact combinedImpact = StyleImpact.None;

        // 1. Validate, sort, and pack rules into SoA arrays.
        StyleRuleLookupKey[] ruleKeys;
        StyleOverride[] rulePatches;
        StyleImpact[] ruleImpacts;
        ulong[] targetIds;
        if (rules.IsEmpty)
        {
            ruleKeys = [];
            rulePatches = [];
            ruleImpacts = [];
            targetIds = [];
        }
        else
        {
            int count = rules.Length;
            var rawKeys = new StyleRuleLookupKey[count];
            int[] order = new int[count];
            for (int i = 0; i < count; i++)
            {
                StyleRuleLookupKey key = rules[i].Key;
                if (!key.Target.IsValid)
                {
                    throw new ArgumentException($"Rule at index {i} has an invalid StyleTargetId.None.", nameof(rules));
                }

                ValidateConditionBucket(key.State, nameof(rules));
                ValidateBreakpointBucket(key.Breakpoint, nameof(rules));
                rawKeys[i] = key;
                order[i] = i;
            }

            SortRuleKeyIndices(order, rawKeys);

            ruleKeys = new StyleRuleLookupKey[count];
            rulePatches = new StyleOverride[count];
            ruleImpacts = new StyleImpact[count];
            ulong[] uniqueTargetsScratch = new ulong[count];
            int uniqueTargetCount = 0;

            for (int i = 0; i < count; i++)
            {
                int src = order[i];
                StyleRuleLookupKey key = rawKeys[src];
                if (i > 0 && CompareRuleKey(in ruleKeys[i - 1], in key) == 0)
                {
                    throw new ArgumentException("Duplicate StyleRuleLookupKey found in rules.", nameof(rules));
                }

                ref readonly StyleRuleEntry entry = ref rules[src];
                ruleKeys[i] = key;
                rulePatches[i] = entry.Patch;
                ruleImpacts[i] = entry.Impact;
                combinedImpact |= entry.Impact;

                ulong tVal = key.Target.Value;
                if (uniqueTargetCount == 0 || uniqueTargetsScratch[uniqueTargetCount - 1] != tVal)
                {
                    uniqueTargetsScratch[uniqueTargetCount++] = tVal;
                }
            }

            targetIds = uniqueTargetCount == count
                ? uniqueTargetsScratch
                : uniqueTargetsScratch.AsSpan(0, uniqueTargetCount).ToArray();
        }

        // 2. Validate, sort, and pack public classes into SoA arrays.
        PublicClassKey[] classKeys;
        StyleOverride[] classPatches;
        StyleImpact[] classImpacts;
        ulong[] classIds;
        if (publicClasses.IsEmpty)
        {
            classKeys = [];
            classPatches = [];
            classImpacts = [];
            classIds = [];
        }
        else
        {
            int count = publicClasses.Length;
            var rawKeys = new PublicClassKey[count];
            int[] order = new int[count];
            for (int i = 0; i < count; i++)
            {
                ref readonly StylePublicClassEntry entry = ref publicClasses[i];
                if (!entry.ClassId.IsValid)
                {
                    throw new ArgumentException($"Public class at index {i} has an invalid StyleClassId.None.", nameof(publicClasses));
                }

                ValidateConditionBucket(entry.State, nameof(publicClasses));
                ValidateBreakpointBucket(entry.Breakpoint, nameof(publicClasses));
                rawKeys[i] = new PublicClassKey(entry.ClassId.Value, (byte)entry.State, (byte)entry.Breakpoint);
                order[i] = i;
            }

            SortClassKeyIndices(order, rawKeys);

            classKeys = new PublicClassKey[count];
            classPatches = new StyleOverride[count];
            classImpacts = new StyleImpact[count];
            ulong[] uniqueClassesScratch = new ulong[count];
            int uniqueClassCount = 0;

            for (int i = 0; i < count; i++)
            {
                int src = order[i];
                PublicClassKey key = rawKeys[src];
                if (i > 0 && CompareClassKey(in classKeys[i - 1], in key) == 0)
                {
                    throw new ArgumentException("Duplicate StylePublicClassEntry key found in publicClasses.", nameof(publicClasses));
                }

                ref readonly StylePublicClassEntry entry = ref publicClasses[src];
                classKeys[i] = key;
                classPatches[i] = entry.Patch;
                classImpacts[i] = entry.Impact;
                combinedImpact |= entry.Impact;

                ulong cVal = key.ClassIdValue;
                if (uniqueClassCount == 0 || uniqueClassesScratch[uniqueClassCount - 1] != cVal)
                {
                    uniqueClassesScratch[uniqueClassCount++] = cVal;
                }
            }

            classIds = uniqueClassCount == count
                ? uniqueClassesScratch
                : uniqueClassesScratch.AsSpan(0, uniqueClassCount).ToArray();
        }

        // 3. Optional cold rule debug table (null when empty -> zero debug allocations in production).
        StyleRuleLookupKey[]? debugKeys = null;
        StyleRuleDebugInfo[]? debugInfos = null;
        if (!debugEntries.IsEmpty)
        {
            int count = debugEntries.Length;
            var rawKeys = new StyleRuleLookupKey[count];
            int[] order = new int[count];
            for (int i = 0; i < count; i++)
            {
                StyleRuleLookupKey key = debugEntries[i].Key;
                if (!key.Target.IsValid)
                {
                    throw new ArgumentException($"Debug entry at index {i} has an invalid StyleTargetId.None.", nameof(debugEntries));
                }

                ValidateConditionBucket(key.State, nameof(debugEntries));
                ValidateBreakpointBucket(key.Breakpoint, nameof(debugEntries));
                rawKeys[i] = key;
                order[i] = i;
            }

            SortRuleKeyIndices(order, rawKeys);

            debugKeys = new StyleRuleLookupKey[count];
            debugInfos = new StyleRuleDebugInfo[count];
            for (int i = 0; i < count; i++)
            {
                int src = order[i];
                StyleRuleLookupKey key = rawKeys[src];
                if (i > 0 && CompareRuleKey(in debugKeys[i - 1], in key) == 0)
                {
                    throw new ArgumentException("Duplicate StyleRuleLookupKey found in debugEntries.", nameof(debugEntries));
                }

                debugKeys[i] = key;
                debugInfos[i] = debugEntries[src].Info;
            }
        }

        // 4. Optional cold public-class debug table (null when empty).
        PublicClassKey[]? classDebugKeys = null;
        StyleRuleDebugInfo[]? classDebugInfos = null;
        if (!publicClassDebugEntries.IsEmpty)
        {
            int count = publicClassDebugEntries.Length;
            var rawKeys = new PublicClassKey[count];
            int[] order = new int[count];
            for (int i = 0; i < count; i++)
            {
                ref readonly StylePublicClassDebugEntry entry = ref publicClassDebugEntries[i];
                if (!entry.ClassId.IsValid)
                {
                    throw new ArgumentException($"Public class debug entry at index {i} has an invalid StyleClassId.None.", nameof(publicClassDebugEntries));
                }

                ValidateConditionBucket(entry.State, nameof(publicClassDebugEntries));
                ValidateBreakpointBucket(entry.Breakpoint, nameof(publicClassDebugEntries));
                rawKeys[i] = new PublicClassKey(entry.ClassId.Value, (byte)entry.State, (byte)entry.Breakpoint);
                order[i] = i;
            }

            SortClassKeyIndices(order, rawKeys);

            classDebugKeys = new PublicClassKey[count];
            classDebugInfos = new StyleRuleDebugInfo[count];
            for (int i = 0; i < count; i++)
            {
                int src = order[i];
                PublicClassKey key = rawKeys[src];
                if (i > 0 && CompareClassKey(in classDebugKeys[i - 1], in key) == 0)
                {
                    throw new ArgumentException("Duplicate public class key found in publicClassDebugEntries.", nameof(publicClassDebugEntries));
                }

                classDebugKeys[i] = key;
                classDebugInfos[i] = publicClassDebugEntries[src].Info;
            }
        }

        return new ImmutableStyleProvider(
            id,
            name,
            version,
            ruleKeys,
            rulePatches,
            ruleImpacts,
            targetIds,
            classKeys,
            classPatches,
            classImpacts,
            classIds,
            debugKeys,
            debugInfos,
            classDebugKeys,
            classDebugInfos,
            lightPaletteOverride,
            darkPaletteOverride,
            combinedImpact);
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasTarget(StyleTargetId target)
    {
        if (!target.IsValid || _targetIds.Length == 0)
        {
            return false;
        }

        return BinarySearchUInt64(_targetIds, target.Value) >= 0;
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasPublicClass(StyleClassId classId)
    {
        if (!classId.IsValid || _classIds.Length == 0)
        {
            return false;
        }

        return BinarySearchUInt64(_classIds, classId.Value) >= 0;
    }

    /// <inheritdoc />
    public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
    {
        int idx = BinarySearchRuleKey(_ruleKeys, in key);
        if (idx < 0)
        {
            return false;
        }

        target = StyleOverride.Merge(in target, in _rulePatches[idx]);
        impact |= _ruleImpacts[idx];
        return true;
    }

    /// <inheritdoc />
    public bool TryApplyPublicClass(
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride target,
        ref StyleImpact impact)
    {
        var searchKey = new PublicClassKey(classId.Value, (byte)state, (byte)breakpoint);
        int idx = BinarySearchClassKey(_classKeys, in searchKey);
        if (idx < 0)
        {
            return false;
        }

        target = StyleOverride.Merge(in target, in _classPatches[idx]);
        impact |= _classImpacts[idx];
        return true;
    }

    /// <inheritdoc />
    public bool TryGetDebugMetadata(in StyleRuleLookupKey key, out StyleRuleDebugInfo info)
    {
        if (_debugKeys is null || _debugInfos is null)
        {
            info = default;
            return false;
        }

        int idx = BinarySearchRuleKey(_debugKeys, in key);
        if (idx < 0)
        {
            info = default;
            return false;
        }

        info = _debugInfos[idx];
        return true;
    }

    /// <summary>
    /// Looks up optional cold debug origin metadata for a public stylesheet class entry (returns <c>false</c>
    /// when omitted at creation time or not found; 0 B GC).
    /// </summary>
    public bool TryGetPublicClassDebugMetadata(
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        out StyleRuleDebugInfo info)
    {
        if (_classDebugKeys is null || _classDebugInfos is null)
        {
            info = default;
            return false;
        }

        var searchKey = new PublicClassKey(classId.Value, (byte)state, (byte)breakpoint);
        int idx = BinarySearchClassKey(_classDebugKeys, in searchKey);
        if (idx < 0)
        {
            info = default;
            return false;
        }

        info = _classDebugInfos[idx];
        return true;
    }

    /// <summary>
    /// Compares all sorted rule and public-class tables (keys, masked patches, and impacts) against
    /// <paramref name="other"/> with 0 B GC for <see cref="StyleImpactClassifier.ClassifyProviderSwitch"/>.
    /// </summary>
    internal bool HasIdenticalRulesAndClasses(ImmutableStyleProvider other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (_ruleKeys.Length != other._ruleKeys.Length || _classKeys.Length != other._classKeys.Length)
        {
            return false;
        }

        for (int i = 0; i < _ruleKeys.Length; i++)
        {
            if (CompareRuleKey(in _ruleKeys[i], in other._ruleKeys[i]) != 0 ||
                _ruleImpacts[i] != other._ruleImpacts[i] ||
                !_rulePatches[i].Equals(other._rulePatches[i]))
            {
                return false;
            }
        }

        for (int i = 0; i < _classKeys.Length; i++)
        {
            if (CompareClassKey(in _classKeys[i], in other._classKeys[i]) != 0 ||
                _classImpacts[i] != other._classImpacts[i] ||
                !_classPatches[i].Equals(other._classPatches[i]))
            {
                return false;
            }
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int BinarySearchUInt64(ulong[] sorted, ulong value)
    {
        int lo = 0;
        int hi = sorted.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            ulong v = sorted[mid];
            if (v == value)
            {
                return mid;
            }

            if (v < value)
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
    private static int CompareRuleKey(in StyleRuleLookupKey a, in StyleRuleLookupKey b)
    {
        if (a.Target.Value != b.Target.Value)
        {
            return a.Target.Value < b.Target.Value ? -1 : 1;
        }

        if (a.Part.Value != b.Part.Value)
        {
            return a.Part.Value < b.Part.Value ? -1 : 1;
        }

        if (a.Scope.Value != b.Scope.Value)
        {
            return a.Scope.Value < b.Scope.Value ? -1 : 1;
        }

        if (a.Variant.Value != b.Variant.Value)
        {
            return a.Variant.Value < b.Variant.Value ? -1 : 1;
        }

        if (a.State != b.State)
        {
            return (byte)a.State < (byte)b.State ? -1 : 1;
        }

        if (a.Breakpoint != b.Breakpoint)
        {
            return (byte)a.Breakpoint < (byte)b.Breakpoint ? -1 : 1;
        }

        return 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CompareClassKey(in PublicClassKey a, in PublicClassKey b)
    {
        if (a.ClassIdValue != b.ClassIdValue)
        {
            return a.ClassIdValue < b.ClassIdValue ? -1 : 1;
        }

        if (a.State != b.State)
        {
            return a.State < b.State ? -1 : 1;
        }

        if (a.Breakpoint != b.Breakpoint)
        {
            return a.Breakpoint < b.Breakpoint ? -1 : 1;
        }

        return 0;
    }

    private static void ValidateConditionBucket(StyleConditionBucket state, string paramName)
    {
        if ((byte)state > (byte)StyleConditionBucket.Disabled)
        {
            throw new ArgumentException($"Invalid StyleConditionBucket value {(byte)state}.", paramName);
        }
    }

    private static void ValidateBreakpointBucket(StyleBreakpointBucket breakpoint, string paramName)
    {
        if ((byte)breakpoint > (byte)StyleBreakpointBucket.Xl)
        {
            throw new ArgumentException($"Invalid StyleBreakpointBucket value {(byte)breakpoint}.", paramName);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int BinarySearchRuleKey(StyleRuleLookupKey[] keys, in StyleRuleLookupKey key)
    {
        int lo = 0;
        int hi = keys.Length - 1;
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
    private static int BinarySearchClassKey(PublicClassKey[] keys, in PublicClassKey key)
    {
        int lo = 0;
        int hi = keys.Length - 1;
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
}
