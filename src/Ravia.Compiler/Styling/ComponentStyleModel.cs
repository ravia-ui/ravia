using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal delegate ulong StyleHashFunc(string domainPrefix, string name, bool asciiLowercase);

internal readonly record struct StylesheetSourceFile(string Path, string SystemName, string Content);

internal readonly record struct StylesheetDiagnostic(
    string DiagnosticId,
    string FilePath,
    SourceSpan Span,
    string Subject,
    string Message);

internal enum ParsedScalarKind : byte
{
    Pixels = 0,
    Percent = 1,
    Auto = 2,
    Normal = 3,
    TokenVar = 4,
}

internal readonly struct ParsedScalarValue : IEquatable<ParsedScalarValue>
{
    public readonly ParsedScalarKind Kind;
    public readonly float NumericValue;
    public readonly ThemeTokenKind VarKind;
    public readonly string? VarTokenName;
    public readonly string? VarCssName;

    private ParsedScalarValue(ParsedScalarKind kind, float numericValue, ThemeTokenKind varKind, string? varTokenName, string? varCssName)
    {
        Kind = kind;
        NumericValue = StyleFloatBits.Canonicalize(numericValue);
        VarKind = varKind;
        VarTokenName = varTokenName;
        VarCssName = varCssName;
    }

    public static ParsedScalarValue Px(float px) => new(ParsedScalarKind.Pixels, px, default, null, null);
    public static ParsedScalarValue Pct(float pct) => new(ParsedScalarKind.Percent, pct, default, null, null);
    public static ParsedScalarValue Auto => new(ParsedScalarKind.Auto, 0f, default, null, null);
    public static ParsedScalarValue Normal => new(ParsedScalarKind.Normal, 0f, default, null, null);
    public static ParsedScalarValue Var(ThemeTokenKind kind, string tokenName, string cssName) =>
        new(ParsedScalarKind.TokenVar, 0f, kind, tokenName, cssName);

    public bool Equals(ParsedScalarValue other) =>
        Kind == other.Kind &&
        StyleFloatBits.Bits(NumericValue) == StyleFloatBits.Bits(other.NumericValue) &&
        VarKind == other.VarKind &&
        string.Equals(VarTokenName, other.VarTokenName, StringComparison.Ordinal) &&
        string.Equals(VarCssName, other.VarCssName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ParsedScalarValue other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = (int)Kind;
            h = (h * 397) ^ StyleFloatBits.Hash(NumericValue);
            h = (h * 397) ^ (int)VarKind;
            h = (h * 397) ^ (VarTokenName is null ? 0 : StringComparer.Ordinal.GetHashCode(VarTokenName));
            h = (h * 397) ^ (VarCssName is null ? 0 : StringComparer.Ordinal.GetHashCode(VarCssName));
            return h;
        }
    }
}

internal enum ParsedStyleValueKind : byte
{
    Scalar = 0,
    FourEdges = 1,
    FourCorners = 2,
    EnumValue = 3,
    FontWeight = 4,
    Color = 5,
}

internal readonly record struct ParsedStyleValue(
    ParsedStyleValueKind Kind,
    ParsedScalarValue S0 = default,
    ParsedScalarValue S1 = default,
    ParsedScalarValue S2 = default,
    ParsedScalarValue S3 = default,
    string? EnumText = null,
    ushort FontWeight = 0,
    bool ColorIsVar = false,
    bool ColorIsTransparent = false,
    string? ColorVarName = null,
    uint ColorRgba8 = 0u)
{
    public static ParsedStyleValue FromScalar(ParsedScalarValue s) => new(ParsedStyleValueKind.Scalar, S0: s);
    public static ParsedStyleValue FromFourEdges(ParsedScalarValue top, ParsedScalarValue right, ParsedScalarValue bottom, ParsedScalarValue left) =>
        new(ParsedStyleValueKind.FourEdges, top, right, bottom, left);
    public static ParsedStyleValue FromFourCorners(ParsedScalarValue tl, ParsedScalarValue tr, ParsedScalarValue br, ParsedScalarValue bl) =>
        new(ParsedStyleValueKind.FourCorners, tl, tr, br, bl);
    public static ParsedStyleValue FromEnum(string enumText) => new(ParsedStyleValueKind.EnumValue, EnumText: enumText);
    public static ParsedStyleValue FromFontWeight(ushort weight) => new(ParsedStyleValueKind.FontWeight, FontWeight: weight);
    public static ParsedStyleValue FromHexColor(uint rgba8) => new(ParsedStyleValueKind.Color, ColorRgba8: rgba8);
    public static ParsedStyleValue FromTransparentColor() => new(ParsedStyleValueKind.Color, ColorIsTransparent: true);
    public static ParsedStyleValue FromColorVar(string varName) => new(ParsedStyleValueKind.Color, ColorIsVar: true, ColorVarName: varName);
}

