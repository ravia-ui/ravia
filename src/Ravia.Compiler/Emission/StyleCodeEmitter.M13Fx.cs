using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static partial class StyleCodeEmitter
{
    /// <summary>
    /// Formats a compile-time <c>global::Ravia.NodeFxPatch</c> initializer expression for a static
    /// <see cref="StyleDelta"/> containing M13 Tier-1 visual-FX tokens.
    /// </summary>
    public static bool TryFormatStaticNodeFxPatchExpr(StyleDelta d, out string expr)
    {
        expr = "default(global::Ravia.NodeFxPatch)";
        if (!d.HasAnyNodeFx)
        {
            return false;
        }

        var maskParts = new List<string>(6);
        string glassKindExpr = "global::Ravia.GpuFxKind.None";
        string glassFlagsExpr = "global::Ravia.GpuFxFlags.None";
        float gp0 = 0f, gp1 = 0f, gp2 = 0f, gp3 = 0f;
        string innerShadowExpr = "default(global::Ravia.InnerShadow)";
        float grainIntensity = 0f;
        float shimmerSpeed = 1f;
        float shimmerAngle = TailwindParser.DefaultShimmerAngleRad;
        string shimmerColorExpr = "default(global::Ravia.ColorToken)";
        float ringGlowRadius = 0f;
        float ringGlowIntensity = 1f;
        string ringGlowColorExpr = "default(global::Ravia.ColorToken)";

        // 1. Backdrop Liquid / Fluted Glass
        if (d.BackdropGlassCleared)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.ClearBackdropGlass");
        }
        else if (d.BackdropFxKind is not null)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.BackdropGlass");
            glassKindExpr = "global::Ravia.GpuFxKind." + d.BackdropFxKind;
            glassFlagsExpr = $"(global::Ravia.GpuFxFlags)0x{d.BackdropFxFlags.ToString("X", CultureInfo.InvariantCulture)}";
            gp0 = d.GlassParam0 ?? 0f;
            gp1 = d.GlassParam1 ?? 0f;
            gp2 = d.GlassParam2 ?? 0f;
            gp3 = d.GlassParam3 ?? 0f;
        }

        // 2. Analytic Gaussian Inner Shadow (standalone color synthesizes default preset geometry (0, 2, 6, 0))
        if (d.InnerShadowCleared)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.ClearInnerShadow");
        }
        else if (d.HasInnerShadowPreset || d.InnerShadowColor.HasValue)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.InnerShadow");
            float ox = d.InnerShadowOffsetX ?? 0f;
            float oy = d.InnerShadowOffsetY ?? 2f;
            float blur = d.InnerShadowBlur ?? 6f;
            float spread = d.InnerShadowSpread ?? 0f;
            string col = d.InnerShadowColor.HasValue
                ? FormatColorToken(d.InnerShadowColor.Value)
                : "global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.Shadow)";
            innerShadowExpr = $"new global::Ravia.InnerShadow({FormatFloat(ox)}, {FormatFloat(oy)}, {FormatFloat(blur)}, {FormatFloat(spread)}, {col})";
        }

        // 3. Anti-banding IGN Dither
        if (d.DitherEnabled.HasValue)
        {
            maskParts.Add(d.DitherEnabled.Value
                ? "global::Ravia.NodeFxPatchMask.Dither"
                : "global::Ravia.NodeFxPatchMask.ClearDither");
        }

        // 4. Procedural Film Grain
        if (d.GrainCleared)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.ClearGrain");
        }
        else if (d.GrainIntensity.HasValue)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.Grain");
            grainIntensity = d.GrainIntensity.Value;
        }

        // 5. Instanced Specular Shimmer (standalone color synthesizes default speed=1, angle=0.45)
        if (d.ShimmerCleared)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.ClearShimmer");
        }
        else if (d.HasShimmerPreset || d.ShimmerColor.HasValue)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.Shimmer");
            shimmerSpeed = d.ShimmerSpeed ?? 1f;
            shimmerAngle = d.ShimmerAngleRad ?? TailwindParser.DefaultShimmerAngleRad;
            shimmerColorExpr = d.ShimmerColor.HasValue
                ? FormatColorToken(d.ShimmerColor.Value)
                : $"global::Ravia.ColorToken.FromHexRgba(0x{TailwindParser.DefaultShimmerColorRgba8.ToString("X8", CultureInfo.InvariantCulture)}u)";
        }

        // 6. Outer SDF Ring Glow (standalone color synthesizes default radius=8, intensity=1)
        if (d.RingGlowCleared)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.ClearRingGlow");
        }
        else if (d.HasRingGlowPreset || d.RingGlowColor.HasValue)
        {
            maskParts.Add("global::Ravia.NodeFxPatchMask.RingGlow");
            ringGlowRadius = d.RingGlowRadiusPx ?? 8f;
            ringGlowIntensity = d.RingGlowIntensity ?? 1f;
            ringGlowColorExpr = d.RingGlowColor.HasValue
                ? FormatColorToken(d.RingGlowColor.Value)
                : "global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.FocusRing)";
        }

        if (maskParts.Count == 0)
        {
            return false;
        }

        var sb = new StringBuilder(224);
        sb.Append("new global::Ravia.NodeFxPatch(");
        for (int i = 0; i < maskParts.Count; i++)
        {
            if (i > 0) sb.Append(" | ");
            sb.Append(maskParts[i]);
        }

        if (d.BackdropFxKind is not null && !d.BackdropGlassCleared)
        {
            sb.Append(", backdropFxKind: ").Append(glassKindExpr)
                .Append(", backdropFxFlags: ").Append(glassFlagsExpr)
                .Append(", glassParam0: ").Append(FormatFloat(gp0))
                .Append(", glassParam1: ").Append(FormatFloat(gp1))
                .Append(", glassParam2: ").Append(FormatFloat(gp2))
                .Append(", glassParam3: ").Append(FormatFloat(gp3));
        }

        if (!d.InnerShadowCleared && (d.HasInnerShadowPreset || d.InnerShadowColor.HasValue))
        {
            sb.Append(", innerShadow: ").Append(innerShadowExpr);
        }

        if (!d.GrainCleared && d.GrainIntensity.HasValue)
        {
            sb.Append(", grainIntensity: ").Append(FormatFloat(grainIntensity));
        }

        if (!d.ShimmerCleared && (d.HasShimmerPreset || d.ShimmerColor.HasValue))
        {
            sb.Append(", shimmerSpeed: ").Append(FormatFloat(shimmerSpeed))
                .Append(", shimmerAngleRad: ").Append(FormatFloat(shimmerAngle))
                .Append(", shimmerColor: ").Append(shimmerColorExpr);
        }

        if (!d.RingGlowCleared && (d.HasRingGlowPreset || d.RingGlowColor.HasValue))
        {
            sb.Append(", ringGlowRadiusPx: ").Append(FormatFloat(ringGlowRadius))
                .Append(", ringGlowIntensity: ").Append(FormatFloat(ringGlowIntensity))
                .Append(", ringGlowColor: ").Append(ringGlowColorExpr);
        }

        sb.Append(')');
        expr = sb.ToString();
        return true;
    }

    /// <summary>
    /// Emits a Hot-Reload-safe <c>private static global::Ravia.NodeFxPatch</c> factory method (never a
    /// <c>static readonly</c> field) so <c>Debug</c> Hot Reload remains rude-edit-free and <c>Release</c>
    /// NativeAOT constant-folds cleanly.
    /// </summary>
    public static void EmitNodeFxPatchMethod(StringBuilder sb, string methodName, StyleDelta delta)
    {
        if (!TryFormatStaticNodeFxPatchExpr(delta, out string expr))
        {
            sb.Append("    private static global::Ravia.NodeFxPatch ").Append(methodName).AppendLine("() => default;");
            return;
        }

        sb.Append("    private static global::Ravia.NodeFxPatch ").Append(methodName)
            .Append("() => ").Append(expr).AppendLine(";");
    }
}
