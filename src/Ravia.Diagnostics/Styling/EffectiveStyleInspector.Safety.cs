using System.Globalization;

namespace Ravia.Diagnostics;

public static partial class EffectiveStyleInspector
{
    private const float MinAccessibleTouchTargetPt = 44f;

    private static readonly StyleTargetId ButtonTargetId = StyleTargetId.ForPrimitive("Button");
    private static readonly StyleTargetId TextInputTargetId = StyleTargetId.ForPrimitive("TextInput");
    private static readonly StyleTargetId TextAreaTargetId = StyleTargetId.ForPrimitive("TextArea");

    private static bool UsesShadowFocusRing(StyleTargetId target) =>
        target == ButtonTargetId || target == TextInputTargetId || target == TextAreaTargetId;

    private static void EvaluateSafetyAdjustments(
        PropertyLedger ledger,
        in StyleOverride resolved,
        EffectiveStyleInspectionRequest request,
        EffectiveStyleLiveContext live,
        in ThemePalette palette,
        bool hasActiveFocusRule,
        List<DiagnosticsStyleSafetyAdjustment> adjustments)
    {
        AccessibilityPreferences prefs = live.AccessibilityPreferences;
        RenderCapabilities caps = live.ActiveCapabilities;
        bool isDisplayNone = (resolved.Mask & StyleOverrideMask.DisplayNone) != 0 && resolved.Values.IsDisplayNone;

        // 1. High-contrast / color-inversion accessibility indicator.
        if (prefs.PrefersHighContrast || prefs.InvertColors)
        {
            string modeLabel = prefs.PrefersHighContrast && prefs.InvertColors
                ? "PrefersHighContrast + InvertColors"
                : (prefs.PrefersHighContrast ? "PrefersHighContrast" : "InvertColors");
            adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                StyleSafetyAdjustmentKind.HighContrast,
                "contrast",
                $"OS {modeLabel} active; translucent materials degrade to opaque high-contrast surfaces."));
        }

        // 2. Backdrop Glass & Backdrop Blur capability / reduced-transparency / BackdropFallbackSolid degradation.
        //    Matches both native (emit_m6c.rs) and Web (WebFrameArenaStyleEmitter.M13Fx.cs): demote each unavailable
        //    effect individually, and substitute an opaque background ONLY when no backdrop effect remains active.
        bool hasActiveGlass = resolved.HasFxPatch && (resolved.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0;
        bool hasActiveBlur = resolved.HasEffects &&
            (((resolved.Effects.Mask & NodeEffectPatchMask.BackdropBlur) != 0 && resolved.Effects.BackdropBlurPx > 0f) ||
             ((resolved.Effects.Mask & NodeEffectPatchMask.BackdropSaturation) != 0 && MathF.Abs(resolved.Effects.BackdropSaturation - 1f) > 1e-4f));
        bool forcedFallbackSolid = resolved.HasEffects &&
            (resolved.Effects.Mask & NodeEffectPatchMask.BackdropFallbackSolid) != 0 &&
            resolved.Effects.BackdropFallbackSolid;

        bool glassEnabled = hasActiveGlass &&
            !forcedFallbackSolid &&
            FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.LiquidGlass);
        bool blurEnabled = hasActiveBlur &&
            !forcedFallbackSolid &&
            FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.BackdropBlur);

        bool noBackdropRemains = (hasActiveGlass || hasActiveBlur) && !glassEnabled && !blurEnabled;
        bool backgroundSubstituted = false;

        if (hasActiveGlass && !glassEnabled)
        {
            bool degradedByPrefs = prefs.ShouldDegradeGlass;
            StyleSafetyAdjustmentKind kind = forcedFallbackSolid || degradedByPrefs
                ? StyleSafetyAdjustmentKind.ReducedTransparencyFallback
                : StyleSafetyAdjustmentKind.CapabilityFallback;
            string reason = forcedFallbackSolid
                ? "Degraded: explicit BackdropFallbackSolid active"
                : degradedByPrefs
                    ? "Degraded: OS reduced transparency / high contrast active"
                    : $"Degraded: RenderCapabilities.LiquidGlass unavailable ({live.ActiveBackend})";

            string originalGlass = FormatBackdropGlass(in resolved.FxPatch);
            ledger.DemoteWinnerForCapability("backdrop-glass", reason, "none (degraded fallback)");
            if (noBackdropRemains)
            {
                EvaluateBackdropOpaqueBackgroundFallback(
                    ledger,
                    in resolved,
                    in palette,
                    kind,
                    "backdrop-glass",
                    originalGlass,
                    reason,
                    adjustments,
                    ref backgroundSubstituted);
            }
            else
            {
                adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                    kind,
                    "backdrop-glass",
                    $"{reason}; backdrop blur remains active so translucent background is preserved.",
                    AdjustedValue: "none",
                    OriginalValue: originalGlass));
            }
        }

        if (hasActiveBlur && !blurEnabled)
        {
            bool degradedByPrefs = prefs.ShouldDegradeGlass;
            StyleSafetyAdjustmentKind kind = forcedFallbackSolid || degradedByPrefs
                ? StyleSafetyAdjustmentKind.ReducedTransparencyFallback
                : StyleSafetyAdjustmentKind.CapabilityFallback;
            string reason = forcedFallbackSolid
                ? "Degraded: explicit BackdropFallbackSolid active"
                : degradedByPrefs
                    ? "Degraded: OS reduced transparency / high contrast active"
                    : $"Degraded: RenderCapabilities.BackdropBlur unavailable ({live.ActiveBackend})";

            string originalBlur = FormatBackdropBlur(in resolved.Effects, in palette);
            ledger.DemoteWinnerForCapability("backdrop-blur", reason, "none (degraded fallback)");
            if (noBackdropRemains)
            {
                EvaluateBackdropOpaqueBackgroundFallback(
                    ledger,
                    in resolved,
                    in palette,
                    kind,
                    "backdrop-blur",
                    originalBlur,
                    reason,
                    adjustments,
                    ref backgroundSubstituted);
            }
            else
            {
                adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                    kind,
                    "backdrop-blur",
                    $"{reason}; backdrop glass remains active so translucent background is preserved.",
                    AdjustedValue: "none",
                    OriginalValue: originalBlur));
            }
        }

        // 3. Remaining GPU-only M13 visual-FX capability checks & reduced-motion animation freeze.
        if (resolved.HasFxPatch)
        {
            NodeFxPatchMask fxm = resolved.FxPatch.Mask;
            if ((fxm & NodeFxPatchMask.InnerShadow) != 0 && (caps & RenderCapabilities.InnerShadow) == 0)
            {
                string reason = $"Skipped: RenderCapabilities.InnerShadow unavailable ({live.ActiveBackend})";
                ledger.DemoteWinnerForCapability("inner-shadow", reason, "none (skipped by capability)");
                adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                    StyleSafetyAdjustmentKind.CapabilityFallback,
                    "inner-shadow",
                    reason,
                    AdjustedValue: "none",
                    OriginalValue: FormatInnerShadow(in resolved.FxPatch.InnerShadow, in palette)));
            }

            if ((fxm & NodeFxPatchMask.Dither) != 0 && (caps & RenderCapabilities.DitherAndGrain) == 0)
            {
                string reason = $"Skipped: RenderCapabilities.DitherAndGrain unavailable ({live.ActiveBackend})";
                ledger.DemoteWinnerForCapability("dither", reason, "none (skipped by capability)");
                adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                    StyleSafetyAdjustmentKind.CapabilityFallback,
                    "dither",
                    reason,
                    AdjustedValue: "none",
                    OriginalValue: "ign-8bit"));
            }

            if ((fxm & NodeFxPatchMask.Grain) != 0 && (caps & RenderCapabilities.DitherAndGrain) == 0)
            {
                string reason = $"Skipped: RenderCapabilities.DitherAndGrain unavailable ({live.ActiveBackend})";
                ledger.DemoteWinnerForCapability("grain", reason, "none (skipped by capability)");
                adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                    StyleSafetyAdjustmentKind.CapabilityFallback,
                    "grain",
                    reason,
                    AdjustedValue: "none",
                    OriginalValue: $"grain({FormatFloat(resolved.FxPatch.GrainIntensity)})"));
            }

            if ((fxm & NodeFxPatchMask.RingGlow) != 0 && (caps & RenderCapabilities.ShimmerAndBeam) == 0)
            {
                string reason = $"Skipped: RenderCapabilities.ShimmerAndBeam unavailable ({live.ActiveBackend})";
                ledger.DemoteWinnerForCapability("ring-glow", reason, "none (skipped by capability)");
                adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                    StyleSafetyAdjustmentKind.CapabilityFallback,
                    "ring-glow",
                    reason,
                    AdjustedValue: "none",
                    OriginalValue: FormatRingGlow(in resolved.FxPatch, in palette)));
            }

            if ((fxm & NodeFxPatchMask.Shimmer) != 0)
            {
                if ((caps & RenderCapabilities.ShimmerAndBeam) == 0)
                {
                    string reason = $"Skipped: RenderCapabilities.ShimmerAndBeam unavailable ({live.ActiveBackend})";
                    ledger.DemoteWinnerForCapability("shimmer", reason, "none (skipped by capability)");
                    adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                        StyleSafetyAdjustmentKind.CapabilityFallback,
                        "shimmer",
                        reason,
                        AdjustedValue: "none",
                        OriginalValue: FormatShimmer(in resolved.FxPatch, in palette)));
                }
                else if ((prefs.PrefersReducedMotion || prefs.LowPowerMode) &&
                         !FxFallbackPolicy.ShouldAnimateFx(in prefs, caps, RenderCapabilities.ShimmerAndBeam, resolved.FxPatch.ShimmerSpeed))
                {
                    string cause = prefs.PrefersReducedMotion ? "PrefersReducedMotion" : "LowPowerMode";
                    adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                        StyleSafetyAdjustmentKind.ReducedMotionFreeze,
                        "shimmer",
                        $"Shimmer animation frozen at static phase ({cause}; 0% idle CPU).",
                        AdjustedValue: "static-phase",
                        OriginalValue: FormatShimmer(in resolved.FxPatch, in palette)));
                }
            }
        }

        // 4. Focus ring safety preservation:
        //    Only built-in primitives that render the automatic focus ring via outer shadow (Button/TextInput/TextArea)
        //    suppress it when an active focus: rule contributed and overwrite the "shadow" property when active.
        //    Library controls (Chip, FilterChip, DataGrid, etc.) render their focus ring via border and keep both
        //    their border ring and any stylesheet outer shadow (R16).
        bool hasFocusState = live.IsFocused || (request.ActiveConditions & StyleConditionFlags.Focus) != 0;
        bool usesShadowRing = UsesShadowFocusRing(request.Target);
        bool focusModeAllowsRing = live.FocusRingMode == FocusRingMode.Always ||
            (live.FocusRingMode == FocusRingMode.KeyboardOnly && live.IsKeyboardFocus);
        bool autoFocusRingActive = focusModeAllowsRing && (!usesShadowRing || !hasActiveFocusRule);
        if (!isDisplayNone && hasFocusState && autoFocusRingActive)
        {
            string ringColor = FormatColorToken(ColorToken.FromTheme(ThemeColorId.FocusRing), in palette);
            if (usesShadowRing)
            {
                string ringShadow = $"0px 0px 0px 2px {ringColor}";
                var safetyShadowDecl = new DiagnosticsStyleDeclaration
                {
                    CascadeOrder = ledger.NextOrder(),
                    Origin = StyleOrigin.Safety,
                    State = StyleConditionBucket.Focus,
                    Breakpoint = StyleBreakpointBucket.None,
                    FormattedValue = ringShadow,
                    IsExplicitClear = false,
                    Status = StyleDeclarationStatus.Applied,
                    SelectorText = $"Automatic focus ring ({live.FocusRingMode})",
                };
                ledger.ApplyWinner("shadow", safetyShadowDecl, isSafety: true);
            }

            bool borderCleared = (resolved.Mask & StyleOverrideMask.BorderWidth) != 0 && resolved.Values.BorderWidth <= 0f;
            string detail = borderCleared
                ? $"Automatic focus ring ({live.FocusRingMode}) preserved using {ringColor} despite local border-0."
                : $"Automatic focus ring ({live.FocusRingMode}) active using {ringColor}.";
            adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                StyleSafetyAdjustmentKind.FocusRing,
                "focus-ring",
                detail,
                AdjustedValue: ringColor));
        }

        // 5. Accessible touch target minimum (44x44 pt) — skip DisplayNone and Auto dimensions when LayoutBounds == null.
        if (!isDisplayNone && live.IsInteractive)
        {
            if (live.LayoutBounds is { } rect)
            {
                if (rect.Width < MinAccessibleTouchTargetPt || rect.Height < MinAccessibleTouchTargetPt)
                {
                    adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                        StyleSafetyAdjustmentKind.TouchTargetMinimum,
                        "touch-target",
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Interactive bounds ({rect.Width:0.#}×{rect.Height:0.#}pt) fall below the 44×44pt minimum touch target."),
                        AdjustedValue: "min 44×44pt",
                        OriginalValue: string.Create(CultureInfo.InvariantCulture, $"{rect.Width:0.#}×{rect.Height:0.#}pt")));
                }
            }
            else
            {
                bool hasNarrowPxWidth = (resolved.Mask & StyleOverrideMask.Width) != 0 &&
                    resolved.Values.Width.Unit == DimensionUnit.Pixels &&
                    float.IsFinite(resolved.Values.Width.Value) &&
                    resolved.Values.Width.Value < MinAccessibleTouchTargetPt;
                bool hasShortPxHeight = (resolved.Mask & StyleOverrideMask.Height) != 0 &&
                    resolved.Values.Height.Unit == DimensionUnit.Pixels &&
                    float.IsFinite(resolved.Values.Height.Value) &&
                    resolved.Values.Height.Value < MinAccessibleTouchTargetPt;
                if (hasNarrowPxWidth || hasShortPxHeight)
                {
                    string wLabel = (resolved.Mask & StyleOverrideMask.Width) != 0 ? FormatDimension(resolved.Values.Width) : "auto";
                    string hLabel = (resolved.Mask & StyleOverrideMask.Height) != 0 ? FormatDimension(resolved.Values.Height) : "auto";
                    adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                        StyleSafetyAdjustmentKind.TouchTargetMinimum,
                        "touch-target",
                        $"Explicit interactive size ({wLabel} × {hLabel}) falls below the 44×44pt minimum touch target.",
                        AdjustedValue: "min 44×44pt",
                        OriginalValue: $"{wLabel} × {hLabel}"));
                }
            }
        }
    }

    private static void EvaluateBackdropOpaqueBackgroundFallback(
        PropertyLedger ledger,
        in StyleOverride resolved,
        in ThemePalette palette,
        StyleSafetyAdjustmentKind kind,
        string effectPropertyName,
        string originalEffectValue,
        string reason,
        List<DiagnosticsStyleSafetyAdjustment> adjustments,
        ref bool backgroundSubstituted)
    {
        ColorToken currentBg = (resolved.Mask & StyleOverrideMask.Background) != 0
            ? resolved.Values.Background
            : ColorToken.Transparent;

        if (FxFallbackPolicy.IsOpaque(currentBg, in palette))
        {
            string preserved = FormatColorToken(currentBg, in palette);
            adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
                kind,
                effectPropertyName,
                $"{reason}; existing opaque background ({preserved}) preserved.",
                AdjustedValue: preserved,
                OriginalValue: originalEffectValue));
            return;
        }

        ColorToken explicitFallback = resolved.HasEffects && (resolved.Effects.Mask & NodeEffectPatchMask.BackdropFallbackColor) != 0
            ? resolved.Effects.BackdropFallbackColor
            : ColorToken.Transparent;
        ColorToken fallbackFill = FxFallbackPolicy.ResolveFallbackFill(
            explicitFallback,
            currentBg,
            ColorToken.FromTheme(ThemeColorId.Surface),
            in palette);
        string fallbackFormatted = FormatColorToken(fallbackFill, in palette);

        if (!backgroundSubstituted)
        {
            backgroundSubstituted = true;
            var safetyDecl = new DiagnosticsStyleDeclaration
            {
                CascadeOrder = ledger.NextOrder(),
                Origin = StyleOrigin.Safety,
                State = StyleConditionBucket.Base,
                Breakpoint = StyleBreakpointBucket.None,
                FormattedValue = fallbackFormatted,
                IsExplicitClear = false,
                Status = StyleDeclarationStatus.Applied,
                SelectorText = reason,
            };
            ledger.ApplyWinner("background", safetyDecl, isSafety: true);
        }

        adjustments.Add(new DiagnosticsStyleSafetyAdjustment(
            kind,
            effectPropertyName,
            $"{reason}; substituted opaque background {fallbackFormatted}.",
            AdjustedValue: fallbackFormatted,
            OriginalValue: originalEffectValue));
    }
}
