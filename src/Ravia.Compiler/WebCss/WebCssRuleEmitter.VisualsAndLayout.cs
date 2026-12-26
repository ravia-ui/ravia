using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.WebCss;

internal static partial class WebCssRuleEmitter
{
    internal const string ComposedTransformExpr =
        "translate(var(--ravia-tx, 0px), var(--ravia-ty, 0px)) rotate(var(--ravia-rot, 0deg)) scale(var(--ravia-sx, 1), var(--ravia-sy, 1))";

    internal const string ComposedBoxShadowExpr =
        "var(--ravia-ring-val, 0 0 #0000), var(--ravia-ring-glow-val, 0 0 #0000), var(--ravia-shadow-val, 0 0 #0000), var(--ravia-inner-shadow-val, 0 0 #0000), var(--ravia-glass-rim-val, 0 0 #0000)";

    internal const string ComposedBackdropExpr =
        "blur(var(--ravia-bd-blur, 0px)) saturate(var(--ravia-bd-sat, 1)) contrast(var(--ravia-bd-contrast, 1))";

    private const string ComposedGradientStopsFallback =
        "var(--ravia-grad-stops, var(--ravia-grad-from, transparent) var(--ravia-grad-from-pos, 0%), var(--ravia-grad-to, transparent) var(--ravia-grad-to-pos, 100%))";

    private const string DefaultTransitionTiming = "cubic-bezier(0.4, 0, 0.2, 1)";

