namespace Ravia;

/// <summary>
/// 50-bit field mask identifying which properties, edges, corners, or shadow channels
/// are explicitly specified on a <see cref="StyleOverride"/> (0 B GC, 100% lossless resets).
/// </summary>
[Flags]
public enum StyleOverrideMask : ulong
{
    /// <summary>No style fields overridden.</summary>
    None = 0UL,

    /// <summary>Overrides <see cref="Style.Direction"/>.</summary>
    Direction = 1UL << 0,

    /// <summary>Overrides <see cref="Style.JustifyContent"/>.</summary>
    JustifyContent = 1UL << 1,

    /// <summary>Overrides <see cref="Style.AlignItems"/>.</summary>
    AlignItems = 1UL << 2,

    /// <summary>Overrides <see cref="Style.FlexWrap"/>.</summary>
    FlexWrap = 1UL << 3,

    /// <summary>Overrides <see cref="Style.Position"/>.</summary>
    Position = 1UL << 4,

    /// <summary>Overrides <see cref="Style.Overflow"/>.</summary>
    Overflow = 1UL << 5,

    /// <summary>Overrides <see cref="Style.OverflowY"/>.</summary>
    OverflowY = 1UL << 6,

    /// <summary>Overrides <see cref="Style.FontWeight"/>.</summary>
    FontWeight = 1UL << 7,

    /// <summary>Overrides <see cref="Style.Width"/>.</summary>
    Width = 1UL << 8,

    /// <summary>Overrides <see cref="Style.Height"/>.</summary>
    Height = 1UL << 9,

    /// <summary>Overrides <see cref="Style.MinWidth"/>.</summary>
    MinWidth = 1UL << 10,

    /// <summary>Overrides <see cref="Style.MinHeight"/>.</summary>
    MinHeight = 1UL << 11,

    /// <summary>Overrides <see cref="Style.MaxWidth"/>.</summary>
    MaxWidth = 1UL << 12,

    /// <summary>Overrides <see cref="Style.MaxHeight"/>.</summary>
    MaxHeight = 1UL << 13,

    /// <summary>Overrides <see cref="Style.Padding"/> top edge.</summary>
    PaddingTop = 1UL << 14,

    /// <summary>Overrides <see cref="Style.Padding"/> right edge.</summary>
    PaddingRight = 1UL << 15,

    /// <summary>Overrides <see cref="Style.Padding"/> bottom edge.</summary>
    PaddingBottom = 1UL << 16,

    /// <summary>Overrides <see cref="Style.Padding"/> left edge.</summary>
    PaddingLeft = 1UL << 17,

    /// <summary>Overrides <see cref="Style.Margin"/> top edge.</summary>
    MarginTop = 1UL << 18,

    /// <summary>Overrides <see cref="Style.Margin"/> right edge.</summary>
    MarginRight = 1UL << 19,

    /// <summary>Overrides <see cref="Style.Margin"/> bottom edge.</summary>
    MarginBottom = 1UL << 20,

    /// <summary>Overrides <see cref="Style.Margin"/> left edge.</summary>
    MarginLeft = 1UL << 21,

    /// <summary>Overrides <see cref="Style.Inset"/> top edge.</summary>
    InsetTop = 1UL << 22,

    /// <summary>Overrides <see cref="Style.Inset"/> right edge.</summary>
    InsetRight = 1UL << 23,

    /// <summary>Overrides <see cref="Style.Inset"/> bottom edge.</summary>
    InsetBottom = 1UL << 24,

    /// <summary>Overrides <see cref="Style.Inset"/> left edge.</summary>
    InsetLeft = 1UL << 25,

    /// <summary>Overrides <see cref="Style.FlexGrow"/>.</summary>
    FlexGrow = 1UL << 26,

    /// <summary>Overrides <see cref="Style.FlexShrink"/>.</summary>
    FlexShrink = 1UL << 27,

    /// <summary>Overrides <see cref="Style.FlexBasis"/>.</summary>
    FlexBasis = 1UL << 28,

    /// <summary>Overrides <see cref="Style.GapRow"/>.</summary>
    GapRow = 1UL << 29,

    /// <summary>Overrides <see cref="Style.GapColumn"/>.</summary>
    GapColumn = 1UL << 30,

    /// <summary>Overrides <see cref="Style.BorderRadius"/> top-left corner.</summary>
    RadiusTopLeft = 1UL << 31,

    /// <summary>Overrides <see cref="Style.BorderRadius"/> top-right corner.</summary>
    RadiusTopRight = 1UL << 32,

    /// <summary>Overrides <see cref="Style.BorderRadius"/> bottom-right corner.</summary>
    RadiusBottomRight = 1UL << 33,

    /// <summary>Overrides <see cref="Style.BorderRadius"/> bottom-left corner.</summary>
    RadiusBottomLeft = 1UL << 34,

    /// <summary>Overrides <see cref="Style.BorderWidth"/>.</summary>
    BorderWidth = 1UL << 35,

