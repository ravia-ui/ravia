using System.Globalization;
using System.Text.Unicode;
using Acme.Controls;

namespace Ravia.Samples.M16.LaneE;

public sealed partial class LaneEShowcasePage
{
    private const int MaxInspectorLines = 15;
    private const int LineBufferCapacityBytes = 192;
    private const int MaxInspectorLayers = 5;
    private const ushort CustomColorSlotStart = 24;
    private const ushort BrandColorSlot = 24;
    private const ushort OnBrandColorSlot = 26;

    private readonly struct SafetyDegradationResult
    {
        public readonly bool GlassDegraded;
        public readonly bool BlurDegraded;
        public readonly bool InnerShadowSkipped;
        public readonly bool SafetyBgSubstituted;
        public readonly ColorToken SafetyBgFallbackToken;

        public SafetyDegradationResult(
            bool glassDegraded,
            bool blurDegraded,
            bool innerShadowSkipped,
            bool safetyBgSubstituted,
            ColorToken safetyBgFallbackToken)
        {
            GlassDegraded = glassDegraded;
            BlurDegraded = blurDegraded;
            InnerShadowSkipped = innerShadowSkipped;
            SafetyBgSubstituted = safetyBgSubstituted;
            SafetyBgFallbackToken = safetyBgFallbackToken;
        }
    }

    private enum InspectedPropertyKind : byte
    {
        PaddingLeft = 0,
        PaddingTop = 1,
        Background = 2,
        BorderWidth = 3,
        BackdropGlass = 4,
        InnerShadow = 5,
    }

    private enum DiscardedStatusKind : byte
    {
        Overridden = 0,
        StrippedByUnstyled = 1,
        SkippedByCapability = 2,
    }

    private readonly struct InspectorLayer
    {
        public readonly StyleOverride Patch;
        public readonly StyleOrigin Origin;
        public readonly StyleConditionBucket State;
        public readonly StyleRuleDebugInfo DebugInfo;
        public readonly bool HasDebugInfo;
        public readonly bool IsStrippedByUnstyled;

        public InspectorLayer(
            in StyleOverride patch,
            StyleOrigin origin,
            StyleConditionBucket state,
            in StyleRuleDebugInfo debugInfo,
            bool hasDebugInfo,
            bool isStrippedByUnstyled)
        {
            Patch = patch;
            Origin = origin;
            State = state;
            DebugInfo = debugInfo;
            HasDebugInfo = hasDebugInfo;
            IsStrippedByUnstyled = isStrippedByUnstyled;
        }
    }

    private ref struct Utf8LineWriter
    {
        private readonly Span<byte> _dest;
        private int _pos;

        public Utf8LineWriter(Span<byte> dest)
        {
            _dest = dest;
            _pos = 0;
        }

        public readonly int Length => _pos;

        public void Append(ReadOnlySpan<byte> utf8)
        {
            int remaining = _dest.Length - _pos;
            if (remaining <= 0 || utf8.IsEmpty)
            {
                return;
            }

            int toCopy = Math.Min(remaining, utf8.Length);
            utf8[..toCopy].CopyTo(_dest[_pos..]);
            _pos += toCopy;
        }

        public void AppendUtf16(ReadOnlySpan<char> text)
        {
            int remaining = _dest.Length - _pos;
            if (remaining <= 0 || text.IsEmpty)
            {
                return;
            }

            _ = Utf8.FromUtf16(text, _dest[_pos..], out _, out int written, replaceInvalidSequences: true);
            _pos += written;
        }

        public void AppendInt(int value)
        {
            if (value.TryFormat(_dest[_pos..], out int written, ReadOnlySpan<char>.Empty, CultureInfo.InvariantCulture))
            {
                _pos += written;
            }
        }

        public void AppendUInt(uint value)
        {
            if (value.TryFormat(_dest[_pos..], out int written, ReadOnlySpan<char>.Empty, CultureInfo.InvariantCulture))
            {
                _pos += written;
            }
        }

        public void AppendHex8(uint value)
        {
            if (value.TryFormat(_dest[_pos..], out int written, "X8".AsSpan(), CultureInfo.InvariantCulture))
            {
                _pos += written;
            }
        }

        public void AppendPx(float value)
        {
            if (value.TryFormat(_dest[_pos..], out int written, "0.#".AsSpan(), CultureInfo.InvariantCulture))
            {
                _pos += written;
            }

            Append("px"u8);
        }
    }

    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;

