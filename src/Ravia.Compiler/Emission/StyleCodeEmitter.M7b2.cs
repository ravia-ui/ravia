using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static partial class StyleCodeEmitter
{
    private const float MaxBorderPx16 = 4095.9375f;

    /// <summary>
    /// Compile-time Q12.4 (<c>1/16 px</c>) border thickness encoding matching <c>NodeLayoutExt.EncodePx16</c> byte-for-byte.
    /// </summary>
    public static ushort EncodePx16(float px)
    {
        if (float.IsNaN(px) || float.IsInfinity(px) || px <= 0f)
        {
            return 0;
        }

        if (px >= MaxBorderPx16)
        {
            return ushort.MaxValue;
        }

        double scaled = Math.Round((double)px * 16.0, MidpointRounding.AwayFromZero);
        if (scaled <= 0.0)
        {
            return 0;
        }

        return scaled >= ushort.MaxValue ? ushort.MaxValue : (ushort)scaled;
    }

    public static bool TryFormatStaticNodeLayoutPatchExpr(
        StyleDelta d,
        bool includeDirection,
        out string expr)
    {
        uint mask = 0u;
        if (includeDirection && d.TextDirection is not null)
        {
            mask |= 1u << 0; // NodeLayoutPatchMask.TextDirection
        }

        if (d.TextAlignPhysical.HasValue)
        {
            mask |= 1u << 1; // NodeLayoutPatchMask.TextAlignPhysical
        }

        if (d.BorderTopPx.HasValue) mask |= 1u << 2;
        if (d.BorderRightPx.HasValue) mask |= 1u << 3;
        if (d.BorderBottomPx.HasValue) mask |= 1u << 4;
        if (d.BorderLeftPx.HasValue) mask |= 1u << 5;

        if (mask == 0u)
        {
            expr = string.Empty;
            return false;
        }

        var sb = new StringBuilder(128);
        sb.Append("new global::Ravia.NodeLayoutPatch { Mask = (global::Ravia.NodeLayoutPatchMask)0x")
            .Append(mask.ToString("X", CultureInfo.InvariantCulture))
            .Append('u');

        if (includeDirection && d.TextDirection is not null)
        {
            sb.Append(", Direction = global::Ravia.TextDirection.").Append(d.TextDirection);
        }

        if (d.TextAlignPhysical.HasValue && d.TextAlignPhysical.Value)
        {
            sb.Append(", Flags = 1");
        }

        if (d.BorderTopPx.HasValue)
        {
            sb.Append(", BorderTopPx16 = ").Append(EncodePx16(d.BorderTopPx.Value).ToString(CultureInfo.InvariantCulture));
        }

        if (d.BorderRightPx.HasValue)
        {
            sb.Append(", BorderRightPx16 = ").Append(EncodePx16(d.BorderRightPx.Value).ToString(CultureInfo.InvariantCulture));
        }

        if (d.BorderBottomPx.HasValue)
        {
            sb.Append(", BorderBottomPx16 = ").Append(EncodePx16(d.BorderBottomPx.Value).ToString(CultureInfo.InvariantCulture));
        }

        if (d.BorderLeftPx.HasValue)
        {
            sb.Append(", BorderLeftPx16 = ").Append(EncodePx16(d.BorderLeftPx.Value).ToString(CultureInfo.InvariantCulture));
        }

        sb.Append(" }");
        expr = sb.ToString();
        return true;
    }

    public static void EmitNodeLayoutPatchMethod(
        StringBuilder sb,
        string methodName,
        StyleDelta delta,
        bool includeDirection)
    {
        if (!TryFormatStaticNodeLayoutPatchExpr(delta, includeDirection, out string expr))
        {
            sb.Append("    private static global::Ravia.NodeLayoutPatch ").Append(methodName).AppendLine("() => default;");
            return;
        }

        sb.Append("    private static global::Ravia.NodeLayoutPatch ").Append(methodName)
            .Append("() => ").Append(expr).AppendLine(";");
    }

    public static void EmitBaseStyleMethodPair(
        StringBuilder sb,
        string methodName,
        StyleDelta ltrDelta,
        StyleDelta? rtlDelta,
        bool isButton)
    {
        EmitBaseStyleMethod(sb, methodName, ltrDelta, isButton);
        if (rtlDelta is not null)
        {
            EmitBaseStyleMethod(sb, methodName + "_Rtl", rtlDelta, isButton);
        }
    }

    public static void EmitVariantStyleMethodPair(
        StringBuilder sb,
        string methodName,
        StyleDelta ltrDelta,
        StyleDelta? rtlDelta)
    {
        EmitVariantStyleMethod(sb, methodName, ltrDelta);
        if (rtlDelta is not null)
        {
            EmitVariantStyleMethod(sb, methodName + "_Rtl", rtlDelta);
        }
    }

    public static void EmitStyleOverrideMethodPair(
        StringBuilder sb,
        string methodName,
        StyleDelta ltrDelta,
        StyleDelta? rtlDelta,
        bool omitGradient = false)
    {
        EmitStyleOverrideMethod(sb, methodName, ltrDelta, omitGradient);
        if (rtlDelta is not null)
        {
            EmitStyleOverrideMethod(sb, methodName + "_Rtl", rtlDelta, omitGradient);
        }
    }

    public static void EmitStyleOverrideMethod(
        StringBuilder sb,
        string methodName,
        StyleDelta delta,
        bool omitGradient = false)
    {
        string paramList = delta.HasAnySafePadding ? "in global::Ravia.SafeAreaInsets safe" : string.Empty;
        ulong mask = ComputeStyleOverrideMask(delta);
        if (omitGradient)
        {
            mask &= ~(1UL << 62);
        }

        bool includeGradient = !omitGradient && delta.HasAnyGradient;
        string layoutPatchExpr = string.Empty;
        bool hasLayoutPatch = delta.HasAnyNodeLayout && TryFormatStaticNodeLayoutPatchExpr(delta, includeDirection: true, out layoutPatchExpr);
        string fxPatchExpr = string.Empty;
        bool hasFxPatch = delta.HasAnyNodeFx && TryFormatStaticNodeFxPatchExpr(delta, out fxPatchExpr);

        if (mask == 0UL && !hasLayoutPatch && !hasFxPatch)
        {
            sb.Append("    private static global::Ravia.StyleOverride ").Append(methodName).Append('(').Append(paramList).AppendLine(") => global::Ravia.StyleOverride.None;");
            return;
        }

        sb.Append("    private static global::Ravia.StyleOverride ").Append(methodName).Append('(').Append(paramList)
            .AppendLine(") => new global::Ravia.StyleOverride(");
        if (delta.HasAnyStyleChanges)
        {
            sb.AppendLine("        global::Ravia.Style.Default with");
            sb.AppendLine("        {");
            EmitDeltaProperties(sb, delta, isVariantDelta: false);
            sb.Append("        }, (global::Ravia.StyleOverrideMask)0x")
                .Append(mask.ToString("X", CultureInfo.InvariantCulture))
                .Append("UL");
        }
        else
        {
            sb.Append("        global::Ravia.Style.Default, (global::Ravia.StyleOverrideMask)0x")
                .Append(mask.ToString("X", CultureInfo.InvariantCulture))
                .Append("UL");
        }

        bool hasNodeExtOrCustomAr = delta.HasAnyNodeExt || delta.CustomAspectRatio.HasValue || delta.CustomAspectRatioCleared || delta.CursorStyle is not null;
        string effectsExpr = string.Empty;
        bool hasEffects = delta.HasAnyNodeEffects && TryFormatStaticNodeEffectPatchExpr(delta, out effectsExpr);
        if (delta.HasAnyVisualEffect || hasNodeExtOrCustomAr || includeGradient || hasEffects || hasLayoutPatch || hasFxPatch)
        {
            sb.AppendLine(",");
            sb.Append("        new global::Ravia.VisualEffect(")
                .Append(FormatFloat(delta.TranslateX ?? 0f)).Append(", ")
                .Append(FormatFloat(delta.TranslateY ?? 0f)).Append(", ")
                .Append(FormatFloat(delta.ScaleX ?? 1f)).Append(", ")
                .Append(FormatFloat(delta.ScaleY ?? 1f)).Append(", ")
                .Append(FormatFloat(delta.Opacity ?? 1f)).Append(", ")
                .Append(FormatFloat(delta.RotationRadians ?? 0f)).Append(", ")
                .Append(FormatFloat(delta.OriginX ?? 0.5f)).Append(", ")
                .Append(FormatFloat(delta.OriginY ?? 0.5f)).Append(')');

            if (hasNodeExtOrCustomAr || includeGradient || hasEffects || hasLayoutPatch || hasFxPatch)
            {
                sb.AppendLine(",");
                sb.Append("        ");
                if (hasNodeExtOrCustomAr)
                {
                    AppendNodeExtPatchExpr(sb, delta, includeCursor: true);
                }
                else
                {
                    sb.Append("default(global::Ravia.NodeExtPatch)");
                }

                if (includeGradient || hasEffects || hasLayoutPatch || hasFxPatch)
                {
                    sb.AppendLine(",");
                    sb.Append("        ");
                    string gradExpr = string.Empty;
                    bool hasGrad = includeGradient && TryFormatGradientSpecExpr(delta, out gradExpr);
                    sb.Append(hasGrad ? gradExpr : "global::Ravia.GradientSpec.None");
                    sb.Append(", ").Append(includeGradient && delta.GradientCleared ? "true" : "false");
                    if (hasEffects)
                    {
                        sb.AppendLine(",");
                        sb.Append("        ").Append(effectsExpr);
                    }

                    if (hasLayoutPatch)
                    {
                        sb.AppendLine(",");
                        sb.Append("        layoutPatch: ").Append(layoutPatchExpr);
                    }

                    if (hasFxPatch)
                    {
                        sb.AppendLine(",");
                        sb.Append("        fxPatch: ").Append(fxPatchExpr);
                    }
                }

                sb.AppendLine(");");
            }
            else
            {
                sb.AppendLine(");");
            }
        }
        else
        {
            sb.AppendLine(");");
        }
    }
}
