using System.Globalization;

namespace Ravia.Diagnostics;

public static partial class TailwindStylePatchParser
{
    private struct GradientAccumulator
    {
        public byte Kind;
        public float AngleDeg;
        public ColorToken From;
        public ColorToken Via;
        public ColorToken To;
        public bool HasFrom;
        public bool HasVia;
        public bool HasTo;
        public float FromPos;
        public float ViaPos;
        public float ToPos;
        public bool Cleared;

        public static GradientAccumulator Empty => new()
        {
            AngleDeg = 90f,
            FromPos = 0f,
            ViaPos = 0.5f,
            ToPos = 1f,
        };

        public readonly bool TryBuild(out GradientSpec spec, out bool cleared)
        {
            if (Cleared)
            {
                spec = GradientSpec.None;
                cleared = true;
                return true;
            }

            cleared = false;
            if (Kind == 0 || (!HasFrom && !HasVia && !HasTo))
            {
                spec = GradientSpec.None;
                return false;
            }

            ColorToken c0 = HasFrom ? From : ColorToken.Transparent;
            ColorToken cLast = HasTo ? To : ColorToken.Transparent;
            if (Kind == 1)
            {
                spec = HasVia
                    ? GradientSpec.Linear(AngleDeg, c0, Via, cLast, FromPos, ViaPos, ToPos)
                    : GradientSpec.Linear(AngleDeg, c0, cLast, FromPos, ToPos);
                return spec.IsActive;
            }

            if (Kind == 2)
            {
                spec = HasVia
                    ? GradientSpec.Radial(c0, Via, cLast, 0.5f, 0.5f, 0f, 0f, FromPos, ViaPos, ToPos)
                    : GradientSpec.Radial(c0, cLast, 0.5f, 0.5f, 0f, 0f, FromPos, ToPos);
                return spec.IsActive;
            }

            spec = GradientSpec.None;
            return false;
        }
    }