internal readonly record struct ParsedApplyToken(string RawToken, SourceSpan Span);

internal enum ParsedStyleDeclKind : byte
{
    DirectProperty = 0,
    Apply = 1,
}

internal readonly record struct ParsedStyleDeclaration(
    ParsedStyleDeclKind Kind,
    string CanonicalName,
    string RawName,
    ParsedStyleValue Value,
    EquatableArray<ParsedApplyToken> ApplyTokens,
    SourceSpan Span);

internal enum ParsedStyleRuleKind : byte
{
    ClassHelper = 0,
    Target = 1,
    ScopedTarget = 2,
}

internal readonly record struct ParsedPartBlock(
    string PartName,
    EquatableArray<ParsedStyleDeclaration> Declarations,
    SourceSpan Span);

internal readonly record struct ParsedStyleBlock(
    ParsedStyleRuleKind Kind,
    string Name,
    string? LibraryAlias,
    string TargetLocalName,
    string? VariantName,
    string? ScopeName,
    EquatableArray<ParsedStyleDeclaration> Declarations,
    EquatableArray<ParsedPartBlock> Parts,
    SourceSpan Span);

internal readonly record struct ParsedStylesheetDocument(
    string FilePath,
    string SystemName,
    EquatableArray<RawNonColorTokenSnapshot> ThemeTokens,
    EquatableArray<ParsedStyleBlock> Blocks,
    EquatableArray<StylesheetDiagnostic> Diagnostics,
    EquatableArray<string> DeclaredScopes = default);

internal enum StyleConditionBucketKind : byte
{
    Base = 0,
    Hover = 1,
    Focus = 2,
    Active = 3,
    Disabled = 4,
}

internal enum StyleBreakpointBucketKind : byte
{
    None = 0,
    Sm = 1,
    Md = 2,
    Lg = 3,
    Xl = 4,
}

[Flags]
internal enum ResolvedNodeLayoutPatchMask : uint
{
    None = 0u,
    TextDirection = 1u << 0,
    TextAlignPhysical = 1u << 1,
    BorderTop = 1u << 2,
    BorderRight = 1u << 3,
    BorderBottom = 1u << 4,
    BorderLeft = 1u << 5,
    ClearPerSideBorders = 1u << 6,
    BorderSidesAll = BorderTop | BorderRight | BorderBottom | BorderLeft,
}

internal readonly struct ResolvedNodeLayoutPatch : IEquatable<ResolvedNodeLayoutPatch>
{
    public readonly ResolvedNodeLayoutPatchMask Mask;
    public readonly string? TextDirection;
    public readonly bool TextAlignPhysical;
    public readonly float BorderTopPx;
    public readonly float BorderRightPx;
    public readonly float BorderBottomPx;
    public readonly float BorderLeftPx;

    public ResolvedNodeLayoutPatch(
        ResolvedNodeLayoutPatchMask mask,
        string? textDirection,
        bool textAlignPhysical,
        float borderTopPx,
        float borderRightPx,
        float borderBottomPx,
        float borderLeftPx)
    {
        Mask = mask;
        TextDirection = textDirection;
        TextAlignPhysical = textAlignPhysical;
        BorderTopPx = StyleFloatBits.Canonicalize(borderTopPx);
        BorderRightPx = StyleFloatBits.Canonicalize(borderRightPx);
        BorderBottomPx = StyleFloatBits.Canonicalize(borderBottomPx);
        BorderLeftPx = StyleFloatBits.Canonicalize(borderLeftPx);
    }

    public bool Equals(ResolvedNodeLayoutPatch other) =>
        Mask == other.Mask &&
        string.Equals(TextDirection, other.TextDirection, StringComparison.Ordinal) &&
        TextAlignPhysical == other.TextAlignPhysical &&
        StyleFloatBits.Bits(BorderTopPx) == StyleFloatBits.Bits(other.BorderTopPx) &&
        StyleFloatBits.Bits(BorderRightPx) == StyleFloatBits.Bits(other.BorderRightPx) &&
        StyleFloatBits.Bits(BorderBottomPx) == StyleFloatBits.Bits(other.BorderBottomPx) &&
        StyleFloatBits.Bits(BorderLeftPx) == StyleFloatBits.Bits(other.BorderLeftPx);

    public override bool Equals(object? obj) => obj is ResolvedNodeLayoutPatch other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = (int)Mask;
            h = (h * 397) ^ (TextDirection is null ? 0 : StringComparer.Ordinal.GetHashCode(TextDirection));
            h = (h * 397) ^ (TextAlignPhysical ? 1 : 0);
            h = (h * 397) ^ StyleFloatBits.Hash(BorderTopPx);
            h = (h * 397) ^ StyleFloatBits.Hash(BorderRightPx);
            h = (h * 397) ^ StyleFloatBits.Hash(BorderBottomPx);
            h = (h * 397) ^ StyleFloatBits.Hash(BorderLeftPx);
            return h;
        }
    }
}