    private static readonly StyleOverride PaddingX20 = StyleOverride.Empty.WithPaddingX(20f);
    private static readonly StyleOverride ClearGlassAndBorder = StyleOverride.Empty.ClearBackdropGlass().WithBorderWidth(0f);
    private static readonly StyleOverride ClearInnerShadowOnly = StyleOverride.Empty.ClearInnerShadow();

#if DEBUG || RAVIA_DIAGNOSTICS
    private static readonly ImmutableStyleProvider[] ProvidersWithDebug =
    [
        CreateDefaultProvider(includeDebug: true),
        CreateGlassProvider(includeDebug: true),
        CreateCompactProvider(includeDebug: true),
    ];
#endif

    private static readonly ImmutableStyleProvider[] ProvidersNoDebug =
    [
        CreateDefaultProvider(includeDebug: false),
        CreateGlassProvider(includeDebug: false),
        CreateCompactProvider(includeDebug: false),
    ];

    // Page-owned pre-allocated buffers: 0 B GC across all 3 * 2 * 3 * 1024 unseen or repeated states.
    private readonly byte[][] _inspectorLines;
    private readonly int[] _inspectorLineLengths;
    private readonly bool[] _inspectorLineIsPrimary;
    private readonly InspectorLayer[] _scratchLayers;
    private int _inspectorLineCount;
    private uint _activeInspectorCacheKey = uint.MaxValue;

    private uint ComputeInspectorCacheKey()
    {
        uint key = (uint)Math.Clamp(_selectedSystemIndex, 0, 2);
        if (_effectiveColorScheme == SystemColorScheme.Dark)
        {
            key |= 1u << 2;
        }

        key |= ((uint)_requestedColorScheme & 3u) << 3;
        if (_useEditorScope) key |= 1u << 5;
        if (_usePrimaryVariant) key |= 1u << 6;
        if (_useLocalPx5) key |= 1u << 7;
        if (_useClearGlassAndBorder) key |= 1u << 8;
        if (_useClearInnerShadow) key |= 1u << 9;
        if (_useUnstyled) key |= 1u << 10;
        if (_simulateHover) key |= 1u << 11;
        if (_simulateFocus) key |= 1u << 12;
        if (_simulateReducedTransparencyCpu) key |= 1u << 13;
        if (_stripDebugMetadata) key |= 1u << 14;
        return key;
    }

    private ThemePalette GetActivePalette(ImmutableStyleProvider provider) =>
        _effectiveColorScheme == SystemColorScheme.Light
            ? (provider.LightPaletteOverride ?? ThemePalettes.Light)
            : (provider.DarkPaletteOverride ?? ThemePalettes.Dark);

    private static ColorToken ResolveCustomSlotTokenIfNeeded(ColorToken token, in ThemePalette palette) =>
        !token.IsLiteral && token.PaletteIndex >= CustomColorSlotStart
            ? ColorToken.FromHexRgba(palette.Resolve(token).ToHexRgba())
            : token;

