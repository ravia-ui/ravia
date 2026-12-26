using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// Optional cold lookup table mapping 64-bit style identities to human-readable display names
/// for <see cref="EffectiveStyleInspector"/> reports.
/// </summary>
public sealed class EffectiveStyleNameTable
{
    private readonly Dictionary<ulong, string> _targets = new();
    private readonly Dictionary<ulong, string> _parts = new();
    private readonly Dictionary<ulong, string> _scopes = new();
    private readonly Dictionary<ulong, string> _variants = new();
    private readonly Dictionary<ulong, string> _classes = new();

    /// <summary>Registers a human-readable display name for <paramref name="targetId"/>.</summary>
    public EffectiveStyleNameTable AddTarget(StyleTargetId targetId, string name)
    {
        if (targetId.IsValid && !string.IsNullOrWhiteSpace(name))
        {
            _targets[targetId.Value] = name;
        }

        return this;
    }

    /// <summary>Registers a human-readable display name for <paramref name="partId"/>.</summary>
    public EffectiveStyleNameTable AddPart(StylePartId partId, string name)
    {
        if (partId.IsValid && !string.IsNullOrWhiteSpace(name))
        {
            _parts[partId.Value] = name;
        }

        return this;
    }

    /// <summary>Registers a human-readable display name for <paramref name="scopeId"/>.</summary>
    public EffectiveStyleNameTable AddScope(StyleScopeId scopeId, string name)
    {
        if (scopeId.IsValid && !string.IsNullOrWhiteSpace(name))
        {
            _scopes[scopeId.Value] = name;
        }

        return this;
    }

    /// <summary>Registers a human-readable display name for <paramref name="variantId"/>.</summary>
    public EffectiveStyleNameTable AddVariant(StyleVariantId variantId, string name)
    {
        if (variantId.IsValid && !string.IsNullOrWhiteSpace(name))
        {
            _variants[variantId.Value] = name;
        }

        return this;
    }

    /// <summary>Registers a human-readable display name for <paramref name="classId"/>.</summary>
    public EffectiveStyleNameTable AddClass(StyleClassId classId, string name)
    {
        if (classId.IsValid && !string.IsNullOrWhiteSpace(name))
        {
            _classes[classId.Value] = name;
        }

        return this;
    }

    /// <summary>Looks up a display name for <paramref name="targetId"/>, or <c>null</c>.</summary>
    public string? GetTargetName(StyleTargetId targetId) =>
        targetId.IsValid && _targets.TryGetValue(targetId.Value, out string? name) ? name : null;

    /// <summary>Looks up a display name for <paramref name="partId"/>, or <c>null</c>.</summary>
    public string? GetPartName(StylePartId partId) =>
        partId.IsValid && _parts.TryGetValue(partId.Value, out string? name) ? name : null;

    /// <summary>Looks up a display name for <paramref name="scopeId"/>, or <c>null</c>.</summary>
    public string? GetScopeName(StyleScopeId scopeId) =>
        scopeId.IsValid && _scopes.TryGetValue(scopeId.Value, out string? name) ? name : null;

    /// <summary>Looks up a display name for <paramref name="variantId"/>, or <c>null</c>.</summary>
    public string? GetVariantName(StyleVariantId variantId) =>
        variantId.IsValid && _variants.TryGetValue(variantId.Value, out string? name) ? name : null;

    /// <summary>Looks up a display name for <paramref name="classId"/>, or <c>null</c>.</summary>
    public string? GetClassName(StyleClassId classId) =>
        classId.IsValid && _classes.TryGetValue(classId.Value, out string? name) ? name : null;
}

/// <summary>
/// Live host, palette, renderer capability, accessibility, and optional mounted-node snapshot
/// consumed by <see cref="EffectiveStyleInspector"/> when evaluating color formatting and safety adjustments.
/// </summary>
public sealed class EffectiveStyleLiveContext
{
    /// <summary>Active <see cref="ThemePalette"/> used to resolve semantic color tokens.</summary>
    public ThemePalette Palette { get; init; } = ThemePalettes.Dark;

    /// <summary>Requested <see cref="ColorScheme"/> (<c>System</c>, <c>Light</c>, or <c>Dark</c>).</summary>
    public ColorScheme RequestedColorScheme { get; init; } = ColorScheme.System;