[Flags]
internal enum ResolvedNodeFxPatchMask : uint
{
    None = 0u,
    BackdropGlass = 1u << 0,
    ClearBackdropGlass = 1u << 1,
    InnerShadow = 1u << 2,
    ClearInnerShadow = 1u << 3,
    Dither = 1u << 4,
    ClearDither = 1u << 5,
    Grain = 1u << 6,
    ClearGrain = 1u << 7,
    Shimmer = 1u << 8,
    ClearShimmer = 1u << 9,
    RingGlow = 1u << 10,
    ClearRingGlow = 1u << 11,
    InnerShadowColor = 1u << 12,
    ShimmerColor = 1u << 13,
    RingGlowColor = 1u << 14,
}

internal readonly struct ResolvedNodeFxPatch : IEquatable<ResolvedNodeFxPatch>
{
    public readonly ResolvedNodeFxPatchMask Mask;
    public readonly string? BackdropFxKind;
    public readonly ushort BackdropFxFlags;
    public readonly float GlassParam0;
    public readonly float GlassParam1;
    public readonly float GlassParam2;
    public readonly float GlassParam3;
    public readonly float InnerShadowOffsetX;
    public readonly float InnerShadowOffsetY;
    public readonly float InnerShadowBlur;
    public readonly float InnerShadowSpread;
    public readonly TailwindColor InnerShadowColor;
    public readonly float GrainIntensity;
    public readonly float ShimmerSpeed;
    public readonly float ShimmerAngleRad;
    public readonly TailwindColor ShimmerColor;
    public readonly float RingGlowRadiusPx;
    public readonly float RingGlowIntensity;
    public readonly TailwindColor RingGlowColor;

    public ResolvedNodeFxPatch(
        ResolvedNodeFxPatchMask mask,
        string? backdropFxKind = null,
        ushort backdropFxFlags = 0,
        float glassParam0 = 0f,
        float glassParam1 = 0f,
        float glassParam2 = 0f,
        float glassParam3 = 0f,
        float innerShadowOffsetX = 0f,
        float innerShadowOffsetY = 0f,
        float innerShadowBlur = 0f,
        float innerShadowSpread = 0f,
        TailwindColor innerShadowColor = default,
        float grainIntensity = 0f,
        float shimmerSpeed = 0f,
        float shimmerAngleRad = 0f,
        TailwindColor shimmerColor = default,
        float ringGlowRadiusPx = 0f,
        float ringGlowIntensity = 0f,
        TailwindColor ringGlowColor = default)
    {
        Mask = mask;
        BackdropFxKind = backdropFxKind;
        BackdropFxFlags = backdropFxFlags;
        GlassParam0 = StyleFloatBits.Canonicalize(glassParam0);
        GlassParam1 = StyleFloatBits.Canonicalize(glassParam1);
        GlassParam2 = StyleFloatBits.Canonicalize(glassParam2);
        GlassParam3 = StyleFloatBits.Canonicalize(glassParam3);
        InnerShadowOffsetX = StyleFloatBits.Canonicalize(innerShadowOffsetX);
        InnerShadowOffsetY = StyleFloatBits.Canonicalize(innerShadowOffsetY);
        InnerShadowBlur = StyleFloatBits.Canonicalize(innerShadowBlur);
        InnerShadowSpread = StyleFloatBits.Canonicalize(innerShadowSpread);
        InnerShadowColor = innerShadowColor;
        GrainIntensity = StyleFloatBits.Canonicalize(grainIntensity);
        ShimmerSpeed = StyleFloatBits.Canonicalize(shimmerSpeed);
        ShimmerAngleRad = StyleFloatBits.Canonicalize(shimmerAngleRad);
        ShimmerColor = shimmerColor;
        RingGlowRadiusPx = StyleFloatBits.Canonicalize(ringGlowRadiusPx);
        RingGlowIntensity = StyleFloatBits.Canonicalize(ringGlowIntensity);
        RingGlowColor = ringGlowColor;
    }

    public bool Equals(ResolvedNodeFxPatch other) =>
        Mask == other.Mask &&
        string.Equals(BackdropFxKind, other.BackdropFxKind, StringComparison.Ordinal) &&
        BackdropFxFlags == other.BackdropFxFlags &&
        StyleFloatBits.Bits(GlassParam0) == StyleFloatBits.Bits(other.GlassParam0) &&
        StyleFloatBits.Bits(GlassParam1) == StyleFloatBits.Bits(other.GlassParam1) &&
        StyleFloatBits.Bits(GlassParam2) == StyleFloatBits.Bits(other.GlassParam2) &&
        StyleFloatBits.Bits(GlassParam3) == StyleFloatBits.Bits(other.GlassParam3) &&
        StyleFloatBits.Bits(InnerShadowOffsetX) == StyleFloatBits.Bits(other.InnerShadowOffsetX) &&
        StyleFloatBits.Bits(InnerShadowOffsetY) == StyleFloatBits.Bits(other.InnerShadowOffsetY) &&
        StyleFloatBits.Bits(InnerShadowBlur) == StyleFloatBits.Bits(other.InnerShadowBlur) &&
        StyleFloatBits.Bits(InnerShadowSpread) == StyleFloatBits.Bits(other.InnerShadowSpread) &&
        InnerShadowColor.Equals(other.InnerShadowColor) &&
        StyleFloatBits.Bits(GrainIntensity) == StyleFloatBits.Bits(other.GrainIntensity) &&
        StyleFloatBits.Bits(ShimmerSpeed) == StyleFloatBits.Bits(other.ShimmerSpeed) &&
        StyleFloatBits.Bits(ShimmerAngleRad) == StyleFloatBits.Bits(other.ShimmerAngleRad) &&
        ShimmerColor.Equals(other.ShimmerColor) &&
        StyleFloatBits.Bits(RingGlowRadiusPx) == StyleFloatBits.Bits(other.RingGlowRadiusPx) &&
        StyleFloatBits.Bits(RingGlowIntensity) == StyleFloatBits.Bits(other.RingGlowIntensity) &&
        RingGlowColor.Equals(other.RingGlowColor);

    public override bool Equals(object? obj) => obj is ResolvedNodeFxPatch other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = (int)Mask;
            h = (h * 397) ^ (BackdropFxKind is null ? 0 : StringComparer.Ordinal.GetHashCode(BackdropFxKind));
            h = (h * 397) ^ BackdropFxFlags;
            h = (h * 397) ^ StyleFloatBits.Hash(GlassParam0);
            h = (h * 397) ^ StyleFloatBits.Hash(InnerShadowBlur);
            h = (h * 397) ^ InnerShadowColor.GetHashCode();
            h = (h * 397) ^ StyleFloatBits.Hash(GrainIntensity);
            h = (h * 397) ^ StyleFloatBits.Hash(ShimmerSpeed);
            h = (h * 397) ^ StyleFloatBits.Hash(RingGlowRadiusPx);
            return h;
        }
    }
}