    private SafetyDegradationResult EvaluateSafetyDegradation(in StyleOverride resolved, in ThemePalette activePalette)
    {
        // Compute exact safety & capability degradation matching EffectiveStyleInspector.Safety.cs (0 B GC).
        AccessibilityPreferences prefs = _simulateReducedTransparencyCpu
            ? new AccessibilityPreferences(prefersReducedTransparency: true)
            : AccessibilityPreferences.Default;
        RenderCapabilities caps = _simulateReducedTransparencyCpu
            ? RenderCapabilities.None
            : RenderCapabilities.StandardGpu;

        bool hasActiveGlass = resolved.HasFxPatch && (resolved.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0;
        bool hasActiveBlur = resolved.HasEffects &&
            (((resolved.Effects.Mask & NodeEffectPatchMask.BackdropBlur) != 0 && resolved.Effects.BackdropBlurPx > 0f) ||
             ((resolved.Effects.Mask & NodeEffectPatchMask.BackdropSaturation) != 0 && MathF.Abs(resolved.Effects.BackdropSaturation - 1f) > 1e-4f));
        bool forcedFallbackSolid = resolved.HasEffects &&
            (resolved.Effects.Mask & NodeEffectPatchMask.BackdropFallbackSolid) != 0 &&
            resolved.Effects.BackdropFallbackSolid;
        bool hasActiveInnerShadow = resolved.HasFxPatch && (resolved.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0;

        bool glassEnabled = hasActiveGlass &&
            !forcedFallbackSolid &&
            FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.LiquidGlass);
        bool blurEnabled = hasActiveBlur &&
            !forcedFallbackSolid &&
            FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.BackdropBlur);

        bool glassDegraded = hasActiveGlass && !glassEnabled;
        bool blurDegraded = hasActiveBlur && !blurEnabled;
        bool noBackdropRemains = (hasActiveGlass || hasActiveBlur) && !glassEnabled && !blurEnabled;
        bool innerShadowSkipped = hasActiveInnerShadow && (caps & RenderCapabilities.InnerShadow) == 0;

        bool safetyBgSubstituted = false;
        ColorToken safetyBgFallbackToken = default;
        if (noBackdropRemains)
        {
            ColorToken currentBg = (resolved.Mask & StyleOverrideMask.Background) != 0
                ? resolved.Values.Background
                : ColorToken.Transparent;
            if (!FxFallbackPolicy.IsOpaque(currentBg, in activePalette))
            {
                ColorToken explicitFallback = resolved.HasEffects &&
                    (resolved.Effects.Mask & NodeEffectPatchMask.BackdropFallbackColor) != 0
                    ? resolved.Effects.BackdropFallbackColor
                    : ColorToken.Transparent;
                safetyBgFallbackToken = FxFallbackPolicy.ResolveFallbackFill(
                    explicitFallback,
                    currentBg,
                    ColorToken.FromTheme(ThemeColorId.Surface),
                    in activePalette);
                safetyBgSubstituted = true;
            }
        }

        return new SafetyDegradationResult(
            glassDegraded,
            blurDegraded,
            innerShadowSkipped,
            safetyBgSubstituted,
            safetyBgFallbackToken);
    }

    private static StyleOverride ApplySafetyDegradation(in StyleOverride resolved, in SafetyDegradationResult safety)
    {
        StyleOverride effective = resolved;
        if (safety.SafetyBgSubstituted)
        {
            effective = effective.WithBackground(safety.SafetyBgFallbackToken);
        }

        if (safety.BlurDegraded)
        {
            effective = effective.WithBackdropBlur(0f);
        }
        else if (safety.GlassDegraded)
        {
            effective = effective.ClearBackdropGlass();
        }

        if (safety.InnerShadowSkipped)
        {
            effective = effective.ClearInnerShadow();
        }

        return effective;
    }

    private void RefreshInspectorSummaryCacheIfNeeded()
    {
        uint key = ComputeInspectorCacheKey();
        if (key == _activeInspectorCacheKey && _inspectorLineCount > 0)
        {
            return;
        }

        ImmutableStyleProvider provider = GetActiveInspectorProvider();
        ThemePalette activePalette = GetActivePalette(provider);

        int layerCount = CollectActiveInspectorLayers(provider);

        StyleScopeChain scopes = _useEditorScope ? StyleScopeChain.Empty.Push(EditorScope) : StyleScopeChain.Empty;
        StyleVariantId variant = _usePrimaryVariant ? PrimaryVariant : StyleVariantId.None;
        StyleConditionFlags conditions = StyleConditionFlags.None;
        if (_simulateHover)
        {
            conditions |= StyleConditionFlags.Hover;
        }

        if (_simulateFocus)
        {
            conditions |= StyleConditionFlags.Focus;
        }

        StyleOverride localOverride = BuildLocalOverride();
        var ctx = new ComponentStyleContext(provider, ButtonTarget, variant, _useUnstyled, conditions, StyleBreakpointBucket.None, in scopes);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in localOverride, StyleClassId.None, out _);