    /// <summary>Overrides <see cref="Style.FontSize"/>.</summary>
    FontSize = 1UL << 36,

    /// <summary>Overrides <see cref="Style.LineHeight"/>.</summary>
    LineHeight = 1UL << 37,

    /// <summary>Overrides <see cref="Style.Background"/>.</summary>
    Background = 1UL << 38,

    /// <summary>Overrides <see cref="Style.BorderColor"/>.</summary>
    BorderColor = 1UL << 39,

    /// <summary>Overrides <see cref="Style.TextColor"/>.</summary>
    TextColor = 1UL << 40,

    /// <summary>Overrides <see cref="Style.ShadowOffsetX"/>.</summary>
    ShadowOffsetX = 1UL << 41,

    /// <summary>Overrides <see cref="Style.ShadowOffsetY"/>.</summary>
    ShadowOffsetY = 1UL << 42,

    /// <summary>Overrides <see cref="Style.ShadowBlur"/>.</summary>
    ShadowBlur = 1UL << 43,

    /// <summary>Overrides <see cref="Style.ShadowSpread"/>.</summary>
    ShadowSpread = 1UL << 44,

    /// <summary>Overrides <see cref="Style.ShadowColor"/>.</summary>
    ShadowColor = 1UL << 45,

    /// <summary>Overrides <see cref="Style.ImageFit"/>.</summary>
    ImageFit = 1UL << 46,

    /// <summary>Overrides <see cref="Style.AspectRatio"/>.</summary>
    AspectRatio = 1UL << 47,

    /// <summary>Overrides <see cref="StyleFlags.TextNoWrap"/>.</summary>
    TextNoWrap = 1UL << 48,

    /// <summary>Overrides <see cref="StyleFlags.TextEllipsis"/>.</summary>
    TextEllipsis = 1UL << 49,

    /// <summary>Overrides <see cref="StyleFlags.DisplayNone"/>.</summary>
    DisplayNone = 1UL << 50,

    /// <summary>Overrides <see cref="VisualEffect.Opacity"/>.</summary>
    Opacity = 1UL << 51,

    /// <summary>Overrides <see cref="VisualEffect.TranslateX"/>.</summary>
    TranslateX = 1UL << 52,

    /// <summary>Overrides <see cref="VisualEffect.TranslateY"/>.</summary>
    TranslateY = 1UL << 53,

    /// <summary>Overrides <see cref="VisualEffect.ScaleX"/>.</summary>
    ScaleX = 1UL << 54,

    /// <summary>Overrides <see cref="VisualEffect.ScaleY"/>.</summary>
    ScaleY = 1UL << 55,

    /// <summary>Overrides <see cref="VisualEffect.OriginX"/> and <see cref="VisualEffect.OriginY"/>.</summary>
    TransformOrigin = 1UL << 56,

    /// <summary>Overrides CSS Grid container mode (<see cref="Style.IsGrid"/>, <see cref="Style.GridColumns"/>, <see cref="Style.GridAutoFitMinPx"/>).</summary>
    GridLayout = 1UL << 57,

    /// <summary>Overrides CSS Grid item column span (<see cref="Style.GridColSpan"/>).</summary>
    GridColSpan = 1UL << 58,

    /// <summary>Overrides CSS Grid item row span (<see cref="Style.GridRowSpan"/>).</summary>
    GridRowSpan = 1UL << 59,

    /// <summary>Overrides extended typography/node metadata (<see cref="Ravia.NodeExtPatch"/>).</summary>
    NodeExt = 1UL << 60,

    /// <summary>Overrides <see cref="VisualEffect.RotationRadians"/>.</summary>
    Rotation = 1UL << 61,

    /// <summary>Overrides element-local analytical GPU <see cref="Ravia.GradientSpec"/> (or clears it via <c>bg-none</c>).</summary>
    Gradient = 1UL << 62,

    /// <summary>Overrides backdrop filter, foreground blur, multi-shadow, or ring effects (<see cref="Ravia.NodeEffectPatch"/>).</summary>
    Effects = 1UL << 63,

    /// <summary>Both grid item span bits (<see cref="GridColSpan"/> and <see cref="GridRowSpan"/>).</summary>
    GridSpanAll = GridColSpan | GridRowSpan,

    /// <summary>All four padding edge bits.</summary>
    PaddingAll = PaddingTop | PaddingRight | PaddingBottom | PaddingLeft,

    /// <summary>All four margin edge bits.</summary>
    MarginAll = MarginTop | MarginRight | MarginBottom | MarginLeft,

    /// <summary>All four inset edge bits.</summary>
    InsetAll = InsetTop | InsetRight | InsetBottom | InsetLeft,

    /// <summary>All four corner radius bits.</summary>
    RadiusAll = RadiusTopLeft | RadiusTopRight | RadiusBottomRight | RadiusBottomLeft,

    /// <summary>Both horizontal and vertical translation bits.</summary>
    TranslateAll = TranslateX | TranslateY,