[Flags]
internal enum ResolvedNodeEffectFlags : uint
{
    None = 0u,
    ShadowCleared = 1u << 0,
    GradientCleared = 1u << 1,
    RingSet = 1u << 2,
    RingCleared = 1u << 3,
    BackdropBlurSet = 1u << 4,
    BackdropBlurCleared = 1u << 5,
    ForegroundBlurSet = 1u << 6,
    ShadowColorExplicit = 1u << 7,
    RingColorExplicit = 1u << 8,
    InnerShadowColorExplicit = 1u << 9,
    ShimmerColorExplicit = 1u << 10,
    RingGlowColorExplicit = 1u << 11,
    RingSpreadSet = 1u << 12,
    RingColorSet = 1u << 13,
    BackdropBlurPxSet = 1u << 14,
    BackdropSaturationSet = 1u << 15,
    ShadowResetPrior = 1u << 16,
    RingResetPrior = 1u << 17,
    InnerShadowResetPrior = 1u << 18,
    ShimmerResetPrior = 1u << 19,
    RingGlowResetPrior = 1u << 20,
    BackdropBlurResetPrior = 1u << 21,
}

internal sealed class ResolvedStylePatch : IEquatable<ResolvedStylePatch>
{
    public ulong StyleOverrideMaskBits { get; init; }
    public string? Direction { get; init; }
    public string? JustifyContent { get; init; }
    public string? AlignItems { get; init; }
    public string? FlexWrap { get; init; }
    public string? Position { get; init; }
    public string? Overflow { get; init; }
    public string? OverflowY { get; init; }
    public ushort FontWeight { get; init; }
    public TailwindDimension Width { get; init; }
    public TailwindDimension Height { get; init; }
    public TailwindDimension MinWidth { get; init; }
    public TailwindDimension MinHeight { get; init; }
    public TailwindDimension MaxWidth { get; init; }
    public TailwindDimension MaxHeight { get; init; }
    public TailwindDimension FlexBasis { get; init; }
    public float PaddingTop { get; init; }
    public float PaddingRight { get; init; }
    public float PaddingBottom { get; init; }
    public float PaddingLeft { get; init; }
    public float MarginTop { get; init; }
    public float MarginRight { get; init; }
    public float MarginBottom { get; init; }
    public float MarginLeft { get; init; }
    public float InsetTop { get; init; }
    public float InsetRight { get; init; }
    public float InsetBottom { get; init; }
    public float InsetLeft { get; init; }
    public float FlexGrow { get; init; }
    public float FlexShrink { get; init; }
    public float GapRow { get; init; }
    public float GapColumn { get; init; }
    public float RadiusTopLeft { get; init; }
    public float RadiusTopRight { get; init; }
    public float RadiusBottomRight { get; init; }
    public float RadiusBottomLeft { get; init; }
    public float BorderWidth { get; init; }
    public float FontSize { get; init; }
    public float LineHeight { get; init; }
    public TailwindColor Background { get; init; }
    public TailwindColor BorderColor { get; init; }
    public TailwindColor TextColor { get; init; }
    public float ShadowOffsetX { get; init; }
    public float ShadowOffsetY { get; init; }
    public float ShadowBlur { get; init; }
    public float ShadowSpread { get; init; }
    public TailwindColor ShadowColor { get; init; }
    public float Opacity { get; init; }
    public float TranslateX { get; init; }
    public float TranslateY { get; init; }
    public float ScaleX { get; init; }
    public float ScaleY { get; init; }
    public float RotationRadians { get; init; }
    public float OriginX { get; init; }
    public float OriginY { get; init; }
    public string? ImageFit { get; init; }
    public string? AspectRatio { get; init; }
    public bool TextNoWrap { get; init; }
    public bool TextEllipsis { get; init; }
    public bool DisplayNone { get; init; }
    public float RingSpreadPx { get; init; }
    public TailwindColor RingColor { get; init; }
    public float BackdropBlurPx { get; init; }
    public float BackdropSaturation { get; init; }
    public float ForegroundBlurPx { get; init; }
    public ResolvedNodeLayoutPatch LayoutPatch { get; init; }
    public ResolvedNodeFxPatch FxPatch { get; init; }
    public ResolvedNodeEffectFlags EffectFlags { get; init; }