    /// <summary>Effective resolved <see cref="SystemColorScheme"/> (<c>Light</c> or <c>Dark</c>).</summary>
    public SystemColorScheme EffectiveColorScheme { get; init; } = SystemColorScheme.Dark;

    /// <summary><c>true</c> when the inspected window inherits the application default design system.</summary>
    public bool InheritsSystem { get; init; } = true;

    /// <summary><c>true</c> when the inspected window inherits the application default color scheme.</summary>
    public bool InheritsColorScheme { get; init; } = true;

    /// <summary>Active rendering capabilities mask (defaults to <see cref="RenderCapabilities.StandardGpu"/>).</summary>
    public RenderCapabilities ActiveCapabilities { get; init; } = RenderCapabilities.StandardGpu;

    /// <summary>Active rendering backend kind.</summary>
    public RaviaRendererBackendKind ActiveBackend { get; init; } = RaviaRendererBackendKind.HardwareGpu;

    /// <summary>Active OS accessibility preferences.</summary>
    public AccessibilityPreferences AccessibilityPreferences { get; init; } = AccessibilityPreferences.Default;

    /// <summary>Active global automatic focus-ring policy.</summary>
    public FocusRingMode FocusRingMode { get; init; } = FocusRingMode.Always;

    /// <summary><c>true</c> when the inspected element is an interactive control (for <c>44×44 pt</c> touch-target audits).</summary>
    public bool IsInteractive { get; init; }

    /// <summary><c>true</c> when the inspected element currently holds focus.</summary>
    public bool IsFocused { get; init; }

    /// <summary><c>true</c> when focus originated from keyboard navigation or accessibility focus (required for <see cref="FocusRingMode.KeyboardOnly"/>).</summary>
    public bool IsKeyboardFocus { get; init; }

    /// <summary><c>true</c> when anchored to a live mounted <see cref="ElementNode"/>.</summary>
    public bool HasLiveNode { get; init; }

    /// <summary>Live <see cref="FrameArena"/> node index, if anchored.</summary>
    public uint? LiveNodeIndex { get; init; }

    /// <summary>Owning <see cref="ComponentId"/> value, if anchored.</summary>
    public uint OwnerComponentId { get; init; }

    /// <summary>Owning <see cref="ElementNode.StableKey"/>, if anchored.</summary>
    public uint OwnerStableKey { get; init; }

    /// <summary>64-bit <see cref="StyleTargetId"/> of the owning styled component, if any.</summary>
    public ulong OwnerStyleTargetId { get; init; }

    /// <summary>Human-readable target name of the owning styled component, if known.</summary>
    public string? OwnerStyleTargetName { get; init; }

    /// <summary>Active-arena node index that received the owning styled component's resolved root style, if any.</summary>
    public uint? StyledRootNodeIndex { get; init; }

    /// <summary>Measured logical bounds of the live node, if anchored.</summary>
    public UiRect? LayoutBounds { get; init; }

    /// <summary>Compile-time <c>.ravia</c> source location of the live element, if available.</summary>
    public DiagnosticsSourceInfo? ElementSource { get; init; }

    /// <summary>Active transient live <c>diagnostics.setStyleOverride</c> patch on the node, if any.</summary>
    public StyleOverride? LiveDiagnosticsOverride { get; init; }

    /// <summary>Any unrecognized tokens encountered while parsing a live element's <c>RawClass</c>.</summary>
    public string[]? UnparsedRawClassTokens { get; init; }

    /// <summary>Live-node cascade inputs omitted by the caller and not directly observable from <see cref="ElementNode"/>.</summary>
    public string[]? UnobservedLiveInputs { get; init; }
}

/// <summary>
/// Single conditional or responsive local override bucket supplied to <see cref="EffectiveStyleInspectionRequest.LocalBucketOverrides"/>.
/// </summary>
/// <param name="State">Interactive condition bucket in which this override applies.</param>
/// <param name="Breakpoint">Responsive breakpoint bucket in which this override applies.</param>
/// <param name="Origin">Origin classification (<see cref="StyleOrigin.LocalClass"/> or <see cref="StyleOrigin.LocalStyle"/>).</param>
/// <param name="Patch">Typed <see cref="StyleOverride"/> patch merged in this bucket.</param>
/// <param name="SelectorText">Optional selector/source label for diagnostics display.</param>
public sealed record EffectiveStyleLocalBucketEntry(
    StyleConditionBucket State,
    StyleBreakpointBucket Breakpoint,
    StyleOrigin Origin,
    StyleOverride Patch,
    string? SelectorText = null);

