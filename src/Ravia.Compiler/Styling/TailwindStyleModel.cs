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
    public readonly ushort? CustomSlotIndex;
    public readonly byte? AlphaScale;
    public readonly uint LiteralRgba8;

    private TailwindColor(
        bool isLiteral,
        string? themeEnumMember,
        ushort? customSlotIndex,
        byte? alphaScale,
        uint literalRgba8)
    {
        IsLiteral = isLiteral;
        ThemeEnumMember = themeEnumMember;
        CustomSlotIndex = customSlotIndex;
        AlphaScale = alphaScale == 255 ? null : alphaScale;
        LiteralRgba8 = literalRgba8;
    }

    public static TailwindColor FromTheme(string enumMember, byte? alphaScale = null) =>
        new(false, enumMember, null, alphaScale, 0u);

    public static TailwindColor FromCustomSlot(ushort slotIndex, byte? alphaScale = null) =>
        new(false, null, slotIndex, alphaScale, 0u);

    public static TailwindColor FromHexRgba(uint rgba8) =>
        new(true, null, null, null, rgba8);

    public bool IsVisible =>
        IsLiteral
            ? (LiteralRgba8 & 0xFFu) != 0
            : (CustomSlotIndex.HasValue
                ? (!AlphaScale.HasValue || AlphaScale.Value != 0)
                : (!string.Equals(ThemeEnumMember, "Transparent", StringComparison.Ordinal) &&
                   (!AlphaScale.HasValue || AlphaScale.Value != 0)));

    public bool Equals(TailwindColor other) =>
        IsLiteral == other.IsLiteral &&
        string.Equals(ThemeEnumMember, other.ThemeEnumMember, StringComparison.Ordinal) &&
        CustomSlotIndex == other.CustomSlotIndex &&
        AlphaScale == other.AlphaScale &&
        LiteralRgba8 == other.LiteralRgba8;

    public override bool Equals(object? obj) => obj is TailwindColor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = IsLiteral ? 1 : 0;
            h = (h * 397) ^ (ThemeEnumMember is null ? 0 : StringComparer.Ordinal.GetHashCode(ThemeEnumMember));
            h = (h * 397) ^ (CustomSlotIndex.HasValue ? CustomSlotIndex.Value + 1 : 0);
            h = (h * 397) ^ (AlphaScale.HasValue ? AlphaScale.Value + 1 : 0);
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

