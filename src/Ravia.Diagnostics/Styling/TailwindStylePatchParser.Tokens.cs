using System.Globalization;

namespace Ravia.Diagnostics;

public static partial class TailwindStylePatchParser
{
    private enum ColorUsage : byte
    {
        Background = 0,
        Text = 1,
        Border = 2,
    }

    private static bool TryApplyTypographyOrGridOrEffectToken(
        string token,
        ref Style v,
        ref StyleOverrideMask mask,
        ref VisualEffect fx,
        ref NodeExtPatch nodeExt)
    {
        switch (token)
        {
            case "font-thin": v.FontWeight = 100; mask |= StyleOverrideMask.FontWeight; return true;
            case "font-extralight": v.FontWeight = 200; mask |= StyleOverrideMask.FontWeight; return true;
            case "font-light": v.FontWeight = 300; mask |= StyleOverrideMask.FontWeight; return true;
            case "font-extrabold": v.FontWeight = 800; mask |= StyleOverrideMask.FontWeight; return true;
            case "font-black": v.FontWeight = 900; mask |= StyleOverrideMask.FontWeight; return true;
            case "font-sans":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForFontFamily(RaviaFontRegistry.DefaultSansFamilyId));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "italic":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForItalic(true));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "not-italic":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForItalic(false));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "underline":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForUnderline(true));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "no-underline":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForUnderline(false));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "line-through":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForStrikethrough(true));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "no-line-through":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForStrikethrough(false));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "tabular-nums":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForTabularNums(true));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "normal-nums":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForTabularNums(false));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "text-left":
            case "text-start":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForTextAlign(TextAlign.Start));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "text-center":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForTextAlign(TextAlign.Center));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "text-right":
            case "text-end":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForTextAlign(TextAlign.End));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "text-fade":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForTextOverflow(TextOverflow.Fade));
                v.Overflow = OverflowMode.Clip;
                mask |= StyleOverrideMask.NodeExt | StyleOverrideMask.Overflow;
                return true;
            case "text-scale-none":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForIgnoreTextScale(true));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "tracking-tighter":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(-0.8f));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "tracking-tight":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(-0.4f));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "tracking-normal":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(0f));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "tracking-wide":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(0.4f));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "tracking-wider":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(0.8f));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "tracking-widest":
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(1.6f));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            case "text-xs":
                v.FontSize = 12f;
                v.LineHeight = 16f;
                mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
                return true;
            case "text-sm":
                v.FontSize = 14f;
                v.LineHeight = 20f;
                mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
                return true;
            case "text-base":
                v.FontSize = 16f;
                v.LineHeight = 24f;
                mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
                return true;
            case "text-lg":
                v.FontSize = 18f;
                v.LineHeight = 26f;
                mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
                return true;
            case "text-xl":
                v.FontSize = 20f;
                v.LineHeight = 28f;
                mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
                return true;
            case "text-2xl":
                v.FontSize = 24f;
                v.LineHeight = 32f;
                mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
                return true;
            case "text-3xl":
                v.FontSize = 30f;
                v.LineHeight = 38f;
                mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
                return true;
            case "shadow-none":
                ApplyShadowPreset(ref v, ref mask, 0f, 0f, 0f, ColorToken.Transparent);
                return true;
            case "shadow-sm":
                ApplyShadowPreset(ref v, ref mask, 1f, 2f, 0f, ColorToken.FromRgba(0, 0, 0, 38));
                return true;
            case "shadow":
                ApplyShadowPreset(ref v, ref mask, 2f, 4f, 0f, ColorToken.FromRgba(0, 0, 0, 51));
                return true;
            case "shadow-md":
                ApplyShadowPreset(ref v, ref mask, 4f, 8f, -1f, ColorToken.FromRgba(0, 0, 0, 64));
                return true;
            case "shadow-lg":
                ApplyShadowPreset(ref v, ref mask, 8f, 16f, -2f, ColorToken.FromRgba(0, 0, 0, 77));
                return true;
            case "shadow-xl":
                ApplyShadowPreset(ref v, ref mask, 12f, 24f, -4f, ColorToken.FromRgba(0, 0, 0, 96));
                return true;
            case "shadow-2xl":
                ApplyShadowPreset(ref v, ref mask, 20f, 36f, -6f, ColorToken.FromRgba(0, 0, 0, 115));
                return true;
        }

        if (TryMatchPrefix(token, "font-[", out string famRaw) && famRaw.EndsWith(']') && famRaw.Length > 1)
        {
            string family = famRaw[..^1].Trim().Replace('_', ' ');
            bool valid = family.Length > 0;
            for (int i = 0; i < family.Length && valid; i++)
            {
                char ch = family[i];
                if (ch is '"' or '\'' or '|' or '\\' || char.IsControl(ch))
                {
                    valid = false;
                }
            }

            if (valid)
            {
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForFontFamily(RaviaFontRegistry.GetOrRegisterId(family)));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            }
        }

        if (TryMatchPrefix(token, "tracking-[", out string trkRaw) && trkRaw.EndsWith(']') && trkRaw.Length > 2)
        {
            string inner = trkRaw[..^1].Trim();
            if (inner.EndsWith("px", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(inner[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float trkPx) &&
                float.IsFinite(trkPx))
            {
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(trkPx));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            }

            if (inner.EndsWith("em", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(inner[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float trkEm) &&
                float.IsFinite(trkEm))
            {
                nodeExt = NodeExtPatch.Merge(in nodeExt, NodeExtPatch.ForLetterSpacing(trkEm * 16f));
                mask |= StyleOverrideMask.NodeExt;
                return true;
            }
        }

        if (TryMatchPrefix(token, "text-", out string s) && TryParseBracketPx(s, out float fsPx) && fsPx > 0f)
        {
            v.FontSize = fsPx;
            v.LineHeight = MathF.Round(fsPx * 1.4f);
            mask |= StyleOverrideMask.FontSize | StyleOverrideMask.LineHeight;
            return true;
        }

        if (TryMatchPrefix(token, "leading-", out s) && TryParseBracketPx(s, out float lhPx) && lhPx > 0f)
        {
            v.LineHeight = lhPx;
            mask |= StyleOverrideMask.LineHeight;
            return true;
        }

        if (TryMatchPrefix(token, "grid-cols-", out s) &&
            byte.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte cols) &&
            cols is >= 1 and <= Style.MaxGridTracks)
        {
            v.GridColumns = cols;
            mask |= StyleOverrideMask.GridLayout;
            return true;
        }

        if (string.Equals(token, "col-span-full", StringComparison.Ordinal))
        {
            v.GridColSpan = Style.GridColSpanFull;
            mask |= StyleOverrideMask.GridColSpan;
            return true;
        }

        if (TryMatchPrefix(token, "col-span-", out s) &&
            byte.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte cSpan) &&
            cSpan is >= 1 and <= Style.MaxGridTracks)
        {
            v.GridColSpan = cSpan;
            mask |= StyleOverrideMask.GridColSpan;
            return true;
        }

        if (TryMatchPrefix(token, "row-span-", out s) &&
            byte.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte rSpan) &&
            rSpan is >= 1 and <= Style.MaxGridTracks)
        {
            v.GridRowSpan = rSpan;
            mask |= StyleOverrideMask.GridRowSpan;
            return true;
        }

        if (TryMatchPrefix(token, "opacity-", out s) &&
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct) &&
            pct is >= 0 and <= 100)
        {
            fx.Opacity = pct / 100f;
            mask |= StyleOverrideMask.Opacity;
            return true;
        }

        if (TryMatchPrefix(token, "scale-", out s) &&
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int scPct) &&
            scPct is >= 0 and <= 500)
        {
            fx.ScaleX = scPct / 100f;
            fx.ScaleY = scPct / 100f;
            mask |= StyleOverrideMask.ScaleAll;
            return true;
        }

        if (TryMatchPrefix(token, "translate-x-", out s) && TryParseSpacing(s, out float tx))
        {
            fx.TranslateX = tx;
            mask |= StyleOverrideMask.TranslateX;
            return true;
        }

        if (TryMatchPrefix(token, "translate-y-", out s) && TryParseSpacing(s, out float ty))
        {
            fx.TranslateY = ty;
            mask |= StyleOverrideMask.TranslateY;
            return true;
        }

        return false;
    }

    private static void ApplyShadowPreset(
        ref Style v,
        ref StyleOverrideMask mask,
        float offsetY,
        float blur,
        float spread,
        ColorToken color)
    {
        v.ShadowOffsetX = 0f;
        v.ShadowOffsetY = offsetY;
        v.ShadowBlur = blur;
        v.ShadowSpread = spread;
        v.ShadowColor = color;
        mask |= StyleOverrideMask.ShadowOffsetX |
                StyleOverrideMask.ShadowOffsetY |
                StyleOverrideMask.ShadowBlur |
                StyleOverrideMask.ShadowSpread |
                StyleOverrideMask.ShadowColor;
    }

    private static bool TryApplyColorUtilityToken(string token, ref Style v, ref StyleOverrideMask mask)
    {
        if (TryMatchPrefix(token, "bg-", out string bgSpec) &&
            TryParseColorSpec(bgSpec, ColorUsage.Background, out ColorToken bg))
        {
            v.Background = bg;
            mask |= StyleOverrideMask.Background;
            return true;
        }

        if (TryMatchPrefix(token, "text-", out string fgSpec) &&
            TryParseColorSpec(fgSpec, ColorUsage.Text, out ColorToken fg))
        {
            v.TextColor = fg;
            mask |= StyleOverrideMask.TextColor;
            return true;
        }

        if (TryMatchPrefix(token, "border-", out string bcSpec) &&
            TryParseColorSpec(bcSpec, ColorUsage.Border, out ColorToken bc))
        {
            v.BorderColor = bc;
            mask |= StyleOverrideMask.BorderColor;
            return true;
        }

        return false;
    }

    private static bool TryParseColorSpec(string rawSpec, ColorUsage usage, out ColorToken token)
    {
        token = default;
        string spec = rawSpec;
        int? opacityPercent = null;
        int slashIdx = rawSpec.LastIndexOf('/');
        if (slashIdx > 0 && slashIdx < rawSpec.Length - 1)
        {
            ReadOnlySpan<char> opSpan = rawSpec.AsSpan(slashIdx + 1);
            if (!int.TryParse(opSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int pct) ||
                pct < 0 || pct > 100)
            {
                return false;
            }

            opacityPercent = pct;
            spec = rawSpec[..slashIdx];
        }

        spec = UnwrapBrackets(spec);
        if (spec.StartsWith('#'))
        {
            if (!TryParseHexColor(spec.AsSpan(1), out ColorToken hexToken))
            {
                return false;
            }

            token = opacityPercent.HasValue ? ApplyLiteralOpacity(hexToken, opacityPercent.Value) : hexToken;
            return true;
        }

        ThemeColorId? themeId = (spec, usage) switch
        {
            ("transparent", _) => ThemeColorId.Transparent,
            ("app", _) => ThemeColorId.AppBackground,
            ("surface", _) => ThemeColorId.Surface,
            ("surface-elevated" or "elevated", _) => ThemeColorId.SurfaceElevated,
            ("surface-hover", _) => ThemeColorId.SurfaceHover,
            ("subtle" or "border-subtle", _) => ThemeColorId.BorderSubtle,
            ("strong" or "border-strong", _) => ThemeColorId.BorderStrong,
            ("primary" or "text-primary", _) => ThemeColorId.TextPrimary,
            ("secondary" or "text-secondary", _) => ThemeColorId.TextSecondary,
            ("muted", ColorUsage.Background) => ThemeColorId.AccentMuted,
            ("muted" or "text-muted", _) => ThemeColorId.TextMuted,
            ("accent", _) => ThemeColorId.Accent,
            ("accent-muted", _) => ThemeColorId.AccentMuted,
            ("accent-hover", _) => ThemeColorId.AccentHover,
            ("accent-pressed", _) => ThemeColorId.AccentPressed,
            ("success" or "status-success", _) => ThemeColorId.StatusSuccess,
            ("danger" or "error", _) => ThemeColorId.Danger,
            ("warning", _) => ThemeColorId.Warning,
            ("badge", ColorUsage.Background) => ThemeColorId.BadgeBackground,
            ("badge", ColorUsage.Border) => ThemeColorId.BadgeBorder,
            ("badge", ColorUsage.Text) => ThemeColorId.BadgeText,
            ("focus-ring", _) => ThemeColorId.FocusRing,
            _ => null,
        };

        if (themeId.HasValue)
        {
            token = opacityPercent.HasValue
                ? ColorToken.FromThemeOpacity(themeId.Value, opacityPercent.Value)
                : ColorToken.FromTheme(themeId.Value);
            return true;
        }

        uint? literal = spec switch
        {
            "white" => 0xFFFFFFFFu,
            "black" => 0x000000FFu,
            "slate-500" => 0x64748BFFu,
            "slate-700" => 0x334155FFu,
            "slate-800" => 0x1E293BFFu,
            "slate-900" => 0x0F172AFFu,
            "blue-500" => 0x3B82F6FFu,
            "blue-600" => 0x2563EBFFu,
            "emerald-500" => 0x10B981FFu,
            "emerald-600" => 0x059669FFu,
            "red-500" => 0xEF4444FFu,
            "red-600" => 0xDC2626FFu,
            "amber-500" => 0xF59E0BFFu,
            "violet-500" => 0x8B5CF6FFu,
            _ => null,
        };

        if (literal.HasValue)
        {
            ColorToken litToken = ColorToken.FromHexRgba(literal.Value);
            token = opacityPercent.HasValue ? ApplyLiteralOpacity(litToken, opacityPercent.Value) : litToken;
            return true;
        }

        return false;
    }

    private static ColorToken ApplyLiteralOpacity(ColorToken literal, int opacityPercent)
    {
        uint rgba = literal.LiteralRgba8;
        uint baseAlpha = rgba & 0xFFu;
        uint scaled = (baseAlpha * (uint)opacityPercent + 50u) / 100u;
        return ColorToken.FromHexRgba((rgba & 0xFFFFFF00u) | (scaled & 0xFFu));
    }

    private static bool TryParseHexColor(ReadOnlySpan<char> hex, out ColorToken token)
    {
        token = default;
        if (hex.Length == 3 &&
            uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb12))
        {
            byte r = (byte)(((rgb12 >> 8) & 0xFu) * 17u);
            byte g = (byte)(((rgb12 >> 4) & 0xFu) * 17u);
            byte b = (byte)((rgb12 & 0xFu) * 17u);
            token = ColorToken.FromRgba(r, g, b, 255);
            return true;
        }

        if (hex.Length == 6 &&
            uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb24))
        {
            token = ColorToken.FromHexRgba((rgb24 << 8) | 0xFFu);
            return true;
        }

        if (hex.Length == 8 &&
            uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba32))
        {
            token = ColorToken.FromHexRgba(rgba32);
            return true;
        }

        return false;
    }

    private static bool TryParseDimension(string s, out Dimension dim)
    {
        if (string.Equals(s, "auto", StringComparison.Ordinal))
        {
            dim = Dimension.Auto;
            return true;
        }

        if (string.Equals(s, "full", StringComparison.Ordinal))
        {
            dim = Dimension.Percent(100f);
            return true;
        }

        if (string.Equals(s, "1/2", StringComparison.Ordinal))
        {
            dim = Dimension.Percent(50f);
            return true;
        }

        if (s.Length >= 3 && s[0] == '[' && s[^1] == ']' && s.AsSpan(1, s.Length - 2).EndsWith("%", StringComparison.Ordinal))
        {
            ReadOnlySpan<char> num = s.AsSpan(1, s.Length - 3);
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float pct) &&
                float.IsFinite(pct) && pct >= 0f)
            {
                dim = Dimension.Percent(pct);
                return true;
            }
        }

        if (TryParseSpacing(s, out float px) && px >= 0f)
        {
            dim = Dimension.Px(px);
            return true;
        }

        dim = Dimension.Auto;
        return false;
    }

    private static bool TryParseSpacing(string s, out float points)
    {
        if (TryParseBracketPx(s, out points))
        {
            return points >= 0f;
        }

        if (string.Equals(s, "px", StringComparison.Ordinal))
        {
            points = 1f;
            return true;
        }

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float scale) &&
            float.IsFinite(scale) && scale >= 0f)
        {
            points = scale * 4f;
            return true;
        }

        points = 0f;
        return false;
    }

    private static bool TryParseBracketPx(string s, out float px)
    {
        px = 0f;
        if (s.Length < 3 || s[0] != '[' || s[^1] != ']')
        {
            return false;
        }

        ReadOnlySpan<char> inner = s.AsSpan(1, s.Length - 2).Trim();
        if (inner.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            inner = inner[..^2];
        }
        else if (inner.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
        {
            inner = inner[..^2];
        }

        return float.TryParse(inner, NumberStyles.Float, CultureInfo.InvariantCulture, out px) &&
            float.IsFinite(px);
    }

    private static string UnwrapBrackets(string s) =>
        s.Length >= 3 && s[0] == '[' && s[^1] == ']' ? s[1..^1] : s;

    private static bool TryMatchPrefix(string value, string prefix, out string rest)
    {
        if (value.StartsWith(prefix, StringComparison.Ordinal) && value.Length > prefix.Length)
        {
            rest = value[prefix.Length..];
            return true;
        }

        rest = string.Empty;
        return false;
    }
}