/// <summary>
/// Cold inspection query describing the provider, target/part, placement scopes, variant,
/// interactive/responsive buckets, local overrides, and optional live host context.
/// </summary>
public sealed class EffectiveStyleInspectionRequest
{
    /// <summary>Active design-system <see cref="IStyleProvider"/>, or <c>null</c> for unstyled inspection.</summary>
    public IStyleProvider? Provider { get; init; }

    /// <summary>Target identity of the primitive or component being inspected.</summary>
    public StyleTargetId Target { get; init; }

    /// <summary>Optional explicitly published <c>@part</c> identity (<see cref="StylePartId.None"/> for root).</summary>
    public StylePartId Part { get; init; }

    /// <summary>Active outer-to-inner visual placement <see cref="StyleScopeChain"/>.</summary>
    public StyleScopeChain Scopes { get; init; }

    /// <summary>Optional selected named style variant.</summary>
    public StyleVariantId Variant { get; init; }

    /// <summary>When <c>true</c>, visual defaults and target rules are stripped and recorded as <see cref="StyleDeclarationStatus.StrippedByUnstyled"/>.</summary>
    public bool IsUnstyled { get; init; }

    /// <summary>Simultaneously active interactive states evaluated in canonical LVHFA order.</summary>
    public StyleConditionFlags ActiveConditions { get; init; }

    /// <summary>Active responsive viewport breakpoint bucket evaluated in mobile-first order.</summary>
    public StyleBreakpointBucket Breakpoint { get; init; }

    /// <summary>Effective reading and layout directionality at the inspected element (<c>true</c> for RTL).</summary>
    public bool IsRtl { get; init; }

    /// <summary>Optional ordered public stylesheet classes referenced on a root element (ignored when <see cref="Part"/> is valid).</summary>
    public StyleClassId[]? PublicClasses { get; init; }

    /// <summary>Optional component visual defaults applied in <c>(Base, None)</c> unless <see cref="IsUnstyled"/> is <c>true</c>.</summary>
    public StyleOverride VisualDefaults { get; init; }

    /// <summary>Optional base local Tailwind <c>Class</c> override merged in <c>(Base, None)</c>.</summary>
    public StyleOverride LocalClassOverride { get; init; }

    /// <summary>Optional base explicit local <c>Style</c> override merged in <c>(Base, None)</c> after <see cref="LocalClassOverride"/>.</summary>
    public StyleOverride LocalStyleOverride { get; init; }

    /// <summary>Optional additional per-bucket local <c>Class</c> or <c>Style</c> overrides (e.g., <c>hover:</c>, <c>md:</c>).</summary>
    public EffectiveStyleLocalBucketEntry[]? LocalBucketOverrides { get; init; }

    /// <summary>Optional human-readable display name lookup table for targets, parts, scopes, variants, and classes.</summary>
    public EffectiveStyleNameTable? Names { get; init; }

    /// <summary>Optional live host, palette, accessibility, capability, and mounted-node snapshot.</summary>
    public EffectiveStyleLiveContext? LiveContext { get; init; }
}

/// <summary>
/// Cold, on-demand Effective Style Inspector reproducing <see cref="ComponentStyleContext"/> cascade
/// resolution verbatim while capturing full winning and discarded declaration provenance, lazy
/// <see cref="StyleRuleDebugInfo"/> locations, <c>Unstyled</c> stripping, and forced safety adjustments.
/// </summary>
/// <remarks>
/// Never invoked on the render, layout, or input hot paths; adds <c>0</c> per-frame work and <c>0 B</c> GC
/// when diagnostics are disabled or idle.
/// </remarks>
public static partial class EffectiveStyleInspector
{
    private const string StrippedByUnstyledReason = "Stripped by Unstyled=\"true\"";
    private const int MaxCascadeBuckets = 25;

    /// <summary>
    /// Evaluates <paramref name="request"/> and returns a full effective-style inspection report.
    /// </summary>
    public static DiagnosticsEffectiveStyleInspection Inspect(EffectiveStyleInspectionRequest request) =>
        Inspect(request, out _);

