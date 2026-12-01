namespace Ravia.Compiler.Styling;

internal enum TailwindDimensionKind : byte
{
    Auto = 0,
    Pixels = 1,
    Percent = 2,
}

internal readonly struct TailwindDimension : IEquatable<TailwindDimension>
{
    public readonly TailwindDimensionKind Kind;
    public readonly float Value;

    public TailwindDimension(TailwindDimensionKind kind, float value)
    {
        Kind = kind;
        Value = value;
    }

    public static TailwindDimension Auto => new(TailwindDimensionKind.Auto, 0f);
    public static TailwindDimension Px(float px) => new(TailwindDimensionKind.Pixels, px);
    public static TailwindDimension Percent(float pct) => new(TailwindDimensionKind.Percent, pct);

    public bool Equals(TailwindDimension other) => Kind == other.Kind && Value.Equals(other.Value);
    public override bool Equals(object? obj) => obj is TailwindDimension other && Equals(other);
    public override int GetHashCode() => unchecked(((int)Kind * 397) ^ Value.GetHashCode());
}

internal readonly struct TailwindColor : IEquatable<TailwindColor>
{
    public readonly bool IsLiteral;
    public readonly string? ThemeEnumMember;
    public readonly uint LiteralRgba8;

    private TailwindColor(bool isLiteral, string? themeEnumMember, uint literalRgba8)
    {
        IsLiteral = isLiteral;
        ThemeEnumMember = themeEnumMember;
        LiteralRgba8 = literalRgba8;
    }

    public static TailwindColor FromTheme(string enumMember) => new(false, enumMember, 0u);
    public static TailwindColor FromHexRgba(uint rgba8) => new(true, null, rgba8);

    public bool Equals(TailwindColor other) =>
        IsLiteral == other.IsLiteral &&
        string.Equals(ThemeEnumMember, other.ThemeEnumMember, StringComparison.Ordinal) &&
        LiteralRgba8 == other.LiteralRgba8;

    public override bool Equals(object? obj) => obj is TailwindColor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = IsLiteral ? 1 : 0;
            h = (h * 397) ^ (ThemeEnumMember is null ? 0 : StringComparer.Ordinal.GetHashCode(ThemeEnumMember));
            h = (h * 397) ^ (int)LiteralRgba8;
            return h;
        }
    }
}

internal enum SafeBottomMode : byte
{
    None = 0,
    Safe = 1,
    Keyboard = 2,
}

internal sealed class StyleDelta
{
    public string? Direction;
    public string? JustifyContent;
    public string? AlignItems;
    public string? FlexWrap;
    public string? Position;
    public string? Overflow;
    public string? OverflowY;
    public bool OverflowYExplicit;
    public ushort? FontWeight;

    public TailwindDimension? Width;
    public TailwindDimension? Height;
    public TailwindDimension? MinWidth;
    public TailwindDimension? MinHeight;
    public TailwindDimension? MaxWidth;
    public TailwindDimension? MaxHeight;

    public float? PaddingTop;
    public float? PaddingRight;
    public float? PaddingBottom;
    public float? PaddingLeft;

    public bool SafePaddingTop;
    public bool SafePaddingRight;
    public bool SafePaddingLeft;
    public SafeBottomMode SafePaddingBottomMode;

    public float? MarginTop;
    public float? MarginRight;
    public float? MarginBottom;
    public float? MarginLeft;

    public float? InsetTop;
    public float? InsetRight;
    public float? InsetBottom;
    public float? InsetLeft;

    public float? FlexGrow;
    public float? FlexShrink;
    public TailwindDimension? FlexBasis;

    public float? GapRow;
    public float? GapColumn;

    public float? RadiusTopLeft;
    public float? RadiusTopRight;
    public float? RadiusBottomRight;
    public float? RadiusBottomLeft;

    public float? BorderWidth;
    public float? FontSize;
    public float? LineHeight;

    public TailwindColor? Background;
    public TailwindColor? BorderColor;
    public TailwindColor? TextColor;

    public float? ShadowOffsetX;
    public float? ShadowOffsetY;
    public float? ShadowBlur;
    public float? ShadowSpread;
    public TailwindColor? ShadowColor;
    public bool ShadowColorExplicit;
    public bool ShadowColorFromRing;
    public bool HasShadowPreset;
    public bool HasRingPreset;

    public bool HasAnySafePadding =>
        SafePaddingTop || SafePaddingRight || SafePaddingLeft || SafePaddingBottomMode != SafeBottomMode.None;

    public bool HasAnyPadding =>
        PaddingTop.HasValue || PaddingRight.HasValue || PaddingBottom.HasValue || PaddingLeft.HasValue || HasAnySafePadding;

