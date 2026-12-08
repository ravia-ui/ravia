using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static partial class StyleCodeEmitter
{
    private const uint HeroFnvOffsetBasis = 2166136261u;
    private const uint HeroFnvPrime = 16777619u;

    /// <summary>
    /// Compile-time FNV-1a 32-bit hash matching <c>Ravia.HeroKey.From(ReadOnlySpan&lt;char&gt;)</c> bit-for-bit
    /// so string-literal <c>HeroKey="..."</c> attributes lower to zero-GC <c>new HeroKey(0x...u)</c>.
    /// </summary>
    public static uint ComputeHeroKeyHash(string literal)
    {
        if (string.IsNullOrEmpty(literal))
        {
            return 0u;
        }

        uint hash = HeroFnvOffsetBasis;
        for (int i = 0; i < literal.Length; i++)
        {
            char c = literal[i];
            hash ^= (byte)(c & 0xFF);
            hash *= HeroFnvPrime;
            if (c > 0xFF)
            {
                hash ^= (byte)(c >> 8);
                hash *= HeroFnvPrime;
            }
        }

        return hash == 0u ? 1u : hash;
    }

    /// <summary>
    /// Formats a compile-time <c>global::Ravia.NodeEffectPatch</c> initializer expression for a static
    /// <see cref="StyleDelta"/> containing blur, backdrop, or dedicated <c>ring-*</c> tokens.
    /// </summary>
    public static bool TryFormatStaticNodeEffectPatchExpr(StyleDelta d, out string expr)
    {
        expr = "default(global::Ravia.NodeEffectPatch)";
        if (!d.HasAnyNodeEffects)
        {
            return false;
        }

        var maskParts = new List<string>(5);
        float backdropBlur = 0f;
        float backdropSat = 1f;
        float fgBlur = 0f;
        string ringShadowExpr = "default(global::Ravia.ExtraShadow)";

        if (d.BackdropCleared)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.ClearBackdrop");
        }

        if (d.BackdropBlurPx.HasValue && (!d.BackdropCleared || d.BackdropBlurPx.Value > 0f))
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.BackdropBlur");
            backdropBlur = d.BackdropBlurPx.Value;
        }

        if (d.BackdropSaturation.HasValue && !d.BackdropCleared)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.BackdropSaturation");
            backdropSat = d.BackdropSaturation.Value;
        }

        if (d.ForegroundBlurPx.HasValue)
        {
            if (d.ForegroundBlurPx.Value <= 0f)
            {
                maskParts.Add("global::Ravia.NodeEffectPatchMask.ClearForegroundBlur");
            }
            else
            {
                maskParts.Add("global::Ravia.NodeEffectPatchMask.ForegroundBlur");
                fgBlur = d.ForegroundBlurPx.Value;
            }
        }

        if (d.ShadowCleared)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.ClearExtraShadows");
        }

        if (d.RingCleared)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.RingShadow");
            maskParts.Add("global::Ravia.NodeEffectPatchMask.RingColor");
            ringShadowExpr = "default(global::Ravia.ExtraShadow)";
        }
        else if (d.RingSpread.HasValue || d.RingColor.HasValue)
        {
            if (d.RingSpread.HasValue)
            {
                maskParts.Add("global::Ravia.NodeEffectPatchMask.RingShadow");
            }

            if (d.RingColor.HasValue)
            {
                maskParts.Add("global::Ravia.NodeEffectPatchMask.RingColor");
            }

            float spread = d.RingSpread ?? 0f;
            string colorExpr = d.RingColor.HasValue
                ? FormatColorToken(d.RingColor.Value)
                : "default(global::Ravia.ColorToken)";
            ringShadowExpr = $"new global::Ravia.ExtraShadow(0f, 0f, 0f, {FormatFloat(spread)}, {colorExpr})";
        }

        if (maskParts.Count == 0)
        {
            return false;
        }

        var sb = new StringBuilder(160);
        sb.Append("new global::Ravia.NodeEffectPatch(");
        for (int i = 0; i < maskParts.Count; i++)
        {
            if (i > 0) sb.Append(" | ");
            sb.Append(maskParts[i]);
        }

        sb.Append(", backdropBlurPx: ").Append(FormatFloat(backdropBlur))
            .Append(", backdropSaturation: ").Append(FormatFloat(backdropSat))
            .Append(", backdropFallbackColor: default(global::Ravia.ColorToken)")
            .Append(", backdropFallbackSolid: false")
            .Append(", foregroundBlurPx: ").Append(FormatFloat(fgBlur))
            .Append(", extraShadowCount: 0, extraShadow0: default, extraShadow1: default, extraShadow2: default")
            .Append(", ringShadow: ").Append(ringShadowExpr)
            .Append(')');
        expr = sb.ToString();
        return true;
    }

    public static string FormatHeroKeyLiteralExpr(string literal)
    {
        uint hash = ComputeHeroKeyHash(literal);
        return hash == 0u
            ? "global::Ravia.HeroKey.None"
            : $"new global::Ravia.HeroKey(0x{hash.ToString("X8", CultureInfo.InvariantCulture)}u)";
    }
}