    /// <summary>
    /// Evaluates <paramref name="request"/>, returns the full inspection report, and outputs the exact
    /// pre-safety merged <see cref="StyleOverride"/> matching <see cref="ComponentStyleContext"/> bit-for-bit.
    /// </summary>
    public static DiagnosticsEffectiveStyleInspection Inspect(
        EffectiveStyleInspectionRequest request,
        out StyleOverride resolvedOverride)
    {
        ArgumentNullException.ThrowIfNull(request);

        EffectiveStyleLiveContext live = request.LiveContext ?? new EffectiveStyleLiveContext();
        ThemePalette palette = live.Palette;
        EffectiveStyleNameTable? names = request.Names;
        IStyleProvider? provider = request.Provider;

        var ledger = new PropertyLedger();
        StyleOverride acc = StyleOverride.None;
        StyleImpact providerImpact = StyleImpact.None;
        StyleImpact localImpact = StyleImpact.None;
        bool anyDebugMetadataObserved = false;
        bool hasActiveFocusRule = false;

        // 1. Visual defaults (applied in Base/None unless Unstyled="true", in which case recorded as StrippedByUnstyled).
        StyleOverride visualDefaults = request.VisualDefaults;
        if (visualDefaults.HasAny)
        {
            if (request.IsUnstyled)
            {
                RecordShadowStrippedStep(
                    ledger,
                    in visualDefaults,
                    StyleOrigin.VisualDefault,
                    StyleConditionBucket.Base,
                    StyleBreakpointBucket.None,
                    debugInfo: null,
                    StyleScopeId.None,
                    StyleVariantId.None,
                    StyleClassId.None,
                    names,
                    in palette);
            }
            else
            {
                StyleOverride before = acc;
                acc = StyleOverride.Merge(in acc, in visualDefaults);
                RecordAppliedStep(
                    ledger,
                    in before,
                    in visualDefaults,
                    in acc,
                    StyleOrigin.VisualDefault,
                    StyleConditionBucket.Base,
                    StyleBreakpointBucket.None,
                    debugInfo: null,
                    StyleScopeId.None,
                    StyleVariantId.None,
                    StyleClassId.None,
                    names,
                    in palette);
            }
        }

        // 2. Build canonical state-outer × breakpoint-inner cascade buckets matching ComponentStyleContext.
        Span<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)> buckets =
            stackalloc (StyleConditionBucket, StyleBreakpointBucket)[MaxCascadeBuckets];
        int bucketCount = FillCascadeBuckets(request.ActiveConditions, request.Breakpoint, buckets);

        bool isPart = request.Part.IsValid;
        bool providerHasTarget = provider is not null && request.Target.IsValid && provider.HasTarget(request.Target);
        StyleClassId[]? orderedPublicClasses = !isPart && provider is not null && request.PublicClasses is { Length: > 0 } rawPublicClasses
            ? OrderPublicClassesForProvider(provider, rawPublicClasses)
            : null;

