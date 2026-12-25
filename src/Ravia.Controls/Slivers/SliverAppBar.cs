namespace Ravia.Controls;

/// <summary>
/// Ready-to-use collapsing and stretching app bar designed for <see cref="CustomScrollView.Header"/>.
/// Smoothly interpolates title scale, padding, subtitle fade, and overscroll background stretch using
/// GPU <see cref="VisualEffect"/> transforms with WCAG AA contrast-safe theme tokens (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("SliverAppBar")]
public sealed class SliverAppBar : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.SliverAppBar;

    private const uint TitleKey = 0x5341_4254u; // 'SABT'

    private SliverHeaderMetrics _cascadedMetrics;
    private bool _hasCascadedMetrics;

    /// <summary>Primary bar title rendered with smooth font-size collapse (<c>22 pt -&gt; 16 pt</c>).</summary>
    [Parameter]
    public string? Title { get; set; }

    /// <summary>Optional subtitle rendered while expanded and faded out cleanly over <c>0..0.6</c> collapse.</summary>
    [Parameter]
    public string? Subtitle { get; set; }

    /// <summary>Optional leading slot (e.g. back button or brand icon).</summary>
    [Parameter]
    public RenderFragment Leading { get; set; }

    /// <summary>Optional trailing action buttons slot.</summary>
    [Parameter]
    public RenderFragment Actions { get; set; }

    /// <summary>Optional full-bleed background slot scaled smoothly during overscroll stretch.</summary>
    [Parameter]
    public RenderFragment Background { get; set; }

    /// <summary>Optional explicit header metrics (falls back to cascaded <see cref="SliverHeaderMetrics"/> from <see cref="CustomScrollView"/>).</summary>
    [Parameter]
    public SliverHeaderMetrics? Metrics { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out SliverHeaderMetrics next))
        {
            bool changed = !_hasCascadedMetrics || !_cascadedMetrics.Equals(next);
            _cascadedMetrics = next;
            _hasCascadedMetrics = true;
            return changed;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        SliverHeaderMetrics m = Metrics ?? (_hasCascadedMetrics
            ? _cascadedMetrics
            : new SliverHeaderMetrics(0f, 56f, 56f, 56f, 0f, IsPinned: true, IsCollapsed: true));

        float t = Math.Clamp(m.CollapseProgress, 0f, 1f);
        float titleSize = 22f - (6f * t);
        float subtitleOpacity = Math.Clamp(1f - (t / 0.6f), 0f, 1f);
        float padV = 12f - (6f * t);

        Style structuralBase = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 12f,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithPadding(new Edges(padV, 16f, padV, 16f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBase,
            in visualDefaults,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedRoot);

        uint rootIdx = b.OpenBox(in rootStyle);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolvedRoot);

        // Optional stretched background layer positioned behind foreground content.
        if (Background.HasValue)
        {
            float stretchScale = m.ExpandedHeight > 1f
                ? 1f + Math.Clamp(m.StretchOffsetPx / m.ExpandedHeight, 0f, 0.5f)
                : 1f;
            Style bgStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = Edges.Zero,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Overflow = OverflowMode.Clip,
                OverflowY = OverflowAxis.Clip,
            };
            if (stretchScale > 1.001f)
            {
                var stretchFx = new VisualEffect(0f, 0f, stretchScale, stretchScale, 1f);
                b.AttachVisualEffect(ref bgStyle, in stretchFx);
            }

            _ = b.OpenBox(in bgStyle);
            Background.Invoke(ref b);
            b.CloseBox();
        }

        // Foreground leading + title/subtitle column.
        Style leftGroup = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
        };
        _ = b.OpenBox(in leftGroup);

        if (Leading.HasValue)
        {
            Style leadWrap = global::Ravia.Style.Default with
            {
                FlexShrink = 0f,
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
            };
            _ = b.OpenBox(in leadWrap);
            Leading.Invoke(ref b);
            b.CloseBox();
        }

        Style titleCol = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Column,
            JustifyContent = JustifyContent.Center,
            GapRow = 2f,
        };
        _ = b.OpenBox(in titleCol);

        if (!string.IsNullOrEmpty(Title))
        {
            Style titleStyle = global::Ravia.Style.Default with
            {
                FontSize = titleSize,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            uint titleIdx = b.Text(in titleStyle, $"{Title}", selfId.Value, TitleKey);
            b.SetAccessibilityRole(titleIdx, selfId.Value, TitleKey, AccessibilityRole.Heading);
            b.SetAccessibilityState(titleIdx, selfId.Value, TitleKey, AccessibilityStates.None, headingLevel: 1);
            b.SetAccessibilityLabel(titleIdx, selfId.Value, TitleKey, Title);
        }

        // Only emit subtitle while expanded enough to fit without clipping or truncation.
        if (!string.IsNullOrEmpty(Subtitle) && subtitleOpacity > 0.05f && m.CurrentHeight >= 76f)
        {
            Style subStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            if (subtitleOpacity < 0.999f)
            {
                var fadeFx = new VisualEffect(0f, 0f, 1f, 1f, subtitleOpacity);
                b.AttachVisualEffect(ref subStyle, in fadeFx);
            }

            _ = b.Text(in subStyle, $"{Subtitle}");
        }

        b.CloseBox(); // titleCol
        b.CloseBox(); // leftGroup

        if (Actions.HasValue)
        {
            Style actionsWrap = global::Ravia.Style.Default with
            {
                FlexShrink = 0f,
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 8f,
            };
            _ = b.OpenBox(in actionsWrap);
            Actions.Invoke(ref b);
            b.CloseBox();
        }

        b.CloseBox(); // root
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
    }
}