    public bool HasAny =>
        StyleOverrideMaskBits != 0UL ||
        LayoutPatch.Mask != ResolvedNodeLayoutPatchMask.None ||
        FxPatch.Mask != ResolvedNodeFxPatchMask.None ||
        EffectFlags != ResolvedNodeEffectFlags.None;

    public bool Equals(ResolvedStylePatch? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        return StyleOverrideMaskBits == other.StyleOverrideMaskBits &&
               string.Equals(Direction, other.Direction, StringComparison.Ordinal) &&
               string.Equals(JustifyContent, other.JustifyContent, StringComparison.Ordinal) &&
               string.Equals(AlignItems, other.AlignItems, StringComparison.Ordinal) &&
               string.Equals(FlexWrap, other.FlexWrap, StringComparison.Ordinal) &&
               string.Equals(Position, other.Position, StringComparison.Ordinal) &&
               string.Equals(Overflow, other.Overflow, StringComparison.Ordinal) &&
               string.Equals(OverflowY, other.OverflowY, StringComparison.Ordinal) &&
               FontWeight == other.FontWeight &&
               Width.Equals(other.Width) && Height.Equals(other.Height) &&
               MinWidth.Equals(other.MinWidth) && MinHeight.Equals(other.MinHeight) &&
               MaxWidth.Equals(other.MaxWidth) && MaxHeight.Equals(other.MaxHeight) &&
               FlexBasis.Equals(other.FlexBasis) &&
               StyleFloatBits.Bits(PaddingTop) == StyleFloatBits.Bits(other.PaddingTop) &&
               StyleFloatBits.Bits(PaddingRight) == StyleFloatBits.Bits(other.PaddingRight) &&
               StyleFloatBits.Bits(PaddingBottom) == StyleFloatBits.Bits(other.PaddingBottom) &&
               StyleFloatBits.Bits(PaddingLeft) == StyleFloatBits.Bits(other.PaddingLeft) &&
               StyleFloatBits.Bits(MarginTop) == StyleFloatBits.Bits(other.MarginTop) &&
               StyleFloatBits.Bits(MarginRight) == StyleFloatBits.Bits(other.MarginRight) &&
               StyleFloatBits.Bits(MarginBottom) == StyleFloatBits.Bits(other.MarginBottom) &&
               StyleFloatBits.Bits(MarginLeft) == StyleFloatBits.Bits(other.MarginLeft) &&
               StyleFloatBits.Bits(InsetTop) == StyleFloatBits.Bits(other.InsetTop) &&
               StyleFloatBits.Bits(InsetRight) == StyleFloatBits.Bits(other.InsetRight) &&
               StyleFloatBits.Bits(InsetBottom) == StyleFloatBits.Bits(other.InsetBottom) &&
               StyleFloatBits.Bits(InsetLeft) == StyleFloatBits.Bits(other.InsetLeft) &&
               StyleFloatBits.Bits(FlexGrow) == StyleFloatBits.Bits(other.FlexGrow) &&
               StyleFloatBits.Bits(FlexShrink) == StyleFloatBits.Bits(other.FlexShrink) &&
               StyleFloatBits.Bits(GapRow) == StyleFloatBits.Bits(other.GapRow) &&
               StyleFloatBits.Bits(GapColumn) == StyleFloatBits.Bits(other.GapColumn) &&
               StyleFloatBits.Bits(RadiusTopLeft) == StyleFloatBits.Bits(other.RadiusTopLeft) &&
               StyleFloatBits.Bits(RadiusTopRight) == StyleFloatBits.Bits(other.RadiusTopRight) &&
               StyleFloatBits.Bits(RadiusBottomRight) == StyleFloatBits.Bits(other.RadiusBottomRight) &&
               StyleFloatBits.Bits(RadiusBottomLeft) == StyleFloatBits.Bits(other.RadiusBottomLeft) &&
               StyleFloatBits.Bits(BorderWidth) == StyleFloatBits.Bits(other.BorderWidth) &&
               StyleFloatBits.Bits(FontSize) == StyleFloatBits.Bits(other.FontSize) &&
               StyleFloatBits.Bits(LineHeight) == StyleFloatBits.Bits(other.LineHeight) &&
               Background.Equals(other.Background) &&
               BorderColor.Equals(other.BorderColor) &&
               TextColor.Equals(other.TextColor) &&
               StyleFloatBits.Bits(ShadowOffsetX) == StyleFloatBits.Bits(other.ShadowOffsetX) &&
               StyleFloatBits.Bits(ShadowOffsetY) == StyleFloatBits.Bits(other.ShadowOffsetY) &&
               StyleFloatBits.Bits(ShadowBlur) == StyleFloatBits.Bits(other.ShadowBlur) &&
               StyleFloatBits.Bits(ShadowSpread) == StyleFloatBits.Bits(other.ShadowSpread) &&
               ShadowColor.Equals(other.ShadowColor) &&
               StyleFloatBits.Bits(Opacity) == StyleFloatBits.Bits(other.Opacity) &&
               StyleFloatBits.Bits(TranslateX) == StyleFloatBits.Bits(other.TranslateX) &&
               StyleFloatBits.Bits(TranslateY) == StyleFloatBits.Bits(other.TranslateY) &&
               StyleFloatBits.Bits(ScaleX) == StyleFloatBits.Bits(other.ScaleX) &&
               StyleFloatBits.Bits(ScaleY) == StyleFloatBits.Bits(other.ScaleY) &&
               StyleFloatBits.Bits(RotationRadians) == StyleFloatBits.Bits(other.RotationRadians) &&
               StyleFloatBits.Bits(OriginX) == StyleFloatBits.Bits(other.OriginX) &&
               StyleFloatBits.Bits(OriginY) == StyleFloatBits.Bits(other.OriginY) &&
               string.Equals(ImageFit, other.ImageFit, StringComparison.Ordinal) &&
               string.Equals(AspectRatio, other.AspectRatio, StringComparison.Ordinal) &&
               TextNoWrap == other.TextNoWrap && TextEllipsis == other.TextEllipsis && DisplayNone == other.DisplayNone &&
               StyleFloatBits.Bits(RingSpreadPx) == StyleFloatBits.Bits(other.RingSpreadPx) &&
               RingColor.Equals(other.RingColor) &&
               StyleFloatBits.Bits(BackdropBlurPx) == StyleFloatBits.Bits(other.BackdropBlurPx) &&
               StyleFloatBits.Bits(BackdropSaturation) == StyleFloatBits.Bits(other.BackdropSaturation) &&
               StyleFloatBits.Bits(ForegroundBlurPx) == StyleFloatBits.Bits(other.ForegroundBlurPx) &&
               LayoutPatch.Equals(other.LayoutPatch) &&
               FxPatch.Equals(other.FxPatch) &&
               EffectFlags == other.EffectFlags;
    }