internal sealed partial class StyleDelta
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
    public bool HasShadowPreset;
    public bool ShadowCleared;

    // Dedicated non-clobbering ring-* slot (M6c.1a, emitted via NodeEffectExt.RingShadow).
    public float? RingSpread;
    public TailwindColor? RingColor;
    public bool RingColorExplicit;
    public bool HasRingPreset;
    public bool RingCleared;

    // M6c.1a GPU blur & BackdropFilter properties (allowed in base, responsive, interactive, and conditionals).
    public float? ForegroundBlurPx;
    public float? BackdropBlurPx;
    public float? BackdropSaturation;
    public bool BackdropCleared;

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
    public bool? DisplayNone;

    // CSS Grid layout & item span properties (M4b.1).
    public bool? DisplayGrid;
    public byte? GridColumns;
    public ushort? GridAutoFitMinPx;
    public byte? GridColSpan;
    public byte? GridRowSpan;
    public bool ClearGridItemSpan;

    // Single-pass SDF tap ripple mode (Auto / Accent / None; base or conditional ternary only).
    public string? RippleMode;

    // Post-layout GPU VisualEffect fields (allowed in base, variants, ternaries, and StyleOverride).
    public float? Opacity;
    public float? TranslateX;
    public float? TranslateY;
    public float? ScaleX;
    public float? ScaleY;
    public float? RotationRadians;
    public float? OriginX;
    public float? OriginY;

    // Element-local M5a.2 visual extensions (custom float aspect ratio + analytical GPU gradients).
    public float? CustomAspectRatio;
    public bool CustomAspectRatioCleared;
    public byte? GradientKind; // 0 = cleared (bg-none), 1 = Linear, 2 = Radial
    public float? GradientAngleDeg;
    public TailwindColor? GradientFrom;
    public TailwindColor? GradientVia;
    public TailwindColor? GradientTo;
    public float? GradientFromPos;
    public float? GradientViaPos;
    public float? GradientToPos;
    public bool GradientCleared;
    public string? CursorStyle;

    // Motion directives (allowed in base and conditional ternaries only; rejected under variants with RAV012 and custom components with RAV029).
    public ushort? TransitionPropertyMask;
    public bool TransitionPropertyReset;
    public float? TransitionDurationSeconds;
    public string? TransitionEasing;
    public bool? TransitionUseSpring;
    public bool TransitionHasExplicitTiming;
    public string? PresetAnimation;

    // Extended per-node typography metadata (M5a.1 NodeExt side-table).
    public string? FontFamily;
    public bool? Italic;
    public bool? Underline;
    public bool? Strikethrough;
    public bool? TabularNums;
    public bool? IgnoreTextScale;
    public string? TextAlign;
    public string? TextOverflow;
    public float? LetterSpacingPx;

    public bool HasAnyNodeExt =>
        FontFamily is not null ||
        Italic.HasValue ||
        Underline.HasValue ||
        Strikethrough.HasValue ||
        TabularNums.HasValue ||
        IgnoreTextScale.HasValue ||
        TextAlign is not null ||
        TextOverflow is not null ||
        LetterSpacingPx.HasValue;

    public bool HasAnyNonSpanLayoutTokens =>
        Direction is not null ||
        JustifyContent is not null ||
        AlignItems is not null ||
        FlexWrap is not null ||
        Position is not null ||
        Overflow is not null ||
        OverflowY is not null ||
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
        Background.HasValue ||
        BorderColor.HasValue ||
        ShadowOffsetX.HasValue ||
        ShadowOffsetY.HasValue ||
        ShadowBlur.HasValue ||
        ShadowSpread.HasValue ||
        ShadowColor.HasValue ||
        ImageFit is not null ||
        AspectRatio is not null ||
        DisplayNone.HasValue ||
        HasAnyGridLayout ||
        HasAnyGridSpan ||
        RippleMode is not null ||
        HasAnyVisualEffect ||
        HasAnyNodeVisuals ||
        HasAnyNodeEffects ||
        HasAnyNodeFx ||
        HasAnyMotionDirective ||
        TextAlign is not null ||
        TextOverflow is not null ||
        TextNoWrap.HasValue ||
        TextEllipsis.HasValue ||
        IgnoreTextScale.HasValue ||
        HasAnyPerSideBorder ||
        TextDirection is not null;

    public bool HasAnyVisualEffect =>
        Opacity.HasValue ||
        TranslateX.HasValue ||
        TranslateY.HasValue ||
        ScaleX.HasValue ||
        ScaleY.HasValue ||
        RotationRadians.HasValue ||
        OriginX.HasValue ||
        OriginY.HasValue;

    public bool HasAnyGradient =>
        GradientKind.HasValue ||
        GradientFrom.HasValue ||
        GradientVia.HasValue ||
        GradientTo.HasValue ||
        GradientFromPos.HasValue ||
        GradientViaPos.HasValue ||
        GradientToPos.HasValue ||
        GradientCleared;

    public bool HasAnyRing =>
        RingSpread.HasValue ||
        RingColor.HasValue ||
        RingCleared;

    public bool HasAnyBlurEffects =>
        ForegroundBlurPx.HasValue ||
        BackdropBlurPx.HasValue ||
        BackdropSaturation.HasValue ||
        BackdropCleared;

    public bool HasAnyNodeEffects =>
        HasAnyRing || HasAnyBlurEffects || ShadowCleared;

    public bool HasAnyNodeVisuals =>
        CustomAspectRatio.HasValue ||
        CustomAspectRatioCleared ||
        HasAnyGradient ||
        CursorStyle is not null;

    public bool HasAnyMotionDirective =>
        TransitionPropertyMask.HasValue ||
        TransitionDurationSeconds.HasValue ||
        TransitionEasing is not null ||
        TransitionUseSpring.HasValue ||
        PresetAnimation is not null;

    public bool HasAnyGridLayout =>
        DisplayGrid.HasValue || GridColumns.HasValue || GridAutoFitMinPx.HasValue;

    public bool HasAnyGridSpan =>
        GridColSpan.HasValue || GridRowSpan.HasValue || ClearGridItemSpan;

    public bool HasAnyFlagsChanges =>
        ImageFit is not null ||
        AspectRatio is not null ||
        TextNoWrap.HasValue ||
        TextEllipsis.HasValue ||
        DisplayNone.HasValue ||
        HasAnyGridLayout ||
        HasAnyGridSpan;

    public bool HasAnyStyleChanges =>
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

    public bool HasAnyChanges => HasAnyStyleChanges || HasAnyVisualEffect || HasAnyNodeExt || HasAnyNodeVisuals || HasAnyNodeEffects || HasAnyNodeLayout || HasAnyNodeFx;
}

