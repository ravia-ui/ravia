using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.WebCss;

internal enum WebCssVariantState : byte
{
    None = 0,
    Hover = 1,
    Focus = 2,
    Active = 3,
    Disabled = 4,
}

[Flags]
internal enum WebCssRequiredKeyframes : byte
{
    None = 0,
    Spin = 1 << 0,
    Pulse = 1 << 1,
    Bounce = 1 << 2,
    Ping = 1 << 3,
    Shimmer = 1 << 4,
}

internal readonly struct WebCssRuleEntry
{
    public readonly string RawToken;
    public readonly TailwindBreakpoint Breakpoint;
    public readonly WebCssVariantState State;
    public readonly byte CascadeRank;
    public readonly string Declarations;
    public readonly WebCssRequiredKeyframes Keyframes;
    public readonly WebCssFxMediaFlags FxMedia;

    public WebCssRuleEntry(
        string rawToken,
        TailwindBreakpoint breakpoint,
        WebCssVariantState state,
        byte cascadeRank,
        string declarations,
        WebCssRequiredKeyframes keyframes = WebCssRequiredKeyframes.None,
        WebCssFxMediaFlags fxMedia = WebCssFxMediaFlags.None)
    {
        RawToken = rawToken;
        Breakpoint = breakpoint;
        State = state;
        CascadeRank = cascadeRank;
        Declarations = declarations;
        Keyframes = keyframes;
        FxMedia = fxMedia;
    }
}

/// <summary>
/// Synthesizes deterministic, injection-safe CSS declarations from single Tailwind utility tokens
/// by reusing <see cref="TailwindParser"/>'s parsed <see cref="StyleDelta"/> and color/scale tables.
/// </summary>
internal static partial class WebCssRuleEmitter
{
    private static readonly Dictionary<string, string> ThemeEnumToCssVar = new(StringComparer.Ordinal)
    {
        ["Transparent"] = "--ravia-transparent",
        ["AppBackground"] = "--ravia-app-background",
        ["Surface"] = "--ravia-surface",
        ["SurfaceElevated"] = "--ravia-surface-elevated",
        ["BorderSubtle"] = "--ravia-border-subtle",
        ["BorderStrong"] = "--ravia-border-strong",
        ["TextPrimary"] = "--ravia-text-primary",
        ["TextSecondary"] = "--ravia-text-secondary",
        ["TextMuted"] = "--ravia-text-muted",
        ["Accent"] = "--ravia-accent",
        ["AccentMuted"] = "--ravia-accent-muted",
        ["StatusSuccess"] = "--ravia-status-success",
        ["Shadow"] = "--ravia-shadow",
        ["BadgeBackground"] = "--ravia-badge-background",
        ["BadgeBorder"] = "--ravia-badge-border",
        ["BadgeText"] = "--ravia-badge-text",
        ["AccentHover"] = "--ravia-accent-hover",
        ["AccentPressed"] = "--ravia-accent-pressed",
        ["SurfaceHover"] = "--ravia-surface-hover",
        ["FocusRing"] = "--ravia-focus-ring",
        ["Danger"] = "--ravia-danger",
        ["Warning"] = "--ravia-warning",
        ["Selection"] = "--ravia-selection",
        ["ScrollbarThumb"] = "--ravia-scrollbar-thumb",
    };

    internal static bool IsGuaranteedOpaqueColor(TailwindColor color, CustomThemeModel customTheme)
    {
        if (color.AlphaScale.HasValue && color.AlphaScale.Value < 255)
        {
            return false;
        }

        if (color.IsLiteral)
        {
            return (color.LiteralRgba8 & 0xFFu) == 255u;
        }

        if (color.CustomSlotIndex.HasValue)
        {
            for (int i = 0; i < customTheme.Colors.Length; i++)
            {
                CustomThemeColorEntry c = customTheme.Colors[i];
                if (!c.IsBuiltInOverride && c.SlotIndex == color.CustomSlotIndex.Value)
                {
                    return (c.DarkRgba8 & 0xFFu) == 255u && (c.LightRgba8 & 0xFFu) == 255u;
                }
            }

            return false;
        }

        if (!string.IsNullOrEmpty(color.ThemeEnumMember))
        {
            for (int i = 0; i < customTheme.Colors.Length; i++)
            {
                CustomThemeColorEntry c = customTheme.Colors[i];
                if (c.IsBuiltInOverride && string.Equals(c.BuiltInEnumMember, color.ThemeEnumMember, StringComparison.Ordinal))
                {
                    return (c.DarkRgba8 & 0xFFu) == 255u && (c.LightRgba8 & 0xFFu) == 255u;
                }
            }

            return color.ThemeEnumMember is not (
                "Transparent" or
                "AccentMuted" or
                "Shadow" or
                "BadgeBorder" or
                "FocusRing" or
                "Selection" or
                "ScrollbarThumb");
        }

        return false;
    }

