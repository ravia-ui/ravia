using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Application or per-window requested color scheme, kept independent of <see cref="DesignSystemId"/>.
/// </summary>
public enum ColorScheme : byte
{
    /// <summary>Follow the operating system's current <see cref="SystemColorScheme"/>.</summary>
    System = 0,

    /// <summary>Explicit light palette independent of OS preference.</summary>
    Light = 1,

    /// <summary>Explicit dark palette independent of OS preference.</summary>
    Dark = 2,
}

/// <summary>
/// Invalidation impact classification reported by design-system switches and rule applications (0 B GC).
/// </summary>
[Flags]
public enum StyleImpact : uint
{
    /// <summary>No visual or layout impact (strict no-op; schedules zero work).</summary>
    None = 0u,

    /// <summary>Pure semantic color-slot palette substitution eligible for O(1) cached GPU redraw.</summary>
    PaletteOnly = 1u << 0,

    /// <summary>Re-emission of paint, border-color, radius, or visual-FX descriptors without relayout.</summary>
    Paint = 1u << 1,

    /// <summary>Typography metric change (font size, weight, or line-height) requiring remeasurement and relayout.</summary>
    Metrics = 1u << 2,

    /// <summary>Geometry change (dimensions, padding, margin, gap, flex, border width) requiring Flexbox relayout.</summary>
    Layout = 1u << 3,

    /// <summary>Conservative full invalidation combining all impact channels.</summary>
    Full = PaletteOnly | Paint | Metrics | Layout,
}

/// <summary>
/// Canonical style-origin precedence layer within each condition bucket (lowest to highest priority).
/// </summary>
public enum StyleOrigin : byte
{
    /// <summary>Control's own visual defaults (stripped when <c>Unstyled="true"</c>).</summary>
    VisualDefault = 0,

    /// <summary>Application global base rule for the target (e.g., <c>Button { ... }</c>).</summary>
    GlobalBase = 1,

    /// <summary>Placement <c>@scope</c> rule applied outer-to-inner (e.g., <c>@scope editor { Button { ... } }</c>).</summary>
    Scope = 2,

    /// <summary>Selected named variant rule (e.g., <c>Button.primary { ... }</c>).</summary>
    Variant = 3,

    /// <summary>Direct public stylesheet class referenced in Razor markup (e.g., <c>Class="surface"</c>).</summary>
    PublicClass = 4,

    /// <summary>Local Tailwind utility <c>Class</c> patch on the element or component call site.</summary>
    LocalClass = 5,

    /// <summary>Explicit local <c>Style</c> / <see cref="StyleOverride"/> patch on the call site.</summary>
    LocalStyle = 6,

    /// <summary>Accessibility, touch target minima, contrast, and renderer capability fallback applied last.</summary>
    Safety = 7,
}

/// <summary>Interactive condition bucket evaluated in standard LVHFA precedence order.</summary>
public enum StyleConditionBucket : byte
{
    /// <summary>Unconditional base state.</summary>
    Base = 0,

    /// <summary>Pointer hover state (<c>hover:</c>).</summary>
    Hover = 1,

    /// <summary>Keyboard focus state (<c>focus:</c>).</summary>
    Focus = 2,

    /// <summary>Active / pressed state (<c>active:</c>).</summary>
    Active = 3,

    /// <summary>Disabled state (<c>disabled:</c>).</summary>
    Disabled = 4,
}

/// <summary>
/// Bitmask of simultaneously active interactive states evaluated in canonical LVHFA order
/// (<see cref="Hover"/> -&gt; <see cref="Focus"/> -&gt; <see cref="Active"/> -&gt; <see cref="Disabled"/>; 0 B GC).
/// </summary>
[Flags]
public enum StyleConditionFlags : byte
{
    /// <summary>Base state only (no interactive states active).</summary>
    None = 0,

    /// <summary>Pointer hover state (<c>hover:</c>).</summary>
    Hover = 1 << 0,

    /// <summary>Keyboard focus state (<c>focus:</c>).</summary>
    Focus = 1 << 1,

    /// <summary>Active / pressed state (<c>active:</c>).</summary>
    Active = 1 << 2,

    /// <summary>Disabled state (<c>disabled:</c>).</summary>
    Disabled = 1 << 3,
}