internal enum TailwindBreakpoint : byte
{
    None = 0,
    Sm = 1,
    Md = 2,
    Lg = 3,
    Xl = 4,
}

internal sealed class ResponsiveBucket
{
    public StyleDelta Base { get; } = new();
    public StyleDelta Hover { get; } = new();
    public StyleDelta Focus { get; } = new();
    public StyleDelta Active { get; } = new();

    public bool HasBase => Base.HasAnyChanges;
    public bool HasHover => Hover.HasAnyChanges;
    public bool HasFocus => Focus.HasAnyChanges;
    public bool HasActive => Active.HasAnyChanges;
    public bool HasAnyInteractive => HasHover || HasFocus || HasActive;
    public bool HasAnyChanges => HasBase || HasAnyInteractive;

    public IEnumerable<StyleDelta> AllDeltas()
    {
        yield return Base;
        yield return Hover;
        yield return Focus;
        yield return Active;
    }
}

internal sealed partial class CompiledStyleSpec
{
    public StyleDelta Base { get; } = new();
    public StyleDelta Hover { get; } = new();
    public StyleDelta Focus { get; } = new();
    public StyleDelta Active { get; } = new();

    private ResponsiveBucket? _sm;
    private ResponsiveBucket? _md;
    private ResponsiveBucket? _lg;
    private ResponsiveBucket? _xl;

    public ResponsiveBucket? Sm => _sm;
    public ResponsiveBucket? Md => _md;
    public ResponsiveBucket? Lg => _lg;
    public ResponsiveBucket? Xl => _xl;

    public ResponsiveBucket GetOrCreateBreakpoint(TailwindBreakpoint bp) => bp switch
    {
        TailwindBreakpoint.Sm => _sm ??= new ResponsiveBucket(),
        TailwindBreakpoint.Md => _md ??= new ResponsiveBucket(),
        TailwindBreakpoint.Lg => _lg ??= new ResponsiveBucket(),
        TailwindBreakpoint.Xl => _xl ??= new ResponsiveBucket(),
        _ => throw new ArgumentOutOfRangeException(nameof(bp)),
    };

    public ResponsiveBucket? GetBreakpoint(TailwindBreakpoint bp) => bp switch
    {
        TailwindBreakpoint.Sm => _sm,
        TailwindBreakpoint.Md => _md,
        TailwindBreakpoint.Lg => _lg,
        TailwindBreakpoint.Xl => _xl,
        _ => null,
    };

    public bool HasHover => Hover.HasAnyChanges;
    public bool HasFocus => Focus.HasAnyChanges;
    public bool HasActive => Active.HasAnyChanges;
    public bool HasAnyResponsive =>
        (_sm?.HasAnyChanges ?? false) ||
        (_md?.HasAnyChanges ?? false) ||
        (_lg?.HasAnyChanges ?? false) ||
        (_xl?.HasAnyChanges ?? false);

    public bool HasAnyInteractiveVariant =>
        HasHover || HasFocus || HasActive ||
        (_sm?.HasAnyInteractive ?? false) ||
        (_md?.HasAnyInteractive ?? false) ||
        (_lg?.HasAnyInteractive ?? false) ||
        (_xl?.HasAnyInteractive ?? false);

    public bool HasAnyHoverOrActive =>
        HasHover || HasActive ||
        (_sm is { HasHover: true } or { HasActive: true }) ||
        (_md is { HasHover: true } or { HasActive: true }) ||
        (_lg is { HasHover: true } or { HasActive: true }) ||
        (_xl is { HasHover: true } or { HasActive: true });

    public bool HasAnyFocus =>
        HasFocus ||
        (_sm?.HasFocus ?? false) ||
        (_md?.HasFocus ?? false) ||
        (_lg?.HasFocus ?? false) ||
        (_xl?.HasFocus ?? false);

    public bool HasAnyVariant => HasAnyInteractiveVariant || HasAnyResponsive;

    public IEnumerable<StyleDelta> AllDeltas()
    {
        yield return Base;
        yield return Hover;
        yield return Focus;
        yield return Active;
        if (_sm is not null) foreach (StyleDelta d in _sm.AllDeltas()) yield return d;
        if (_md is not null) foreach (StyleDelta d in _md.AllDeltas()) yield return d;
        if (_lg is not null) foreach (StyleDelta d in _lg.AllDeltas()) yield return d;
        if (_xl is not null) foreach (StyleDelta d in _xl.AllDeltas()) yield return d;
    }