    public static bool TryGetBuiltInCssVarName(string? builtInEnumMember, out string cssVarName)
    {
        if (builtInEnumMember is not null && ThemeEnumToCssVar.TryGetValue(builtInEnumMember, out string? found))
        {
            cssVarName = found;
            return true;
        }

        cssVarName = string.Empty;
        return false;
    }

    public static bool TryBuildRule(
        string fullToken,
        CustomThemeModel customTheme,
        out WebCssRuleEntry entry,
        bool emitBgLayerVars = true)
    {
        entry = default;
        if (string.IsNullOrWhiteSpace(fullToken))
        {
            return false;
        }

        if (!TrySplitPrefixes(fullToken, out TailwindBreakpoint bp, out WebCssVariantState state, out string bare))
        {
            return false;
        }

        if (TryBuildWebOnlyRule(fullToken, bare, bp, state, out entry))
        {
            return true;
        }

        // Parse the bare token through TailwindParser (zero duplicated scales/color tables).
        var diags = new List<RazorDiagnosticInfo>(2);
        CompiledStyleSpec spec = TailwindParser.ParseTokenList(bare, default, diags, customTheme);
        if (diags.Count > 0)
        {
            return false;
        }

        StyleDelta d = spec.Base;

        // Handle RTL logical utilities directly so CSS emits native logical properties
        // (padding-inline-start, margin-inline-start, inset-inline-start, border-start-start-radius, etc.).
        if (TryBuildLogicalRule(fullToken, bare, d, bp, state, out entry))
        {
            return true;
        }

        // Handle M13 visual-FX utilities (before generic shadow/ring/backdrop/motion handlers, except animate-none/backdrop-blur-none handled below).
        if (!d.BackdropCleared && d.PresetAnimation is null && TryBuildM13FxRule(fullToken, bare, d, customTheme, bp, state, out entry, emitBgLayerVars))
        {
            return true;
        }

        // Handle visual/layout/grid/gradient/transform/effect/motion tokens.
        if (TryBuildVisualOrLayoutRule(fullToken, bare, d, customTheme, bp, state, out entry, emitBgLayerVars))
        {
            return true;
        }

        // Standard spacing, sizing, colors, typography, and borders from StyleDelta.
        return TryBuildCoreDeltaRule(fullToken, bare, d, customTheme, bp, state, out entry);
    }

    private static bool TrySplitPrefixes(
        string fullToken,
        out TailwindBreakpoint breakpoint,
        out WebCssVariantState state,
        out string bareToken)
    {
        breakpoint = TailwindBreakpoint.None;
        state = WebCssVariantState.None;
        bareToken = fullToken;

        int firstColon = IndexOfColonOutsideBrackets(fullToken, 0);
        if (firstColon < 0)
        {
            return true;
        }

        string p1 = fullToken.Substring(0, firstColon);
        string rem1 = fullToken.Substring(firstColon + 1);
        int secondColon = IndexOfColonOutsideBrackets(rem1, 0);

        if (secondColon < 0)
        {
            if (TryParseBreakpoint(p1, out breakpoint))
            {
                bareToken = rem1;
                return bareToken.Length > 0;
            }

            if (TryParseState(p1, out state))
            {
                bareToken = rem1;
                return bareToken.Length > 0;
            }

            return false;
        }

        string p2 = rem1.Substring(0, secondColon);
        string rem2 = rem1.Substring(secondColon + 1);
        if (IndexOfColonOutsideBrackets(rem2, 0) >= 0)
        {
            return false;
        }

        if (!TryParseBreakpoint(p1, out breakpoint) || !TryParseState(p2, out state))
        {
            return false;
        }

        bareToken = rem2;
        return bareToken.Length > 0;
    }