/// <summary>Zero-GC helpers converting <see cref="InteractionState"/> and <see cref="StyleConditionBucket"/> to <see cref="StyleConditionFlags"/>.</summary>
public static class StyleConditionFlagsHelper
{
    /// <summary>Builds <see cref="StyleConditionFlags"/> preserving all simultaneously active interaction states.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static StyleConditionFlags FromInteraction(in InteractionState interaction, bool isDisabled = false)
    {
        StyleConditionFlags flags = StyleConditionFlags.None;
        if (interaction.IsHovered)
        {
            flags |= StyleConditionFlags.Hover;
        }

        if (interaction.IsFocused)
        {
            flags |= StyleConditionFlags.Focus;
        }

        if (interaction.IsPressed)
        {
            flags |= StyleConditionFlags.Active;
        }

        if (isDisabled)
        {
            flags |= StyleConditionFlags.Disabled;
        }

        return flags;
    }

    /// <summary>Converts a single <see cref="StyleConditionBucket"/> into the corresponding <see cref="StyleConditionFlags"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static StyleConditionFlags FromBucket(StyleConditionBucket bucket) => bucket switch
    {
        StyleConditionBucket.Hover => StyleConditionFlags.Hover,
        StyleConditionBucket.Focus => StyleConditionFlags.Focus,
        StyleConditionBucket.Active => StyleConditionFlags.Active,
        StyleConditionBucket.Disabled => StyleConditionFlags.Disabled,
        _ => StyleConditionFlags.None,
    };

    /// <summary>Returns the highest-precedence active <see cref="StyleConditionBucket"/> in <paramref name="flags"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static StyleConditionBucket HighestBucket(StyleConditionFlags flags)
    {
        if ((flags & StyleConditionFlags.Disabled) != 0)
        {
            return StyleConditionBucket.Disabled;
        }

        if ((flags & StyleConditionFlags.Active) != 0)
        {
            return StyleConditionBucket.Active;
        }

        if ((flags & StyleConditionFlags.Focus) != 0)
        {
            return StyleConditionBucket.Focus;
        }

        if ((flags & StyleConditionFlags.Hover) != 0)
        {
            return StyleConditionBucket.Hover;
        }

        return StyleConditionBucket.Base;
    }
}

/// <summary>
/// Zero-GC value-type hook supplying local <c>Class</c> / <c>Style</c> overrides inside each evaluated
/// (<see cref="StyleConditionBucket"/>, <see cref="StyleBreakpointBucket"/>) cascade bucket.
/// Implement on a <c>struct</c> and pass to <see cref="ComponentStyleContext"/> generic overloads so JIT/NativeAOT
/// devirtualizes with 0 B GC and zero boxing.
/// </summary>
public interface ILocalStyleBuckets
{
    /// <summary>Merges any local override belonging to (<paramref name="condition"/>, <paramref name="breakpoint"/>) into <paramref name="target"/>.</summary>
    void ApplyLocalBucket(StyleConditionBucket condition, StyleBreakpointBucket breakpoint, ref StyleOverride target);
}

/// <summary>Responsive viewport breakpoint bucket evaluated in ascending mobile-first order.</summary>
public enum StyleBreakpointBucket : byte
{
    /// <summary>Unconditional (all viewports).</summary>
    None = 0,

    /// <summary>Small breakpoint (<c>sm:</c>, &gt;= 640 pt).</summary>
    Sm = 1,

    /// <summary>Medium breakpoint (<c>md:</c>, &gt;= 768 pt).</summary>
    Md = 2,

    /// <summary>Large breakpoint (<c>lg:</c>, &gt;= 1024 pt).</summary>
    Lg = 3,

    /// <summary>Extra-large breakpoint (<c>xl:</c>, &gt;= 1280 pt).</summary>
    Xl = 4,
}

/// <summary>
/// Zero-GC lookup key identifying one rule slot in an <see cref="IStyleProvider"/> table.
/// </summary>
public readonly record struct StyleRuleLookupKey(
    StyleTargetId Target,
    StylePartId Part = default,
    StyleScopeId Scope = default,
    StyleVariantId Variant = default,
    StyleConditionBucket State = StyleConditionBucket.Base,
    StyleBreakpointBucket Breakpoint = StyleBreakpointBucket.None);

