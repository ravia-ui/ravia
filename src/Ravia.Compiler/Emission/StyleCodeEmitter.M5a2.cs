using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static partial class StyleCodeEmitter
{
    /// <summary>
    /// Formats a compile-time <c>GradientSpec</c> expression from a self-contained
    /// <see cref="StyleDelta"/> (returns <c>false</c> if cleared or lacking both kind and color stops).
    /// </summary>
    public static bool TryFormatGradientSpecExpr(StyleDelta d, out string expr)
    {
        expr = "global::Ravia.GradientSpec.None";
        if (d.GradientCleared || !d.GradientKind.HasValue || d.GradientKind.Value == 0)
        {
            return false;
        }

        if (!d.GradientFrom.HasValue && !d.GradientVia.HasValue && !d.GradientTo.HasValue)
        {
            return false;
        }

        string c0 = d.GradientFrom.HasValue
            ? FormatColorToken(d.GradientFrom.Value)
            : "global::Ravia.ColorToken.Transparent";
        string cLast = d.GradientTo.HasValue
            ? FormatColorToken(d.GradientTo.Value)
            : "global::Ravia.ColorToken.Transparent";
        float p0 = d.GradientFromPos ?? 0f;
        float pLast = d.GradientToPos ?? 1f;

        if (d.GradientKind.Value == 1)
        {
            float angleDeg = d.GradientAngleDeg ?? 90f;
            if (d.GradientVia.HasValue)
            {
                string cMid = FormatColorToken(d.GradientVia.Value);
                float pMid = d.GradientViaPos ?? 0.5f;
                expr = $"global::Ravia.GradientSpec.Linear({FormatFloat(angleDeg)}, {c0}, {cMid}, {cLast}, {FormatFloat(p0)}, {FormatFloat(pMid)}, {FormatFloat(pLast)})";
            }
            else
            {
                expr = $"global::Ravia.GradientSpec.Linear({FormatFloat(angleDeg)}, {c0}, {cLast}, {FormatFloat(p0)}, {FormatFloat(pLast)})";
            }

            return true;
        }

        if (d.GradientKind.Value == 2)
        {
            if (d.GradientVia.HasValue)
            {
                string cMid = FormatColorToken(d.GradientVia.Value);
                float pMid = d.GradientViaPos ?? 0.5f;
                expr = $"global::Ravia.GradientSpec.Radial({c0}, {cMid}, {cLast}, 0.5f, 0.5f, 0f, 0f, {FormatFloat(p0)}, {FormatFloat(pMid)}, {FormatFloat(pLast)})";
            }
            else
            {
                expr = $"global::Ravia.GradientSpec.Radial({c0}, {cLast}, 0.5f, 0.5f, 0f, 0f, {FormatFloat(p0)}, {FormatFloat(pLast)})";
            }

            return true;
        }

        return false;
    }
}
