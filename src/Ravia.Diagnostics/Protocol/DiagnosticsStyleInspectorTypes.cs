using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>
/// Outcome status of an individual candidate style declaration evaluated by
/// <see cref="EffectiveStyleInspector"/>.
/// </summary>
public enum StyleDeclarationStatus : byte
{
    /// <summary>This declaration won the cascade and produced the property's effective value.</summary>
    Applied = 0,

    /// <summary>This declaration was superseded by a higher-precedence or later-bucket declaration.</summary>
    Overridden = 1,

    /// <summary>This declaration was omitted because <c>Unstyled="true"</c> stripped visual defaults and target rules.</summary>
    StrippedByUnstyled = 2,

    /// <summary>This declaration was omitted or degraded due to missing <see cref="RenderCapabilities"/> or accessibility preferences.</summary>
    SkippedByCapability = 3,

    /// <summary>This declaration was an implicit fallback or inactive-effect tint that did not overwrite an active channel.</summary>
    IgnoredFallback = 4,
}

/// <summary>
/// Classification of a forced platform, accessibility, or renderer safety adjustment applied last
/// during effective style inspection.
/// </summary>
public enum StyleSafetyAdjustmentKind : byte
{
    /// <summary>Automatic keyboard/accessibility focus ring preserved via <see cref="FocusRingMode"/>.</summary>
    FocusRing = 0,

    /// <summary>Interactive control dimensions fell below the <c>44×44 pt</c> accessible minimum touch target.</summary>
    TouchTargetMinimum = 1,

    /// <summary>OS high-contrast or inverted-colors mode active.</summary>
    HighContrast = 2,

    /// <summary>Translucent backdrop/glass degraded to an opaque fill due to reduced transparency or high contrast.</summary>
    ReducedTransparencyFallback = 3,

    /// <summary>GPU-only visual effect degraded or skipped because its <see cref="RenderCapabilities"/> bit was unavailable.</summary>
    CapabilityFallback = 4,

    /// <summary>Time-varying visual effect animation frozen due to reduced motion or low-power mode.</summary>
    ReducedMotionFreeze = 5,
}

/// <summary>
/// Active design system, provider metadata, and independent color scheme state captured during
/// effective style inspection.
/// </summary>
/// <param name="DesignSystemId">Normalized 64-bit <see cref="DesignSystemId"/> value (<c>0</c> when no provider is active).</param>
/// <param name="DesignSystemName">Human-readable design system name (<c>"None"</c> when no provider is active).</param>
/// <param name="ProviderVersion">Monotonic active <see cref="IStyleProvider.Version"/> (<c>0</c> when no provider is active).</param>
/// <param name="HasDebugMetadata"><c>true</c> when Debug origin metadata (<see cref="StyleRuleDebugInfo"/>) is available on the active provider.</param>
/// <param name="RequestedColorScheme">Requested <see cref="ColorScheme"/> (<c>System</c>, <c>Light</c>, or <c>Dark</c>).</param>
/// <param name="EffectiveColorScheme">Resolved <see cref="SystemColorScheme"/> (<c>Light</c> or <c>Dark</c>).</param>
/// <param name="InheritsSystem"><c>true</c> when the inspected window inherits the application default design system.</param>
/// <param name="InheritsColorScheme"><c>true</c> when the inspected window inherits the application default color scheme.</param>
/// <param name="HasLightPaletteOverride"><c>true</c> when the active provider supplies a custom Light <see cref="ThemePalette"/>.</param>
/// <param name="HasDarkPaletteOverride"><c>true</c> when the active provider supplies a custom Dark <see cref="ThemePalette"/>.</param>
public sealed record DiagnosticsStyleSystemInfo(
    ulong DesignSystemId,
    string DesignSystemName,
    uint ProviderVersion,
    bool HasDebugMetadata,
    ColorScheme RequestedColorScheme,
    SystemColorScheme EffectiveColorScheme,
    bool InheritsSystem,
    bool InheritsColorScheme,
    bool HasLightPaletteOverride,
    bool HasDarkPaletteOverride);