/// <summary>
/// Lazy Debug-only origin metadata returned on demand for the <c>E9a</c> Effective Style Inspector
/// (never allocated during steady-state frames or production builds).
/// </summary>
public readonly record struct StyleRuleDebugInfo(
    StyleOrigin Origin,
    StyleConditionBucket State,
    StyleBreakpointBucket Breakpoint,
    string? SourceFile,
    int Line,
    int Column,
    string? SelectorText);

/// <summary>
/// Compact value-type snapshot of up to <see cref="MaxDepth"/> (<c>8</c>) nested visual placement
/// scopes ordered outer-to-inner, carrying a deterministic 64-bit fingerprint for memoization (0 B GC).
/// </summary>
public readonly struct StyleScopeChain : IEquatable<StyleScopeChain>
{
    /// <summary>Maximum number of nested <see cref="StyleScopeId"/> entries retained in a chain.</summary>
    public const int MaxDepth = 8;

    /// <summary>Empty scope chain with depth <c>0</c> and fingerprint <c>0</c>.</summary>
    public static readonly StyleScopeChain Empty;

    private readonly StyleScopeId _s0;
    private readonly StyleScopeId _s1;
    private readonly StyleScopeId _s2;
    private readonly StyleScopeId _s3;
    private readonly StyleScopeId _s4;
    private readonly StyleScopeId _s5;
    private readonly StyleScopeId _s6;
    private readonly StyleScopeId _s7;

    /// <summary>Number of active scopes (<c>0..8</c>).</summary>
    public readonly byte Count;

    /// <summary>True when a push exceeded <see cref="MaxDepth"/> and saturated deterministically.</summary>
    public readonly bool Overflowed;

    /// <summary>Deterministic 64-bit FNV-1a fingerprint of the ordered scope stack (<c>0</c> when empty).</summary>
    public readonly ulong Fingerprint;

    internal StyleScopeChain(
        byte count,
        bool overflowed,
        ulong fingerprint,
        StyleScopeId s0,
        StyleScopeId s1,
        StyleScopeId s2,
        StyleScopeId s3,
        StyleScopeId s4,
        StyleScopeId s5,
        StyleScopeId s6,
        StyleScopeId s7)
    {
        Count = count;
        Overflowed = overflowed;
        Fingerprint = fingerprint;
        _s0 = s0;
        _s1 = s1;
        _s2 = s2;
        _s3 = s3;
        _s4 = s4;
        _s5 = s5;
        _s6 = s6;
        _s7 = s7;
    }

    /// <summary>True when zero placement scopes are active.</summary>
    public bool IsEmpty => Count == 0;

    /// <summary>Returns the <paramref name="index"/>-th active scope from outermost (<c>0</c>) to innermost (<c>Count - 1</c>).</summary>
    public StyleScopeId this[int index] => index switch
    {
        0 when Count > 0 => _s0,
        1 when Count > 1 => _s1,
        2 when Count > 2 => _s2,
        3 when Count > 3 => _s3,
        4 when Count > 4 => _s4,
        5 when Count > 5 => _s5,
        6 when Count > 6 => _s6,
        7 when Count > 7 => _s7,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    /// <summary>
    /// Returns a new <see cref="StyleScopeChain"/> with <paramref name="scopeId"/> appended;
    /// invalid (<c>None</c>) scopes return <c>this</c> unchanged, and depths beyond <see cref="MaxDepth"/>
    /// saturate cleanly with <see cref="Overflowed"/> set to <c>true</c> (0 B GC).
    /// </summary>
    public StyleScopeChain Push(StyleScopeId scopeId)
    {
        if (!scopeId.IsValid)
        {
            return this;
        }

        if (Count >= MaxDepth)
        {
            return Overflowed
                ? this
                : new StyleScopeChain(Count, overflowed: true, Fingerprint, _s0, _s1, _s2, _s3, _s4, _s5, _s6, _s7);
        }

        ulong nextFp = StyleIdentityHash.CombineScope(Fingerprint, scopeId.Value);
        return Count switch
        {
            0 => new StyleScopeChain(1, Overflowed, nextFp, scopeId, _s1, _s2, _s3, _s4, _s5, _s6, _s7),
            1 => new StyleScopeChain(2, Overflowed, nextFp, _s0, scopeId, _s2, _s3, _s4, _s5, _s6, _s7),
            2 => new StyleScopeChain(3, Overflowed, nextFp, _s0, _s1, scopeId, _s3, _s4, _s5, _s6, _s7),
            3 => new StyleScopeChain(4, Overflowed, nextFp, _s0, _s1, _s2, scopeId, _s4, _s5, _s6, _s7),
            4 => new StyleScopeChain(5, Overflowed, nextFp, _s0, _s1, _s2, _s3, scopeId, _s5, _s6, _s7),
            5 => new StyleScopeChain(6, Overflowed, nextFp, _s0, _s1, _s2, _s3, _s4, scopeId, _s6, _s7),
            6 => new StyleScopeChain(7, Overflowed, nextFp, _s0, _s1, _s2, _s3, _s4, _s5, scopeId, _s7),
            _ => new StyleScopeChain(8, Overflowed, nextFp, _s0, _s1, _s2, _s3, _s4, _s5, _s6, scopeId),
        };
    }

    /// <inheritdoc />
    public bool Equals(StyleScopeChain other)
    {
        if (Count != other.Count || Overflowed != other.Overflowed || Fingerprint != other.Fingerprint)
        {
            return false;
        }

        for (int i = 0; i < Count; i++)
        {
            if (this[i].Value != other[i].Value)
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StyleScopeChain other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Count, Overflowed, Fingerprint);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(StyleScopeChain left, StyleScopeChain right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(StyleScopeChain left, StyleScopeChain right) => !left.Equals(right);
}

/// <summary>
/// Zero-GC, reflection-free immutable design-system style provider contract.
/// Lookup methods mutate a caller-owned <see cref="StyleOverride"/> accumulator in place so misses
/// copy <c>0</c> bytes and multi-layer merges avoid repeated large-struct return copies.
/// </summary>
public interface IStyleProvider
{
    /// <summary>Canonical normalized identifier of this design system (e.g., <see cref="DesignSystemId.Default"/>).</summary>
    DesignSystemId Id { get; }

    /// <summary>Human-readable system name (setup/diagnostics metadata only; never allocated per frame).</summary>
    string Name { get; }

    /// <summary>Monotonic provider version bumped on valid Debug Hot Reload edits.</summary>
    uint Version { get; }

    /// <summary>Fast O(1) check indicating whether this provider defines any rule for <paramref name="target"/>.</summary>
    bool HasTarget(StyleTargetId target);

    /// <summary>Fast O(1) check indicating whether this provider defines the public Razor class <paramref name="classId"/>.</summary>
    bool HasPublicClass(StyleClassId classId);

    /// <summary>
    /// Applies the rule matching <paramref name="key"/> onto <paramref name="target"/> in place and
    /// ORs its <see cref="StyleImpact"/> into <paramref name="impact"/> (0 B GC; 0 B copied on miss).
    /// </summary>
    bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact);

    /// <summary>
    /// Applies a public stylesheet class (<paramref name="classId"/>) matching (<paramref name="state"/>,
    /// <paramref name="breakpoint"/>) onto <paramref name="target"/> in place (0 B GC; 0 B copied on miss).
    /// </summary>
    bool TryApplyPublicClass(
        StyleClassId classId,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint,
        ref StyleOverride target,
        ref StyleImpact impact);

    /// <summary>
    /// Optional lazy Debug-only origin metadata lookup for the <c>E9a</c> Effective Style Inspector
    /// (default no-op returning <c>false</c> in production builds).
    /// </summary>
    bool TryGetDebugMetadata(in StyleRuleLookupKey key, out StyleRuleDebugInfo info)
    {
        _ = key;
        info = default;
        return false;
    }

    /// <summary>
    /// Optional stylesheet declaration order index for <paramref name="classId"/> (<c>0</c>-based,
    /// ascending in stylesheet source order) so multi-class resolution matches CSS source-order precedence
    /// across custom and wrapper <see cref="IStyleProvider"/> implementations (0 B GC).
    /// Implementations returning <c>false</c> fall back to attribute order.
    /// </summary>
    bool TryGetPublicClassDeclarationOrder(StyleClassId classId, out int declarationOrder)
    {
        _ = classId;
        declarationOrder = int.MaxValue;
        return false;
    }

    /// <summary>Optional system-specific Light <see cref="ThemePalette"/> override (or <c>null</c> to keep app Light palette).</summary>
    ThemePalette? LightPaletteOverride => null;

    /// <summary>Optional system-specific Dark <see cref="ThemePalette"/> override (or <c>null</c> to keep app Dark palette).</summary>
    ThemePalette? DarkPaletteOverride => null;
}