    private static bool TryBuildVisualOrLayoutRule(
        string fullToken,
        string bare,
        StyleDelta d,
        CustomThemeModel customTheme,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry,
        bool emitBgLayerVars = false)
    {
        entry = default;

        // 1. Flexbox / Position / Overflow / Aspect / Object-Fit / Cursor
        if (TryBuildFlexPositionOverflowRule(fullToken, bare, d, bp, state, out entry))
        {
            return true;
        }

        // 2. CSS Grid
        if (d.HasAnyGridLayout || d.HasAnyGridSpan)
        {
            return TryBuildGridRule(fullToken, d, bp, state, out entry);
        }

        // 3. Composable Gradients (bg-gradient-*, bg-radial, bg-none, from-*, via-*, to-*)
        if (d.HasAnyGradient)
        {
            return TryBuildGradientRule(fullToken, d, customTheme, bp, state, out entry, emitBgLayerVars);
        }

        // 4. Composable Transforms & Opacity
        if (d.HasAnyVisualEffect)
        {
            return TryBuildVisualEffectRule(fullToken, bare, d, bp, state, out entry);
        }

        // 5. Shadows, Rings & Blur/BackdropFilter
        if (d.HasShadowPreset || d.ShadowCleared || d.ShadowColorExplicit ||
            d.HasAnyRing || d.HasAnyBlurEffects)
        {
            return TryBuildShadowRingBlurRule(fullToken, d, customTheme, bp, state, out entry, emitBgLayerVars);
        }

        // 6. Motion: Transitions & Preset Animations
        if (d.HasAnyMotionDirective)
        {
            return TryBuildMotionRule(fullToken, d, bp, state, out entry, emitBgLayerVars);
        }

        // 7. Ripple directives (no-op CSS marker on Web; valid portable token)
        if (d.RippleMode is not null)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 0, "--ravia-ripple: 1;");
            return true;
        }

        return false;
    }

    private static bool TryBuildFlexPositionOverflowRule(
        string fullToken,
        string bare,
        StyleDelta d,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry)
    {
        entry = default;
        var sb = new StringBuilder(64);
        byte rank = 0;

        if (d.Direction is not null)
        {
            string dir = d.Direction switch
            {
                "Row" => "row",
                "Column" => "column",
                "RowReverse" => "row-reverse",
                "ColumnReverse" => "column-reverse",
                _ => "row",
            };
            AppendDecl(sb, "flex-direction", dir);
        }

        if (d.JustifyContent is not null)
        {
            string jc = d.JustifyContent switch
            {
                "FlexStart" => "flex-start",
                "FlexEnd" => "flex-end",
                "Center" => "center",
                "SpaceBetween" => "space-between",
                "SpaceAround" => "space-around",
                "SpaceEvenly" => "space-evenly",
                _ => "flex-start",
            };
            AppendDecl(sb, "justify-content", jc);
        }

        if (d.AlignItems is not null)
        {
            string ai = d.AlignItems switch
            {
                "Stretch" => "stretch",
                "FlexStart" => "flex-start",
                "FlexEnd" => "flex-end",
                "Center" => "center",
                _ => "stretch",
            };
            AppendDecl(sb, "align-items", ai);
        }

        if (d.FlexWrap is not null)
        {
            string fw = d.FlexWrap switch
            {
                "Wrap" => "wrap",
                "WrapReverse" => "wrap-reverse",
                _ => "nowrap",
            };
            AppendDecl(sb, "flex-wrap", fw);
        }

        if (bare == "flex-1")
        {
            AppendDecl(sb, "flex", "1 1 0%");
        }
        else if (bare == "flex-auto")
        {
            AppendDecl(sb, "flex", "1 1 auto");
        }
        else if (bare == "flex-none")
        {
            AppendDecl(sb, "flex", "none");
        }
        else
        {
            if (d.FlexGrow.HasValue) AppendDecl(sb, "flex-grow", FormatFloat(d.FlexGrow.Value));
            if (d.FlexShrink.HasValue) AppendDecl(sb, "flex-shrink", FormatFloat(d.FlexShrink.Value));
            if (d.FlexBasis.HasValue) AppendDecl(sb, "flex-basis", FormatDimension(d.FlexBasis.Value));
        }

        if (d.Position is not null)
        {
            AppendDecl(sb, "position", string.Equals(d.Position, "Absolute", StringComparison.Ordinal) ? "absolute" : "relative");
        }

        if (bare.StartsWith("overflow-x-", StringComparison.Ordinal) && d.Overflow is not null)
        {
            rank = 1;
            AppendDecl(sb, "overflow-x", MapOverflow(d.Overflow));
        }
        else if (bare.StartsWith("overflow-y-", StringComparison.Ordinal) && d.OverflowY is not null)
        {
            rank = 1;
            AppendDecl(sb, "overflow-y", MapOverflow(d.OverflowY));
        }
        else if (bare.StartsWith("overflow-", StringComparison.Ordinal) && d.Overflow is not null)
        {
            AppendDecl(sb, "overflow", MapOverflow(d.Overflow));
        }

        if (d.ImageFit is not null)
        {
            string fit = d.ImageFit switch
            {
                "Cover" => "cover",
                "Contain" => "contain",
                "None" => "none",
                _ => "fill",
            };
            AppendDecl(sb, "object-fit", fit);
        }

        if (d.CustomAspectRatio.HasValue)
        {
            AppendDecl(sb, "aspect-ratio", FormatFloat(d.CustomAspectRatio.Value));
        }
        else if (d.AspectRatio is not null)
        {
            string ar = d.AspectRatio switch
            {
                "Square" => "1 / 1",
                "Video" => "16 / 9",
                "Photo" => "4 / 3",
                "Portrait" => "9 / 16",
                _ => "auto",
            };
            AppendDecl(sb, "aspect-ratio", ar);
        }

        if (d.CursorStyle is not null)
        {
            string cur = d.CursorStyle switch
            {
                "Default" => "default",
                "Pointer" => "pointer",
                "Text" => "text",
                "Grab" => "grab",
                "Grabbing" => "grabbing",
                "Move" => "move",
                "Crosshair" => "crosshair",
                "NotAllowed" => "not-allowed",
                "ResizeEw" => "ew-resize",
                "ResizeNs" => "ns-resize",
                "ResizeNwse" => "nwse-resize",
                "ResizeNesw" => "nesw-resize",
                _ => "auto",
            };
            AppendDecl(sb, "cursor", cur);
        }

        if (sb.Length == 0)
        {
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, rank, sb.ToString());
        return true;
    }

    private static string MapOverflow(string overflow) => overflow switch
    {
        "Clip" => "hidden",
        "Scroll" => "scroll",
        _ => "visible",
    };

    private static bool TryBuildGridRule(
        string fullToken,
        StyleDelta d,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry)
    {
        var sb = new StringBuilder(96);
        if (d.DisplayGrid == true)
        {
            AppendDecl(sb, "display", "grid");
        }

        if (d.GridColumns.HasValue)
        {
            string cols = d.GridColumns.Value.ToString(CultureInfo.InvariantCulture);
            AppendDecl(sb, "grid-template-columns", $"repeat({cols}, minmax(0, 1fr))");
        }
        else if (d.GridAutoFitMinPx.HasValue)
        {
            string minPx = d.GridAutoFitMinPx.Value.ToString(CultureInfo.InvariantCulture);
            AppendDecl(sb, "grid-template-columns", $"repeat(auto-fit, minmax({minPx}px, 1fr))");
        }

        if (d.GridColSpan.HasValue)
        {
            string span = d.GridColSpan.Value == 255
                ? "1 / -1"
                : $"span {d.GridColSpan.Value.ToString(CultureInfo.InvariantCulture)} / span {d.GridColSpan.Value.ToString(CultureInfo.InvariantCulture)}";
            AppendDecl(sb, "grid-column", span);
        }

        if (d.GridRowSpan.HasValue)
        {
            string rspan = d.GridRowSpan.Value.ToString(CultureInfo.InvariantCulture);
            AppendDecl(sb, "grid-row", $"span {rspan} / span {rspan}");
        }

        if (sb.Length == 0)
        {
            entry = default;
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, 0, sb.ToString());
        return true;
    }

    private static bool TryBuildGradientRule(
        string fullToken,
        StyleDelta d,
        CustomThemeModel customTheme,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry,
        bool emitBgLayerVars = false)
    {
        var sb = new StringBuilder(160);
        byte rank = 3;

        if (d.GradientCleared || d.GradientKind == 0)
        {
            if (emitBgLayerVars)
            {
                AppendDecl(sb, "--ravia-bg-grad", TransparentLayer);
                AppendComposedBgImageDecls(sb);
            }
            else
            {
                AppendDecl(sb, "background-image", "none");
            }

            rank = 0;
        }
        else if (d.GradientKind == 2)
        {
            string gradExpr = $"radial-gradient(circle, {ComposedGradientStopsFallback})";
            if (emitBgLayerVars)
            {
                AppendDecl(sb, "--ravia-bg-grad", gradExpr);
                AppendComposedBgImageDecls(sb);
            }
            else
            {
                AppendDecl(sb, "background-image", gradExpr);
            }

            rank = 0;
        }
        else if (d.GradientKind == 1)
        {
            float deg = d.GradientAngleDeg ?? 180f;
            string gradExpr = $"linear-gradient({FormatFloat(deg)}deg, {ComposedGradientStopsFallback})";
            if (emitBgLayerVars)
            {
                AppendDecl(sb, "--ravia-bg-grad", gradExpr);
                AppendComposedBgImageDecls(sb);
            }
            else
            {
                AppendDecl(sb, "background-image", gradExpr);
            }

            rank = 0;
        }

        if (d.GradientFrom.HasValue)
        {
            AppendDecl(sb, "--ravia-grad-from", FormatCssColor(d.GradientFrom.Value, customTheme));
        }

        if (d.GradientFromPos.HasValue)
        {
            AppendDecl(sb, "--ravia-grad-from-pos", FormatFloat(d.GradientFromPos.Value * 100f) + "%");
        }

        if (d.GradientVia.HasValue)
        {
            AppendDecl(sb, "--ravia-grad-via", FormatCssColor(d.GradientVia.Value, customTheme));
            AppendDecl(sb, "--ravia-grad-stops",
                "var(--ravia-grad-from, transparent) var(--ravia-grad-from-pos, 0%), var(--ravia-grad-via) var(--ravia-grad-via-pos, 50%), var(--ravia-grad-to, transparent) var(--ravia-grad-to-pos, 100%)");
        }

        if (d.GradientViaPos.HasValue)
        {
            AppendDecl(sb, "--ravia-grad-via-pos", FormatFloat(d.GradientViaPos.Value * 100f) + "%");
        }

        if (d.GradientTo.HasValue)
        {
            AppendDecl(sb, "--ravia-grad-to", FormatCssColor(d.GradientTo.Value, customTheme));
        }

        if (d.GradientToPos.HasValue)
        {
            AppendDecl(sb, "--ravia-grad-to-pos", FormatFloat(d.GradientToPos.Value * 100f) + "%");
        }

        if (sb.Length == 0)
        {
            entry = default;
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, rank, sb.ToString());
        return true;
    }

    private static bool TryBuildVisualEffectRule(
        string fullToken,
        string bare,
        StyleDelta d,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry)
    {
        var sb = new StringBuilder(128);
        bool hasTransform = false;
        byte rank = 0;

        if (d.Opacity.HasValue)
        {
            AppendDecl(sb, "opacity", FormatFloat(d.Opacity.Value));
        }

        if (d.TranslateX.HasValue)
        {
            AppendDecl(sb, "--ravia-tx", FormatPx(d.TranslateX.Value));
            hasTransform = true;
            rank = 1;
        }

        if (d.TranslateY.HasValue)
        {
            AppendDecl(sb, "--ravia-ty", FormatPx(d.TranslateY.Value));
            hasTransform = true;
            rank = 1;
        }

        if (d.ScaleX.HasValue)
        {
            AppendDecl(sb, "--ravia-sx", FormatFloat(d.ScaleX.Value));
            hasTransform = true;
            if (bare.StartsWith("scale-x-", StringComparison.Ordinal) || bare.StartsWith("-scale-x-", StringComparison.Ordinal))
            {
                rank = 1;
            }
        }

        if (d.ScaleY.HasValue)
        {
            AppendDecl(sb, "--ravia-sy", FormatFloat(d.ScaleY.Value));
            hasTransform = true;
            if (bare.StartsWith("scale-y-", StringComparison.Ordinal) || bare.StartsWith("-scale-y-", StringComparison.Ordinal))
            {
                rank = 1;
            }
        }

        if (d.RotationRadians.HasValue)
        {
            float deg = d.RotationRadians.Value * (180f / (float)Math.PI);
            AppendDecl(sb, "--ravia-rot", FormatFloat(deg) + "deg");
            hasTransform = true;
            rank = 1;
        }

        if (hasTransform)
        {
            AppendDecl(sb, "transform", ComposedTransformExpr);
        }

        if (d.OriginX.HasValue && d.OriginY.HasValue)
        {
            string ox = FormatFloat(d.OriginX.Value * 100f) + "%";
            string oy = FormatFloat(d.OriginY.Value * 100f) + "%";
            AppendDecl(sb, "transform-origin", $"{ox} {oy}");
        }

        if (sb.Length == 0)
        {
            entry = default;
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, rank, sb.ToString());
        return true;
    }

    private static bool TryBuildShadowRingBlurRule(
        string fullToken,
        StyleDelta d,
        CustomThemeModel customTheme,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry,
        bool emitBgLayerVars = false)
    {
        var sb = new StringBuilder(160);
        byte rank = 0;

        if (d.ShadowCleared)
        {
            AppendDecl(sb, "--ravia-shadow-val", "0 0 #0000");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }
        else if (d.HasShadowPreset)
        {
            string oy = FormatPx(d.ShadowOffsetY ?? 0f);
            string blur = FormatPx(d.ShadowBlur ?? 0f);
            string spread = FormatPx(d.ShadowSpread ?? 0f);
            AppendDecl(sb, "--ravia-shadow-val", $"0 {oy} {blur} {spread} var(--ravia-shadow-color, var(--ravia-shadow))");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }

        if (d.ShadowColorExplicit && d.ShadowColor.HasValue)
        {
            rank = 3;
            AppendDecl(sb, "--ravia-shadow-color", FormatCssColor(d.ShadowColor.Value, customTheme));
        }

        if (d.RingCleared)
        {
            AppendDecl(sb, "--ravia-ring-val", "0 0 #0000");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }
        else if (d.HasRingPreset && d.RingSpread.HasValue)
        {
            string sp = FormatPx(d.RingSpread.Value);
            AppendDecl(sb, "--ravia-ring-val", $"0 0 0 {sp} var(--ravia-ring-color, var(--ravia-focus-ring))");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }

        if (d.RingColorExplicit && d.RingColor.HasValue)
        {
            rank = 3;
            AppendDecl(sb, "--ravia-ring-color", FormatCssColor(d.RingColor.Value, customTheme));
        }

        if (d.ForegroundBlurPx.HasValue)
        {
            float px = d.ForegroundBlurPx.Value;
            AppendDecl(sb, "filter", px <= 0f ? "blur(0px)" : $"blur({FormatPx(px)})");
        }

        if (d.BackdropCleared)
        {
            rank = 1;
            AppendDecl(sb, "--ravia-bd-blur", "0px");
            AppendDecl(sb, "--ravia-bd-sat", "1");
            AppendDecl(sb, "--ravia-bd-contrast", "1");
            AppendDecl(sb, "--ravia-glass-rim-val", "0 0 #0000");
            AppendDecl(sb, "--ravia-bg-fluted", TransparentLayer);
            AppendDecl(sb, "--ravia-glass-fallback-bg", "initial");
            AppendDecl(sb, "backdrop-filter", "none");
            AppendDecl(sb, "-webkit-backdrop-filter", "none");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
            if (emitBgLayerVars)
            {
                AppendComposedBgImageDecls(sb);
            }
        }
        else
        {
            bool hasBackdrop = false;
            if (d.BackdropBlurPx.HasValue)
            {
                rank = 1;
                AppendDecl(sb, "--ravia-bd-blur", FormatPx(d.BackdropBlurPx.Value));
                hasBackdrop = true;
            }

            if (d.BackdropSaturation.HasValue)
            {
                rank = 1;
                AppendDecl(sb, "--ravia-bd-sat", FormatFloat(d.BackdropSaturation.Value));
                hasBackdrop = true;
            }

            if (hasBackdrop)
            {
                AppendDecl(sb, "backdrop-filter", ComposedBackdropExpr);
                AppendDecl(sb, "-webkit-backdrop-filter", ComposedBackdropExpr);
            }
        }

        if (sb.Length == 0)
        {
            entry = default;
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, rank, sb.ToString());
        return true;
    }

    private static bool TryBuildMotionRule(
        string fullToken,
        StyleDelta d,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry,
        bool emitBgLayerVars = false)
    {
        var sb = new StringBuilder(160);
        WebCssRequiredKeyframes keyframes = WebCssRequiredKeyframes.None;
        byte rank = 0;

        if (d.TransitionPropertyReset)
        {
            AppendDecl(sb, "transition-property", "none");
        }
        else if (d.TransitionPropertyMask.HasValue)
        {
            ushort mask = d.TransitionPropertyMask.Value;
            string props = mask switch
            {
                0x1F => "all",
                0x01 => "color, background-color, border-color, text-decoration-color, fill, stroke",
                0x02 => "opacity",
                0x04 => "transform",
                0x08 => "box-shadow",
                0x20 => "width, height, inset, transform",
                _ => "color, background-color, border-color, opacity, box-shadow, transform",
            };
            AppendDecl(sb, "transition-property", props);
            AppendDecl(sb, "transition-duration", "150ms");
            AppendDecl(sb, "transition-timing-function", DefaultTransitionTiming);
        }

        if (d.TransitionDurationSeconds.HasValue)
        {
            rank = 3;
            float ms = d.TransitionDurationSeconds.Value * 1000f;
            AppendDecl(sb, "transition-duration", FormatFloat(ms) + "ms");
        }

        if (d.TransitionUseSpring == true)
        {
            rank = 3;
            AppendDecl(sb, "transition-timing-function", "cubic-bezier(0.22, 1.2, 0.36, 1)");
        }
        else if (d.TransitionEasing is not null)
        {
            rank = 3;
            string easing = d.TransitionEasing switch
            {
                "Linear" => "linear",
                "EaseIn" => "cubic-bezier(0.4, 0, 1, 1)",
                "EaseOut" => "cubic-bezier(0, 0, 0.2, 1)",
                _ => DefaultTransitionTiming,
            };
            AppendDecl(sb, "transition-timing-function", easing);
        }

        if (d.PresetAnimation is not null)
        {
            switch (d.PresetAnimation)
            {
                case "None":
                    rank = 1;
                    AppendDecl(sb, "--ravia-bg-shimmer", TransparentLayer);
                    AppendDecl(sb, "--ravia-bg-shimmer-size", "auto");
                    AppendDecl(sb, "animation", "none");
                    if (emitBgLayerVars)
                    {
                        AppendComposedBgImageDecls(sb);
                    }

                    break;
                case "Spin":
                    AppendDecl(sb, "animation", "ravia-spin 1s linear infinite");
                    keyframes |= WebCssRequiredKeyframes.Spin;
                    break;
                case "Pulse":
                    AppendDecl(sb, "animation", "ravia-pulse 2s cubic-bezier(0.4, 0, 0.6, 1) infinite");
                    keyframes |= WebCssRequiredKeyframes.Pulse;
                    break;
                case "Bounce":
                    AppendDecl(sb, "animation", "ravia-bounce 1s infinite");
                    keyframes |= WebCssRequiredKeyframes.Bounce;
                    break;
                case "Ping":
                    AppendDecl(sb, "animation", "ravia-ping 1s cubic-bezier(0, 0, 0.2, 1) infinite");
                    keyframes |= WebCssRequiredKeyframes.Ping;
                    break;
            }
        }

        if (sb.Length == 0)
        {
            entry = default;
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, rank, sb.ToString(), keyframes);
        return true;
    }
}