    public IEnumerable<StyleDelta> NonBaseDeltas()
    {
        yield return Hover;
        yield return Focus;
        yield return Active;
        if (_sm is not null) foreach (StyleDelta d in _sm.AllDeltas()) yield return d;
        if (_md is not null) foreach (StyleDelta d in _md.AllDeltas()) yield return d;
        if (_lg is not null) foreach (StyleDelta d in _lg.AllDeltas()) yield return d;
        if (_xl is not null) foreach (StyleDelta d in _xl.AllDeltas()) yield return d;
    }
}

internal sealed class ClassSegment
{
    public bool IsConditional { get; }
    public string? ConditionExpression { get; }
    public Parsing.SourceSpan ConditionSpan { get; }
    public CompiledStyleSpec Primary { get; }
    public CompiledStyleSpec? FalseBranch { get; }

    public ClassSegment(CompiledStyleSpec staticSpec)
    {
        IsConditional = false;
        Primary = staticSpec;
    }

    public ClassSegment(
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
}

internal sealed partial class ParsedClassAttribute
{
    public IReadOnlyList<ClassSegment> Segments { get; }
    public bool IsConditional { get; }
    public bool HasConditionals { get; }
    public bool IsMultiSegment { get; }
    public string? ConditionExpression { get; }
    public Parsing.SourceSpan ConditionSpan { get; }
    public CompiledStyleSpec Primary { get; }
    public CompiledStyleSpec? FalseBranch { get; }

    public ParsedClassAttribute(CompiledStyleSpec primary)
    {
        Segments = new[] { new ClassSegment(primary) };
        IsConditional = false;
        HasConditionals = false;
        IsMultiSegment = false;
        Primary = primary;
    }

    public ParsedClassAttribute(
        string conditionExpression,
        CompiledStyleSpec trueBranch,
        CompiledStyleSpec falseBranch,
        Parsing.SourceSpan conditionSpan = default)
    {
        Segments = new[] { new ClassSegment(conditionExpression, trueBranch, falseBranch, conditionSpan) };
        IsConditional = true;
        HasConditionals = true;
        IsMultiSegment = false;
        ConditionExpression = conditionExpression;
        ConditionSpan = conditionSpan;
        Primary = trueBranch;
        FalseBranch = falseBranch;
    }

