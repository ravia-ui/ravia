using Ravia;

namespace Acme.Controls;

/// <summary>Attaches optional test and accessibility identifiers to a control's root node (stable key <c>1</c>).</summary>
internal static class AcmeIdentity
{
    public static void Apply(scoped ref FrameBuilder b, uint rootIndex, string? testId, string? ariaLabel)
    {
        if (!string.IsNullOrEmpty(testId))
        {
            b.SetTestId(rootIndex, b.OwnerId.Value, 1u, testId);
        }

        if (!string.IsNullOrEmpty(ariaLabel))
        {
            b.SetAccessibilityLabel(rootIndex, b.OwnerId.Value, 1u, ariaLabel);
        }
    }
}

/// <summary>
/// Non-friend two-assembly same-named <c>Button</c> control (<c>Acme/Button</c>) proving
/// cross-assembly target disambiguation against built-in <c>ravia/Button</c> strictly via public APIs.
/// </summary>
[RaviaStyleTarget("Button")]
public sealed class Button : RaviaComponent
{
    public static readonly StyleTargetId ButtonTargetId = StyleTargetId.ForQualified("Acme/Button");

    public override StyleTargetId StyleTarget => ButtonTargetId;

    [Parameter] public string Label { get; set; } = "Acme Button";
    [Parameter] public StyleVariantId StyleVariant { get; set; }
    [Parameter] public StyleClassId PublicClass { get; set; }
    [Parameter] public bool Unstyled { get; set; }
    [Parameter] public StyleOverride Style { get; set; }
    [Parameter] public string? TestId { get; set; }
    [Parameter] public string? AriaLabel { get; set; }
    [Parameter] public RaviaCallback OnClick { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        InteractionState interaction = b.GetInteraction(1u);
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in interaction);

        ComponentStyleContext ctx = b.GetComponentStyle(
            variant: StyleVariant,
            unstyled: Unstyled,
            conditions: conditions);

        StyleOverride visualDefaults = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderWidth(1f)
            .WithBorderRadius(Corners.All(6f))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));

        StyleOverride localStyle = Style;
        StyleOverride resolved = ctx.ResolveRoot(in visualDefaults, in localStyle, PublicClass);
        Ravia.Style structural = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = Edges.Symmetric(vertical: 6f, horizontal: 12f),
        };
        Ravia.Style finalStyle = b.BuildStyle(in structural, in resolved);
        uint nodeIdx = b.OpenButton(
            in finalStyle,
            componentId: b.OwnerId.Value,
            stableKey: 1u,
            interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        AcmeIdentity.Apply(ref b, nodeIdx, TestId, AriaLabel);

        Ravia.Style labelStyle = Ravia.Style.Default with
        {
            FontSize = finalStyle.FontSize > 0f ? finalStyle.FontSize : 14f,
            FontWeight = finalStyle.FontWeight,
            LineHeight = finalStyle.LineHeight,
            TextColor = finalStyle.TextColor,
        };
        _ = b.Text(in labelStyle, $"{Label}", stableKey: 2u);
        b.CloseButton();
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click)
        {
            OnClick.Invoke();
        }
    }
}

/// <summary>
/// Non-friend packaged handwritten control (<c>Acme/Meter</c>) with an explicitly published
/// opt-in <c>@part fill</c>, verifying parameterless <see cref="FrameBuilder.GetComponentStyle(StyleVariantId, bool, StyleConditionFlags, StyleBreakpointBucket)"/>,
/// <see cref="FrameBuilder.BuildStyle"/>, and <see cref="FrameBuilder.ApplyStyleChannels"/>.
/// </summary>
[RaviaStyleTarget("Meter")]
[RaviaStylePart("fill")]
public sealed class Meter : RaviaComponent
{
    public static readonly StyleTargetId MeterTargetId = StyleTargetId.ForQualified("Acme/Meter");
    public static readonly StylePartId FillPartId = StylePartId.FromName("fill");

    public override StyleTargetId StyleTarget => MeterTargetId;