    public bool HasAnyMargin =>
        MarginTop.HasValue || MarginRight.HasValue || MarginBottom.HasValue || MarginLeft.HasValue;

    public bool HasAnyInset =>
        InsetTop.HasValue || InsetRight.HasValue || InsetBottom.HasValue || InsetLeft.HasValue;

    public bool HasAnyRadius =>
        RadiusTopLeft.HasValue || RadiusTopRight.HasValue || RadiusBottomRight.HasValue || RadiusBottomLeft.HasValue;

    public string? ImageFit;
    public string? AspectRatio;
    public bool? TextNoWrap;
    public bool? TextEllipsis;

    public bool HasAnyFlagsChanges =>
        ImageFit is not null || AspectRatio is not null || TextNoWrap.HasValue || TextEllipsis.HasValue;

    public bool HasAnyChanges =>
        Direction is not null ||
        JustifyContent is not null ||
        AlignItems is not null ||
        FlexWrap is not null ||
        Position is not null ||
        Overflow is not null ||
        OverflowY is not null ||
        HasAnyFlagsChanges ||
        FontWeight.HasValue ||
        Width.HasValue ||
        Height.HasValue ||
        MinWidth.HasValue ||
        MinHeight.HasValue ||
        MaxWidth.HasValue ||
        MaxHeight.HasValue ||
        HasAnyPadding ||
        HasAnyMargin ||
        HasAnyInset ||
        FlexGrow.HasValue ||
        FlexShrink.HasValue ||
        FlexBasis.HasValue ||
        GapRow.HasValue ||
        GapColumn.HasValue ||
        HasAnyRadius ||
        BorderWidth.HasValue ||
        FontSize.HasValue ||
        LineHeight.HasValue ||
        Background.HasValue ||
        BorderColor.HasValue ||
        TextColor.HasValue ||
        ShadowOffsetX.HasValue ||
        ShadowOffsetY.HasValue ||
        ShadowBlur.HasValue ||
        ShadowSpread.HasValue ||
        ShadowColor.HasValue;
}

internal sealed class CompiledStyleSpec
{
    public StyleDelta Base { get; } = new();
    public StyleDelta Hover { get; } = new();
    public StyleDelta Focus { get; } = new();
    public StyleDelta Active { get; } = new();

    public bool HasHover => Hover.HasAnyChanges;
    public bool HasFocus => Focus.HasAnyChanges;
    public bool HasActive => Active.HasAnyChanges;
    public bool HasAnyVariant => HasHover || HasFocus || HasActive;
}

internal sealed class ParsedClassAttribute
{
    public bool IsConditional { get; }
    public string? ConditionExpression { get; }
    public Parsing.SourceSpan ConditionSpan { get; }
    public CompiledStyleSpec Primary { get; }
    public CompiledStyleSpec? FalseBranch { get; }

    public ParsedClassAttribute(CompiledStyleSpec primary)
    {
        IsConditional = false;
        Primary = primary;
    }

    public ParsedClassAttribute(
        string conditionExpression,
        CompiledStyleSpec trueBranch,
        CompiledStyleSpec falseBranch,
        Parsing.SourceSpan conditionSpan = default)
    {
        IsConditional = true;
        ConditionExpression = conditionExpression;
        ConditionSpan = conditionSpan;
        Primary = trueBranch;
        FalseBranch = falseBranch;
    }

    public bool HasAnyHoverOrActive =>
        Primary.HasHover || Primary.HasActive || (FalseBranch is not null && (FalseBranch.HasHover || FalseBranch.HasActive));

    public bool HasAnyFocus =>
        Primary.HasFocus || (FalseBranch is not null && FalseBranch.HasFocus);

    public bool HasAnyDirectionOverride =>
        SpecHasDirection(Primary) || (FalseBranch is not null && SpecHasDirection(FalseBranch));

    public bool HasTextFontSize => SpecHasFontSize(Primary) || (FalseBranch is not null && SpecHasFontSize(FalseBranch));
    public bool HasTextFontWeight => SpecHasFontWeight(Primary) || (FalseBranch is not null && SpecHasFontWeight(FalseBranch));
    public bool HasTextLineHeight => SpecHasLineHeight(Primary) || (FalseBranch is not null && SpecHasLineHeight(FalseBranch));
    public bool HasTextColor => SpecHasTextColor(Primary) || (FalseBranch is not null && SpecHasTextColor(FalseBranch));
    public bool HasTextNoWrap => SpecHasTextNoWrap(Primary) || (FalseBranch is not null && SpecHasTextNoWrap(FalseBranch));
    public bool HasTextEllipsis => SpecHasTextEllipsis(Primary) || (FalseBranch is not null && SpecHasTextEllipsis(FalseBranch));

