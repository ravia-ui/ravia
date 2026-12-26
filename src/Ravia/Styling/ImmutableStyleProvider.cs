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
public sealed partial class ImmutableStyleProvider : IStyleProvider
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
        targetRanges: [],
        classKeys: [],
        classPatches: [],
        classImpacts: [],
        classIds: [],
        classRanges: [],
        debugKeys: null,
        debugInfos: null,
        classDebugKeys: null,
        classDebugInfos: null,
        lightPaletteOverride: null,
        darkPaletteOverride: null,
        combinedRuleImpact: StyleImpact.None,
        ruleRtlIndex: null,
        rtlRulePatches: null,
        rtlRuleImpacts: null,
        classRtlIndex: null,
        rtlClassPatches: null,
        rtlClassImpacts: null);

    private readonly DesignSystemId _id;
    private readonly string _name;
    private readonly uint _version;
    private readonly StyleRuleLookupKey[] _ruleKeys;
    private readonly StyleOverride[] _rulePatches;
    private readonly StyleImpact[] _ruleImpacts;
    private readonly ulong[] _targetIds;
    private readonly TargetRuleRange[] _targetRanges;
    private readonly PublicClassKey[] _classKeys;
    private readonly StyleOverride[] _classPatches;
    private readonly StyleImpact[] _classImpacts;
    private readonly ulong[] _classIds;
    private readonly PublicClassRange[] _classRanges;
    private readonly StyleRuleLookupKey[]? _debugKeys;
    private readonly StyleRuleDebugInfo[]? _debugInfos;
    private readonly PublicClassKey[]? _classDebugKeys;
    private readonly StyleRuleDebugInfo[]? _classDebugInfos;
    private readonly ThemePalette? _lightPaletteOverride;
    private readonly ThemePalette? _darkPaletteOverride;
    private readonly StyleImpact _combinedRuleImpact;
    private readonly int[]? _ruleRtlIndex;
    private readonly StyleOverride[]? _rtlRulePatches;
    private readonly StyleImpact[]? _rtlRuleImpacts;
    private readonly int[]? _classRtlIndex;
    private readonly StyleOverride[]? _rtlClassPatches;
    private readonly StyleImpact[]? _rtlClassImpacts;

    private ImmutableStyleProvider(
        DesignSystemId id,
        string name,
        uint version,
        StyleRuleLookupKey[] ruleKeys,
        StyleOverride[] rulePatches,
        StyleImpact[] ruleImpacts,
        ulong[] targetIds,
        TargetRuleRange[] targetRanges,
        PublicClassKey[] classKeys,
        StyleOverride[] classPatches,
        StyleImpact[] classImpacts,
        ulong[] classIds,
        PublicClassRange[] classRanges,
        StyleRuleLookupKey[]? debugKeys,
        StyleRuleDebugInfo[]? debugInfos,
        PublicClassKey[]? classDebugKeys,
        StyleRuleDebugInfo[]? classDebugInfos,
        ThemePalette? lightPaletteOverride,
        ThemePalette? darkPaletteOverride,
        StyleImpact combinedRuleImpact,
        int[]? ruleRtlIndex,
        StyleOverride[]? rtlRulePatches,
        StyleImpact[]? rtlRuleImpacts,
        int[]? classRtlIndex,
        StyleOverride[]? rtlClassPatches,
        StyleImpact[]? rtlClassImpacts)
    {
        _id = id;
        _name = name;
        _version = version;
        _ruleKeys = ruleKeys;
        _rulePatches = rulePatches;
        _ruleImpacts = ruleImpacts;
        _targetIds = targetIds;
        _targetRanges = targetRanges;
        _classKeys = classKeys;
        _classPatches = classPatches;
        _classImpacts = classImpacts;
        _classIds = classIds;
        _classRanges = classRanges;
        _debugKeys = debugKeys;
        _debugInfos = debugInfos;
        _classDebugKeys = classDebugKeys;
        _classDebugInfos = classDebugInfos;
        _lightPaletteOverride = lightPaletteOverride;
        _darkPaletteOverride = darkPaletteOverride;
        _combinedRuleImpact = combinedRuleImpact;
        _ruleRtlIndex = ruleRtlIndex;
        _rtlRulePatches = rtlRulePatches;
        _rtlRuleImpacts = rtlRuleImpacts;
        _classRtlIndex = classRtlIndex;
        _rtlClassPatches = rtlClassPatches;
        _rtlClassImpacts = rtlClassImpacts;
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

    /// <summary>True when this provider carries per-subtree RTL override patches for logical properties.</summary>
    public bool HasDirectionalRules => _ruleRtlIndex is not null || _classRtlIndex is not null;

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
        ThemePalette? darkPaletteOverride = null,
        ReadOnlySpan<StyleRuleEntry> rtlRuleOverrides = default,
        ReadOnlySpan<StylePublicClassEntry> rtlPublicClassOverrides = default)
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

        // 1. Validate, sort, and pack rules into SoA arrays + per-target range descriptors.
        StyleRuleLookupKey[] ruleKeys;
        StyleOverride[] rulePatches;
        StyleImpact[] ruleImpacts;
        ulong[] targetIds;
        TargetRuleRange[] targetRanges;
        if (rules.IsEmpty)
        {
            ruleKeys = [];
            rulePatches = [];
            ruleImpacts = [];
            targetIds = [];
            targetRanges = [];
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
            TargetRuleRange[] targetRangesScratch = new TargetRuleRange[count];
            int uniqueTargetCount = 0;

            int runStart = 0;
            byte runStateMask = 0;
            byte runBpMask = 0;
            TargetRuleFeatureFlags runFeatures = TargetRuleFeatureFlags.None;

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
                    if (uniqueTargetCount > 0)
                    {
                        targetRangesScratch[uniqueTargetCount - 1] = new TargetRuleRange(
                            runStart,
                            i - runStart,
                            runStateMask,
                            runBpMask,
                            runFeatures);
                    }

                    uniqueTargetsScratch[uniqueTargetCount++] = tVal;
                    runStart = i;
                    runStateMask = 0;
                    runBpMask = 0;
                    runFeatures = TargetRuleFeatureFlags.None;
                }

                runStateMask |= (byte)(1 << (int)key.State);
                runBpMask |= (byte)(1 << (int)key.Breakpoint);
                if (key.Part.IsValid)
                {
                    runFeatures |= TargetRuleFeatureFlags.HasParts;
                }

                bool hasScope = key.Scope.IsValid;
                bool hasVariant = key.Variant.IsValid;
                if (hasScope && !hasVariant)
                {
                    runFeatures |= TargetRuleFeatureFlags.HasScopes;
                }
                else if (hasVariant && !hasScope)
                {
                    runFeatures |= TargetRuleFeatureFlags.HasVariants;
                }
                else if (hasVariant && hasScope)
                {
                    runFeatures |= TargetRuleFeatureFlags.HasScopedVariants;
                }
            }

            if (uniqueTargetCount > 0)
            {
                targetRangesScratch[uniqueTargetCount - 1] = new TargetRuleRange(
                    runStart,
                    count - runStart,
                    runStateMask,
                    runBpMask,
                    runFeatures);
            }

            targetIds = uniqueTargetCount == count
                ? uniqueTargetsScratch
                : uniqueTargetsScratch.AsSpan(0, uniqueTargetCount).ToArray();
            targetRanges = uniqueTargetCount == count
                ? targetRangesScratch
                : targetRangesScratch.AsSpan(0, uniqueTargetCount).ToArray();
        }

        // 2. Validate, sort, and pack public classes into SoA arrays + per-class range descriptors.
        PublicClassKey[] classKeys;
        StyleOverride[] classPatches;
        StyleImpact[] classImpacts;
        ulong[] classIds;
        PublicClassRange[] classRanges;
        if (publicClasses.IsEmpty)
        {
            classKeys = [];
            classPatches = [];
            classImpacts = [];
            classIds = [];
            classRanges = [];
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
            PublicClassRange[] classRangesScratch = new PublicClassRange[count];
            int uniqueClassCount = 0;

            int runStart = 0;
            int runMinSrc = int.MaxValue;
            byte runStateMask = 0;
            byte runBpMask = 0;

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
                    if (uniqueClassCount > 0)
                    {
                        classRangesScratch[uniqueClassCount - 1] = new PublicClassRange(
                            runStart,
                            i - runStart,
                            runMinSrc,
                            runStateMask,
                            runBpMask);
                    }

                    uniqueClassesScratch[uniqueClassCount++] = cVal;
                    runStart = i;
                    runMinSrc = src;
                    runStateMask = 0;
                    runBpMask = 0;
                }
                else if (src < runMinSrc)
                {
                    runMinSrc = src;
                }

                runStateMask |= (byte)(1 << key.State);
                runBpMask |= (byte)(1 << key.Breakpoint);
            }

            if (uniqueClassCount > 0)
            {
                classRangesScratch[uniqueClassCount - 1] = new PublicClassRange(
                    runStart,
                    count - runStart,
                    runMinSrc,
                    runStateMask,
                    runBpMask);
                NormalizePublicClassDeclarationOrders(classRangesScratch, uniqueClassCount);
            }

            classIds = uniqueClassCount == count
                ? uniqueClassesScratch
                : uniqueClassesScratch.AsSpan(0, uniqueClassCount).ToArray();
            classRanges = uniqueClassCount == count
                ? classRangesScratch
                : classRangesScratch.AsSpan(0, uniqueClassCount).ToArray();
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

        // 5. Optional compact per-subtree RTL override pools (null when empty -> zero overhead).
        BuildRuleRtlOverrides(
            ruleKeys,
            rtlRuleOverrides,
            ref combinedImpact,
            out int[]? ruleRtlIndex,
            out StyleOverride[]? rtlRulePatches,
            out StyleImpact[]? rtlRuleImpacts);
        BuildClassRtlOverrides(
            classKeys,
            rtlPublicClassOverrides,
            ref combinedImpact,
            out int[]? classRtlIndex,
            out StyleOverride[]? rtlClassPatches,
            out StyleImpact[]? rtlClassImpacts);

        return new ImmutableStyleProvider(
            id,
            name,
            version,
            ruleKeys,
            rulePatches,
            ruleImpacts,
            targetIds,
            targetRanges,
            classKeys,
            classPatches,
            classImpacts,
            classIds,
            classRanges,
            debugKeys,
            debugInfos,
            classDebugKeys,
            classDebugInfos,
            lightPaletteOverride,
            darkPaletteOverride,
            combinedImpact,
            ruleRtlIndex,
            rtlRulePatches,
            rtlRuleImpacts,
            classRtlIndex,
            rtlClassPatches,
            rtlClassImpacts);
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
    public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) =>
        TryApplyRule(in key, isRtl: false, ref target, ref impact);

    /// <summary>
    /// Applies a matching rule selecting the per-subtree RTL override patch when <paramref name="isRtl"/> is <c>true</c>
    /// and a directional override exists for <paramref name="key"/> (0 B GC).
    /// </summary>
    public bool TryApplyRule(in StyleRuleLookupKey key, bool isRtl, ref StyleOverride target, ref StyleImpact impact)
    {
        if (!TryGetTargetRange(key.Target, out TargetRuleRange range))
        {
            return false;
        }

        return TryApplyRuleInRange(in range, in key, ref target, ref impact, isRtl);
    }

    /// <inheritdoc />
    public bool TryApplyPublicClass(
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride target,
        ref StyleImpact impact) =>
        TryApplyPublicClass(classId, state, breakpoint, isRtl: false, ref target, ref impact);

    /// <summary>
    /// Applies a matching public stylesheet class rule selecting the per-subtree RTL override patch when
    /// <paramref name="isRtl"/> is <c>true</c> and a directional override exists (0 B GC).
    /// </summary>
    public bool TryApplyPublicClass(
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        bool isRtl,
        ref StyleOverride target,
        ref StyleImpact impact)
    {
        if (!TryGetPublicClassRange(classId, out PublicClassRange range))
        {
            return false;
        }

        return TryApplyPublicClassInRange(in range, classId, state, breakpoint, ref target, ref impact, isRtl);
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
    /// Compares all sorted rule and public-class tables (keys, masked patches, RTL override patches,
    /// class declaration order, and impacts) against <paramref name="other"/> with 0 B GC for
    /// <see cref="StyleImpactClassifier.ClassifyProviderSwitch"/>.
    /// </summary>
    internal bool HasIdenticalRulesAndClasses(ImmutableStyleProvider other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (_ruleKeys.Length != other._ruleKeys.Length ||
            _classKeys.Length != other._classKeys.Length ||
            _classRanges.Length != other._classRanges.Length)
        {
            return false;
        }

        for (int i = 0; i < _classRanges.Length; i++)
        {
            if (_classRanges[i].DeclarationOrder != other._classRanges[i].DeclarationOrder)
            {
                return false;
            }
        }

        bool checkRuleRtl = _ruleRtlIndex is not null || other._ruleRtlIndex is not null;
        for (int i = 0; i < _ruleKeys.Length; i++)
        {
            if (CompareRuleKey(in _ruleKeys[i], in other._ruleKeys[i]) != 0 ||
                _ruleImpacts[i] != other._ruleImpacts[i] ||
                !_rulePatches[i].Equals(other._rulePatches[i]))
            {
                return false;
            }

            if (checkRuleRtl &&
                (GetEffectiveRuleImpact(i, isRtl: true) != other.GetEffectiveRuleImpact(i, isRtl: true) ||
                 !GetEffectiveRulePatch(i, isRtl: true).Equals(other.GetEffectiveRulePatch(i, isRtl: true))))
            {
                return false;
            }
        }

        bool checkClassRtl = _classRtlIndex is not null || other._classRtlIndex is not null;
        for (int i = 0; i < _classKeys.Length; i++)
        {
            if (CompareClassKey(in _classKeys[i], in other._classKeys[i]) != 0 ||
                _classImpacts[i] != other._classImpacts[i] ||
                !_classPatches[i].Equals(other._classPatches[i]))
            {
                return false;
            }

            if (checkClassRtl &&
                (GetEffectiveClassImpact(i, isRtl: true) != other.GetEffectiveClassImpact(i, isRtl: true) ||
                 !GetEffectiveClassPatch(i, isRtl: true).Equals(other.GetEffectiveClassPatch(i, isRtl: true))))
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
    private static int BinarySearchRuleKey(StyleRuleLookupKey[] keys, in StyleRuleLookupKey key) =>
        BinarySearchRuleKeyRange(keys, 0, keys.Length - 1, in key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int BinarySearchClassKey(PublicClassKey[] keys, in PublicClassKey key) =>
        BinarySearchClassKeyRange(keys, 0, keys.Length - 1, in key);
}