/// <summary>
/// Single entry in the inspected element's outer-to-inner visual placement <see cref="StyleScopeChain"/>.
/// </summary>
/// <param name="ScopeId">64-bit <see cref="StyleScopeId"/> value.</param>
/// <param name="ScopeName">Optional human-readable scope name (e.g., <c>"editor"</c>).</param>
/// <param name="Depth">Zero-based nesting depth (<c>0</c> = outermost scope).</param>
public sealed record DiagnosticsStyleScopeEntry(
    ulong ScopeId,
    string? ScopeName,
    int Depth);

/// <summary>
/// Single winning, overridden, stripped, capability-skipped, or ignored-fallback declaration
/// recorded for one resolved style property.
/// </summary>
public sealed record DiagnosticsStyleDeclaration
{
    /// <summary>Monotonic zero-based evaluation order across the cascade.</summary>
    public int CascadeOrder { get; init; }

    /// <summary>Precedence origin layer that contributed this declaration.</summary>
    public StyleOrigin Origin { get; init; }

    /// <summary>Interactive condition bucket in which this declaration was evaluated.</summary>
    public StyleConditionBucket State { get; init; }

    /// <summary>Responsive breakpoint bucket in which this declaration was evaluated.</summary>
    public StyleBreakpointBucket Breakpoint { get; init; }

    /// <summary>Deterministic human-readable formatted value (e.g., <c>"20px"</c>, <c>"#FFFFFF20"</c>, <c>"none (cleared)"</c>).</summary>
    public required string FormattedValue { get; init; }

    /// <summary><c>true</c> when this declaration represents an explicit reset/clear (<c>border-0</c>, <c>backdrop-glass-none</c>, etc.).</summary>
    public bool IsExplicitClear { get; init; }

    /// <summary>Cascade outcome status of this declaration.</summary>
    public StyleDeclarationStatus Status { get; init; }

    /// <summary>Optional human-readable explanation when <see cref="Status"/> is not <see cref="StyleDeclarationStatus.Applied"/>.</summary>
    public string? Reason { get; init; }

    /// <summary>Associated <see cref="StyleScopeId"/> value when <see cref="Origin"/> is scoped (<c>0</c> otherwise).</summary>
    public ulong ScopeId { get; init; }

    /// <summary>Optional human-readable scope name when scoped.</summary>
    public string? ScopeName { get; init; }

    /// <summary>Associated <see cref="StyleVariantId"/> value when <see cref="Origin"/> is variant-qualified (<c>0</c> otherwise).</summary>
    public ulong VariantId { get; init; }

    /// <summary>Optional human-readable variant name when variant-qualified.</summary>
    public string? VariantName { get; init; }

    /// <summary>Associated <see cref="StyleClassId"/> value when <see cref="Origin"/> is <see cref="StyleOrigin.PublicClass"/> (<c>0</c> otherwise).</summary>
    public ulong ClassId { get; init; }

    /// <summary>Optional human-readable public stylesheet class name.</summary>
    public string? ClassName { get; init; }

    /// <summary>Lazy Debug-only source stylesheet path (<c>null</c> in Release or when debug metadata is unavailable).</summary>
    public string? SourceFile { get; init; }

    /// <summary>Lazy Debug-only 1-based source line (<c>0</c> when unavailable).</summary>
    public int Line { get; init; }

    /// <summary>Lazy Debug-only 1-based source column (<c>0</c> when unavailable).</summary>
    public int Column { get; init; }

    /// <summary>Lazy Debug-only selector text (e.g., <c>"@scope editor { Button }"</c> or <c>"diagnostics.setStyleOverride"</c>).</summary>
    public string? SelectorText { get; init; }
}

/// <summary>
/// Effective resolved value, winning declaration, and discarded layer history for one style property.
/// </summary>
/// <param name="PropertyName">Canonical kebab-case property name (aligned verbatim with <see cref="StyleResolver"/>).</param>
/// <param name="EffectiveValue">Formatted effective value after cascade resolution and safety adjustments.</param>
/// <param name="HasSafetyOverride"><c>true</c> when a <see cref="StyleOrigin.Safety"/> adjustment modified or degraded this property.</param>
/// <param name="Winner">Winning declaration, or <c>null</c> when all declarations were stripped by <c>Unstyled</c>, skipped by capability, or ignored as fallbacks.</param>
/// <param name="Discarded">Non-winning declarations ordered highest-precedence discarded first (descending <see cref="DiagnosticsStyleDeclaration.CascadeOrder"/>).</param>
public sealed record DiagnosticsStylePropertyEntry(
    string PropertyName,
    string EffectiveValue,
    bool HasSafetyOverride,
    DiagnosticsStyleDeclaration? Winner,
    DiagnosticsStyleDeclaration[] Discarded);