        for (int b = 0; b < bucketCount; b++)
        {
            StyleConditionBucket state = buckets[b].State;
            StyleBreakpointBucket bp = buckets[b].Breakpoint;

            // 2a. Target rules: GlobalBase -> Scopes (outer->inner) -> Variant (unscoped, then scoped outer->inner).
            if (provider is not null && providerHasTarget)
            {
                EvaluateOriginLayers(
                    provider,
                    request,
                    state,
                    bp,
                    ledger,
                    names,
                    in palette,
                    ref acc,
                    ref providerImpact,
                    ref anyDebugMetadataObserved,
                    ref hasActiveFocusRule);
            }

            // 2b. Public classes (root only; ComponentStyleContext.ResolvePart never applies public classes).
            if (orderedPublicClasses is { Length: > 0 } publicClasses && provider is not null)
            {
                for (int i = 0; i < publicClasses.Length; i++)
                {
                    StyleClassId cls = publicClasses[i];
                    if (!cls.IsValid || !provider.HasPublicClass(cls))
                    {
                        continue;
                    }

                    StyleOverride step = StyleOverride.None;
                    bool matched = provider is ImmutableStyleProvider immCls
                        ? immCls.TryApplyPublicClass(cls, state, bp, request.IsRtl, ref step, ref providerImpact)
                        : provider.TryApplyPublicClass(cls, state, bp, ref step, ref providerImpact);
                    if (!matched)
                    {
                        continue;
                    }

                    if (state == StyleConditionBucket.Focus && step.HasAny)
                    {
                        hasActiveFocusRule = true;
                    }

                    // Custom non-ImmutableStyleProvider implementations do not expose public-class debug metadata (null).
                    StyleRuleDebugInfo? clsDbg = null;
                    if (provider is ImmutableStyleProvider imm &&
                        imm.TryGetPublicClassDebugMetadata(cls, state, bp, out StyleRuleDebugInfo foundDbg))
                    {
                        clsDbg = foundDbg;
                        anyDebugMetadataObserved = true;
                    }

                    StyleOverride before = acc;
                    acc = StyleOverride.Merge(in acc, in step);
                    RecordAppliedStep(
                        ledger,
                        in before,
                        in step,
                        in acc,
                        StyleOrigin.PublicClass,
                        state,
                        bp,
                        clsDbg,
                        StyleScopeId.None,
                        StyleVariantId.None,
                        cls,
                        names,
                        in palette);
                }
            }

            // 2c. LocalClass overrides in this bucket.
            StyleOverride localClassBase = request.LocalClassOverride;
            if (state == StyleConditionBucket.Base && bp == StyleBreakpointBucket.None && localClassBase.HasAny)
            {
                ApplyLocalPatchStep(
                    ledger,
                    in localClassBase,
                    StyleOrigin.LocalClass,
                    state,
                    bp,
                    selectorText: null,
                    names,
                    in palette,
                    ref acc,
                    ref localImpact);
            }

            ApplyMatchingLocalBucketEntries(
                request.LocalBucketOverrides,
                state,
                bp,
                StyleOrigin.LocalClass,
                ledger,
                names,
                in palette,
                ref acc,
                ref localImpact,
                ref hasActiveFocusRule);

            // 2d. LocalStyle overrides in this bucket.
            StyleOverride localStyleBase = request.LocalStyleOverride;
            if (state == StyleConditionBucket.Base && bp == StyleBreakpointBucket.None && localStyleBase.HasAny)
            {
                ApplyLocalPatchStep(
                    ledger,
                    in localStyleBase,
                    StyleOrigin.LocalStyle,
                    state,
                    bp,
                    selectorText: null,
                    names,
                    in palette,
                    ref acc,
                    ref localImpact);
            }

            ApplyMatchingLocalBucketEntries(
                request.LocalBucketOverrides,
                state,
                bp,
                StyleOrigin.LocalStyle,
                ledger,
                names,
                in palette,
                ref acc,
                ref localImpact,
                ref hasActiveFocusRule);
        }

        // 2e. Live transient diagnostics.setStyleOverride (applied last at runtime, after all state/breakpoint buckets).
        if (live.LiveDiagnosticsOverride is { HasAny: true } liveDiagPatch)
        {
            ApplyLocalPatchStep(
                ledger,
                in liveDiagPatch,
                StyleOrigin.LocalStyle,
                StyleConditionBucket.Base,
                StyleBreakpointBucket.None,
                selectorText: "diagnostics.setStyleOverride",
                names,
                in palette,
                ref acc,
                ref localImpact);
        }

        resolvedOverride = acc;

        // 3. Evaluate forced safety & capability adjustments last.
        var safetyAdjustments = new List<DiagnosticsStyleSafetyAdjustment>();
        EvaluateSafetyAdjustments(ledger, in acc, request, live, in palette, hasActiveFocusRule, safetyAdjustments);

        // 4. Assemble system info, scope chain, and sorted property entries.
        bool hasDebugMetadata = provider is ImmutableStyleProvider immProvider
            ? immProvider.HasDebugMetadata
            : anyDebugMetadataObserved;

        DiagnosticsStyleSystemInfo systemInfo = provider is null
            ? new DiagnosticsStyleSystemInfo(
                DesignSystemId: 0UL,
                DesignSystemName: "None",
                ProviderVersion: 0u,
                HasDebugMetadata: false,
                RequestedColorScheme: live.RequestedColorScheme,
                EffectiveColorScheme: live.EffectiveColorScheme,
                InheritsSystem: live.InheritsSystem,
                InheritsColorScheme: live.InheritsColorScheme,
                HasLightPaletteOverride: false,
                HasDarkPaletteOverride: false)
            : new DiagnosticsStyleSystemInfo(
                DesignSystemId: provider.Id.Value,
                DesignSystemName: provider.Name,
                ProviderVersion: provider.Version,
                HasDebugMetadata: hasDebugMetadata,
                RequestedColorScheme: live.RequestedColorScheme,
                EffectiveColorScheme: live.EffectiveColorScheme,
                InheritsSystem: live.InheritsSystem,
                InheritsColorScheme: live.InheritsColorScheme,
                HasLightPaletteOverride: provider.LightPaletteOverride.HasValue,
                HasDarkPaletteOverride: provider.DarkPaletteOverride.HasValue);