    [Parameter] public float Value { get; set; } = 0.5f;
    [Parameter] public bool Unstyled { get; set; }
    [Parameter] public StyleOverride Style { get; set; }
    [Parameter] public string? TestId { get; set; }
    [Parameter] public string? AriaLabel { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentStyleContext target = b.GetComponentStyle(unstyled: Unstyled);

        StyleOverride visualDefaults = StyleOverride.Empty
            .WithWidth(Dimension.Px(120f))
            .WithHeight(Dimension.Px(12f))
            .WithBorderRadius(Corners.All(6f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));

        StyleOverride localStyle = Style;
        StyleOverride resolvedRoot = target.ResolveRoot(in visualDefaults, in localStyle);
        Ravia.Style rootStyle = b.BuildStyle(
            Ravia.Style.Default with { Direction = FlexDirection.Row, Overflow = OverflowMode.Clip },
            in resolvedRoot);
        uint rootIdx = b.OpenRow(in rootStyle, componentId: b.OwnerId.Value, stableKey: 1u);
        b.ApplyStyleChannels(rootIdx, in resolvedRoot);
        AcmeIdentity.Apply(ref b, rootIdx, TestId, AriaLabel);

        StyleOverride fillDefaults = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.AccentMuted))
            .WithBorderRadius(Corners.All(6f));
        StyleOverride resolvedFill = target.ResolvePart(FillPartId, in fillDefaults, StyleOverride.None);
        Ravia.Style fillStyle = b.BuildStyle(
            Ravia.Style.Default with
            {
                Width = Dimension.Percent(Math.Clamp(Value, 0f, 1f) * 100f),
                Height = Dimension.Percent(100f),
            },
            in resolvedFill);
        uint fillIdx = b.OpenBox(in fillStyle, componentId: b.OwnerId.Value, stableKey: 2u);
        b.ApplyStyleChannels(fillIdx, in resolvedFill);
        b.CloseBox();
        b.CloseRow();
    }
}

/// <summary>Sample published <c>Acme/Panel</c> container control used by the M16 Design System Playground.</summary>
[RaviaStyleTarget("Panel")]
public sealed class Panel : RaviaComponent
{
    public static readonly StyleTargetId PanelTargetId = StyleTargetId.ForQualified("Acme/Panel");

    public override StyleTargetId StyleTarget => PanelTargetId;

    [Parameter] public bool Unstyled { get; set; }
    [Parameter] public StyleClassId PublicClass { get; set; }
    [Parameter] public StyleOverride Style { get; set; }
    [Parameter] public string? TestId { get; set; }
    [Parameter] public string? AriaLabel { get; set; }
    [Parameter] public RenderFragment ChildContent { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(unstyled: Unstyled);
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderWidth(1f)
            .WithBorderRadius(Corners.All(8f));
        StyleOverride localStyle = Style;
        StyleOverride resolved = ctx.ResolveRoot(in visualDefaults, in localStyle, PublicClass);
        Ravia.Style structural = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Padding = Edges.All(12f),
            GapRow = 8f,
        };
        Ravia.Style panelStyle = b.BuildStyle(in structural, in resolved);
        uint idx = b.OpenCol(in panelStyle, componentId: b.OwnerId.Value, stableKey: 1u);
        b.ApplyStyleChannels(idx, in resolved);
        AcmeIdentity.Apply(ref b, idx, TestId, AriaLabel);
        ChildContent.Invoke(ref b);
        b.CloseCol();
    }
}

/// <summary>Sample published <c>Acme/Toolbar</c> horizontal container control used by the M16 Design System Playground.</summary>
[RaviaStyleTarget("Toolbar")]
public sealed class Toolbar : RaviaComponent
{
    public static readonly StyleTargetId ToolbarTargetId = StyleTargetId.ForQualified("Acme/Toolbar");

    public override StyleTargetId StyleTarget => ToolbarTargetId;

    [Parameter] public bool Unstyled { get; set; }
    [Parameter] public StyleOverride Style { get; set; }
    [Parameter] public string? TestId { get; set; }
    [Parameter] public string? AriaLabel { get; set; }
    [Parameter] public RenderFragment ChildContent { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(unstyled: Unstyled);
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            .WithBorderRadius(Corners.All(8f));
        StyleOverride localStyle = Style;
        StyleOverride resolved = ctx.ResolveRoot(in visualDefaults, in localStyle);
        Ravia.Style structural = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = Edges.Symmetric(vertical: 6f, horizontal: 10f),
            GapColumn = 8f,
        };
        Ravia.Style barStyle = b.BuildStyle(in structural, in resolved);
        uint idx = b.OpenRow(in barStyle, componentId: b.OwnerId.Value, stableKey: 1u);
        b.ApplyStyleChannels(idx, in resolved);
        AcmeIdentity.Apply(ref b, idx, TestId, AriaLabel);
        ChildContent.Invoke(ref b);
        b.CloseRow();
    }
}