/// <summary>
/// Single forced accessibility, focus, touch-target, contrast, or renderer-capability safety adjustment.
/// </summary>
/// <param name="Kind">Classification of the forced safety adjustment.</param>
/// <param name="PropertyName">Primary affected property or logical surface (e.g., <c>"backdrop-glass"</c>, <c>"focus-ring"</c>, <c>"touch-target"</c>).</param>
/// <param name="Summary">Human-readable description of why the safety rule applied.</param>
/// <param name="AdjustedValue">Optional effective/substituted value after safety enforcement.</param>
/// <param name="OriginalValue">Optional original value before safety enforcement.</param>
public sealed record DiagnosticsStyleSafetyAdjustment(
    StyleSafetyAdjustmentKind Kind,
    string PropertyName,
    string Summary,
    string? AdjustedValue = null,
    string? OriginalValue = null);

/// <summary>
/// Complete effective style cascade inspection snapshot returned by <see cref="EffectiveStyleInspector.Inspect(EffectiveStyleInspectionRequest)"/>
/// and <c>diagnostics.inspectEffectiveStyle</c>.
/// </summary>
public sealed record DiagnosticsEffectiveStyleInspection
{
    /// <summary>Active design system, version, debug-metadata availability, and color scheme info.</summary>
    public required DiagnosticsStyleSystemInfo DesignSystem { get; init; }

    /// <summary>64-bit <see cref="StyleTargetId"/> inspected (<c>0</c> if unset).</summary>
    public ulong TargetId { get; init; }

    /// <summary>Human-readable target name (e.g., <c>"Button"</c>, <c>"Acme/Meter"</c>), when known.</summary>
    public string? TargetName { get; init; }

    /// <summary>64-bit <see cref="StylePartId"/> inspected (<c>0</c> for root).</summary>
    public ulong PartId { get; init; }

    /// <summary>Human-readable published part name (e.g., <c>"fill"</c>, <c>"thumb"</c>), when inspecting a part.</summary>
    public string? PartName { get; init; }

    /// <summary>64-bit selected <see cref="StyleVariantId"/> (<c>0</c> when none).</summary>
    public ulong VariantId { get; init; }

    /// <summary>Human-readable selected variant name (e.g., <c>"primary"</c>), when known.</summary>
    public string? VariantName { get; init; }

    /// <summary><c>true</c> when <c>Unstyled="true"</c> stripped visual defaults and target rules.</summary>
    public bool IsUnstyled { get; init; }

    /// <summary>Active simultaneous interactive condition flags evaluated.</summary>
    public StyleConditionFlags ActiveConditions { get; init; }

    /// <summary>Active responsive viewport breakpoint bucket evaluated.</summary>
    public StyleBreakpointBucket ActiveBreakpoint { get; init; }

    /// <summary>Combined <see cref="StyleImpact"/> accumulated strictly from applied provider rules and public classes.</summary>
    public StyleImpact CombinedImpact { get; init; }

    /// <summary>Separate <see cref="StyleImpact"/> classified from applied local overrides.</summary>
    public StyleImpact LocalImpact { get; init; }

    /// <summary>Active visual placement <see cref="StyleScopeChain"/> ordered outer-to-inner.</summary>
    public DiagnosticsStyleScopeEntry[] ScopeChain { get; init; } = Array.Empty<DiagnosticsStyleScopeEntry>();

    /// <summary><c>true</c> when the scope chain saturated beyond <see cref="StyleScopeChain.MaxDepth"/> (<c>8</c>).</summary>
    public bool ScopeChainOverflowed { get; init; }

    /// <summary>Deterministic 64-bit FNV-1a fingerprint of <see cref="ScopeChain"/>.</summary>
    public ulong ScopeChainFingerprint { get; init; }

    /// <summary>Raw <see cref="RenderCapabilities"/> bitmask active during inspection.</summary>
    public uint ActiveCapabilitiesMask { get; init; }

    /// <summary>Active rendering backend (<c>HardwareGpu</c>, <c>SystemSoftwareGpu</c>, or <c>BuiltInCpu</c>).</summary>
    public RaviaRendererBackendKind ActiveBackend { get; init; }