    public override bool Equals(object? obj) => obj is ResolvedStylePatch other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StyleOverrideMaskBits.GetHashCode();
            h = (h * 397) ^ StyleFloatBits.Hash(PaddingTop);
            h = (h * 397) ^ StyleFloatBits.Hash(PaddingLeft);
            h = (h * 397) ^ StyleFloatBits.Hash(BorderWidth);
            h = (h * 397) ^ Background.GetHashCode();
            h = (h * 397) ^ TextColor.GetHashCode();
            h = (h * 397) ^ LayoutPatch.GetHashCode();
            h = (h * 397) ^ FxPatch.GetHashCode();
            h = (h * 397) ^ StyleFloatBits.Hash(RingSpreadPx);
            h = (h * 397) ^ RingColor.GetHashCode();
            h = (h * 397) ^ StyleFloatBits.Hash(BackdropBlurPx);
            h = (h * 397) ^ StyleFloatBits.Hash(ForegroundBlurPx);
            h = (h * 397) ^ (int)EffectFlags;
            return h;
        }
    }
}

internal readonly record struct ResolvedStyleBucket(
    StyleConditionBucketKind Condition,
    StyleBreakpointBucketKind Breakpoint,
    ResolvedStylePatch Patch,
    ResolvedStylePatch? RtlPeer = null);