        SafetyDegradationResult safety = EvaluateSafetyDegradation(in resolved, in activePalette);
        bool glassDegraded = safety.GlassDegraded;
        bool blurDegraded = safety.BlurDegraded;
        bool innerShadowSkipped = safety.InnerShadowSkipped;
        bool safetyBgSubstituted = safety.SafetyBgSubstituted;
        ColorToken safetyBgFallbackToken = safety.SafetyBgFallbackToken;

        int line = 0;

        // Line 0: Header
        {
            var w = new Utf8LineWriter(_inspectorLines[line]);
            w.Append("System: "u8);
            w.AppendUtf16(provider.Name.AsSpan());
            w.Append(" v"u8);
            w.AppendUInt(provider.Version);
            w.Append(" | Scheme: "u8);
            w.Append(_effectiveColorScheme == SystemColorScheme.Light ? "Light"u8 : "Dark"u8);
            w.Append(" | DebugMeta: "u8);
            w.Append(provider.HasDebugMetadata ? "yes"u8 : "no (stripped)"u8);
            w.Append(" | Scope: "u8);
            w.Append(_useEditorScope ? "editor"u8 : "(none)"u8);
            w.Append(" | Unstyled: "u8);
            w.Append(_useUnstyled ? "true"u8 : "false"u8);
            CommitLine(line++, w.Length, isPrimary: true);
        }

        // Release / stripped-metadata notice (emitted whenever provider carries no debug metadata).
        if (!provider.HasDebugMetadata && line < MaxInspectorLines - 1)
        {
            var w = new Utf8LineWriter(_inspectorLines[line]);
            w.Append("Debug metadata stripped — source file locations omitted (layers & values shown)"u8);
            CommitLine(line++, w.Length, isPrimary: false);
        }

        // Key property winner & discarded lines matching EffectiveStyleInspector verbatim (0 B GC).
        for (int p = 0; p <= (int)InspectedPropertyKind.InnerShadow && line < MaxInspectorLines - 1; p++)
        {
            var prop = (InspectedPropertyKind)p;
            int winnerIdx = -1;
            int topDiscardedIdx = -1;
            DiscardedStatusKind topDiscardedStatus = DiscardedStatusKind.Overridden;
            int discardedCount = 0;

            for (int l = 0; l < layerCount; l++)
            {
                if (!LayerTouchesProperty(in _scratchLayers[l].Patch, prop))
                {
                    continue;
                }

                if (_scratchLayers[l].IsStrippedByUnstyled)
                {
                    topDiscardedIdx = l;
                    topDiscardedStatus = DiscardedStatusKind.StrippedByUnstyled;
                    discardedCount++;
                    continue;
                }

                if (winnerIdx >= 0)
                {
                    topDiscardedIdx = winnerIdx;
                    topDiscardedStatus = DiscardedStatusKind.Overridden;
                    discardedCount++;
                }

                winnerIdx = l;
            }

            bool isSafetyBgWinner = prop == InspectedPropertyKind.Background && safetyBgSubstituted;
            bool isGlassCapabilityDemoted = prop == InspectedPropertyKind.BackdropGlass && glassDegraded && winnerIdx >= 0;
            bool isInnerShadowCapabilityDemoted = prop == InspectedPropertyKind.InnerShadow && innerShadowSkipped && winnerIdx >= 0;

            if (isSafetyBgWinner)
            {
                if (winnerIdx >= 0)
                {
                    topDiscardedIdx = winnerIdx;
                    topDiscardedStatus = DiscardedStatusKind.Overridden;
                    discardedCount++;
                    winnerIdx = -1;
                }
            }
            else if (isGlassCapabilityDemoted || isInnerShadowCapabilityDemoted)
            {
                topDiscardedIdx = winnerIdx;
                topDiscardedStatus = DiscardedStatusKind.SkippedByCapability;
                discardedCount++;
                winnerIdx = -1;
            }

            if (!isSafetyBgWinner && winnerIdx < 0 && discardedCount == 0)
            {
                continue;
            }

            {
                var w = new Utf8LineWriter(_inspectorLines[line]);
                w.Append("  "u8);
                w.Append(GetPropertyNameUtf8(prop));
                w.Append(": "u8);
                if (isSafetyBgWinner)
                {
                    w.Append("#"u8);
                    w.AppendHex8(activePalette.Resolve(safetyBgFallbackToken).ToHexRgba());
                    w.Append("  <- Safety/Base (reduced-transparency fallback)"u8);
                }
                else if (winnerIdx >= 0)
                {
                    ref readonly InspectorLayer winner = ref _scratchLayers[winnerIdx];
                    AppendPropertyValue(ref w, in winner.Patch, prop, in activePalette);
                    w.Append("  <- "u8);
                    AppendOriginAndState(ref w, winner.Origin, winner.State);
                    w.Append(" ("u8);
                    AppendSourceLoc(ref w, in winner);
                    w.Append(")"u8);
                }
                else if (isGlassCapabilityDemoted)
                {
                    w.Append("none (degraded fallback)  <- (no active winner)"u8);
                }
                else if (isInnerShadowCapabilityDemoted)
                {
                    w.Append("none (skipped by capability)  <- (no active winner)"u8);
                }
                else
                {
                    w.Append("(stripped by Unstyled)  <- (no active winner)"u8);
                }

                CommitLine(line++, w.Length, isPrimary: true);
            }

            if (topDiscardedIdx >= 0 && line < MaxInspectorLines - 1)
            {
                ref readonly InspectorLayer disc = ref _scratchLayers[topDiscardedIdx];
                var w = new Utf8LineWriter(_inspectorLines[line]);
                w.Append("    discarded: ["u8);
                AppendDiscardedStatus(ref w, topDiscardedStatus);
                w.Append("] "u8);
                AppendOriginAndState(ref w, disc.Origin, disc.State);
                w.Append(" = "u8);
                AppendPropertyValue(ref w, in disc.Patch, prop, in activePalette);
                w.Append(" ("u8);
                AppendSourceLoc(ref w, in disc);
                w.Append(")"u8);
                if (discardedCount > 1)
                {
                    w.Append(" (+"u8);
                    w.AppendInt(discardedCount - 1);
                    w.Append(" more)"u8);
                }

                CommitLine(line++, w.Length, isPrimary: false);
            }
        }