    public bool HasDynamicFontSize =>
        (IsConditional && HasTextFontSize) ||
        Primary.Hover.FontSize.HasValue || Primary.Focus.FontSize.HasValue || Primary.Active.FontSize.HasValue ||
        (FalseBranch is not null && (FalseBranch.Hover.FontSize.HasValue || FalseBranch.Focus.FontSize.HasValue || FalseBranch.Active.FontSize.HasValue));

    public bool HasDynamicFontWeight =>
        (IsConditional && HasTextFontWeight) ||
        Primary.Hover.FontWeight.HasValue || Primary.Focus.FontWeight.HasValue || Primary.Active.FontWeight.HasValue ||
        (FalseBranch is not null && (FalseBranch.Hover.FontWeight.HasValue || FalseBranch.Focus.FontWeight.HasValue || FalseBranch.Active.FontWeight.HasValue));

    public bool HasDynamicLineHeight =>
        (IsConditional && HasTextLineHeight) ||
        Primary.Hover.LineHeight.HasValue || Primary.Focus.LineHeight.HasValue || Primary.Active.LineHeight.HasValue ||
        (FalseBranch is not null && (FalseBranch.Hover.LineHeight.HasValue || FalseBranch.Focus.LineHeight.HasValue || FalseBranch.Active.LineHeight.HasValue));

    public bool HasDynamicTextColor =>
        (IsConditional && HasTextColor) ||
        Primary.Hover.TextColor.HasValue || Primary.Focus.TextColor.HasValue || Primary.Active.TextColor.HasValue ||
        (FalseBranch is not null && (FalseBranch.Hover.TextColor.HasValue || FalseBranch.Focus.TextColor.HasValue || FalseBranch.Active.TextColor.HasValue));

    public bool HasDynamicTextNoWrap =>
        (IsConditional && HasTextNoWrap) ||
        Primary.Hover.TextNoWrap.HasValue || Primary.Focus.TextNoWrap.HasValue || Primary.Active.TextNoWrap.HasValue ||
        (FalseBranch is not null && (FalseBranch.Hover.TextNoWrap.HasValue || FalseBranch.Focus.TextNoWrap.HasValue || FalseBranch.Active.TextNoWrap.HasValue));

    public bool HasDynamicTextEllipsis =>
        (IsConditional && HasTextEllipsis) ||
        Primary.Hover.TextEllipsis.HasValue || Primary.Focus.TextEllipsis.HasValue || Primary.Active.TextEllipsis.HasValue ||
        (FalseBranch is not null && (FalseBranch.Hover.TextEllipsis.HasValue || FalseBranch.Focus.TextEllipsis.HasValue || FalseBranch.Active.TextEllipsis.HasValue));

    private static bool SpecHasFontSize(CompiledStyleSpec spec) =>
        spec.Base.FontSize.HasValue || spec.Hover.FontSize.HasValue || spec.Focus.FontSize.HasValue || spec.Active.FontSize.HasValue;

    private static bool SpecHasFontWeight(CompiledStyleSpec spec) =>
        spec.Base.FontWeight.HasValue || spec.Hover.FontWeight.HasValue || spec.Focus.FontWeight.HasValue || spec.Active.FontWeight.HasValue;

    private static bool SpecHasLineHeight(CompiledStyleSpec spec) =>
        spec.Base.LineHeight.HasValue || spec.Hover.LineHeight.HasValue || spec.Focus.LineHeight.HasValue || spec.Active.LineHeight.HasValue;

    private static bool SpecHasTextColor(CompiledStyleSpec spec) =>
        spec.Base.TextColor.HasValue || spec.Hover.TextColor.HasValue || spec.Focus.TextColor.HasValue || spec.Active.TextColor.HasValue;

    private static bool SpecHasTextNoWrap(CompiledStyleSpec spec) =>
        spec.Base.TextNoWrap.HasValue || spec.Hover.TextNoWrap.HasValue || spec.Focus.TextNoWrap.HasValue || spec.Active.TextNoWrap.HasValue;

    private static bool SpecHasTextEllipsis(CompiledStyleSpec spec) =>
        spec.Base.TextEllipsis.HasValue || spec.Hover.TextEllipsis.HasValue || spec.Focus.TextEllipsis.HasValue || spec.Active.TextEllipsis.HasValue;

    private static bool SpecHasDirection(CompiledStyleSpec spec) =>
        spec.Base.Direction is not null ||
        spec.Hover.Direction is not null ||
        spec.Focus.Direction is not null ||
        spec.Active.Direction is not null;
}