    private static int IndexOfColonOutsideBrackets(string s, int start)
    {
        int depth = 0;
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '[') depth++;
            else if (c == ']' && depth > 0) depth--;
            else if (c == ':' && depth == 0) return i;
        }

        return -1;
    }

    private static bool TryParseBreakpoint(string prefix, out TailwindBreakpoint bp)
    {
        switch (prefix)
        {
            case "sm": bp = TailwindBreakpoint.Sm; return true;
            case "md": bp = TailwindBreakpoint.Md; return true;
            case "lg": bp = TailwindBreakpoint.Lg; return true;
            case "xl": bp = TailwindBreakpoint.Xl; return true;
            default: bp = TailwindBreakpoint.None; return false;
        }
    }

    private static bool TryParseState(string prefix, out WebCssVariantState state)
    {
        switch (prefix)
        {
            case "hover": state = WebCssVariantState.Hover; return true;
            case "focus": state = WebCssVariantState.Focus; return true;
            case "active": state = WebCssVariantState.Active; return true;
            case "disabled": state = WebCssVariantState.Disabled; return true;
            default: state = WebCssVariantState.None; return false;
        }
    }

    private static bool TryBuildWebOnlyRule(
        string fullToken,
        string bare,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry)
    {
        string? decl = bare switch
        {
            "inline-flex" => "display: inline-flex;",
            "overflow-auto" => "overflow: auto;",
            "overflow-x-auto" => "overflow-x: auto;",
            "overflow-y-auto" => "overflow-y: auto;",
            "select-none" => "user-select: none;",
            "select-text" => "user-select: text;",
            _ => null,
        };

        if (decl is null)
        {
            entry = default;
            return false;
        }

        byte rank = bare is "overflow-x-auto" or "overflow-y-auto" ? (byte)1 : (byte)0;
        entry = new WebCssRuleEntry(fullToken, bp, state, rank, decl);
        return true;
    }

    private static bool TryBuildLogicalRule(
        string fullToken,
        string bare,
        StyleDelta d,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry)
    {
        entry = default;

        switch (bare)
        {
            case "dir-ltr":
                entry = new WebCssRuleEntry(fullToken, bp, state, 0, "direction: ltr;");
                return true;
            case "dir-rtl":
                entry = new WebCssRuleEntry(fullToken, bp, state, 0, "direction: rtl;");
                return true;
            case "dir-auto":
                entry = new WebCssRuleEntry(fullToken, bp, state, 0, "unicode-bidi: plaintext; text-align: start;");
                return true;
            case "text-start":
                entry = new WebCssRuleEntry(fullToken, bp, state, 2, "text-align: start;");
                return true;
            case "text-end":
                entry = new WebCssRuleEntry(fullToken, bp, state, 2, "text-align: end;");
                return true;
            case "text-left":
                entry = new WebCssRuleEntry(fullToken, bp, state, 2, "text-align: left;");
                return true;
            case "text-right":
                entry = new WebCssRuleEntry(fullToken, bp, state, 2, "text-align: right;");
                return true;
            case "text-center":
                entry = new WebCssRuleEntry(fullToken, bp, state, 2, "text-align: center;");
                return true;
            case "ps-safe":
                entry = new WebCssRuleEntry(fullToken, bp, state, 2, "padding-inline-start: env(safe-area-inset-left, 0px);");
                return true;
            case "pe-safe":
                entry = new WebCssRuleEntry(fullToken, bp, state, 2, "padding-inline-end: env(safe-area-inset-right, 0px);");
                return true;
        }

        if (!d.HasLogicalDirectionTokens)
        {
            return false;
        }

        if (bare.StartsWith("ps-", StringComparison.Ordinal) && d.PaddingLeft.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"padding-inline-start: {FormatPx(d.PaddingLeft.Value)};");
            return true;
        }

        if (bare.StartsWith("pe-", StringComparison.Ordinal) && d.PaddingRight.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"padding-inline-end: {FormatPx(d.PaddingRight.Value)};");
            return true;
        }

        if ((bare.StartsWith("ms-", StringComparison.Ordinal) || bare.StartsWith("-ms-", StringComparison.Ordinal)) && d.MarginLeft.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"margin-inline-start: {FormatSpacingOrAuto(d.MarginLeft.Value)};");
            return true;
        }

        if ((bare.StartsWith("me-", StringComparison.Ordinal) || bare.StartsWith("-me-", StringComparison.Ordinal)) && d.MarginRight.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"margin-inline-end: {FormatSpacingOrAuto(d.MarginRight.Value)};");
            return true;
        }

        if ((bare.StartsWith("start-", StringComparison.Ordinal) || bare.StartsWith("-start-", StringComparison.Ordinal)) && d.InsetLeft.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"inset-inline-start: {FormatSpacingOrAuto(d.InsetLeft.Value)};");
            return true;
        }

        if ((bare.StartsWith("end-", StringComparison.Ordinal) || bare.StartsWith("-end-", StringComparison.Ordinal)) && d.InsetRight.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"inset-inline-end: {FormatSpacingOrAuto(d.InsetRight.Value)};");
            return true;
        }

        if (MatchesTokenPrefix(bare, "rounded-ss") && d.RadiusTopLeft.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"border-start-start-radius: {FormatPx(d.RadiusTopLeft.Value)};");
            return true;
        }

        if (MatchesTokenPrefix(bare, "rounded-se") && d.RadiusTopRight.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"border-start-end-radius: {FormatPx(d.RadiusTopRight.Value)};");
            return true;
        }

        if (MatchesTokenPrefix(bare, "rounded-es") && d.RadiusBottomLeft.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"border-end-start-radius: {FormatPx(d.RadiusBottomLeft.Value)};");
            return true;
        }

        if (MatchesTokenPrefix(bare, "rounded-ee") && d.RadiusBottomRight.HasValue)
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, $"border-end-end-radius: {FormatPx(d.RadiusBottomRight.Value)};");
            return true;
        }

        if (MatchesTokenPrefix(bare, "rounded-s") && d.RadiusTopLeft.HasValue)
        {
            string px = FormatPx(d.RadiusTopLeft.Value);
            entry = new WebCssRuleEntry(fullToken, bp, state, 1, $"border-start-start-radius: {px}; border-end-start-radius: {px};");
            return true;
        }

        if (MatchesTokenPrefix(bare, "rounded-e") && d.RadiusTopRight.HasValue)
        {
            string px = FormatPx(d.RadiusTopRight.Value);
            entry = new WebCssRuleEntry(fullToken, bp, state, 1, $"border-start-end-radius: {px}; border-end-end-radius: {px};");
            return true;
        }

        if (MatchesTokenPrefix(bare, "border-s") && d.BorderLeftPx.HasValue)
        {
            float w = d.BorderLeftPx.Value;
            string decl = w > 0f
                ? $"border-inline-start-width: {FormatPx(w)}; border-inline-start-style: solid;"
                : "border-inline-start-width: 0px;";
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, decl);
            return true;
        }

        if (MatchesTokenPrefix(bare, "border-e") && d.BorderRightPx.HasValue)
        {
            float w = d.BorderRightPx.Value;
            string decl = w > 0f
                ? $"border-inline-end-width: {FormatPx(w)}; border-inline-end-style: solid;"
                : "border-inline-end-width: 0px;";
            entry = new WebCssRuleEntry(fullToken, bp, state, 2, decl);
            return true;
        }

        return false;
    }

    private static bool TryBuildCoreDeltaRule(
        string fullToken,
        string bare,
        StyleDelta d,
        CustomThemeModel customTheme,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry)
    {
        entry = default;
        var sb = new StringBuilder(96);
        byte rank = ComputeCoreCascadeRank(bare, d);

        if (bare == "hidden")
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 0, "display: none;");
            return true;
        }

        if (bare == "flex")
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 0, "display: flex;");
            return true;
        }

        if (bare == "block")
        {
            entry = new WebCssRuleEntry(fullToken, bp, state, 0, "display: block;");
            return true;
        }

        // Borders (uniform & per-side)
        if (d.BorderWidth.HasValue)
        {
            float w = d.BorderWidth.Value;
            sb.Append(w > 0f
                ? $"border-width: {FormatPx(w)}; border-style: solid;"
                : "border-width: 0px;");
        }

        if (d.HasAnyPerSideBorder)
        {
            AppendPerSideBorder(sb, "border-top", d.BorderTopPx);
            AppendPerSideBorder(sb, "border-right", d.BorderRightPx);
            AppendPerSideBorder(sb, "border-bottom", d.BorderBottomPx);
            AppendPerSideBorder(sb, "border-left", d.BorderLeftPx);
        }

        // Padding (including safe-area)
        if (d.HasAnySafePadding)
        {
            if (d.SafePaddingTop) AppendDecl(sb, "padding-top", "env(safe-area-inset-top, 0px)");
            if (d.SafePaddingRight) AppendDecl(sb, "padding-right", "env(safe-area-inset-right, 0px)");
            if (d.SafePaddingBottomMode != SafeBottomMode.None) AppendDecl(sb, "padding-bottom", "env(safe-area-inset-bottom, 0px)");
            if (d.SafePaddingLeft) AppendDecl(sb, "padding-left", "env(safe-area-inset-left, 0px)");
        }
        else if (d.PaddingTop.HasValue && d.PaddingRight.HasValue && d.PaddingBottom.HasValue && d.PaddingLeft.HasValue &&
                 d.PaddingTop.Value == d.PaddingRight.Value && d.PaddingTop.Value == d.PaddingBottom.Value && d.PaddingTop.Value == d.PaddingLeft.Value)
        {
            AppendDecl(sb, "padding", FormatPx(d.PaddingTop.Value));
        }
        else
        {
            if (d.PaddingTop.HasValue) AppendDecl(sb, "padding-top", FormatPx(d.PaddingTop.Value));
            if (d.PaddingRight.HasValue) AppendDecl(sb, "padding-right", FormatPx(d.PaddingRight.Value));
            if (d.PaddingBottom.HasValue) AppendDecl(sb, "padding-bottom", FormatPx(d.PaddingBottom.Value));
            if (d.PaddingLeft.HasValue) AppendDecl(sb, "padding-left", FormatPx(d.PaddingLeft.Value));
        }

        // Margin
        if (d.MarginTop.HasValue && d.MarginRight.HasValue && d.MarginBottom.HasValue && d.MarginLeft.HasValue &&
            SpacingValuesEqual(d.MarginTop.Value, d.MarginRight.Value) &&
            SpacingValuesEqual(d.MarginTop.Value, d.MarginBottom.Value) &&
            SpacingValuesEqual(d.MarginTop.Value, d.MarginLeft.Value))
        {
            AppendDecl(sb, "margin", FormatSpacingOrAuto(d.MarginTop.Value));
        }
        else
        {
            if (d.MarginTop.HasValue) AppendDecl(sb, "margin-top", FormatSpacingOrAuto(d.MarginTop.Value));
            if (d.MarginRight.HasValue) AppendDecl(sb, "margin-right", FormatSpacingOrAuto(d.MarginRight.Value));
            if (d.MarginBottom.HasValue) AppendDecl(sb, "margin-bottom", FormatSpacingOrAuto(d.MarginBottom.Value));
            if (d.MarginLeft.HasValue) AppendDecl(sb, "margin-left", FormatSpacingOrAuto(d.MarginLeft.Value));
        }

        // Inset
        if (d.InsetTop.HasValue && d.InsetRight.HasValue && d.InsetBottom.HasValue && d.InsetLeft.HasValue &&
            SpacingValuesEqual(d.InsetTop.Value, d.InsetRight.Value) &&
            SpacingValuesEqual(d.InsetTop.Value, d.InsetBottom.Value) &&
            SpacingValuesEqual(d.InsetTop.Value, d.InsetLeft.Value))
        {
            AppendDecl(sb, "inset", FormatSpacingOrAuto(d.InsetTop.Value));
        }
        else
        {
            if (d.InsetTop.HasValue) AppendDecl(sb, "top", FormatSpacingOrAuto(d.InsetTop.Value));
            if (d.InsetRight.HasValue) AppendDecl(sb, "right", FormatSpacingOrAuto(d.InsetRight.Value));
            if (d.InsetBottom.HasValue) AppendDecl(sb, "bottom", FormatSpacingOrAuto(d.InsetBottom.Value));
            if (d.InsetLeft.HasValue) AppendDecl(sb, "left", FormatSpacingOrAuto(d.InsetLeft.Value));
        }

        // Gap
        if (d.GapRow.HasValue && d.GapColumn.HasValue && d.GapRow.Value == d.GapColumn.Value)
        {
            AppendDecl(sb, "gap", FormatPx(d.GapRow.Value));
        }
        else
        {
            if (d.GapRow.HasValue) AppendDecl(sb, "row-gap", FormatPx(d.GapRow.Value));
            if (d.GapColumn.HasValue) AppendDecl(sb, "column-gap", FormatPx(d.GapColumn.Value));
        }

        // Sizing
        if (d.Width.HasValue) AppendDecl(sb, "width", FormatDimension(d.Width.Value));
        if (d.Height.HasValue) AppendDecl(sb, "height", FormatDimension(d.Height.Value));
        if (d.MinWidth.HasValue) AppendDecl(sb, "min-width", FormatDimension(d.MinWidth.Value));
        if (d.MinHeight.HasValue) AppendDecl(sb, "min-height", FormatDimension(d.MinHeight.Value));
        if (d.MaxWidth.HasValue) AppendDecl(sb, "max-width", FormatDimension(d.MaxWidth.Value));
        if (d.MaxHeight.HasValue) AppendDecl(sb, "max-height", FormatDimension(d.MaxHeight.Value));

        // Radii
        if (d.RadiusTopLeft.HasValue && d.RadiusTopRight.HasValue && d.RadiusBottomRight.HasValue && d.RadiusBottomLeft.HasValue &&
            d.RadiusTopLeft.Value == d.RadiusTopRight.Value && d.RadiusTopLeft.Value == d.RadiusBottomRight.Value && d.RadiusTopLeft.Value == d.RadiusBottomLeft.Value)
        {
            AppendDecl(sb, "border-radius", FormatPx(d.RadiusTopLeft.Value));
        }
        else
        {
            if (d.RadiusTopLeft.HasValue) AppendDecl(sb, "border-top-left-radius", FormatPx(d.RadiusTopLeft.Value));
            if (d.RadiusTopRight.HasValue) AppendDecl(sb, "border-top-right-radius", FormatPx(d.RadiusTopRight.Value));
            if (d.RadiusBottomRight.HasValue) AppendDecl(sb, "border-bottom-right-radius", FormatPx(d.RadiusBottomRight.Value));
            if (d.RadiusBottomLeft.HasValue) AppendDecl(sb, "border-bottom-left-radius", FormatPx(d.RadiusBottomLeft.Value));
        }

        // Colors (unconditionally emit --ravia-bg-current and --ravia-bg-solid on bg-* so precompiled
        // non-glass libraries compose cleanly under app-level reduced-transparency Glass fallbacks).
        if (d.Background.HasValue)
        {
            string bgCss = FormatCssColor(d.Background.Value, customTheme);
            AppendDecl(sb, "background-color", bgCss);
            AppendDecl(sb, "--ravia-bg-current", bgCss);
            AppendDecl(sb, "--ravia-bg-solid", IsGuaranteedOpaqueColor(d.Background.Value, customTheme)
                ? FormatCssSolidColor(d.Background.Value, customTheme)
                : "initial");
        }
        if (d.TextColor.HasValue) AppendDecl(sb, "color", FormatCssColor(d.TextColor.Value, customTheme));
        if (d.BorderColor.HasValue) AppendDecl(sb, "border-color", FormatCssColor(d.BorderColor.Value, customTheme));

        // Typography
        if (d.FontSize.HasValue) AppendDecl(sb, "font-size", FormatPx(d.FontSize.Value));
        if (d.LineHeight.HasValue) AppendDecl(sb, "line-height", FormatPx(d.LineHeight.Value));
        if (d.FontWeight.HasValue) AppendDecl(sb, "font-weight", d.FontWeight.Value.ToString(CultureInfo.InvariantCulture));
        if (d.LetterSpacingPx.HasValue) AppendDecl(sb, "letter-spacing", FormatPx(d.LetterSpacingPx.Value));
        if (d.Italic.HasValue) AppendDecl(sb, "font-style", d.Italic.Value ? "italic" : "normal");
        if (d.Underline == true) AppendDecl(sb, "text-decoration-line", "underline");
        else if (d.Underline == false) AppendDecl(sb, "text-decoration-line", "none");
        if (d.Strikethrough == true) AppendDecl(sb, "text-decoration-line", "line-through");
        else if (d.Strikethrough == false) AppendDecl(sb, "text-decoration-line", "none");
        if (d.TabularNums.HasValue) AppendDecl(sb, "font-variant-numeric", d.TabularNums.Value ? "tabular-nums" : "normal");
        if (d.TextNoWrap.HasValue) AppendDecl(sb, "white-space", d.TextNoWrap.Value ? "nowrap" : "normal");
        if (d.TextEllipsis.HasValue) AppendDecl(sb, "text-overflow", d.TextEllipsis.Value ? "ellipsis" : "clip");
        if (d.FontFamily is not null)
        {
            if (string.Equals(d.FontFamily, "sans", StringComparison.Ordinal))
            {
                AppendDecl(sb, "font-family", "system-ui, -apple-system, BlinkMacSystemFont, \"Segoe UI\", sans-serif");
            }
            else if (TrySanitizeCssIdentifierString(d.FontFamily, out string safeFamily))
            {
                AppendDecl(sb, "font-family", $"\"{safeFamily}\", system-ui, sans-serif");
            }
            else
            {
                return false;
            }
        }

        if (bare == "truncate")
        {
            sb.Clear();
            sb.Append("overflow: hidden; text-overflow: ellipsis; white-space: nowrap;");
        }
        else if (bare == "text-fade")
        {
            sb.Clear();
            sb.Append("overflow: hidden; mask-image: linear-gradient(90deg, #000 80%, transparent);");
        }
        else if (bare == "text-scale-none")
        {
            AppendDecl(sb, "-webkit-text-size-adjust", "none");
            AppendDecl(sb, "text-size-adjust", "none");
        }

        if (sb.Length == 0)
        {
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, rank, sb.ToString());
        return true;
    }

    internal static string FormatCssColor(TailwindColor color, CustomThemeModel customTheme)
    {
        if (color.IsLiteral)
        {
            uint rgba = color.LiteralRgba8;
            byte a = (byte)(rgba & 0xFFu);
            return a == 255
                ? "#" + (rgba >> 8).ToString("x6", CultureInfo.InvariantCulture)
                : "#" + rgba.ToString("x8", CultureInfo.InvariantCulture);
        }

        string varRef;
        if (color.CustomSlotIndex.HasValue)
        {
            string? tokenName = FindCustomSlotTokenName(color.CustomSlotIndex.Value, customTheme);
            varRef = tokenName is not null
                ? $"var(--ravia-custom-{tokenName})"
                : "transparent";
        }
        else if (TryGetBuiltInCssVarName(color.ThemeEnumMember, out string builtInVar))
        {
            varRef = $"var({builtInVar})";
        }
        else
        {
            varRef = "transparent";
        }

        if (color.AlphaScale.HasValue)
        {
            int pct = ((color.AlphaScale.Value * 100) + 127) / 255;
            return $"color-mix(in srgb, {varRef} {pct.ToString(CultureInfo.InvariantCulture)}%, transparent)";
        }

        return varRef;
    }

    private static string? FindCustomSlotTokenName(ushort slotIndex, CustomThemeModel customTheme)
    {
        for (int i = 0; i < customTheme.Colors.Length; i++)
        {
            CustomThemeColorEntry c = customTheme.Colors[i];
            if (!c.IsBuiltInOverride && c.SlotIndex == slotIndex)
            {
                return c.TokenName;
            }
        }

        return null;
    }

    internal static bool TrySanitizeCssIdentifierString(string raw, out string sanitized)
    {
        sanitized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.IndexOf("</style", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (char.IsControl(c) || c == '<' || c == '>' || c == ';' || c == '{' || c == '}' ||
                c == ')' || c == '(' || c == '"' || c == '\'' || c == '\\')
            {
                return false;
            }
        }

        sanitized = trimmed;
        return true;
    }

    private static bool MatchesTokenPrefix(string token, string prefix) =>
        string.Equals(token, prefix, StringComparison.Ordinal) ||
        (token.Length > prefix.Length &&
         token.StartsWith(prefix, StringComparison.Ordinal) &&
         token[prefix.Length] == '-');

    private static byte ComputeCoreCascadeRank(string bare, StyleDelta d)
    {
        string token = bare.Length > 1 && bare[0] == '-' ? bare.Substring(1) : bare;

        if (token.StartsWith("pt-", StringComparison.Ordinal) || token.StartsWith("pr-", StringComparison.Ordinal) ||
            token.StartsWith("pb-", StringComparison.Ordinal) || token.StartsWith("pl-", StringComparison.Ordinal) ||
            token.StartsWith("mt-", StringComparison.Ordinal) || token.StartsWith("mr-", StringComparison.Ordinal) ||
            token.StartsWith("mb-", StringComparison.Ordinal) || token.StartsWith("ml-", StringComparison.Ordinal) ||
            token.StartsWith("top-", StringComparison.Ordinal) || token.StartsWith("right-", StringComparison.Ordinal) ||
            token.StartsWith("bottom-", StringComparison.Ordinal) || token.StartsWith("left-", StringComparison.Ordinal) ||
            (d.HasAnyPerSideBorder && (MatchesTokenPrefix(token, "border-t") || MatchesTokenPrefix(token, "border-r") ||
                MatchesTokenPrefix(token, "border-b") || MatchesTokenPrefix(token, "border-l"))) ||
            MatchesTokenPrefix(token, "rounded-tl") || MatchesTokenPrefix(token, "rounded-tr") ||
            MatchesTokenPrefix(token, "rounded-br") || MatchesTokenPrefix(token, "rounded-bl"))
        {
            return 2;
        }

        if (token.StartsWith("px-", StringComparison.Ordinal) || token.StartsWith("py-", StringComparison.Ordinal) ||
            token.StartsWith("mx-", StringComparison.Ordinal) || token.StartsWith("my-", StringComparison.Ordinal) ||
            token.StartsWith("inset-x-", StringComparison.Ordinal) || token.StartsWith("inset-y-", StringComparison.Ordinal) ||
            (d.HasAnyPerSideBorder && (MatchesTokenPrefix(token, "border-x") || MatchesTokenPrefix(token, "border-y"))) ||
            token.StartsWith("gap-x-", StringComparison.Ordinal) || token.StartsWith("gap-y-", StringComparison.Ordinal) ||
            MatchesTokenPrefix(token, "rounded-t") || MatchesTokenPrefix(token, "rounded-r") ||
            MatchesTokenPrefix(token, "rounded-b") || MatchesTokenPrefix(token, "rounded-l"))
        {
            return 1;
        }

        if (d.BorderColor.HasValue)
        {
            // border-<color> ranks after uniform .border (rank 0) and axis borders (rank 1).
            return 2;
        }

        return 0;
    }

    private static void AppendPerSideBorder(StringBuilder sb, string propPrefix, float? width)
    {
        if (!width.HasValue)
        {
            return;
        }

        float w = width.Value;
        AppendDecl(sb, propPrefix + "-width", FormatPx(w));
        if (w > 0f)
        {
            AppendDecl(sb, propPrefix + "-style", "solid");
        }
    }

    internal static void AppendDecl(StringBuilder sb, string prop, string value)
    {
        if (sb.Length > 0)
        {
            sb.Append(' ');
        }

        sb.Append(prop).Append(": ").Append(value).Append(';');
    }

    internal static string FormatPx(float value) =>
        FormatFloat(value) + "px";

    internal static string FormatFloat(float value)
    {
        if (Math.Abs(value) < 0.0001f)
        {
            return "0";
        }

        return value.ToString("0.####", CultureInfo.InvariantCulture);
    }

    internal static string FormatSpacingOrAuto(float value) =>
        float.IsNaN(value) ? "auto" : FormatPx(value);

    internal static string FormatDimension(TailwindDimension dim) => dim.Kind switch
    {
        TailwindDimensionKind.Auto => "auto",
        TailwindDimensionKind.Percent => FormatFloat(dim.Value) + "%",
        _ => FormatPx(dim.Value),
    };

    private static bool SpacingValuesEqual(float a, float b) =>
        (float.IsNaN(a) && float.IsNaN(b)) || (!float.IsNaN(a) && !float.IsNaN(b) && a == b);
}