internal readonly record struct ResolvedStyleRule(
    ParsedStyleRuleKind Kind,
    string TargetName,
    string? LibraryAlias,
    string LocalTargetName,
    string? PartName,
    string? ScopeName,
    string? VariantName,
    ulong IdentityHash,
    ulong PartHash,
    ulong ScopeHash,
    ulong VariantHash,
    EquatableArray<ResolvedStyleBucket> Buckets,
    SourceSpan Span)
{
    public bool TryGetBucket(StyleConditionBucketKind condition, StyleBreakpointBucketKind breakpoint, out ResolvedStyleBucket bucket)
    {
        for (int i = 0; i < Buckets.Length; i++)
        {
            if (Buckets[i].Condition == condition && Buckets[i].Breakpoint == breakpoint)
            {
                bucket = Buckets[i];
                return true;
            }
        }

        bucket = default;
        return false;
    }
}

internal readonly record struct ResolvedStyleSystem(
    string Name,
    string NormalizedName,
    ulong SystemIdHash,
    string FilePath,
    EquatableArray<CustomThemeTokenEntry> ResolvedTokens,
    EquatableArray<ResolvedStyleRule> Classes,
    EquatableArray<ResolvedStyleRule> Rules,
    EquatableArray<string> DeclaredScopes = default)
{
    public bool TryGetToken(ThemeTokenKind kind, string tokenName, out CustomThemeTokenEntry entry)
    {
        for (int i = 0; i < ResolvedTokens.Length; i++)
        {
            if (ResolvedTokens[i].Kind == kind &&
                string.Equals(ResolvedTokens[i].TokenName, tokenName, StringComparison.Ordinal))
            {
                entry = ResolvedTokens[i];
                return true;
            }
        }

        entry = default;
        return false;
    }

    public bool TryGetClass(string className, out ResolvedStyleRule rule)
    {
        for (int i = 0; i < Classes.Length; i++)
        {
            if (string.Equals(Classes[i].TargetName, className, StringComparison.Ordinal))
            {
                rule = Classes[i];
                return true;
            }
        }

        rule = default;
        return false;
    }

    public bool TryGetRule(string targetName, string? part, string? scope, string? variant, out ResolvedStyleRule rule)
    {
        string canonicalQuery = targetName.IndexOf('/') >= 0 ? targetName : "ravia/" + targetName;
        for (int i = 0; i < Rules.Length; i++)
        {
            ResolvedStyleRule r = Rules[i];
            string canonicalRule = r.LibraryAlias is null ? "ravia/" + r.LocalTargetName : r.TargetName;
            if (string.Equals(canonicalRule, canonicalQuery, StringComparison.Ordinal) &&
                string.Equals(r.PartName, part, StringComparison.Ordinal) &&
                string.Equals(r.ScopeName, scope, StringComparison.Ordinal) &&
                string.Equals(r.VariantName, variant, StringComparison.Ordinal))
            {
                rule = r;
                return true;
            }
        }

        rule = default;
        return false;
    }
}

