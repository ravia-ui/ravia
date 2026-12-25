using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    /// <summary>
    /// Parses a <c>Class="..."</c> attribute value supporting pure static utility lists,
    /// responsive prefixes (<c>sm:</c>–<c>xl:</c>), state prefixes (<c>hover:</c>/<c>focus:</c>/<c>active:</c>),
    /// and arbitrary interleaved inline conditional expressions <c>@(cond ? "a" : "b")</c>.
    /// </summary>
    public static ParsedClassAttribute ParseClassAttribute(
        string rawValue,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo> diagnostics,
        CustomThemeModel customTheme = default,
        StylesheetPublicClassCatalog publicClasses = default) =>
        ParseClassAttributeSegmented(rawValue, attrSpan, diagnostics, customTheme, publicClasses);

    public static CompiledStyleSpec ParseTokenList(
        string tokenList,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo> diagnostics,
        CustomThemeModel customTheme = default,
        StylesheetPublicClassCatalog publicClasses = default)
    {
        var spec = new CompiledStyleSpec();
        ApplyTokenListWithSpans(tokenList, spec, attrSpan, 0, tokenList, diagnostics, customTheme, resolveLogicalAsRtl: false, publicClasses);
        FinalizeShadowColors(spec);
        ReplayRtlPeerIfLogical(spec, tokenList, attrSpan, 0, tokenList, customTheme);
        return spec;
    }

    private static void FinalizeShadowColors(CompiledStyleSpec spec)
    {
        if (spec.Base.HasShadowPreset && !spec.Base.ShadowColorExplicit)
        {
            spec.Base.ShadowColor = TailwindColor.FromTheme("Shadow");
        }

        FinalizeRingColorOnDelta(spec.Base);

        bool baseHasRealShadowColor = IsVisibleShadowColor(spec.Base.ShadowColor);
        bool earlierVariantMutatedShadowColor = false;
        bool baseHasVisibleRingColor = IsVisibleShadowColor(spec.Base.RingColor);
        bool earlierVariantClearedRing = false;

        // Match exact runtime application order in RazorCodeEmitter.Styles:
        // 1) sm..xl Base -> 2) Hover (unscoped, sm..xl) -> 3) Focus (unscoped, sm..xl) -> 4) Active (unscoped, sm..xl).
        FinalizeResponsiveBaseShadowColors(spec, spec.Base.ShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, spec.Base.RingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        FinalizeStateShadowColors(spec, static s => s.Hover, static b => b.Hover, spec.Base.ShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, spec.Base.RingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        FinalizeStateShadowColors(spec, static s => s.Focus, static b => b.Focus, spec.Base.ShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, spec.Base.RingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        FinalizeStateShadowColors(spec, static s => s.Active, static b => b.Active, spec.Base.ShadowColor, baseHasRealShadowColor, ref earlierVariantMutatedShadowColor, spec.Base.RingColor, baseHasVisibleRingColor, ref earlierVariantClearedRing);
        FinalizeFxColors(spec);
    }

    private static void FinalizeVariantShadowColor(
        StyleDelta variant,
        TailwindColor? baseShadowColor,
        bool baseHasRealShadowColor,
        ref bool earlierVariantMutatedShadowColor,
        TailwindColor? baseRingColor,
        bool baseHasVisibleRingColor,
        ref bool earlierVariantClearedRing)
    {
        FinalizeRingColorOnDelta(variant, baseRingColor, baseHasVisibleRingColor, earlierVariantClearedRing);
        if (variant.RingCleared || (variant.RingColor.HasValue && !IsVisibleShadowColor(variant.RingColor)))
        {
            earlierVariantClearedRing = true;
        }

        if (variant.HasShadowPreset && !variant.ShadowColorExplicit)
        {
            if (!baseHasRealShadowColor)
            {
                variant.ShadowColor = TailwindColor.FromTheme("Shadow");
            }
            else if (earlierVariantMutatedShadowColor)
            {
                variant.ShadowColor = baseShadowColor ?? TailwindColor.FromTheme("Shadow");
            }
            else
            {
                variant.ShadowColor = null;
            }
        }

        if (variant.ShadowColor.HasValue && !IsVisibleShadowColor(variant.ShadowColor))
        {
            earlierVariantMutatedShadowColor = true;
        }
    }

    private static bool IsVisibleShadowColor(TailwindColor? color) =>
        color.HasValue && color.Value.IsVisible;

    private static void ParseSingleToken(
        string fullToken,
        CompiledStyleSpec spec,
        SourceSpan attrSpan,
        List<RazorDiagnosticInfo>? diagnostics,
        CustomThemeModel customTheme = default,
        bool resolveLogicalAsRtl = false,
        StylesheetPublicClassCatalog publicClasses = default)
    {
        if (!TryResolveTokenTarget(fullToken, spec, attrSpan, diagnostics, out StyleDelta target, out string token, out bool isVariant, publicClasses))
        {
            return;
        }

        if (TryApplyRtlAndBorderToken(token, target, isVariant, resolveLogicalAsRtl, out string? rtlBorderMalformed))
        {
            return;
        }

        if (rtlBorderMalformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, rtlBorderMalformed));
            return;
        }

        if (TryApplySafeAreaToken(token, target, isVariant, out string? safeMalformed))
        {
            return;
        }

        if (safeMalformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, safeMalformed));
            return;
        }

        bool isPrefixed = !ReferenceEquals(target, spec.Base);
        if (TryApplyMotionToken(token, target, isPrefixed, out string? motionMalformed))
        {
            return;
        }

        if (motionMalformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, motionMalformed));
            return;
        }

        if (TryApplyGridOrRippleToken(token, target, isPrefixed, out string? gridRippleMalformed))
        {
            return;
        }

        if (gridRippleMalformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, gridRippleMalformed));
            return;
        }

        if (TryApplyTypographyToken(token, target, out string? typoMalformed))
        {
            return;
        }

        if (typoMalformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, typoMalformed));
            return;
        }

        if (TryApplyM5b1Token(token, target))
        {
            return;
        }

        if (TryApplyM5a2Token(token, target, customTheme, out string? m5a2Malformed))
        {
            return;
        }

        if (m5a2Malformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, m5a2Malformed));
            return;
        }

        if (TryApplyM13FxToken(token, target, customTheme, out string? m13FxError))
        {
            return;
        }

        if (m13FxError is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV069", attrSpan, fullToken, m13FxError));
            return;
        }

        if (TryApplyEffectsToken(token, target, customTheme, out string? fxMalformed))
        {
            return;
        }

        if (fxMalformed is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, fxMalformed));
            return;
        }

        if (ApplyToken(token, target, customTheme, out string? malformedReason))
        {
            return;
        }

        if (malformedReason is not null)
        {
            diagnostics?.Add(new RazorDiagnosticInfo("RAV012", attrSpan, fullToken, malformedReason));
            return;
        }

        if (!resolveLogicalAsRtl &&
            TryResolvePublicClassToken(fullToken, token, isPrefixed, spec, attrSpan, diagnostics, publicClasses))
        {
            return;
        }

        string suggestion = TailwindSuggestions.FormatDidYouMean(token);
        diagnostics?.Add(new RazorDiagnosticInfo("RAV010", attrSpan, fullToken, suggestion));
    }

    private static bool ApplyToken(string token, StyleDelta d, CustomThemeModel customTheme, out string? malformedReason)
    {
        malformedReason = null;

        // Direct exact-match tokens
        switch (token)
        {
            case "hidden": d.DisplayNone = true; return true;
            case "flex":
            case "block":
                d.DisplayNone = false;
                d.DisplayGrid = false;
                d.GridColumns = null;
                d.GridAutoFitMinPx = null;
                return true;

            case "flex-row": d.Direction = "Row"; return true;
            case "flex-col": d.Direction = "Column"; return true;
            case "flex-row-reverse": d.Direction = "RowReverse"; return true;
            case "flex-col-reverse": d.Direction = "ColumnReverse"; return true;

            case "flex-1":
                d.FlexGrow = 1f;
                d.FlexShrink = 1f;
                d.FlexBasis = TailwindDimension.Px(0f);
                d.GridColSpan = null;
                d.GridRowSpan = null;
                d.ClearGridItemSpan = true;
                return true;
            case "flex-auto":
                d.FlexGrow = 1f;
                d.FlexShrink = 1f;
                d.FlexBasis = TailwindDimension.Auto;
                d.GridColSpan = null;
                d.GridRowSpan = null;
                d.ClearGridItemSpan = true;
                return true;
            case "flex-none":
                d.FlexGrow = 0f;
                d.FlexShrink = 0f;
                d.FlexBasis = TailwindDimension.Auto;
                d.GridColSpan = null;
                d.GridRowSpan = null;
                d.ClearGridItemSpan = true;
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
            case "aspect-auto": d.AspectRatio = "None"; d.CustomAspectRatio = null; d.CustomAspectRatioCleared = true; return true;
            case "aspect-square": d.AspectRatio = "Square"; d.CustomAspectRatio = null; d.CustomAspectRatioCleared = true; return true;
            case "aspect-video": d.AspectRatio = "Video"; d.CustomAspectRatio = null; d.CustomAspectRatioCleared = true; return true;
            case "aspect-4/3": d.AspectRatio = "Photo"; d.CustomAspectRatio = null; d.CustomAspectRatioCleared = true; return true;
            case "aspect-9/16": d.AspectRatio = "Portrait"; d.CustomAspectRatio = null; d.CustomAspectRatioCleared = true; return true;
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
                d.TextOverflow = "Ellipsis";
                return true;
            case "text-clip":
                d.TextEllipsis = false;
                d.TextOverflow = "Default";
                return true;
            case "truncate":
                d.Overflow = "Clip";
                d.OverflowY = "Clip";
                d.OverflowYExplicit = true;
                d.TextNoWrap = true;
                d.TextEllipsis = true;
                d.TextOverflow = "Ellipsis";
                return true;

            case "border": d.BorderWidth = 1f; d.ClearPerSideBorders(); return true;
            case "border-0": d.BorderWidth = 0f; d.ClearPerSideBorders(); return true;
            case "border-2": d.BorderWidth = 2f; d.ClearPerSideBorders(); return true;
            case "border-4": d.BorderWidth = 4f; d.ClearPerSideBorders(); return true;
            case "border-8": d.BorderWidth = 8f; d.ClearPerSideBorders(); return true;

            case "shadow-none":
                d.ShadowOffsetX = 0f;
                d.ShadowOffsetY = 0f;
                d.ShadowBlur = 0f;
                d.ShadowSpread = 0f;
                d.ShadowColor = TailwindColor.FromTheme("Transparent");
                d.ShadowColorExplicit = false;
                d.HasShadowPreset = false;
                d.ShadowCleared = true;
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
            d.ShadowCleared = false;
            if (!d.ShadowColorExplicit)
            {
                d.ShadowColor = null;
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
            if (TailwindColorTable.TryParseColor(colorPart, ColorChannelKind.Background, out TailwindColor color, out malformedReason, customTheme))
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

            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Text, out TailwindColor color, out malformedReason, customTheme))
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
                    d.ClearPerSideBorders();
                    return true;
                }

                return false;
            }

            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Border, out TailwindColor color, out malformedReason, customTheme))
            {
                d.BorderColor = color;
                return true;
            }

            return false;
        }

        if (token.StartsWith("shadow-", StringComparison.Ordinal))
        {
            string val = token.Substring(7);
            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Shadow, out TailwindColor color, out malformedReason, customTheme))
            {
                d.ShadowColor = color;
                d.ShadowColorExplicit = true;
                return true;
            }

            return false;
        }

        return false;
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
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true, allowAuto: true))
            {
                d.MarginTop = d.MarginRight = d.MarginBottom = d.MarginLeft = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "mx-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true, allowAuto: true))
            {
                d.MarginLeft = d.MarginRight = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "my-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true, allowAuto: true))
            {
                d.MarginTop = d.MarginBottom = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "mt-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float mt, out malformedReason, allowNegative: true, allowAuto: true)) { d.MarginTop = mt; return true; } return false; }
        if (TryMatchPrefix(token, "mr-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float mr, out malformedReason, allowNegative: true, allowAuto: true)) { d.MarginRight = mr; return true; } return false; }
        if (TryMatchPrefix(token, "mb-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float mb, out malformedReason, allowNegative: true, allowAuto: true)) { d.MarginBottom = mb; return true; } return false; }
        if (TryMatchPrefix(token, "ml-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ml, out malformedReason, allowNegative: true, allowAuto: true)) { d.MarginLeft = ml; return true; } return false; }

        if (TryMatchPrefix(token, "gap-x-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float gx, out malformedReason)) { d.GapColumn = gx; return true; } return false; }
        if (TryMatchPrefix(token, "gap-y-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float gy, out malformedReason)) { d.GapRow = gy; return true; } return false; }
        if (TryMatchPrefix(token, "gap-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float g, out malformedReason)) { d.GapRow = d.GapColumn = g; return true; } return false; }

        if (TryMatchPrefix(token, "inset-x-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ix, out malformedReason, allowNegative: true, allowAuto: true)) { d.InsetLeft = d.InsetRight = ix; return true; } return false; }
        if (TryMatchPrefix(token, "inset-y-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float iy, out malformedReason, allowNegative: true, allowAuto: true)) { d.InsetTop = d.InsetBottom = iy; return true; } return false; }
        if (TryMatchPrefix(token, "inset-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ia, out malformedReason, allowNegative: true, allowAuto: true)) { d.InsetTop = d.InsetRight = d.InsetBottom = d.InsetLeft = ia; return true; } return false; }
        if (TryMatchPrefix(token, "top-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float it, out malformedReason, allowNegative: true, allowAuto: true)) { d.InsetTop = it; return true; } return false; }
        if (TryMatchPrefix(token, "right-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ir, out malformedReason, allowNegative: true, allowAuto: true)) { d.InsetRight = ir; return true; } return false; }
        if (TryMatchPrefix(token, "bottom-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float ib, out malformedReason, allowNegative: true, allowAuto: true)) { d.InsetBottom = ib; return true; } return false; }
        if (TryMatchPrefix(token, "left-", out val)) { if (TailwindTokenTables.TryParseSpacingValue(val, out float il, out malformedReason, allowNegative: true, allowAuto: true)) { d.InsetLeft = il; return true; } return false; }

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
        if (TryMatchPrefix(token, "basis-", out val)) { if (TailwindTokenTables.TryParseDimensionValue(val, out TailwindDimension basis, out malformedReason)) { d.FlexBasis = basis; d.GridColSpan = null; d.GridRowSpan = null; d.ClearGridItemSpan = true; return true; } return false; }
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

    internal static bool TryParseConditionalLiterals(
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