    /// <summary><c>true</c> when this inspection was anchored to a live mounted <see cref="ElementNode"/>.</summary>
    public bool HasLiveNode { get; init; }

    /// <summary>Live <see cref="FrameArena"/> node index when <see cref="HasLiveNode"/> is <c>true</c>.</summary>
    public uint? LiveNodeIndex { get; init; }

    /// <summary>Owning <see cref="ComponentId"/> value when anchored to a live node.</summary>
    public uint OwnerComponentId { get; init; }

    /// <summary>Owning <see cref="ElementNode.StableKey"/> when anchored to a live node.</summary>
    public uint OwnerStableKey { get; init; }

    /// <summary>
    /// 64-bit <see cref="StyleTargetId"/> of the owning styled component when anchored to a live node
    /// (<c>0</c> when the owning component does not declare a <see cref="RaviaComponent.StyleTarget"/>).
    /// Useful when inspecting an inner part (such as a control's clickable header or input) that does
    /// not itself receive the control's root rules.
    /// </summary>
    public ulong OwnerStyleTargetId { get; init; }

    /// <summary>
    /// Human-readable style target name of the owning styled component (e.g., <c>"Ravia.Controls/AccordionItem"</c>),
    /// when known.
    /// </summary>
    public string? OwnerStyleTargetName { get; init; }

    /// <summary>
    /// Active-arena node index that received the owning styled component's resolved root style,
    /// allowing callers inspecting an inner part or <c>TestId</c> node to navigate directly to the styled root.
    /// </summary>
    public uint? StyledRootNodeIndex { get; init; }

    /// <summary>Laid-out logical bounds of the live node, when available.</summary>
    public UiRect? LayoutBounds { get; init; }

    /// <summary>Compile-time <c>.ravia</c> source location of the live element, when available.</summary>
    public DiagnosticsSourceInfo? ElementSource { get; init; }

    /// <summary>
    /// Any tokens from a live element's <see cref="RaviaSourceLocation.RawClass"/> that were not recognized
    /// as public stylesheet classes or supported diagnostic Tailwind utilities (never silently dropped).
    /// </summary>
    public string[]? UnparsedRawClassTokens { get; init; }

    /// <summary>
    /// Live-node cascade inputs (<c>"scopes"</c>, <c>"variant"</c>, <c>"unstyled"</c>, <c>"visualDefaults"</c>)
    /// that cannot be read back from the mounted <see cref="ElementNode"/> and were not supplied by the caller,
    /// so default assumptions are explicitly surfaced rather than presented as observed runtime facts.
    /// </summary>
    public string[]? UnobservedLiveInputs { get; init; }

    /// <summary>Resolved per-property winning and discarded declarations sorted ordinally by property name.</summary>
    public DiagnosticsStylePropertyEntry[] Properties { get; init; } = Array.Empty<DiagnosticsStylePropertyEntry>();

    /// <summary>Forced accessibility, focus, touch-target, contrast, and capability fallback adjustments.</summary>
    public DiagnosticsStyleSafetyAdjustment[] SafetyAdjustments { get; init; } = Array.Empty<DiagnosticsStyleSafetyAdjustment>();

    /// <summary>Looks up the inspected entry for <paramref name="propertyName"/> using ordinal comparison.</summary>
    public bool TryGetProperty(string propertyName, out DiagnosticsStylePropertyEntry? entry)
    {
        if (!string.IsNullOrEmpty(propertyName))
        {
            DiagnosticsStylePropertyEntry[] props = Properties;
            for (int i = 0; i < props.Length; i++)
            {
                if (string.Equals(props[i].PropertyName, propertyName, StringComparison.Ordinal))
                {
                    entry = props[i];
                    return true;
                }
            }
        }

        entry = null;
        return false;
    }
}

/// <summary>
/// Unified JSON-RPC 2.0 request parameters for <c>diagnostics.inspectEffectiveStyle</c>, supporting
/// live mounted <see cref="UiTarget"/> inspection, pure explicit cascade queries, or combined refinement.
/// </summary>
public sealed class DiagnosticsInspectEffectiveStyleParams
{
    /// <summary>Optional live UI target to resolve on the active <see cref="FrameArena"/>.</summary>
    public UiTarget? Target { get; init; }

