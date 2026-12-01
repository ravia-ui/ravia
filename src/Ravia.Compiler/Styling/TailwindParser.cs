using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    /// <summary>
    /// Parses a <c>Class="..."</c> attribute value supporting pure static utility lists,
    /// top-level <c>@(cond ? "a" : "b")</c>, or mixed static + single inline ternary
    /// <c>Class="px-3 @(cond ? "bg-accent" : "bg-surface")"</c>.
    /// </summary>
    public static ParsedClassAttribute ParseClassAttribute(
        string rawValue,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo> diagnostics)
    {
        int atIdx = rawValue.IndexOf('@');
        if (atIdx < 0)
        {
            CompiledStyleSpec spec = ParseTokenList(rawValue, attrSpan, diagnostics);
            return new ParsedClassAttribute(spec);
        }

        // Mixed static + single inline @(cond ? "a" : "b")
        string prefix = rawValue.Substring(0, atIdx);
        if (atIdx + 1 >= rawValue.Length || rawValue[atIdx + 1] != '(')
        {
            diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attrSpan,
                "Dynamic 'Class' expression must be a compile-time conditional literal '@(cond ? \"tokensA\" : \"tokensB\")'."));
            return new ParsedClassAttribute(new CompiledStyleSpec());
        }

        var scanner = new RazorLexer(rawValue.Substring(atIdx + 1));
        if (!scanner.TryReadBalancedCSharp('(', ')', out string innerExpr, out _))
        {
            diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attrSpan,
                "Unterminated '@(...)' expression inside 'Class' attribute."));
            return new ParsedClassAttribute(new CompiledStyleSpec());
        }

        int suffixOffset = atIdx + 1 + scanner.Position;
        string suffix = rawValue.Substring(suffixOffset);
        if (suffix.IndexOf('@') >= 0)
        {
            diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attrSpan,
                "At most one conditional '@(cond ? \"a\" : \"b\")' expression is supported per 'Class' attribute in M1."));
            return new ParsedClassAttribute(new CompiledStyleSpec());
        }

        if (!TryParseConditionalLiterals(innerExpr, out string condExpr, out string trueTokens, out string falseTokens))
        {
            diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attrSpan,
                "Conditional 'Class' expression must have string-literal branches: '@(condition ? \"true-classes\" : \"false-classes\")'."));
            return new ParsedClassAttribute(new CompiledStyleSpec());
        }

        bool hasSubSpans = TryLocateConditionalSubSpans(
            rawValue,
            atIdx,
            innerExpr,
            condExpr,
            trueTokens,
            falseTokens,
            out int condOffset,
            out int trueOffset,
            out int falseOffset);
        SourceSpan condSpan = hasSubSpans
            ? ComputeSubSpan(attrSpan, rawValue, condOffset, condExpr.Length)
            : attrSpan;

        if (RazorLexer.ContainsForbiddenJsInterop(condExpr, out string jsToken, out _, out _))
        {
            diagnostics.Add(new RazorDiagnosticInfo("RAV002", condSpan, jsToken));
        }

        var trueSpec = new CompiledStyleSpec();
        var falseSpec = new CompiledStyleSpec();

        // Parse prefix/suffix once with diagnostics into trueSpec and silently into falseSpec so typos aren't reported twice.
        ApplyTokenListWithSpans(prefix, trueSpec, attrSpan, 0, rawValue, diagnostics);
        ApplyTokenListWithSpans(trueTokens, trueSpec, attrSpan, hasSubSpans ? trueOffset : -1, rawValue, diagnostics);
        ApplyTokenListWithSpans(suffix, trueSpec, attrSpan, suffixOffset, rawValue, diagnostics);
        FinalizeShadowColors(trueSpec);

        ApplyTokenListWithSpans(prefix, falseSpec, attrSpan, 0, rawValue, diagnostics: null);
        ApplyTokenListWithSpans(falseTokens, falseSpec, attrSpan, hasSubSpans ? falseOffset : -1, rawValue, diagnostics);
        ApplyTokenListWithSpans(suffix, falseSpec, attrSpan, suffixOffset, rawValue, diagnostics: null);
        FinalizeShadowColors(falseSpec);

        return new ParsedClassAttribute(condExpr, trueSpec, falseSpec, condSpan);
    }

    public static CompiledStyleSpec ParseTokenList(
        string tokenList,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo> diagnostics)
    {
        var spec = new CompiledStyleSpec();
        ApplyTokenListWithSpans(tokenList, spec, attrSpan, 0, tokenList, diagnostics);
        FinalizeShadowColors(spec);
        return spec;
    }

    private static void FinalizeShadowColors(CompiledStyleSpec spec)
    {
        if (spec.Base.HasRingPreset && !spec.Base.ShadowColorExplicit)
        {
            spec.Base.ShadowColor = TailwindColor.FromTheme("FocusRing");
        }
        else if (spec.Base.HasShadowPreset && !spec.Base.ShadowColorExplicit)
        {
            spec.Base.ShadowColor = TailwindColor.FromTheme("Shadow");
        }

        // Only treat base shadow color as reusable by shadow-* variants when it came from a real shadow
        // (never inherit an implicit FocusRing tint or explicit ring-<color> into hover:shadow-* / active:shadow-*).
        bool baseHasRealShadowColor =
            !spec.Base.HasRingPreset &&
            !spec.Base.ShadowColorFromRing &&
            IsVisibleShadowColor(spec.Base.ShadowColor);
        bool earlierVariantMutatedShadowColor = false;

        FinalizeVariantShadowColor(spec.Hover, spec.Base.ShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor);
        FinalizeVariantShadowColor(spec.Focus, spec.Base.ShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor);
        FinalizeVariantShadowColor(spec.Active, spec.Base.ShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor);
    }

    private static void FinalizeVariantShadowColor(
        StyleDelta variant,
        TailwindColor? baseShadowColor,
        bool baseHasRealShadowColor,
        ref bool earlierVariantMutatedShadowColor)
    {
        if (variant.HasRingPreset && !variant.ShadowColorExplicit)
        {
            variant.ShadowColor = TailwindColor.FromTheme("FocusRing");
        }
        else if (variant.HasShadowPreset && !variant.ShadowColorExplicit)
        {
            if (!baseHasRealShadowColor)
            {
                variant.ShadowColor = TailwindColor.FromTheme("Shadow");
            }
            else if (earlierVariantMutatedShadowColor)
            {
                variant.ShadowColor = baseShadowColor;
            }
            else
            {
                variant.ShadowColor = null;
            }
        }

        if (variant.ShadowColor.HasValue)
        {
            earlierVariantMutatedShadowColor = true;
        }
    }

    private static bool IsVisibleShadowColor(TailwindColor? color) =>
        color.HasValue &&
        (color.Value.IsLiteral ||
         !string.Equals(color.Value.ThemeEnumMember, "Transparent", StringComparison.Ordinal));

    private static void ParseSingleToken(
        string fullToken,
        CompiledStyleSpec spec,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo>? diagnostics)
    {
        StyleDelta target = spec.Base;
        string token = fullToken;

        int colonIdx = fullToken.IndexOf(':');
        if (colonIdx >= 0)
        {
            string prefix = fullToken.Substring(0, colonIdx);
            string remainder = fullToken.Substring(colonIdx + 1);
            if (remainder.IndexOf(':') >= 0)
            {
                diagnostics?.Add(new RazorDiagnosticInfo("RAV011", attrSpan, fullToken.Substring(0, fullToken.LastIndexOf(':'))));
                return;
            }

            switch (prefix)
            {
                case "hover":
                    target = spec.Hover;
                    break;
                case "focus":
                    target = spec.Focus;
                    break;
                case "active":
                    target = spec.Active;
                    break;
                default:
                    diagnostics?.Add(new RazorDiagnosticInfo("RAV011", attrSpan, prefix));
                    return;
            }

            token = remainder;
        }

        bool isVariant = colonIdx >= 0;
        if (TryApplySafeAreaToken(token, target, isVariant, out string? safeMalformed))
        {
            return;
        }

        if (safeMalformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, safeMalformed));
            return;
        }

        if (ApplyToken(token, target, out string? malformedReason))
        {
            return;
        }

        if (malformedReason is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, malformedReason));
            return;
        }

        string suggestion = TailwindSuggestions.FormatDidYouMean(token);
        diagnostics?.Add(new RazorDiagnosticInfo("RAV010", attrSpan, fullToken, suggestion));
    }

    private static bool ApplyToken(string token, StyleDelta d, out string? malformedReason)
    {
        malformedReason = null;

        // Direct exact-match tokens
        switch (token)
        {
            case "flex-row": d.Direction = "Row"; return true;
            case "flex-col": d.Direction = "Column"; return true;
            case "flex-row-reverse": d.Direction = "RowReverse"; return true;
            case "flex-col-reverse": d.Direction = "ColumnReverse"; return true;

            case "flex-1":
                d.FlexGrow = 1f;
                d.FlexShrink = 1f;
                d.FlexBasis = TailwindDimension.Px(0f);
                return true;
            case "flex-auto":
                d.FlexGrow = 1f;
                d.FlexShrink = 1f;
                d.FlexBasis = TailwindDimension.Auto;
                return true;
            case "flex-none":
                d.FlexGrow = 0f;
                d.FlexShrink = 0f;
                d.FlexBasis = TailwindDimension.Auto;
                return true;
            case "grow": d.FlexGrow = 1f; return true;
            case "grow-0": d.FlexGrow = 0f; return true;
            case "shrink": d.FlexShrink = 1f; return true;
            case "shrink-0": d.FlexShrink = 0f; return true;

            case "flex-nowrap": d.FlexWrap = "NoWrap"; return true;
            case "flex-wrap": d.FlexWrap = "Wrap"; return true;

            case "object-fill": d.ImageFit = "Fill"; return true;
            case "object-cover": d.ImageFit = "Cover"; return true;
            case "object-contain": d.ImageFit = "Contain"; return true;
            case "object-none": d.ImageFit = "None"; return true;
            case "aspect-auto": d.AspectRatio = "None"; return true;
            case "aspect-square": d.AspectRatio = "Square"; return true;
            case "aspect-video": d.AspectRatio = "Video"; return true;
            case "aspect-4/3": d.AspectRatio = "Photo"; return true;
            case "aspect-9/16": d.AspectRatio = "Portrait"; return true;
            case "flex-wrap-reverse": d.FlexWrap = "WrapReverse"; return true;

            case "justify-start": d.JustifyContent = "FlexStart"; return true;
            case "justify-end": d.JustifyContent = "FlexEnd"; return true;
            case "justify-center": d.JustifyContent = "Center"; return true;
            case "justify-between": d.JustifyContent = "SpaceBetween"; return true;
            case "justify-around": d.JustifyContent = "SpaceAround"; return true;
            case "justify-evenly": d.JustifyContent = "SpaceEvenly"; return true;

            case "items-stretch": d.AlignItems = "Stretch"; return true;
            case "items-start": d.AlignItems = "FlexStart"; return true;
            case "items-end": d.AlignItems = "FlexEnd"; return true;
            case "items-center": d.AlignItems = "Center"; return true;

            case "relative": d.Position = "Relative"; return true;
            case "absolute": d.Position = "Absolute"; return true;

            case "overflow-visible":
                d.Overflow = "Visible";
                d.OverflowY = "Visible";
                d.OverflowYExplicit = true;
                return true;
            case "overflow-hidden":
            case "overflow-clip":
                d.Overflow = "Clip";
                d.OverflowY = "Clip";
                d.OverflowYExplicit = true;
                return true;
            case "overflow-scroll":
                d.Overflow = "Scroll";
                d.OverflowY = "Scroll";
                d.OverflowYExplicit = true;
                return true;
            case "overflow-x-visible":
                d.Overflow = "Visible";
                if (!d.OverflowYExplicit) d.OverflowY = "Visible";
                return true;
            case "overflow-x-hidden":
            case "overflow-x-clip":
                d.Overflow = "Clip";
                if (!d.OverflowYExplicit) d.OverflowY = "Visible";
                return true;
            case "overflow-x-scroll":
                d.Overflow = "Scroll";
                if (!d.OverflowYExplicit) d.OverflowY = "Visible";
                return true;
            case "overflow-y-visible":
                d.OverflowY = "Visible";
                d.OverflowYExplicit = true;
                return true;
            case "overflow-y-hidden":
            case "overflow-y-clip":
                d.OverflowY = "Clip";
                d.OverflowYExplicit = true;
                return true;
            case "overflow-y-scroll":
                d.OverflowY = "Scroll";
                d.OverflowYExplicit = true;
                return true;

            case "whitespace-normal":
                d.TextNoWrap = false;
                return true;
            case "whitespace-nowrap":
                d.TextNoWrap = true;
                return true;
            case "text-ellipsis":
                d.TextEllipsis = true;
                return true;
            case "text-clip":
                d.TextEllipsis = false;
                return true;
            case "truncate":
                d.Overflow = "Clip";
                d.OverflowY = "Clip";
                d.OverflowYExplicit = true;
                d.TextNoWrap = true;
                d.TextEllipsis = true;
                return true;

            case "border": d.BorderWidth = 1f; return true;
            case "border-0": d.BorderWidth = 0f; return true;
            case "border-2": d.BorderWidth = 2f; return true;
            case "border-4": d.BorderWidth = 4f; return true;

            case "shadow-none":
                d.ShadowOffsetX = 0f;
                d.ShadowOffsetY = 0f;
                d.ShadowBlur = 0f;
                d.ShadowSpread = 0f;
                d.ShadowColor = TailwindColor.FromTheme("Transparent");
                d.ShadowColorExplicit = false;
                d.ShadowColorFromRing = false;
                d.HasShadowPreset = false;
                d.HasRingPreset = false;
                return true;

            case "ring":
                ApplyRingSpread(d, 2f);
                return true;
            case "ring-0":
                d.ShadowOffsetX = 0f;
                d.ShadowOffsetY = 0f;
                d.ShadowBlur = 0f;
                d.ShadowSpread = 0f;
                d.ShadowColor = TailwindColor.FromTheme("Transparent");
                d.ShadowColorExplicit = false;
                d.ShadowColorFromRing = false;
                d.HasShadowPreset = false;
                d.HasRingPreset = false;
                return true;
            case "ring-1":
                ApplyRingSpread(d, 1f);
                return true;
            case "ring-2":
                ApplyRingSpread(d, 2f);
                return true;
            case "ring-4":
                ApplyRingSpread(d, 4f);
                return true;
        }

        if (TailwindTokenTables.RadiusScale.TryGetValue(token, out float radius))
        {
            d.RadiusTopLeft = radius;
            d.RadiusTopRight = radius;
            d.RadiusBottomRight = radius;
            d.RadiusBottomLeft = radius;
            return true;
        }

        if (TailwindTokenTables.FontSizes.TryGetValue(token, out float fontSize))
        {
            d.FontSize = fontSize;
            return true;
        }

        if (TailwindTokenTables.FontWeights.TryGetValue(token, out ushort weight))
        {
            d.FontWeight = weight;
            return true;
        }

        if (TailwindTokenTables.ShadowPresets.TryGetValue(token, out var shadow))
        {
            d.ShadowOffsetX = 0f;
            d.ShadowOffsetY = shadow.OffsetY;
            d.ShadowBlur = shadow.Blur;
            d.ShadowSpread = shadow.Spread;
            d.HasShadowPreset = true;
            d.HasRingPreset = false;
            if (!d.ShadowColorExplicit || d.ShadowColorFromRing)
            {
                d.ShadowColor = null;
                d.ShadowColorExplicit = false;
                d.ShadowColorFromRing = false;
            }

            return true;
        }

        // Prefixed utility tokens
        if (TryApplySpacingToken(token, d, out malformedReason) || malformedReason is not null)
        {
            return malformedReason is null;
        }

        if (TryApplySizingToken(token, d, out malformedReason) || malformedReason is not null)
        {
            return malformedReason is null;
        }

        if (TryApplyRoundedToken(token, d, out malformedReason) || malformedReason is not null)
        {
            return malformedReason is null;
        }

        if (token.StartsWith("leading-", StringComparison.Ordinal))
        {
            string val = token.Substring("leading-".Length);
            if (TailwindTokenTables.TryParseSpacingValue(val, out float lh, out malformedReason))
            {
                d.LineHeight = lh;
                return true;
            }

            return false;
        }

        if (token.StartsWith("bg-", StringComparison.Ordinal))
        {
            string colorPart = token.Substring(3);
            if (TailwindColorTable.TryParseColor(colorPart, ColorChannelKind.Background, out TailwindColor color, out malformedReason))
            {
                d.Background = color;
                return true;
            }

            return false;
        }

        if (token.StartsWith("text-", StringComparison.Ordinal))
        {
            string val = token.Substring(5);
            // Disambiguate text-[18px] (font size) vs text-[#RRGGBB] (color)
            if (val.StartsWith("[", StringComparison.Ordinal) && val.EndsWith("]", StringComparison.Ordinal) && !val.StartsWith("[#", StringComparison.Ordinal))
            {
                if (TailwindTokenTables.TryParseArbitraryPixels(val, out float arbFs, out malformedReason))
                {
                    d.FontSize = arbFs;
                    return true;
                }

                return false;
            }

            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Text, out TailwindColor color, out malformedReason))
            {
                d.TextColor = color;
                return true;
            }

            return false;
        }

        if (token.StartsWith("border-", StringComparison.Ordinal))
        {
            string val = token.Substring(7);
            // Disambiguate border-[3px] (border width) vs border-[#RRGGBB] (color)
            if (val.StartsWith("[", StringComparison.Ordinal) && val.EndsWith("]", StringComparison.Ordinal) && !val.StartsWith("[#", StringComparison.Ordinal))
            {
                if (TailwindTokenTables.TryParseArbitraryPixels(val, out float arbBw, out malformedReason))
                {
                    d.BorderWidth = arbBw;
                    return true;
                }

                return false;
            }

            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Border, out TailwindColor color, out malformedReason))
            {
                d.BorderColor = color;
                return true;
            }

            return false;
        }

        if (token.StartsWith("shadow-", StringComparison.Ordinal))
        {
            string val = token.Substring(7);
            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Shadow, out TailwindColor color, out malformedReason))
            {
                d.ShadowColor = color;
                d.ShadowColorExplicit = true;
                d.ShadowColorFromRing = false;
                return true;
            }

            return false;
        }

        if (token.StartsWith("ring-", StringComparison.Ordinal))
        {
            string val = token.Substring(5);
            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Border, out TailwindColor color, out malformedReason))
            {
                d.ShadowColor = color;
                d.ShadowColorExplicit = true;
                d.ShadowColorFromRing = true;
                return true;
            }

            return false;
        }

        return false;
    }

    private static void ApplyRingSpread(StyleDelta d, float spreadPx)
    {
        d.ShadowOffsetX = 0f;
        d.ShadowOffsetY = 0f;
        d.ShadowBlur = 0f;
        d.ShadowSpread = spreadPx;
        d.HasRingPreset = true;
        d.HasShadowPreset = false;
        if (!d.ShadowColorExplicit || !d.ShadowColorFromRing)
        {
            d.ShadowColor = null;
            d.ShadowColorExplicit = false;
            d.ShadowColorFromRing = false;
        }
    }

    private static bool TryApplySpacingToken(string token, StyleDelta d, out string? malformedReason)
    {
        malformedReason = null;

        if (TryMatchPrefix(token, "p-", out string val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason))
            {
                d.PaddingTop = d.PaddingRight = d.PaddingBottom = d.PaddingLeft = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "px-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason))
            {
                d.PaddingLeft = d.PaddingRight = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "py-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason))
            {
                d.PaddingTop = d.PaddingBottom = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "pt-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float pt, out malformedReason)) { d.PaddingTop = pt; return true; } return false; }
        if (TryMatchPrefix(token, "pr-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float pr, out malformedReason)) { d.PaddingRight = pr; return true; } return false; }
        if (TryMatchPrefix(token, "pb-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float pb, out malformedReason)) { d.PaddingBottom = pb; return true; } return false; }
        if (TryMatchPrefix(token, "pl-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float pl, out malformedReason)) { d.PaddingLeft = pl; return true; } return false; }

        if (TryMatchPrefix(token, "m-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true))
            {
                d.MarginTop = d.MarginRight = d.MarginBottom = d.MarginLeft = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "mx-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true))
            {
                d.MarginLeft = d.MarginRight = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "my-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true))
            {
                d.MarginTop = d.MarginBottom = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "mt-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float mt, out malformedReason, allowNegative: true)) { d.MarginTop = mt; return true; } return false; }
        if (TryMatchPrefix(token, "mr-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float mr, out malformedReason, allowNegative: true)) { d.MarginRight = mr; return true; } return false; }
        if (TryMatchPrefix(token, "mb-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float mb, out malformedReason, allowNegative: true)) { d.MarginBottom = mb; return true; } return false; }
        if (TryMatchPrefix(token, "ml-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ml, out malformedReason, allowNegative: true)) { d.MarginLeft = ml; return true; } return false; }

        if (TryMatchPrefix(token, "gap-x-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float gx, out malformedReason)) { d.GapColumn = gx; return true; } return false; }
        if (TryMatchPrefix(token, "gap-y-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float gy, out malformedReason)) { d.GapRow = gy; return true; } return false; }
        if (TryMatchPrefix(token, "gap-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float g, out malformedReason)) { d.GapRow = d.GapColumn = g; return true; } return false; }

        if (TryMatchPrefix(token, "inset-x-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ix, out malformedReason, allowNegative: true)) { d.InsetLeft = d.InsetRight = ix; return true; } return false; }
        if (TryMatchPrefix(token, "inset-y-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float iy, out malformedReason, allowNegative: true)) { d.InsetTop = d.InsetBottom = iy; return true; } return false; }
        if (TryMatchPrefix(token, "inset-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ia, out malformedReason, allowNegative: true)) { d.InsetTop = d.InsetRight = d.InsetBottom = d.InsetLeft = ia; return true; } return false; }
        if (TryMatchPrefix(token, "top-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float it, out malformedReason, allowNegative: true)) { d.InsetTop = it; return true; } return false; }
        if (TryMatchPrefix(token, "right-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ir, out malformedReason, allowNegative: true)) { d.InsetRight = ir; return true; } return false; }
        if (TryMatchPrefix(token, "bottom-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ib, out malformedReason, allowNegative: true)) { d.InsetBottom = ib; return true; } return false; }
        if (TryMatchPrefix(token, "left-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float il, out malformedReason, allowNegative: true)) { d.InsetLeft = il; return true; } return false; }

        return false;
    }

    private static bool TryApplySizingToken(string token, StyleDelta d, out string? malformedReason)
    {
        malformedReason = null;
        if (TryMatchPrefix(token, "min-w-", out string val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension minW, out malformedReason)) { d.MinWidth = minW; return true; } return false; }
        if (TryMatchPrefix(token, "min-h-", out val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension minH, out malformedReason)) { d.MinHeight = minH; return true; } return false; }
        if (TryMatchPrefix(token, "max-w-", out val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension maxW, out malformedReason)) { d.MaxWidth = maxW; return true; } return false; }
        if (TryMatchPrefix(token, "max-h-", out val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension maxH, out malformedReason)) { d.MaxHeight = maxH; return true; } return false; }
        if (TryMatchPrefix(token, "w-", out val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension w, out malformedReason)) { d.Width = w; return true; } return false; }
        if (TryMatchPrefix(token, "h-", out val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension h, out malformedReason)) { d.Height = h; return true; } return false; }
        if (TryMatchPrefix(token, "basis-", out val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension basis, out malformedReason)) { d.FlexBasis = basis; return true; } return false; }
        return false;
    }

    private static bool TryApplyRoundedToken(string token, StyleDelta d, out string? malformedReason)
    {
        malformedReason = null;
        if (!token.StartsWith("rounded-", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = token.Substring("rounded-".Length);
        string? cornerScope = null;
        string sizeSuffix = rest;

        int dashIdx = rest.IndexOf('-');
        string head = dashIdx >= 0 ? rest.Substring(0, dashIdx) : rest;
        if (head is "t" or "r" or "b" or "l" or "tl" or "tr" or "br" or "bl")
        {
            cornerScope = head;
            if (dashIdx >= 0)
            {
                sizeSuffix = rest.Substring(dashIdx + 1);
                if (sizeSuffix.Length == 0)
                {
                    return false;
                }
            }
            else
            {
                sizeSuffix = string.Empty;
            }
        }
        else if (sizeSuffix.Length == 0)
        {
            return false;
        }

        float r;
        if (TailwindTokenTables.RadiusSuffixScale.TryGetValue(sizeSuffix, out float scaleRadius))
        {
            r = scaleRadius;
        }
        else if (TailwindTokenTables.TryParseArbitraryPixels(sizeSuffix, out float arbRadius, out malformedReason))
        {
            r = arbRadius;
        }
        else
        {
            return false;
        }

        switch (cornerScope)
        {
            case null:
                d.RadiusTopLeft = r;
                d.RadiusTopRight = r;
                d.RadiusBottomRight = r;
                d.RadiusBottomLeft = r;
                return true;
            case "t":
                d.RadiusTopLeft = r;
                d.RadiusTopRight = r;
                return true;
            case "r":
                d.RadiusTopRight = r;
                d.RadiusBottomRight = r;
                return true;
            case "b":
                d.RadiusBottomRight = r;
                d.RadiusBottomLeft = r;
                return true;
            case "l":
                d.RadiusTopLeft = r;
                d.RadiusBottomLeft = r;
                return true;
            case "tl":
                d.RadiusTopLeft = r;
                return true;
            case "tr":
                d.RadiusTopRight = r;
                return true;
            case "br":
                d.RadiusBottomRight = r;
                return true;
            case "bl":
                d.RadiusBottomLeft = r;
                return true;
            default:
                return false;
        }
    }

    private static bool TryMatchPrefix(string token, string prefix, out string remainder)
    {
        if (token.Length > prefix.Length && token.StartsWith(prefix, StringComparison.Ordinal))
        {
            remainder = token.Substring(prefix.Length);
            return true;
        }

        remainder = string.Empty;
        return false;
    }

    private static bool TryParseConditionalLiterals(
        string expr,
        out string condition,
        out string trueTokens,
        out string falseTokens)
    {
        condition = string.Empty;
        trueTokens = string.Empty;
        falseTokens = string.Empty;

        int depth = 0;
        int qIdx = -1;
        int colonIdx = -1;

        var scanner = new RazorLexer(expr);
        while (!scanner.IsEnd)
        {
            if (scanner.TrySkipCSharpStringOrComment())
            {
                continue;
            }

            char c = scanner.Peek();
            if (c == '?' && (scanner.Peek(1) == '?' || scanner.Peek(1) == '.' || scanner.Peek(1) == '['))
            {
                char next = scanner.Peek(1);
                scanner.Advance();
                scanner.Advance();
                if (next == '[')
                {
                    depth++;
                }

                continue;
            }

            if (c == '(' || c == '[' || c == '{')
            {
                depth++;
                scanner.Advance();
            }
            else if (c == ')' || c == ']' || c == '}')
            {
                depth--;
                scanner.Advance();
            }
            else if (depth == 0 && c == ':' && scanner.Peek(1) == ':')
            {
                scanner.Advance();
                scanner.Advance();
            }
            else if (depth == 0 && c == '?')
            {
                if (colonIdx < 0)
                {
                    qIdx = scanner.Position;
                }

                scanner.Advance();
            }
            else if (depth == 0 && c == ':' && qIdx >= 0 && colonIdx < 0)
            {
                colonIdx = scanner.Position;
                scanner.Advance();
            }
            else
            {
                scanner.Advance();
            }
        }

        if (qIdx <= 0 || colonIdx <= qIdx)
        {
            return false;
        }

        condition = RazorLexer.TrimCSharpExpression(expr.Substring(0, qIdx));
        string trueRaw = expr.Substring(qIdx + 1, colonIdx - qIdx - 1).Trim();
        string falseRaw = expr.Substring(colonIdx + 1).Trim();

        if (condition.Length == 0 ||
            !TryUnquoteStringLiteral(trueRaw, out trueTokens) ||
            !TryUnquoteStringLiteral(falseRaw, out falseTokens))
        {
            return false;
        }

        return true;
    }

    private static bool TryUnquoteStringLiteral(string raw, out string content)
    {
        content = string.Empty;
        if (raw.Length < 2 || raw[0] != '"' || raw[raw.Length - 1] != '"')
        {
            return false;
        }

        // Verify there is no unescaped closing quote before the final character (e.g. "a" + "b").
        for (int i = 1; i < raw.Length - 1; i++)
        {
            if (raw[i] == '\\')
            {
                i++;
                continue;
            }

            if (raw[i] == '"')
            {
                return false;
            }
        }

        content = raw.Substring(1, raw.Length - 2);
        return true;
    }
}