        StyleScopeChain scopeChain = request.Scopes;
        DiagnosticsStyleScopeEntry[] scopeEntries = BuildScopeEntries(in scopeChain, names);

        return new DiagnosticsEffectiveStyleInspection
        {
            DesignSystem = systemInfo,
            TargetId = request.Target.Value,
            TargetName = names?.GetTargetName(request.Target),
            PartId = request.Part.Value,
            PartName = names?.GetPartName(request.Part),
            VariantId = request.Variant.Value,
            VariantName = names?.GetVariantName(request.Variant),
            IsUnstyled = request.IsUnstyled,
            ActiveConditions = request.ActiveConditions,
            ActiveBreakpoint = request.Breakpoint,
            CombinedImpact = providerImpact,
            LocalImpact = localImpact,
            ScopeChain = scopeEntries,
            ScopeChainOverflowed = request.Scopes.Overflowed,
            ScopeChainFingerprint = request.Scopes.Fingerprint,
            ActiveCapabilitiesMask = (uint)live.ActiveCapabilities,
            ActiveBackend = live.ActiveBackend,
            HasLiveNode = live.HasLiveNode,
            LiveNodeIndex = live.LiveNodeIndex,
            OwnerComponentId = live.OwnerComponentId,
            OwnerStableKey = live.OwnerStableKey,
            OwnerStyleTargetId = live.OwnerStyleTargetId,
            OwnerStyleTargetName = live.OwnerStyleTargetName,
            StyledRootNodeIndex = live.StyledRootNodeIndex,
            LayoutBounds = live.LayoutBounds,
            ElementSource = live.ElementSource,
            UnparsedRawClassTokens = live.UnparsedRawClassTokens is { Length: > 0 } ? live.UnparsedRawClassTokens : null,
            UnobservedLiveInputs = live.UnobservedLiveInputs is { Length: > 0 } ? live.UnobservedLiveInputs : null,
            Properties = ledger.BuildSortedEntries(),
            SafetyAdjustments = safetyAdjustments.Count == 0 ? Array.Empty<DiagnosticsStyleSafetyAdjustment>() : safetyAdjustments.ToArray(),
        };
    }

    /// <summary>Converts active <see cref="ResponsiveBreakpoints"/> flags into the highest matching <see cref="StyleBreakpointBucket"/>.</summary>
    public static StyleBreakpointBucket BreakpointFromFlags(ResponsiveBreakpoints breakpoints)
    {
        if ((breakpoints & ResponsiveBreakpoints.Xl) != 0)
        {
            return StyleBreakpointBucket.Xl;
        }

        if ((breakpoints & ResponsiveBreakpoints.Lg) != 0)
        {
            return StyleBreakpointBucket.Lg;
        }

        if ((breakpoints & ResponsiveBreakpoints.Md) != 0)
        {
            return StyleBreakpointBucket.Md;
        }

        if ((breakpoints & ResponsiveBreakpoints.Sm) != 0)
        {
            return StyleBreakpointBucket.Sm;
        }

        return StyleBreakpointBucket.None;
    }

    private static int FillCascadeBuckets(
        StyleConditionFlags activeConditions,
        StyleBreakpointBucket breakpoint,
        Span<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)> destination)
    {
        int count = 0;
        int maxBp = breakpoint == StyleBreakpointBucket.None ? 0 : Math.Min((int)breakpoint, (int)StyleBreakpointBucket.Xl);
        for (int bp = 0; bp <= maxBp; bp++)
        {
            destination[count++] = (StyleConditionBucket.Base, (StyleBreakpointBucket)bp);
        }

        byte condBits = (byte)activeConditions;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((condBits & (1 << bit)) != 0)
            {
                var state = (StyleConditionBucket)(bit + 1);
                for (int bp = 0; bp <= maxBp; bp++)
                {
                    destination[count++] = (state, (StyleBreakpointBucket)bp);
                }
            }
        }

        return count;
    }

    private static void EvaluateOriginLayers(
        IStyleProvider provider,
        EffectiveStyleInspectionRequest request,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        PropertyLedger ledger,
        EffectiveStyleNameTable? names,
        in ThemePalette palette,
        ref StyleOverride acc,
        ref StyleImpact providerImpact,
        ref bool anyDebugMetadataObserved,
        ref bool hasActiveFocusRule)
    {
        // 1. Global base rule.
        var baseKey = new StyleRuleLookupKey(request.Target, request.Part, StyleScopeId.None, StyleVariantId.None, state, bp);
        EvaluateSingleRule(provider, in baseKey, request.IsRtl, StyleOrigin.GlobalBase, StyleScopeId.None, StyleVariantId.None, request.IsUnstyled, ledger, names, in palette, ref acc, ref providerImpact, ref anyDebugMetadataObserved, ref hasActiveFocusRule);

        // 2. Scopes outer-to-inner.
        for (int i = 0; i < request.Scopes.Count; i++)
        {
            StyleScopeId scopeId = request.Scopes[i];
            var scopeKey = new StyleRuleLookupKey(request.Target, request.Part, scopeId, StyleVariantId.None, state, bp);
            EvaluateSingleRule(provider, in scopeKey, request.IsRtl, StyleOrigin.Scope, scopeId, StyleVariantId.None, request.IsUnstyled, ledger, names, in palette, ref acc, ref providerImpact, ref anyDebugMetadataObserved, ref hasActiveFocusRule);
        }

        // 3. Variant (unscoped, then scoped outer-to-inner).
        if (request.Variant.IsValid)
        {
            var variantKey = new StyleRuleLookupKey(request.Target, request.Part, StyleScopeId.None, request.Variant, state, bp);
            EvaluateSingleRule(provider, in variantKey, request.IsRtl, StyleOrigin.Variant, StyleScopeId.None, request.Variant, request.IsUnstyled, ledger, names, in palette, ref acc, ref providerImpact, ref anyDebugMetadataObserved, ref hasActiveFocusRule);

            for (int i = 0; i < request.Scopes.Count; i++)
            {
                StyleScopeId scopeId = request.Scopes[i];
                var scopedVariantKey = new StyleRuleLookupKey(request.Target, request.Part, scopeId, request.Variant, state, bp);
                EvaluateSingleRule(provider, in scopedVariantKey, request.IsRtl, StyleOrigin.Variant, scopeId, request.Variant, request.IsUnstyled, ledger, names, in palette, ref acc, ref providerImpact, ref anyDebugMetadataObserved, ref hasActiveFocusRule);
            }
        }
    }

    private static void EvaluateSingleRule(
        IStyleProvider provider,
        in StyleRuleLookupKey key,
        bool isRtl,
        StyleOrigin origin,
        StyleScopeId scopeId,
        StyleVariantId variantId,
        bool isUnstyled,
        PropertyLedger ledger,
        EffectiveStyleNameTable? names,
        in ThemePalette palette,
        ref StyleOverride acc,
        ref StyleImpact providerImpact,
        ref bool anyDebugMetadataObserved,
        ref bool hasActiveFocusRule)
    {
        StyleOverride step = StyleOverride.None;
        StyleImpact stepImpact = StyleImpact.None;
        bool matched = provider is ImmutableStyleProvider imm
            ? imm.TryApplyRule(in key, isRtl, ref step, ref stepImpact)
            : provider.TryApplyRule(in key, ref step, ref stepImpact);
        if (!matched)
        {
            return;
        }

        StyleRuleDebugInfo? dbg = null;
        if (provider.TryGetDebugMetadata(in key, out StyleRuleDebugInfo found))
        {
            dbg = found;
            anyDebugMetadataObserved = true;
        }

        if (isUnstyled)
        {
            RecordShadowStrippedStep(ledger, in step, origin, key.State, key.Breakpoint, dbg, scopeId, variantId, StyleClassId.None, names, in palette);
            return;
        }

        if (key.State == StyleConditionBucket.Focus && step.HasAny)
        {
            hasActiveFocusRule = true;
        }

        providerImpact |= stepImpact;
        StyleOverride before = acc;
        acc = StyleOverride.Merge(in acc, in step);
        RecordAppliedStep(ledger, in before, in step, in acc, origin, key.State, key.Breakpoint, dbg, scopeId, variantId, StyleClassId.None, names, in palette);
    }

    private static void ApplyMatchingLocalBucketEntries(
        EffectiveStyleLocalBucketEntry[]? entries,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        StyleOrigin targetOrigin,
        PropertyLedger ledger,
        EffectiveStyleNameTable? names,
        in ThemePalette palette,
        ref StyleOverride acc,
        ref StyleImpact localImpact,
        ref bool hasActiveFocusRule)
    {
        if (entries is null || entries.Length == 0)
        {
            return;
        }

        for (int i = 0; i < entries.Length; i++)
        {
            EffectiveStyleLocalBucketEntry? entry = entries[i];
            if (entry is null)
            {
                continue;
            }

            if (entry.State == state && entry.Breakpoint == bp && entry.Origin == targetOrigin && entry.Patch.HasAny)
            {
                if (state == StyleConditionBucket.Focus)
                {
                    hasActiveFocusRule = true;
                }

                StyleOverride patch = entry.Patch;
                ApplyLocalPatchStep(ledger, in patch, targetOrigin, state, bp, entry.SelectorText, names, in palette, ref acc, ref localImpact);
            }
        }
    }

    private static void ApplyLocalPatchStep(
        PropertyLedger ledger,
        in StyleOverride patch,
        StyleOrigin origin,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        string? selectorText,
        EffectiveStyleNameTable? names,
        in ThemePalette palette,
        ref StyleOverride acc,
        ref StyleImpact localImpact)
    {
        localImpact |= StyleImpactClassifier.Classify(in patch);
        StyleOverride before = acc;
        acc = StyleOverride.Merge(in acc, in patch);
        StyleRuleDebugInfo? dbg = selectorText is null
            ? null
            : new StyleRuleDebugInfo(origin, state, bp, null, 0, 0, selectorText);
        RecordAppliedStep(ledger, in before, in patch, in acc, origin, state, bp, dbg, StyleScopeId.None, StyleVariantId.None, StyleClassId.None, names, in palette);
    }

    private static DiagnosticsStyleScopeEntry[] BuildScopeEntries(in StyleScopeChain chain, EffectiveStyleNameTable? names)
    {
        if (chain.Count == 0)
        {
            return Array.Empty<DiagnosticsStyleScopeEntry>();
        }

        var result = new DiagnosticsStyleScopeEntry[chain.Count];
        for (int i = 0; i < chain.Count; i++)
        {
            StyleScopeId sid = chain[i];
            result[i] = new DiagnosticsStyleScopeEntry(sid.Value, names?.GetScopeName(sid), i);
        }

        return result;
    }

    private static StyleClassId[] OrderPublicClassesForProvider(IStyleProvider provider, StyleClassId[] rawClasses)
    {
        if (rawClasses.Length <= 1)
        {
            return rawClasses;
        }

        bool anyOrdered = false;
        for (int i = 0; i < rawClasses.Length; i++)
        {
            if (rawClasses[i].IsValid && provider.TryGetPublicClassDeclarationOrder(rawClasses[i], out _))
            {
                anyOrdered = true;
                break;
            }
        }

        if (!anyOrdered)
        {
            return rawClasses;
        }

        var ordered = new StyleClassId[rawClasses.Length];
        var ranks = new int[rawClasses.Length];
        var unordered = new bool[rawClasses.Length];
        int count = 0;
        for (int i = 0; i < rawClasses.Length; i++)
        {
            StyleClassId cls = rawClasses[i];
            if (!cls.IsValid || !provider.HasPublicClass(cls))
            {
                continue;
            }

            bool dup = false;
            for (int j = 0; j < count; j++)
            {
                if (ordered[j] == cls)
                {
                    dup = true;
                    break;
                }
            }

            if (dup)
            {
                continue;
            }

            bool isUnordered = !provider.TryGetPublicClassDeclarationOrder(cls, out int declOrder);
            int insertAt = count;
            while (insertAt > 0 &&
                   ((unordered[insertAt - 1] && !isUnordered) ||
                    (unordered[insertAt - 1] == isUnordered && ranks[insertAt - 1] > declOrder)))
            {
                ordered[insertAt] = ordered[insertAt - 1];
                ranks[insertAt] = ranks[insertAt - 1];
                unordered[insertAt] = unordered[insertAt - 1];
                insertAt--;
            }

            ordered[insertAt] = cls;
            ranks[insertAt] = declOrder;
            unordered[insertAt] = isUnordered;
            count++;
        }

        if (count == ordered.Length)
        {
            return ordered;
        }

        var trimmed = new StyleClassId[count];
        Array.Copy(ordered, trimmed, count);
        return trimmed;
    }
}