internal readonly record struct ResolvedStylesheetCatalog(
    EquatableArray<ResolvedStyleSystem> Systems,
    bool HasImplicitDefault,
    EquatableArray<StylesheetDiagnostic> Diagnostics,
    EquatableArray<string> PublicClassNames = default,
    EquatableArray<CustomThemeTokenEntry> RootNonColorTokens = default,
    EquatableArray<string> PublicVariantNames = default,
    EquatableArray<string> PublicScopeNames = default)
{
    public static readonly ResolvedStylesheetCatalog Empty = new(
        EquatableArray<ResolvedStyleSystem>.Empty,
        HasImplicitDefault: false,
        EquatableArray<StylesheetDiagnostic>.Empty,
        EquatableArray<string>.Empty,
        EquatableArray<CustomThemeTokenEntry>.Empty,
        EquatableArray<string>.Empty,
        EquatableArray<string>.Empty);

    public bool IsPublicClass(string className)
    {
        for (int i = 0; i < PublicClassNames.Length; i++)
        {
            if (string.Equals(PublicClassNames[i], className, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public bool TryGetSystem(string name, out ResolvedStyleSystem system)
    {
        string normalized = NormalizeSystemName(name);
        for (int i = 0; i < Systems.Length; i++)
        {
            if (string.Equals(Systems[i].NormalizedName, normalized, StringComparison.Ordinal))
            {
                system = Systems[i];
                return true;
            }
        }

        system = default;
        return false;
    }

    public static string NormalizeSystemName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        char[] chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (c >= 'A' && c <= 'Z')
            {
                chars[i] = (char)(c + ('a' - 'A'));
            }
        }

        return new string(chars);
    }
}

internal static class StyleFloatBits
{
    public static float Canonicalize(float value) => value == 0f ? 0f : value;

    public static long Bits(float value) =>
        float.IsNaN(value)
            ? 0x7FF8000000000000L
            : BitConverter.DoubleToInt64Bits(value == 0f ? 0f : value);

    public static int Hash(float value) => Bits(value).GetHashCode();
}