        // Final Safety line (always reserved at index <= MaxInspectorLines - 1).
        if (line < MaxInspectorLines)
        {
            var w = new Utf8LineWriter(_inspectorLines[line]);
            if (glassDegraded || blurDegraded)
            {
                w.Append("Safety: [ReducedTransparencyFallback] Degraded backdrop"u8);
                if (safetyBgSubstituted)
                {
                    w.Append(" to opaque #"u8);
                    w.AppendHex8(activePalette.Resolve(safetyBgFallbackToken).ToHexRgba());
                }
                else
                {
                    w.Append("; opaque background preserved"u8);
                }
            }
            else if (innerShadowSkipped)
            {
                w.Append("Safety: [CapabilityFallback] Skipped inner-shadow (CPU/reduced capabilities)"u8);
            }
            else if (_simulateFocus)
            {
                w.Append("Safety: [FocusRing] Keyboard focus ring active (FocusRingMode.KeyboardOnly)"u8);
            }
            else
            {
                w.Append("Safety: (no forced adjustments active)"u8);
            }

            CommitLine(line++, w.Length, isPrimary: false);
        }

        _inspectorLineCount = line;
        _activeInspectorCacheKey = key;
    }

    private void CommitLine(int index, int length, bool isPrimary)
    {
        _inspectorLineLengths[index] = length;
        _inspectorLineIsPrimary[index] = isPrimary;
    }

    private int CollectActiveInspectorLayers(ImmutableStyleProvider provider)
    {
        int count = 0;
        StyleImpact scratchImpact = StyleImpact.None;

        // Collect all candidate layers in canonical cascade order, tagging target/scope/variant/state
        // rules with IsStrippedByUnstyled when _useUnstyled is true (matching EffectiveStyleInspector).
        var kBase = new StyleRuleLookupKey(ButtonTarget);
        StyleOverride basePatch = StyleOverride.None;
        if (provider.TryApplyRule(in kBase, ref basePatch, ref scratchImpact))
        {
            bool hasDbg = provider.TryGetDebugMetadata(in kBase, out StyleRuleDebugInfo dbg);
            _scratchLayers[count++] = new InspectorLayer(in basePatch, StyleOrigin.GlobalBase, StyleConditionBucket.Base, in dbg, hasDbg, _useUnstyled);
        }

        if (_useEditorScope)
        {
            var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
            StyleOverride editorPatch = StyleOverride.None;
            if (provider.TryApplyRule(in kEditor, ref editorPatch, ref scratchImpact))
            {
                bool hasDbg = provider.TryGetDebugMetadata(in kEditor, out StyleRuleDebugInfo dbg);
                _scratchLayers[count++] = new InspectorLayer(in editorPatch, StyleOrigin.Scope, StyleConditionBucket.Base, in dbg, hasDbg, _useUnstyled);
            }
        }

        if (_usePrimaryVariant)
        {
            var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
            StyleOverride primaryPatch = StyleOverride.None;
            if (provider.TryApplyRule(in kPrimary, ref primaryPatch, ref scratchImpact))
            {
                bool hasDbg = provider.TryGetDebugMetadata(in kPrimary, out StyleRuleDebugInfo dbg);
                _scratchLayers[count++] = new InspectorLayer(in primaryPatch, StyleOrigin.Variant, StyleConditionBucket.Base, in dbg, hasDbg, _useUnstyled);
            }
        }

        StyleOverride localOverride = BuildLocalOverride();
        if (localOverride.Mask != StyleOverrideMask.None || localOverride.HasFxPatch)
        {
            StyleRuleDebugInfo noDbg = default;
            _scratchLayers[count++] = new InspectorLayer(in localOverride, StyleOrigin.LocalClass, StyleConditionBucket.Base, in noDbg, hasDebugInfo: false, isStrippedByUnstyled: false);
        }

        if (_simulateHover)
        {
            var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);
            StyleOverride hoverPatch = StyleOverride.None;
            if (provider.TryApplyRule(in kHover, ref hoverPatch, ref scratchImpact))
            {
                bool hasDbg = provider.TryGetDebugMetadata(in kHover, out StyleRuleDebugInfo dbg);
                _scratchLayers[count++] = new InspectorLayer(in hoverPatch, StyleOrigin.GlobalBase, StyleConditionBucket.Hover, in dbg, hasDbg, _useUnstyled);
            }
        }

        return count;
    }

    private static bool LayerTouchesProperty(in StyleOverride patch, InspectedPropertyKind prop) => prop switch
    {
        InspectedPropertyKind.PaddingLeft => (patch.Mask & StyleOverrideMask.PaddingLeft) != 0,
        InspectedPropertyKind.PaddingTop => (patch.Mask & StyleOverrideMask.PaddingTop) != 0,
        InspectedPropertyKind.Background => (patch.Mask & StyleOverrideMask.Background) != 0,
        InspectedPropertyKind.BorderWidth => (patch.Mask & StyleOverrideMask.BorderWidth) != 0,
        InspectedPropertyKind.BackdropGlass => (patch.FxPatch.Mask & (NodeFxPatchMask.BackdropGlass | NodeFxPatchMask.ClearBackdropGlass)) != 0,
        InspectedPropertyKind.InnerShadow => (patch.FxPatch.Mask & (NodeFxPatchMask.InnerShadow | NodeFxPatchMask.ClearInnerShadow)) != 0,
        _ => false,
    };

    private static ReadOnlySpan<byte> GetPropertyNameUtf8(InspectedPropertyKind prop) => prop switch
    {
        InspectedPropertyKind.PaddingLeft => "padding-left"u8,
        InspectedPropertyKind.PaddingTop => "padding-top"u8,
        InspectedPropertyKind.Background => "background"u8,
        InspectedPropertyKind.BorderWidth => "border-width"u8,
        InspectedPropertyKind.BackdropGlass => "backdrop-glass"u8,
        InspectedPropertyKind.InnerShadow => "inner-shadow"u8,
        _ => ReadOnlySpan<byte>.Empty,
    };

    private static void AppendDiscardedStatus(ref Utf8LineWriter w, DiscardedStatusKind status) =>
        w.Append(status switch
        {
            DiscardedStatusKind.Overridden => "Overridden"u8,
            DiscardedStatusKind.StrippedByUnstyled => "StrippedByUnstyled"u8,
            DiscardedStatusKind.SkippedByCapability => "SkippedByCapability"u8,
            _ => "Overridden"u8,
        });

    private static void AppendPropertyValue(
        ref Utf8LineWriter w,
        in StyleOverride patch,
        InspectedPropertyKind prop,
        in ThemePalette palette)
    {
        switch (prop)
        {
            case InspectedPropertyKind.PaddingLeft:
                w.AppendPx(patch.Values.Padding.Left);
                break;
            case InspectedPropertyKind.PaddingTop:
                w.AppendPx(patch.Values.Padding.Top);
                break;
            case InspectedPropertyKind.Background:
                w.Append("#"u8);
                w.AppendHex8(palette.Resolve(patch.Values.Background).ToHexRgba());
                break;
            case InspectedPropertyKind.BorderWidth:
                w.AppendPx(patch.Values.BorderWidth);
                break;
            case InspectedPropertyKind.BackdropGlass:
                w.Append((patch.FxPatch.Mask & NodeFxPatchMask.ClearBackdropGlass) != 0 ? "none (cleared)"u8 : "liquid-glass"u8);
                break;
            case InspectedPropertyKind.InnerShadow:
                w.Append((patch.FxPatch.Mask & NodeFxPatchMask.ClearInnerShadow) != 0 ? "none (cleared)"u8 : "inner-shadow"u8);
                break;
        }
    }

    private static void AppendOriginAndState(ref Utf8LineWriter w, StyleOrigin origin, StyleConditionBucket state)
    {
        w.Append(origin switch
        {
            StyleOrigin.GlobalBase => "GlobalBase"u8,
            StyleOrigin.Scope => "Scope"u8,
            StyleOrigin.Variant => "Variant"u8,
            StyleOrigin.LocalClass => "LocalClass"u8,
            StyleOrigin.Safety => "Safety"u8,
            _ => "Other"u8,
        });
        w.Append("/"u8);
        w.Append(state switch
        {
            StyleConditionBucket.Base => "Base"u8,
            StyleConditionBucket.Hover => "Hover"u8,
            StyleConditionBucket.Focus => "Focus"u8,
            StyleConditionBucket.Active => "Active"u8,
            _ => "State"u8,
        });
    }

    private static void AppendSourceLoc(ref Utf8LineWriter w, in InspectorLayer layer)
    {
        if (!layer.HasDebugInfo || string.IsNullOrEmpty(layer.DebugInfo.SourceFile))
        {
            w.Append("no-debug-info"u8);
            return;
        }

        w.AppendUtf16(layer.DebugInfo.SourceFile.AsSpan());
        w.Append(":"u8);
        w.AppendInt(layer.DebugInfo.Line);
    }

    private static ImmutableStyleProvider CreateDefaultProvider(bool includeDebug)
    {
        StyleOverride baseBtn = StyleOverride.Empty
            .WithPadding(8f, 16f)
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride editorBtn = StyleOverride.Empty.WithPadding(6f, 12f);
        StyleOverride primaryBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride hoverBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(1f).WithBorderRadius(Corners.All(8f));

        var kBase = new StyleRuleLookupKey(ButtonTarget);
        var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
        var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
        var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);