    /// <summary>Optional explicit design system name to inspect (e.g., <c>"Glass"</c>); defaults to active host provider.</summary>
    public string? DesignSystemName { get; init; }

    /// <summary>Optional explicit 64-bit <see cref="DesignSystemId"/> value; must match <see cref="DesignSystemName"/> if both are supplied.</summary>
    public ulong? DesignSystemId { get; init; }

    /// <summary>
    /// Optional explicit target name: qualified names containing <c>'/'</c> (e.g., <c>"Acme/Meter"</c>) resolve via
    /// <see cref="StyleTargetId.ForQualified"/>; bare names (e.g., <c>"Button"</c>) resolve via <see cref="StyleTargetId.ForPrimitive"/>.
    /// </summary>
    public string? TargetName { get; init; }

    /// <summary>Optional explicit 64-bit <see cref="StyleTargetId"/>; must match <see cref="TargetName"/> if both are supplied.</summary>
    public ulong? TargetId { get; init; }

    /// <summary>Optional published <c>@part</c> name (e.g., <c>"fill"</c>, <c>"thumb"</c>).</summary>
    public string? PartName { get; init; }

    /// <summary>Optional explicit 64-bit <see cref="StylePartId"/>; must match <see cref="PartName"/> if both are supplied.</summary>
    public ulong? PartId { get; init; }

    /// <summary>Optional ordered outer-to-inner <c>@scope</c> names (e.g., <c>["sidebar", "editor"]</c>).</summary>
    public string[]? ScopeNames { get; init; }

    /// <summary>Optional ordered outer-to-inner 64-bit <see cref="StyleScopeId"/> values; must match <see cref="ScopeNames"/> if both are supplied.</summary>
    public ulong[]? ScopeIds { get; init; }

    /// <summary>Optional selected style variant name (e.g., <c>"primary"</c>).</summary>
    public string? VariantName { get; init; }

    /// <summary>Optional explicit 64-bit <see cref="StyleVariantId"/>; must match <see cref="VariantName"/> if both are supplied.</summary>
    public ulong? VariantId { get; init; }

    /// <summary>When <c>true</c>, evaluates the cascade with <c>Unstyled="true"</c> stripping visual defaults and target rules (<c>null</c> when omitted by caller).</summary>
    public bool? IsUnstyled { get; init; }

    /// <summary>Optional ordered public stylesheet class names referenced on a root element (disallowed when inspecting a part).</summary>
    public string[]? PublicClassNames { get; init; }

    /// <summary>Optional ordered 64-bit <see cref="StyleClassId"/> values; must match <see cref="PublicClassNames"/> if both are supplied.</summary>
    public ulong[]? PublicClassIds { get; init; }

    /// <summary>Optional local Tailwind <c>Class</c> utility string (supports conditional prefixes such as <c>hover:</c> and <c>md:</c>).</summary>
    public string? LocalClassTailwind { get; init; }

    /// <summary>Optional structured local <c>Style</c> override patch.</summary>
    public StyleOverridePatch? LocalStylePatch { get; init; }

    /// <summary>Optional component visual-defaults override patch.</summary>
    public StyleOverridePatch? VisualDefaultsPatch { get; init; }

    /// <summary>Optional explicit active interactive condition flags (when omitted on a live target, seeded from live interaction &amp; accessibility state).</summary>
    public StyleConditionFlags? ActiveConditions { get; init; }

    /// <summary>Optional explicit responsive breakpoint bucket (defaults to the active <see cref="FrameArena.ActiveBreakpoints"/>).</summary>
    public StyleBreakpointBucket? Breakpoint { get; init; }

    /// <summary>When <c>true</c> (default), includes any active transient <c>diagnostics.setStyleOverride</c> patch on the live target.</summary>
    public bool IncludeLiveOverrides { get; init; } = true;

    /// <summary>Optional override for interactive hit-target classification (for touch-target safety checks).</summary>
    public bool? OverrideIsInteractive { get; init; }

    /// <summary>Optional override for live focus state.</summary>
    public bool? OverrideIsFocused { get; init; }

    /// <summary>Optional override for keyboard/accessibility focus provenance (for <see cref="FocusRingMode.KeyboardOnly"/>).</summary>
    public bool? OverrideIsKeyboardFocus { get; init; }
}