    private static bool TryApplyM5a2DiagnosticToken(
        string token,
        ref Style v,
        ref StyleOverrideMask mask,
        ref VisualEffect fx,
        ref NodeExtPatch nodeExt,
        ref GradientAccumulator grad)
    {
        switch (token)
        {
            case "aspect-auto":
                v.AspectRatio = AspectRatioPreset.None;
                mask |= StyleOverrideMask.AspectRatio | StyleOverrideMask.NodeExt;
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCustomAspectRatio(null));
                return true;
            case "aspect-square":
                v.AspectRatio = AspectRatioPreset.Square;
                mask |= StyleOverrideMask.AspectRatio | StyleOverrideMask.NodeExt;
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCustomAspectRatio(null));
                return true;
            case "aspect-video":
                v.AspectRatio = AspectRatioPreset.Video;
                mask |= StyleOverrideMask.AspectRatio | StyleOverrideMask.NodeExt;
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCustomAspectRatio(null));
                return true;
            case "aspect-4/3":
                v.AspectRatio = AspectRatioPreset.Photo;
                mask |= StyleOverrideMask.AspectRatio | StyleOverrideMask.NodeExt;
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCustomAspectRatio(null));
                return true;
            case "aspect-9/16":
                v.AspectRatio = AspectRatioPreset.Portrait;
                mask |= StyleOverrideMask.AspectRatio | StyleOverrideMask.NodeExt;
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCustomAspectRatio(null));
                return true;
            case "bg-none":
                grad.Cleared = true;
                grad.Kind = 0;
                return true;
            case "bg-radial":
                grad.Kind = 2;
                grad.Cleared = false;
                return true;
            case "bg-gradient-to-t": grad.Kind = 1; grad.AngleDeg = 0f; grad.Cleared = false; return true;
            case "bg-gradient-to-tr": grad.Kind = 1; grad.AngleDeg = 45f; grad.Cleared = false; return true;
            case "bg-gradient-to-r": grad.Kind = 1; grad.AngleDeg = 90f; grad.Cleared = false; return true;
            case "bg-gradient-to-br": grad.Kind = 1; grad.AngleDeg = 135f; grad.Cleared = false; return true;
            case "bg-gradient-to-b": grad.Kind = 1; grad.AngleDeg = 180f; grad.Cleared = false; return true;
            case "bg-gradient-to-bl": grad.Kind = 1; grad.AngleDeg = 225f; grad.Cleared = false; return true;
            case "bg-gradient-to-l": grad.Kind = 1; grad.AngleDeg = 270f; grad.Cleared = false; return true;
            case "bg-gradient-to-tl": grad.Kind = 1; grad.AngleDeg = 315f; grad.Cleared = false; return true;
            case "cursor-auto": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Auto)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-default": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Default)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-pointer": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Pointer)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-text": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Text)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-grab": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Grab)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-grabbing": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Grabbing)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-move": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Move)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-crosshair": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.Crosshair)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-not-allowed": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.NotAllowed)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-ew-resize": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.ResizeEw)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-ns-resize": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.ResizeNs)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-nwse-resize": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.ResizeNwse)); mask |= StyleOverrideMask.NodeExt; return true;
            case "cursor-nesw-resize": nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCursorStyle(CursorStyle.ResizeNesw)); mask |= StyleOverrideMask.NodeExt; return true;
        }

        if (TryMatchPrefix(token, "aspect-[", out string arRaw) && arRaw.EndsWith(']') && arRaw.Length > 1)
        {
            string inner = arRaw[..^1].Trim();
            if (TryParsePositiveRatio(inner, out float ratio))
            {
                v.AspectRatio = AspectRatioPreset.None;
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForCustomAspectRatio(ratio));
                mask |= StyleOverrideMask.AspectRatio | StyleOverrideMask.NodeExt;
                return true;
            }
        }

        if (TryMatchPrefix(token, "-rotate-", out string negRot) && TryParseRotateDiagRadians(negRot, out float negRad))
        {
            fx.RotationRadians = -negRad;
            mask |= StyleOverrideMask.Rotation;
            return true;
        }

        if (TryMatchPrefix(token, "rotate-", out string rot) && TryParseRotateDiagRadians(rot, out float rad))
        {
            fx.RotationRadians = rad;
            mask |= StyleOverrideMask.Rotation;
            return true;
        }

        if (TryMatchPrefix(token, "-scale-x-", out string negSx) && TryParseScaleDiag(negSx, out float sxVal))
        {
            fx.ScaleX = -sxVal;
            mask |= StyleOverrideMask.ScaleX;
            return true;
        }

        if (TryMatchPrefix(token, "-scale-y-", out string negSy) && TryParseScaleDiag(negSy, out float syVal))
        {
            fx.ScaleY = -syVal;
            mask |= StyleOverrideMask.ScaleY;
            return true;
        }

        if (TryMatchPrefix(token, "-scale-", out string negS) && TryParseScaleDiag(negS, out float sVal))
        {
            fx.ScaleX = -sVal;
            fx.ScaleY = -sVal;
            mask |= StyleOverrideMask.ScaleAll;
            return true;
        }

        if (TryMatchPrefix(token, "scale-x-", out string sxRaw) && TryParseScaleDiag(sxRaw, out float sx))
        {
            fx.ScaleX = sx;
            mask |= StyleOverrideMask.ScaleX;
            return true;
        }

        if (TryMatchPrefix(token, "scale-y-", out string syRaw) && TryParseScaleDiag(syRaw, out float sy))
        {
            fx.ScaleY = sy;
            mask |= StyleOverrideMask.ScaleY;
            return true;
        }

        if (TryMatchPrefix(token, "scale-[", out string scArb) && scArb.EndsWith(']') &&
            float.TryParse(scArb[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float scFactor) &&
            float.IsFinite(scFactor) && MathF.Abs(scFactor) <= 1000f)
        {
            fx.ScaleX = scFactor;
            fx.ScaleY = scFactor;
            mask |= StyleOverrideMask.ScaleAll;
            return true;
        }

        if (TryMatchPrefix(token, "bg-gradient-[", out string gradAngRaw) && gradAngRaw.EndsWith(']') &&
            TryParseAngleDiagDegrees(gradAngRaw[..^1].Trim(), out float angleDeg))
        {
            grad.Kind = 1;
            grad.AngleDeg = angleDeg;
            grad.Cleared = false;
            return true;
        }

        if (TryMatchPrefix(token, "from-", out string fromVal))
        {
            if (TryParseStopPercentDiag(fromVal, out float p))
            {
                grad.FromPos = p;
                return true;
            }

            if (TryParseColorSpec(fromVal, ColorUsage.Background, out ColorToken c))
            {
                grad.From = c;
                grad.HasFrom = true;
                return true;
            }
        }

        if (TryMatchPrefix(token, "via-", out string viaVal))
        {
            if (TryParseStopPercentDiag(viaVal, out float p))
            {
                grad.ViaPos = p;
                return true;
            }

            if (TryParseColorSpec(viaVal, ColorUsage.Background, out ColorToken c))
            {
                grad.Via = c;
                grad.HasVia = true;
                return true;
            }
        }

        if (TryMatchPrefix(token, "to-", out string toVal))
        {
            if (TryParseStopPercentDiag(toVal, out float p))
            {
                grad.ToPos = p;
                return true;
            }

            if (TryParseColorSpec(toVal, ColorUsage.Background, out ColorToken c))
            {
                grad.To = c;
                grad.HasTo = true;
                return true;
            }
        }

        return false;
    }

    private static bool TryParsePositiveRatio(string inner, out float ratio)
    {
        ratio = 0f;
        int slash = inner.IndexOf('/');
        if (slash >= 0)
        {
            if (inner.IndexOf('/', slash + 1) >= 0) return false;
            if (!float.TryParse(inner[..slash].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float w) ||
                !float.TryParse(inner[(slash + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float h) ||
                !float.IsFinite(w) || !float.IsFinite(h) || w <= 0f || h <= 0f)
            {
                return false;
            }

            ratio = w / h;
            return float.IsFinite(ratio) && ratio > 0f;
        }

        return float.TryParse(inner, NumberStyles.Float, CultureInfo.InvariantCulture, out ratio) &&
               float.IsFinite(ratio) && ratio > 0f;
    }

    private static bool TryParseRotateDiagRadians(string val, out float radians)
    {
        radians = 0f;
        if (val.StartsWith('[') && val.EndsWith(']') && val.Length > 2)
        {
            if (TryParseAngleDiagDegrees(val[1..^1].Trim(), out float deg))
            {
                radians = deg * (MathF.PI / 180f);
                return true;
            }

            return false;
        }

        if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float presetDeg) &&
            float.IsFinite(presetDeg))
        {
            radians = presetDeg * (MathF.PI / 180f);
            return true;
        }

        return false;
    }

    private static bool TryParseAngleDiagDegrees(string inner, out float degrees)
    {
        degrees = 0f;
        if (inner.EndsWith("deg", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(inner[..^3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out degrees) &&
            float.IsFinite(degrees))
        {
            return true;
        }

        if (inner.EndsWith("rad", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(inner[..^3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float rad) &&
            float.IsFinite(rad))
        {
            degrees = rad * (180f / MathF.PI);
            return true;
        }

        if (inner.EndsWith("turn", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(inner[..^4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float turns) &&
            float.IsFinite(turns))
        {
            degrees = turns * 360f;
            return true;
        }

        if (inner.EndsWith("grad", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(inner[..^4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float grad) &&
            float.IsFinite(grad))
        {
            degrees = grad * 0.9f;
            return true;
        }

        return false;
    }

    private static bool TryParseScaleDiag(string val, out float scale)
    {
        scale = 1f;
        if (val.StartsWith('[') && val.EndsWith(']') && val.Length > 2)
        {
            return float.TryParse(val[1..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale) &&
                   float.IsFinite(scale) && MathF.Abs(scale) <= 1000f;
        }

        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct) &&
            pct is >= 0 and <= 500)
        {
            scale = pct / 100f;
            return true;
        }

        return false;
    }

    private static bool TryParseStopPercentDiag(string val, out float normalized)
    {
        normalized = 0f;
        string? num = null;
        if (val.EndsWith('%'))
        {
            num = val[..^1];
        }
        else if (val.StartsWith('[') && val.EndsWith("%]", StringComparison.Ordinal) && val.Length > 3)
        {
            num = val[1..^2].Trim();
        }

        if (num is not null &&
            float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float pct) &&
            float.IsFinite(pct) && pct >= 0f && pct <= 100f)
        {
            normalized = pct / 100f;
            return true;
        }

        return false;
    }
}