    public ParsedClassAttribute(List<ClassSegment> segments)
    {
        if (segments.Count == 0)
        {
            var empty = new CompiledStyleSpec();
            Segments = new[] { new ClassSegment(empty) };
            Primary = empty;
            return;
        }

        Segments = segments;
        bool anyCond = false;
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i].IsConditional)
            {
                anyCond = true;
                break;
            }
        }

        HasConditionals = anyCond;
        IsMultiSegment = segments.Count > 1;
        if (segments.Count == 1)
        {
            ClassSegment only = segments[0];
            IsConditional = only.IsConditional;
            ConditionExpression = only.ConditionExpression;
            ConditionSpan = only.ConditionSpan;
            Primary = only.Primary;
            FalseBranch = only.FalseBranch;
        }
        else
        {
            IsConditional = anyCond;
            Primary = segments[0].Primary;
            FalseBranch = segments[0].FalseBranch;
        }
    }

    public bool IsPureStatic => !HasConditionals && !IsMultiSegment && !Primary.HasAnyVariant && !HasAnyMotion;

    public bool HasAnyVisualEffect => AnyDelta(static d => d.HasAnyVisualEffect);
    public bool HasAnyNodeVisuals => AnyDelta(static d => d.HasAnyNodeVisuals);
    public bool HasAnyNodeEffects => AnyDelta(static d => d.HasAnyNodeEffects);
    public bool HasAnyLayoutTransition => AnyDelta(static d => (d.TransitionPropertyMask.GetValueOrDefault() & 0x20u) != 0);
    public bool NeedsNodeAttachment => HasAnyNodeVisuals || HasAnyNodeEffects || HasAnyLayoutTransition || HasAnyNodeLayout || HasAnyNodeFx || HasAnyPublicClass;
    public bool HasAnyMotionDirective => AnyDelta(static d => d.HasAnyMotionDirective);
    public bool HasAnyMotion => HasAnyVisualEffect || HasAnyMotionDirective;

    public bool HasAnyNodeExt
    {
        get
        {
            for (int i = 0; i < Segments.Count; i++)
            {
                ClassSegment seg = Segments[i];
                foreach (StyleDelta d in seg.Primary.AllDeltas())
                {
                    if (d.HasAnyNodeExt) return true;
                }

                if (seg.FalseBranch is not null)
                {
                    foreach (StyleDelta d in seg.FalseBranch.AllDeltas())
                    {
                        if (d.HasAnyNodeExt) return true;
                    }
                }
            }

            return false;
        }
    }

    public bool HasAnyNonSpanLayoutTokens
    {
        get
        {
            for (int i = 0; i < Segments.Count; i++)
            {
                ClassSegment seg = Segments[i];
                foreach (StyleDelta d in seg.Primary.AllDeltas())
                {
                    if (d.HasAnyNonSpanLayoutTokens) return true;
                }

                if (seg.FalseBranch is not null)
                {
                    foreach (StyleDelta d in seg.FalseBranch.AllDeltas())
                    {
                        if (d.HasAnyNonSpanLayoutTokens) return true;
                    }
                }
            }

            return false;
        }
    }

    public bool HasAnyResponsive
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasAnyResponsive) return true;
            }

            return false;
        }
    }

    public bool HasAnyInteractiveVariant
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasAnyInteractiveVariant) return true;
            }

            return false;
        }
    }

    public bool HasAnyHoverOrActive
    {
        get
        {
            if (HasAnyPublicClassHoverOrActive) return true;
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasAnyHoverOrActive) return true;
            }

            return false;
        }
    }

    public bool HasAnyFocus
    {
        get
        {
            if (HasAnyPublicClassFocus) return true;
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasAnyFocus) return true;
            }

            return false;
        }
    }

    public bool HasAnyDirectionOverride => AnyDelta(static d => d.Direction is not null);
    public bool HasAnyGridLayout => AnyDelta(static d => d.HasAnyGridLayout);
    public bool HasAnyGridEnabled => AnyDelta(static d => d.DisplayGrid == true || d.GridColumns.HasValue || d.GridAutoFitMinPx.HasValue);
    public bool HasAnyRipple => AnyDelta(static d => d.RippleMode is "Auto" or "Accent");
    public bool HasAnyRippleDirective => AnyDelta(static d => d.RippleMode is not null);
    public bool HasTextFontSize => AnyDelta(static d => d.FontSize.HasValue);
    public bool HasTextFontWeight => AnyDelta(static d => d.FontWeight.HasValue);
    public bool HasTextLineHeight => AnyDelta(static d => d.LineHeight.HasValue);
    public bool HasTextColor => AnyDelta(static d => d.TextColor.HasValue);
    public bool HasTextNoWrap => AnyDelta(static d => d.TextNoWrap.HasValue);
    public bool HasTextEllipsis => AnyDelta(static d => d.TextEllipsis.HasValue);

    public bool HasDynamicFontSize => (HasConditionals && HasTextFontSize) || AnyNonBaseDelta(static d => d.FontSize.HasValue);
    public bool HasDynamicFontWeight => (HasConditionals && HasTextFontWeight) || AnyNonBaseDelta(static d => d.FontWeight.HasValue);
    public bool HasDynamicLineHeight => (HasConditionals && HasTextLineHeight) || AnyNonBaseDelta(static d => d.LineHeight.HasValue);
    public bool HasDynamicTextColor => (HasConditionals && HasTextColor) || AnyNonBaseDelta(static d => d.TextColor.HasValue);
    public bool HasDynamicTextNoWrap => (HasConditionals && HasTextNoWrap) || AnyNonBaseDelta(static d => d.TextNoWrap.HasValue);
    public bool HasDynamicTextEllipsis => (HasConditionals && HasTextEllipsis) || AnyNonBaseDelta(static d => d.TextEllipsis.HasValue);

    public IEnumerable<CompiledStyleSpec> AllSpecs()
    {
        for (int i = 0; i < Segments.Count; i++)
        {
            yield return Segments[i].Primary;
            if (Segments[i].FalseBranch is { } fb)
            {
                yield return fb;
            }
        }
    }

    private bool AnyDelta(Func<StyleDelta, bool> pred)
    {
        foreach (CompiledStyleSpec spec in AllSpecs())
        {
            foreach (StyleDelta d in spec.AllDeltas())
            {
                if (pred(d)) return true;
            }
        }

        return false;
    }

    private bool AnyNonBaseDelta(Func<StyleDelta, bool> pred)
    {
        foreach (CompiledStyleSpec spec in AllSpecs())
        {
            foreach (StyleDelta d in spec.NonBaseDeltas())
            {
                if (pred(d)) return true;
            }
        }

        return false;
    }
}