    /// <summary>Both horizontal and vertical scale bits.</summary>
    ScaleAll = ScaleX | ScaleY,

    /// <summary>All post-layout <see cref="VisualEffect"/> override bits (<c>51..56, 61</c>).</summary>
    VisualEffectAll = Opacity | TranslateX | TranslateY | ScaleX | ScaleY | TransformOrigin | Rotation,
}

/// <summary>
/// Blittable, zero-GC style patch compiled from <c>Class="..."</c> on custom <see cref="RaviaComponent"/>s.
/// Applies only explicitly masked fields, edges, and corners onto a component's base <see cref="Style"/>
/// so reset utilities (<c>p-0</c>, <c>rounded-none</c>, <c>shrink-0</c>, <c>bg-transparent</c>, <c>w-auto</c>)
/// and partial edge utilities (<c>px-2</c> preserving <c>py</c>) merge losslessly.
/// </summary>
public readonly partial struct StyleOverride : IEquatable<StyleOverride>
{
    /// <summary>Empty override modifying zero fields.</summary>
    public static readonly StyleOverride None;

    /// <summary>Underlying style values (only fields flagged in <see cref="Mask"/> are meaningful).</summary>
    public readonly Style Values;

    /// <summary>Bitmask of explicitly set style fields, edges, corners, flags, and post-layout visual effects.</summary>
    public readonly StyleOverrideMask Mask;

    /// <summary>Underlying post-layout visual effect values (only channels flagged in <see cref="StyleOverrideMask.VisualEffectAll"/> are meaningful).</summary>
    public readonly VisualEffect VisualEffect;

    /// <summary>Underlying extended per-node metadata patch (meaningful when <see cref="StyleOverrideMask.NodeExt"/> is set).</summary>
    public readonly NodeExtPatch NodeExt;

    /// <summary>Underlying analytical GPU gradient (meaningful when <see cref="StyleOverrideMask.Gradient"/> is set and <see cref="GradientCleared"/> is <c>false</c>).</summary>
    public readonly GradientSpec Gradient;

    /// <summary>When <c>true</c> alongside <see cref="StyleOverrideMask.Gradient"/>, clears any base gradient (<c>bg-none</c>).</summary>
    public readonly bool GradientCleared;

    /// <summary>When <c>true</c> alongside <see cref="StyleOverrideMask.ShadowColor"/>, treats <see cref="Style.ShadowColor"/> as an implicit preset fallback.</summary>
    internal readonly bool ShadowColorIsFallback;

    /// <summary>Underlying backdrop/blur/multi-shadow/ring patch (meaningful when <see cref="StyleOverrideMask.Effects"/> is set).</summary>
    public readonly NodeEffectPatch Effects;

    /// <summary>Underlying directionality, physical alignment, and per-side border patch (meaningful when <see cref="HasLayoutPatch"/> is true).</summary>
    public readonly NodeLayoutPatch LayoutPatch;

    /// <summary>Underlying Tier-1 M13 visual-FX patch (meaningful when <see cref="HasFxPatch"/> is true).</summary>
    public readonly NodeFxPatch FxPatch;

    /// <summary>Creates a <see cref="StyleOverride"/> pairing <paramref name="values"/> with <paramref name="mask"/>.</summary>
    public StyleOverride(in Style values, StyleOverrideMask mask)
    {
        Values = values;
        Mask = mask;
        VisualEffect = default;
        NodeExt = default;
        Gradient = default;
        GradientCleared = false;
        Effects = default;
        LayoutPatch = default;
        FxPatch = default;
    }

    /// <summary>Creates a <see cref="StyleOverride"/> pairing <paramref name="values"/>, <paramref name="mask"/>, and <paramref name="visualEffect"/>.</summary>
    public StyleOverride(in Style values, StyleOverrideMask mask, in VisualEffect visualEffect)
    {
        Values = values;
        Mask = mask;
        VisualEffect = visualEffect;
        NodeExt = default;
        Gradient = default;
        GradientCleared = false;
        Effects = default;
        LayoutPatch = default;
        FxPatch = default;
    }

    /// <summary>Creates a <see cref="StyleOverride"/> pairing <paramref name="values"/>, <paramref name="mask"/>, <paramref name="visualEffect"/>, and <paramref name="nodeExt"/>.</summary>
    public StyleOverride(in Style values, StyleOverrideMask mask, in VisualEffect visualEffect, in NodeExtPatch nodeExt)
    {
        Values = values;
        Mask = nodeExt.HasAny ? (mask | StyleOverrideMask.NodeExt) : (mask & ~StyleOverrideMask.NodeExt);
        VisualEffect = visualEffect;
        NodeExt = nodeExt;
        Gradient = default;
        GradientCleared = false;
        Effects = default;
        LayoutPatch = default;
        FxPatch = default;
    }

    /// <summary>Creates a <see cref="StyleOverride"/> pairing style, visual effect, node-ext, gradient, M6c effects, M7a layout patch, and optional M13 FX patch.</summary>
    public StyleOverride(
        in Style values,
        StyleOverrideMask mask,
        in VisualEffect visualEffect,
        in NodeExtPatch nodeExt,
        in GradientSpec gradient,
        bool gradientCleared = false,
        in NodeEffectPatch effects = default,
        in NodeLayoutPatch layoutPatch = default,
        in NodeFxPatch fxPatch = default)
    {
        Values = values;
        StyleOverrideMask effectiveMask = nodeExt.HasAny ? (mask | StyleOverrideMask.NodeExt) : (mask & ~StyleOverrideMask.NodeExt);
        if (gradientCleared || gradient.IsActive)
        {
            effectiveMask |= StyleOverrideMask.Gradient;
        }
        else
        {
            effectiveMask &= ~StyleOverrideMask.Gradient;
        }

        if (effects.HasAny)
        {
            effectiveMask |= StyleOverrideMask.Effects;
        }
        else
        {
            effectiveMask &= ~StyleOverrideMask.Effects;
        }

        Mask = effectiveMask;
        VisualEffect = visualEffect;
        NodeExt = nodeExt;
        Gradient = gradientCleared ? GradientSpec.None : gradient;
        GradientCleared = gradientCleared;
        Effects = effects;
        if ((effectiveMask & StyleOverrideMask.BorderWidth) != 0 &&
            (layoutPatch.Mask & NodeLayoutPatchMask.BorderSidesAll) != 0 &&
            (layoutPatch.Mask & NodeLayoutPatchMask.BorderSidesAll) != NodeLayoutPatchMask.BorderSidesAll)
        {
            NodeLayoutPatch seeded = NodeLayoutPatch.ForUniformSeededSides(NodeLayoutExt.EncodePx16(values.BorderWidth));
            NodeLayoutPatch cleaned = layoutPatch;
            cleaned.Mask &= ~NodeLayoutPatchMask.ClearPerSideBorders;
            LayoutPatch = NodeLayoutPatch.Merge(in seeded, in cleaned);
        }
        else
        {
            LayoutPatch = layoutPatch;
        }

        FxPatch = fxPatch;
    }

    /// <summary>True when at least one style field, edge bit, visual-effect channel, gradient, <see cref="NodeExtPatch"/>, effect, <see cref="NodeLayoutPatch"/>, or <see cref="NodeFxPatch"/> field is set.</summary>
    public bool HasAny => Mask != StyleOverrideMask.None || LayoutPatch.HasAny || FxPatch.HasAny;

    /// <summary>True when at least one post-layout <see cref="VisualEffect"/> channel (<c>bits 51..56, 61</c>) is set.</summary>
    public bool HasVisualEffect => (Mask & StyleOverrideMask.VisualEffectAll) != 0;

    /// <summary>True when at least one <see cref="NodeExtPatch"/> field (<c>bit 60</c>) is set.</summary>
    public bool HasNodeExt => (Mask & StyleOverrideMask.NodeExt) != 0 && NodeExt.HasAny;

    /// <summary>True when this override sets or explicitly clears (<c>bg-none</c>) an analytical GPU gradient (<c>bit 62</c>).</summary>
    public bool HasGradient => (Mask & StyleOverrideMask.Gradient) != 0;

    /// <summary>Returns <c>true</c> if all bits in <paramref name="flag"/> are set on this override.</summary>
    public bool Has(StyleOverrideMask flag) => (Mask & flag) == flag;

    /// <summary>Applies all masked fields, edges, corners, and flags onto <paramref name="target"/> in place (0 B GC).</summary>
    public void ApplyTo(ref Style target)
    {
        StyleOverrideMask m = Mask;
        if (m == StyleOverrideMask.None)
        {
            return;
        }

        // When switching back to Flex (`flex` clearing `DisplayGrid`), clear grid flags and restore
        // Flex defaults BEFORE applying `Direction`/`FlexWrap` so `md:flex md:flex-col` keeps Column.
        if ((m & StyleOverrideMask.GridLayout) != 0 && !Values.IsGrid && target.IsGrid)
        {
            target.ClearGridLayout();
        }

        if ((m & StyleOverrideMask.Direction) != 0)
        {
            target.Direction = Values.Direction;
        }

        if ((m & StyleOverrideMask.JustifyContent) != 0)
        {
            target.JustifyContent = Values.JustifyContent;
        }

        if ((m & StyleOverrideMask.AlignItems) != 0)
        {
            target.AlignItems = Values.AlignItems;
        }

        if ((m & StyleOverrideMask.FlexWrap) != 0)
        {
            target.FlexWrap = Values.FlexWrap;
        }

        // When switching TO Grid (`grid`, `grid-cols-*`, `grid-auto-fit-*`), apply AFTER Direction/FlexWrap.
        if ((m & StyleOverrideMask.GridLayout) != 0 && Values.IsGrid)
        {
            if (Values.IsGridAutoFit)
            {
                target.GridAutoFitMinPx = Values.GridAutoFitMinPx;
            }
            else
            {
                target.GridColumns = Values.GridColumns;
            }
        }

        if ((m & StyleOverrideMask.Position) != 0)
        {
            target.Position = Values.Position;
        }

        if ((m & StyleOverrideMask.Overflow) != 0)
        {
            target.Overflow = Values.Overflow;
        }

        if ((m & StyleOverrideMask.OverflowY) != 0)
        {
            target.OverflowY = Values.OverflowY;
        }

        if ((m & StyleOverrideMask.FontWeight) != 0)
        {
            target.FontWeight = Values.FontWeight;
        }

        if ((m & StyleOverrideMask.Width) != 0)
        {
            target.Width = Values.Width;
        }

        if ((m & StyleOverrideMask.Height) != 0)
        {
            target.Height = Values.Height;
        }

        if ((m & StyleOverrideMask.MinWidth) != 0)
        {
            target.MinWidth = Values.MinWidth;
        }

        if ((m & StyleOverrideMask.MinHeight) != 0)
        {
            target.MinHeight = Values.MinHeight;
        }

        if ((m & StyleOverrideMask.MaxWidth) != 0)
        {
            target.MaxWidth = Values.MaxWidth;
        }

        if ((m & StyleOverrideMask.MaxHeight) != 0)
        {
            target.MaxHeight = Values.MaxHeight;
        }

        if ((m & StyleOverrideMask.PaddingAll) != 0)
        {
            target.Padding = new Edges(
                (m & StyleOverrideMask.PaddingTop) != 0 ? Values.Padding.Top : target.Padding.Top,
                (m & StyleOverrideMask.PaddingRight) != 0 ? Values.Padding.Right : target.Padding.Right,
                (m & StyleOverrideMask.PaddingBottom) != 0 ? Values.Padding.Bottom : target.Padding.Bottom,
                (m & StyleOverrideMask.PaddingLeft) != 0 ? Values.Padding.Left : target.Padding.Left);
        }

        if ((m & StyleOverrideMask.MarginAll) != 0)
        {
            target.Margin = new Edges(
                (m & StyleOverrideMask.MarginTop) != 0 ? Values.Margin.Top : target.Margin.Top,
                (m & StyleOverrideMask.MarginRight) != 0 ? Values.Margin.Right : target.Margin.Right,
                (m & StyleOverrideMask.MarginBottom) != 0 ? Values.Margin.Bottom : target.Margin.Bottom,
                (m & StyleOverrideMask.MarginLeft) != 0 ? Values.Margin.Left : target.Margin.Left);
        }

        if ((m & StyleOverrideMask.InsetAll) != 0)
        {
            target.Inset = new Edges(
                (m & StyleOverrideMask.InsetTop) != 0 ? Values.Inset.Top : target.Inset.Top,
                (m & StyleOverrideMask.InsetRight) != 0 ? Values.Inset.Right : target.Inset.Right,
                (m & StyleOverrideMask.InsetBottom) != 0 ? Values.Inset.Bottom : target.Inset.Bottom,
                (m & StyleOverrideMask.InsetLeft) != 0 ? Values.Inset.Left : target.Inset.Left);
        }

        if ((m & StyleOverrideMask.FlexGrow) != 0)
        {
            target.FlexGrow = Values.FlexGrow;
        }

        if ((m & StyleOverrideMask.FlexShrink) != 0)
        {
            target.FlexShrink = Values.FlexShrink;
        }

        if ((m & StyleOverrideMask.FlexBasis) != 0 && (m & StyleOverrideMask.GridSpanAll) == 0)
        {
            target.Flags &= ~StyleFlags.GridItemSpan;
            target.FlexBasis = Values.FlexBasis;
        }

        if ((m & StyleOverrideMask.GridColSpan) != 0)
        {
            target.GridColSpan = Values.GridColSpan;
        }

        if ((m & StyleOverrideMask.GridRowSpan) != 0)
        {
            target.GridRowSpan = Values.GridRowSpan;
        }

        if ((m & StyleOverrideMask.GapRow) != 0)
        {
            target.GapRow = Values.GapRow;
        }

        if ((m & StyleOverrideMask.GapColumn) != 0)
        {
            target.GapColumn = Values.GapColumn;
        }

        if ((m & StyleOverrideMask.RadiusAll) != 0)
        {
            target.BorderRadius = new Corners(
                (m & StyleOverrideMask.RadiusTopLeft) != 0 ? Values.BorderRadius.TopLeft : target.BorderRadius.TopLeft,
                (m & StyleOverrideMask.RadiusTopRight) != 0 ? Values.BorderRadius.TopRight : target.BorderRadius.TopRight,
                (m & StyleOverrideMask.RadiusBottomRight) != 0 ? Values.BorderRadius.BottomRight : target.BorderRadius.BottomRight,
                (m & StyleOverrideMask.RadiusBottomLeft) != 0 ? Values.BorderRadius.BottomLeft : target.BorderRadius.BottomLeft);
        }

        if ((m & StyleOverrideMask.BorderWidth) != 0)
        {
            target.BorderWidth = Values.BorderWidth;
        }

        if ((m & StyleOverrideMask.FontSize) != 0)
        {
            target.FontSize = Values.FontSize;
        }

        if ((m & StyleOverrideMask.LineHeight) != 0)
        {
            target.LineHeight = Values.LineHeight;
        }

        if ((m & StyleOverrideMask.Background) != 0)
        {
            target.Background = Values.Background;
        }

        if ((m & StyleOverrideMask.BorderColor) != 0)
        {
            target.BorderColor = Values.BorderColor;
        }

        if ((m & StyleOverrideMask.TextColor) != 0)
        {
            target.TextColor = Values.TextColor;
        }

        if ((m & StyleOverrideMask.ShadowOffsetX) != 0)
        {
            target.ShadowOffsetX = Values.ShadowOffsetX;
        }

        if ((m & StyleOverrideMask.ShadowOffsetY) != 0)
        {
            target.ShadowOffsetY = Values.ShadowOffsetY;
        }

        if ((m & StyleOverrideMask.ShadowBlur) != 0)
        {
            target.ShadowBlur = Values.ShadowBlur;
        }

        if ((m & StyleOverrideMask.ShadowSpread) != 0)
        {
            target.ShadowSpread = Values.ShadowSpread;
        }

        if ((m & StyleOverrideMask.ShadowColor) != 0 && (!ShadowColorIsFallback || !target.ShadowColor.IsVisible))
        {
            target.ShadowColor = Values.ShadowColor;
        }

        if ((m & StyleOverrideMask.ImageFit) != 0)
        {
            target.ImageFit = Values.ImageFit;
        }

        if ((m & StyleOverrideMask.AspectRatio) != 0)
        {
            target.AspectRatio = Values.AspectRatio;
        }

        if ((m & StyleOverrideMask.TextNoWrap) != 0)
        {
            target.Flags = (Values.Flags & StyleFlags.TextNoWrap) != 0
                ? target.Flags | StyleFlags.TextNoWrap
                : target.Flags & ~StyleFlags.TextNoWrap;
        }

        if ((m & StyleOverrideMask.TextEllipsis) != 0)
        {
            target.Flags = (Values.Flags & StyleFlags.TextEllipsis) != 0
                ? target.Flags | StyleFlags.TextEllipsis
                : target.Flags & ~StyleFlags.TextEllipsis;
        }

        if ((m & StyleOverrideMask.DisplayNone) != 0)
        {
            target.Flags = (Values.Flags & StyleFlags.DisplayNone) != 0
                ? target.Flags | StyleFlags.DisplayNone
                : target.Flags & ~StyleFlags.DisplayNone;
        }
    }

    /// <summary>Returns a copy of <paramref name="baseStyle"/> with this override applied (0 B GC).</summary>
    public Style Apply(in Style baseStyle)
    {
        Style copy = baseStyle;
        ApplyTo(ref copy);
        return copy;
    }

    /// <summary>Applies all masked <see cref="VisualEffect"/> channels (<c>bits 51..56</c>) onto <paramref name="target"/> in place (0 B GC).</summary>
    public void ApplyVisualEffectTo(ref VisualEffect target)
    {
        StyleOverrideMask m = Mask & StyleOverrideMask.VisualEffectAll;
        if (m == StyleOverrideMask.None)
        {
            return;
        }

        if ((m & StyleOverrideMask.Opacity) != 0)
        {
            target.Opacity = VisualEffect.Opacity;
        }

        if ((m & StyleOverrideMask.TranslateX) != 0)
        {
            target.TranslateX = VisualEffect.TranslateX;
        }

        if ((m & StyleOverrideMask.TranslateY) != 0)
        {
            target.TranslateY = VisualEffect.TranslateY;
        }

        if ((m & StyleOverrideMask.ScaleX) != 0)
        {
            target.ScaleX = VisualEffect.ScaleX;
        }

        if ((m & StyleOverrideMask.ScaleY) != 0)
        {
            target.ScaleY = VisualEffect.ScaleY;
        }

        if ((m & StyleOverrideMask.TransformOrigin) != 0)
        {
            target.OriginX = VisualEffect.OriginX;
            target.OriginY = VisualEffect.OriginY;
        }

        if ((m & StyleOverrideMask.Rotation) != 0)
        {
            target.RotationRadians = VisualEffect.RotationRadians;
        }
    }

    /// <summary>Applies all masked <see cref="NodeExtPatch"/> fields onto <paramref name="target"/> in place (0 B GC).</summary>
    public void ApplyNodeExtTo(ref NodeExt target)
    {
        if (HasNodeExt)
        {
            NodeExt.ApplyTo(ref target);
        }
    }

    /// <summary>
    /// Losslessly composes two <see cref="StyleOverride"/> patches so <paramref name="topOverride"/> wins on
    /// overlapping fields while preserving non-overlapping masked fields from <paramref name="baseOverride"/> (0 B GC).
    /// </summary>
    public static StyleOverride Merge(in StyleOverride baseOverride, in StyleOverride topOverride)
    {
        if (!baseOverride.HasAny)
        {
            return topOverride;
        }

        if (!topOverride.HasAny)
        {
            return baseOverride;
        }

        Style merged = baseOverride.Values;
        topOverride.ApplyTo(ref merged);
        bool mergedShadowFallback = MergeOuterShadowFallback(in baseOverride, in topOverride, ref merged);

        StyleOverrideMask mergedMask = baseOverride.Mask | topOverride.Mask;
        if ((topOverride.Mask & StyleOverrideMask.FlexBasis) != 0 &&
            (topOverride.Mask & StyleOverrideMask.GridSpanAll) == 0)
        {
            mergedMask &= ~StyleOverrideMask.GridSpanAll;
        }
        else if ((topOverride.Mask & StyleOverrideMask.GridSpanAll) != 0)
        {
            mergedMask &= ~StyleOverrideMask.FlexBasis;
        }

        if ((topOverride.Mask & StyleOverrideMask.GridLayout) != 0 && topOverride.Values.IsGrid)
        {
            mergedMask &= ~(StyleOverrideMask.Direction | StyleOverrideMask.FlexWrap);
        }

        VisualEffect mergedEffect = VisualEffect.Identity;
        baseOverride.ApplyVisualEffectTo(ref mergedEffect);
        topOverride.ApplyVisualEffectTo(ref mergedEffect);
        NodeExtPatch mergedExt = NodeExtPatch.Merge(in baseOverride.NodeExt, in topOverride.NodeExt);
        GradientSpec mergedGradient = topOverride.HasGradient ? topOverride.Gradient : baseOverride.Gradient;
        bool mergedGradientCleared = topOverride.HasGradient ? topOverride.GradientCleared : baseOverride.GradientCleared;
        NodeEffectPatch mergedEffects = NodeEffectPatch.Merge(in baseOverride.Effects, in topOverride.Effects);
        NodeLayoutPatch baseLayout = baseOverride.LayoutPatch;
        NodeLayoutPatch topLayout = topOverride.LayoutPatch;
        if ((baseOverride.Mask & StyleOverrideMask.BorderWidth) != 0 &&
            (baseLayout.Mask & NodeLayoutPatchMask.BorderSidesAll) == 0 &&
            (topLayout.Mask & NodeLayoutPatchMask.BorderSidesAll) != 0 &&
            (topLayout.Mask & NodeLayoutPatchMask.ClearPerSideBorders) == 0)
        {
            NodeLayoutPatch seeded = NodeLayoutPatch.ForUniformSeededSides(NodeLayoutExt.EncodePx16(baseOverride.Values.BorderWidth));
            baseLayout.Mask &= ~NodeLayoutPatchMask.ClearPerSideBorders;
            baseLayout = NodeLayoutPatch.Merge(in baseLayout, in seeded);
        }

        if ((topOverride.Mask & StyleOverrideMask.BorderWidth) != 0 &&
            (topLayout.Mask & NodeLayoutPatchMask.BorderSidesAll) == 0)
        {
            NodeLayoutPatch clearBorders = NodeLayoutPatch.ForClearPerSideBorders();
            topLayout = NodeLayoutPatch.Merge(in topLayout, in clearBorders);
        }

        NodeLayoutPatch mergedLayout = NodeLayoutPatch.Merge(in baseLayout, in topLayout);
        NodeFxPatch topFx = topOverride.FxPatch;
        if ((topOverride.Effects.Mask & NodeEffectPatchMask.ClearBackdrop) != 0 &&
            (topFx.Mask & NodeFxPatchMask.BackdropGlass) == 0)
        {
            var clearGlass = new NodeFxPatch(NodeFxPatchMask.ClearBackdropGlass);
            topFx = NodeFxPatch.Merge(in topFx, in clearGlass);
        }

        NodeFxPatch mergedFx = NodeFxPatch.Merge(in baseOverride.FxPatch, in topFx);
        return new StyleOverride(in merged, mergedMask, in mergedEffect, in mergedExt, in mergedGradient, mergedGradientCleared, in mergedEffects, in mergedLayout, in mergedFx, mergedShadowFallback);
    }

    /// <inheritdoc />
    public bool Equals(StyleOverride other)
    {
        if (Mask != other.Mask || ShadowColorIsFallback != other.ShadowColorIsFallback || !LayoutPatch.Equals(other.LayoutPatch) || !FxPatch.Equals(other.FxPatch))
        {
            return false;
        }

        if (Mask == StyleOverrideMask.None)
        {
            return true;
        }

        StyleOverrideMask styleMask = Mask & ~(StyleOverrideMask.VisualEffectAll | StyleOverrideMask.NodeExt | StyleOverrideMask.Gradient | StyleOverrideMask.Effects);
        if (styleMask != StyleOverrideMask.None && !MaskedValuesEquals(in Values, in other.Values, styleMask))
        {
            return false;
        }

        if ((Mask & StyleOverrideMask.NodeExt) != 0 && !NodeExt.Equals(other.NodeExt))
        {
            return false;
        }

        if ((Mask & StyleOverrideMask.Gradient) != 0 &&
            (GradientCleared != other.GradientCleared || (!GradientCleared && !Gradient.Equals(other.Gradient))))
        {
            return false;
        }

        if ((Mask & StyleOverrideMask.Effects) != 0 && !Effects.Equals(other.Effects))
        {
            return false;
        }

        StyleOverrideMask fxMask = Mask & StyleOverrideMask.VisualEffectAll;
        if (fxMask == StyleOverrideMask.None)
        {
            return true;
        }

        if ((fxMask & StyleOverrideMask.Opacity) != 0 &&
            BitConverter.SingleToInt32Bits(VisualEffect.Opacity) != BitConverter.SingleToInt32Bits(other.VisualEffect.Opacity))
        {
            return false;
        }

        if ((fxMask & StyleOverrideMask.TranslateX) != 0 &&
            BitConverter.SingleToInt32Bits(VisualEffect.TranslateX) != BitConverter.SingleToInt32Bits(other.VisualEffect.TranslateX))
        {
            return false;
        }

        if ((fxMask & StyleOverrideMask.TranslateY) != 0 &&
            BitConverter.SingleToInt32Bits(VisualEffect.TranslateY) != BitConverter.SingleToInt32Bits(other.VisualEffect.TranslateY))
        {
            return false;
        }

        if ((fxMask & StyleOverrideMask.ScaleX) != 0 &&
            BitConverter.SingleToInt32Bits(VisualEffect.ScaleX) != BitConverter.SingleToInt32Bits(other.VisualEffect.ScaleX))
        {
            return false;
        }

        if ((fxMask & StyleOverrideMask.ScaleY) != 0 &&
            BitConverter.SingleToInt32Bits(VisualEffect.ScaleY) != BitConverter.SingleToInt32Bits(other.VisualEffect.ScaleY))
        {
            return false;
        }

        if ((fxMask & StyleOverrideMask.TransformOrigin) != 0 &&
            (BitConverter.SingleToInt32Bits(VisualEffect.OriginX) != BitConverter.SingleToInt32Bits(other.VisualEffect.OriginX) ||
             BitConverter.SingleToInt32Bits(VisualEffect.OriginY) != BitConverter.SingleToInt32Bits(other.VisualEffect.OriginY)))
        {
            return false;
        }

        if ((fxMask & StyleOverrideMask.Rotation) != 0 &&
            BitConverter.SingleToInt32Bits(VisualEffect.RotationRadians) != BitConverter.SingleToInt32Bits(other.VisualEffect.RotationRadians))
        {
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StyleOverride other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        if (Mask == StyleOverrideMask.None && !LayoutPatch.HasAny && !FxPatch.HasAny)
        {
            return 0;
        }

        HashCode hash = default;
        hash.Add(Mask);
        if (ShadowColorIsFallback) hash.Add(true);
        if (LayoutPatch.HasAny)
        {
            hash.Add(LayoutPatch);
        }

        if (FxPatch.HasAny)
        {
            hash.Add(FxPatch);
        }

        if (Mask == StyleOverrideMask.None)
        {
            return hash.ToHashCode();
        }
        StyleOverrideMask styleMask = Mask & ~(StyleOverrideMask.VisualEffectAll | StyleOverrideMask.NodeExt | StyleOverrideMask.Gradient | StyleOverrideMask.Effects);
        if (styleMask != StyleOverrideMask.None)
        {
            AddMaskedValuesHash(ref hash, in Values, styleMask);
        }

        if ((Mask & StyleOverrideMask.NodeExt) != 0)
        {
            hash.Add(NodeExt);
        }

        if ((Mask & StyleOverrideMask.Gradient) != 0)
        {
            hash.Add(GradientCleared);
            if (!GradientCleared)
            {
                hash.Add(Gradient);
            }
        }

        if ((Mask & StyleOverrideMask.Effects) != 0)
        {
            hash.Add(Effects);
        }

        StyleOverrideMask fxMask = Mask & StyleOverrideMask.VisualEffectAll;
        if ((fxMask & StyleOverrideMask.Opacity) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.Opacity));
        }

        if ((fxMask & StyleOverrideMask.TranslateX) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.TranslateX));
        }

        if ((fxMask & StyleOverrideMask.TranslateY) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.TranslateY));
        }

        if ((fxMask & StyleOverrideMask.ScaleX) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.ScaleX));
        }

        if ((fxMask & StyleOverrideMask.ScaleY) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.ScaleY));
        }

        if ((fxMask & StyleOverrideMask.TransformOrigin) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.OriginX));
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.OriginY));
        }

        if ((fxMask & StyleOverrideMask.Rotation) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(VisualEffect.RotationRadians));
        }

        return hash.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(StyleOverride left, StyleOverride right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(StyleOverride left, StyleOverride right) => !left.Equals(right);
}