#if DEBUG || RAVIA_DIAGNOSTICS
        StyleRuleDebugEntry[] debugEntries = includeDebug
            ? [
                new(kBase, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 2, 1, "Button")),
                new(kEditor, new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 7, 1, "@scope editor { Button }")),
                new(kPrimary, new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 3, 1, "Button.primary")),
                new(kHover, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Default.ravia.css", 4, 5, "Button { @apply hover:bg-accent-hover; }")),
            ]
            : [];
#else
        _ = includeDebug;
        StyleRuleDebugEntry[] debugEntries = [];
#endif

        return ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [new(kBase, in baseBtn), new(kEditor, in editorBtn), new(kPrimary, in primaryBtn), new(kHover, in hoverBtn)],
            publicClasses: [new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface)],
            debugEntries: debugEntries);
    }

    private static ImmutableStyleProvider CreateGlassProvider(bool includeDebug)
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithBackdropBlur(12f)
            .WithBackdropSaturation(1.35f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: false)
            .WithLiquidGlass(18f, 0.55f, 0.28f, 0.78f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF48u)))
            .WithBackground(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));

        ThemePalette glassLightPalette = ThemePalettes.Light;
        glassLightPalette.SetColor(BrandColorSlot, ThemeColorRgba.FromHexRgba(0x2563EBFFu));
        glassLightPalette.SetColor(OnBrandColorSlot, ThemeColorRgba.FromHexRgba(0xFFFFFFFFu));

        ThemePalette glassDarkPalette = ThemePalettes.Dark;
        glassDarkPalette.SetColor(BrandColorSlot, ThemeColorRgba.FromHexRgba(0x60A5FAFFu));
        glassDarkPalette.SetColor(OnBrandColorSlot, ThemeColorRgba.FromHexRgba(0x09090BFFu));

        StyleOverride baseBtn = StyleOverride.Merge(
            in glassSurface,
            StyleOverride.Empty
                .WithPadding(8f, 16f)
                .WithBorderRadius(Corners.All(12f))
                .WithMinWidth(Dimension.Px(96f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));
        StyleOverride editorBtn = StyleOverride.Empty.WithPadding(4f, 8f);
        StyleOverride primaryBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride hoverBtn = StyleOverride.Empty
            .WithBackground(ColorToken.FromThemeSlotOpacity(BrandColorSlot, 95))
            .WithBackdropFallbackColor(ColorToken.FromThemeSlot(BrandColorSlot), forceSolid: false)
            .WithTextColor(ColorToken.FromThemeSlot(OnBrandColorSlot));

        var kBase = new StyleRuleLookupKey(ButtonTarget);
        var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
        var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
        var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);

