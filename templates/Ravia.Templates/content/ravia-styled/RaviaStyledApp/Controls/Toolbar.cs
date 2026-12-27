using Ravia;

namespace __RAVIA_SAFE_NAMESPACE__.Controls;

/// <summary>
/// Styleable horizontal toolbar container publishing <c>[RaviaStyleTarget("Toolbar")]</c> and resolving
/// active design-system rules (including per-system <c>gap: var(--spacing-toolbar)</c>) with <c>0 B</c> steady-state GC.
/// </summary>
[RaviaStyleTarget("Toolbar")]
public sealed class Toolbar : RaviaComponent
{
    private static readonly StyleOverride s_visualDefaults = StyleOverride.Empty
        .WithPadding(8f, 12f)
        .WithBorderRadius(Corners.All(8f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaStyleTargets.Toolbar;

    /// <summary>Child controls rendered horizontally along the toolbar.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional compile-time local <c>Class="..."</c> override.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional stylesheet variant selector matched against <c>Toolbar.&lt;variant&gt;</c>.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and stylesheet rules while preserving structure and local overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for testing.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(StyleVariant, Unstyled);
        StyleOverride resolved = ctx.ResolveRoot(s_visualDefaults, Style, PublicClass);

        Style structural = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            FlexWrap = FlexWrap.Wrap,
            Width = Dimension.Percent(100f),
        };
        Style finalStyle = b.BuildStyle(in structural, in resolved);
        uint idx = b.OpenRow(in finalStyle, componentId: b.OwnerId.Value, stableKey: 1u);
        b.MarkStyledRootNode(idx);
        b.ApplyStyleChannels(idx, in resolved);
        if (!string.IsNullOrEmpty(TestId))
        {
            b.SetTestId(idx, b.OwnerId.Value, 1u, TestId);
        }

        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseRow();
    }
}