#if DEBUG || RAVIA_DIAGNOSTICS
        StyleRuleDebugEntry[] debugEntries = includeDebug
            ? [
                new(kBase, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 8, 1, "Button")),
                new(kEditor, new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 19, 1, "@scope editor { Button }")),
                new(kPrimary, new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 14, 1, "Button.primary")),
                new(kHover, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 12, 5, "Button { @apply hover:bg-brand/95 hover:text-on-brand; }")),
            ]
            : [];
#else
        _ = includeDebug;
        StyleRuleDebugEntry[] debugEntries = [];
#endif

        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            1u,
            rules: [new(kBase, in baseBtn), new(kEditor, in editorBtn), new(kPrimary, in primaryBtn), new(kHover, in hoverBtn)],
            publicClasses: [new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface)],
            debugEntries: debugEntries,
            lightPaletteOverride: glassLightPalette,
            darkPaletteOverride: glassDarkPalette);
    }

    private static ImmutableStyleProvider CreateCompactProvider(bool includeDebug)
    {
        StyleOverride baseBtn = StyleOverride.Empty
            .WithPadding(4f, 8f)
            .WithWidth(Dimension.Px(120f))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
        StyleOverride editorBtn = StyleOverride.Empty.WithPadding(2f, 6f);
        StyleOverride primaryBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        StyleOverride hoverBtn = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover));
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(0f);

        var kBase = new StyleRuleLookupKey(ButtonTarget);
        var kEditor = new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope);
        var kPrimary = new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant);
        var kHover = new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover);

#if DEBUG || RAVIA_DIAGNOSTICS
        StyleRuleDebugEntry[] debugEntries = includeDebug
            ? [
                new(kBase, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 2, 1, "Button")),
                new(kEditor, new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 8, 1, "@scope editor { Button }")),
                new(kPrimary, new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 4, 1, "Button.primary")),
                new(kHover, new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Compact.ravia.css", 5, 5, "Button { @apply hover:bg-accent-hover; }")),
            ]
            : [];
#else
        _ = includeDebug;
        StyleRuleDebugEntry[] debugEntries = [];
#endif

        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.CompactId,
            "Compact",
            1u,
            rules: [new(kBase, in baseBtn), new(kEditor, in editorBtn), new(kPrimary, in primaryBtn), new(kHover, in hoverBtn)],
            publicClasses: [new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface)],
            debugEntries: debugEntries);
    }
}
