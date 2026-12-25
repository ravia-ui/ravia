using Acme.Controls;

namespace Ravia.Samples.M16.LaneB;

/// <summary>
/// Isolated Lane B (<c>B9b</c> — Generated Style Providers, Library Manifests &amp; Public Class Binding)
/// interactive showcase page fitting the <c>904 x 470</c> <see cref="Shared.M16ShowcaseShell"/> body with
/// <c>0 B</c> steady-state GC allocation.
/// </summary>
public sealed class LaneBShowcasePage : RaviaComponent
{
    private const uint ToggleClearGlassKey = 80u;

    private static readonly Ravia.Style RootColStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        GapRow = 10f,
    };

    private static readonly Ravia.Style HeaderRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.SpaceBetween,
        GapColumn = 8f,
    };

    private static readonly Ravia.Style TitleStyle = Ravia.Style.Default with
    {
        FontSize = 15f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Ravia.Style BadgeStyle = Ravia.Style.Default with
    {
        Padding = Edges.Symmetric(vertical: 3f, horizontal: 8f),
        BorderRadius = Corners.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
        Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
    };

    private static readonly Ravia.Style BadgeTextStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
    };

    private static readonly Ravia.Style ColumnsRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        FlexGrow = 1f,
        GapColumn = 12f,
    };

    private static readonly Ravia.Style CardStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        FlexGrow = 1f,
        FlexBasis = Dimension.Px(0f),
        Padding = Edges.All(12f),
        GapRow = 8f,
        BorderRadius = Corners.All(8f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
    };

    private static readonly Ravia.Style CardHeadingStyle = Ravia.Style.Default with
    {
        FontSize = 13f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Ravia.Style MonoLineStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };

    private static readonly Ravia.Style PreviewRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        GapColumn = 8f,
    };

    private static readonly Ravia.Style SurfaceCardBaseStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Padding = Edges.Symmetric(vertical: 8f, horizontal: 10f),
        GapRow = 4f,
    };

    private static readonly Ravia.Style FooterBarStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.SpaceBetween,
        Padding = Edges.Symmetric(vertical: 6f, horizontal: 10f),
        BorderRadius = Corners.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
    };

    private static readonly Ravia.Style FooterTextStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
    };

    private static readonly StyleOverride LocalRoundedXl = StyleOverride.Empty.WithBorderRadius(Corners.All(14f));
    private static readonly StyleOverride ClearGlassKeepInner = StyleOverride.Empty
        .WithBorderRadius(Corners.All(14f))
        .ClearBackdropGlass()
        .WithBorderWidth(0f);

    private bool _clearGlassLocally;

    /// <summary>True when local <c>backdrop-glass-none border-0</c> override is active on the public-class preview.</summary>
    public bool ClearGlassLocally => _clearGlassLocally;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        IStyleProvider? activeProvider = b.ActiveStyleProvider;
        string systemLabel = activeProvider is not null ? activeProvider.Name : "None (Unstyled)";

        _ = b.OpenCol(in RootColStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        // Header bar
        _ = b.OpenRow(in HeaderRowStyle, stableKey: 10u);
        _ = b.Text(in TitleStyle, "Lane B (B9b) — Generated Style Providers, Manifests & Public Class Binding"u8, stableKey: 11u);
        _ = b.OpenBox(in BadgeStyle, stableKey: 12u);
        _ = b.Text(in BadgeTextStyle, $"System: {systemLabel}", stableKey: 13u);
        b.CloseBox();
        b.CloseRow();

        // Main 2-column grid (fits 904 x 470 cleanly)
        _ = b.OpenRow(in ColumnsRowStyle, stableKey: 20u);

        // Left card: Generated Provider Tables, Manifests & Public Class Surface Preview
        _ = b.OpenCol(in CardStyle, stableKey: 30u);
        _ = b.Text(in CardHeadingStyle, "Public Class Switch: <Box Class=\"surface rounded-xl\" />"u8, stableKey: 31u);
        RenderPublicClassSurfacePreview(ref b, activeProvider);
        _ = b.Text(in MonoLineStyle, "Providers: DesignSystems.*, RaviaStyleProviders, RaviaStyleTokens (static)"u8, stableKey: 32u);
        _ = b.Text(in MonoLineStyle, "Manifests: [assembly: RaviaStyleManifest] auto-emitted & imported zero-refl"u8, stableKey: 33u);
        _ = b.Text(in MonoLineStyle, "Public vs Private: .glass stays @apply-local; missing class -> RAV096"u8, stableKey: 34u);
        _ = b.Text(in MonoLineStyle, "Collisions: ambiguous bare target -> RAV094; @part -> RAV095; hash -> RAV099"u8, stableKey: 35u);
        b.CloseCol();

        // Right card: Live Prebuilt Library Targets (Acme/*) vs Built-in Primitives (ravia/*)
        _ = b.OpenCol(in CardStyle, stableKey: 40u);
        _ = b.Text(in CardHeadingStyle, "Prebuilt Acme/* Manifest Targets vs ravia/* Primitives"u8, stableKey: 41u);

        // Row 1: ravia/Button vs Acme/Button (distinct StyleTargetId hashes)
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 42u);
        RenderStyledButtonPreview(ref b, 50u, M16FakeStyleProviders.ButtonTarget, StyleVariantId.None, StyleOverride.None, "ravia/Button"u8);
        RenderStyledButtonPreview(ref b, 52u, M16FakeStyleProviders.AcmeButtonTarget, StyleVariantId.None, StyleOverride.None, "Acme/Button"u8);
        b.CloseRow();

        // Row 2: @scope editor + Button.primary + px-5 & local glass-clear toggle
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 43u);
        using (StyleScopeHandle scope = b.PushStyleScope(M16FakeStyleProviders.EditorScope))
        {
            RenderStyledButtonPreview(ref b, 54u, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, M16FakeStyleProviders.PaddingX(20f), "@scope editor + px-5"u8);
        }

        RenderToggleClearGlassButton(ref b);
        b.CloseRow();

        // Row 3: Prebuilt Acme/Meter with opt-in @part fill
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 44u);
        _ = b.Text(in MonoLineStyle, "Acme/Meter (@part fill):"u8, stableKey: 45u);
        RenderAcmeMeterPartPreview(ref b);
        b.CloseRow();

        _ = b.Text(in MonoLineStyle, "Two independent consumers verified against metadata-only prebuilt lib."u8, stableKey: 46u);
        _ = b.Text(in MonoLineStyle, "Zero-style fast path: 0 provider/manifest trees when Styles/ absent."u8, stableKey: 47u);
        b.CloseCol();

        b.CloseRow();

        // Footer status strip
        _ = b.OpenRow(in FooterBarStyle, stableKey: 60u);
        _ = b.Text(in FooterTextStyle, "Gates: B9b-MF1..MF8 | T1+T3 | NativeAOT-safe | <= 1,000 LOC | 0 B GC"u8, stableKey: 61u);
        if (activeProvider is not null)
        {
            _ = b.Text(in FooterTextStyle, $"Provider v{activeProvider.Version}", stableKey: 62u);
        }
        else
        {
            _ = b.Text(in FooterTextStyle, "No Active Provider"u8, stableKey: 62u);
        }

        b.CloseRow();

        b.CloseCol();
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click && e.StableKey == ToggleClearGlassKey)
        {
            _clearGlassLocally = !_clearGlassLocally;
            StateHasChanged();
        }
    }

    private void RenderPublicClassSurfacePreview(ref FrameBuilder b, IStyleProvider? activeProvider)
    {
        var ctx = new ComponentStyleContext(
            activeProvider,
            StyleTargetId.None,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);
        StyleOverride localPatch = _clearGlassLocally ? ClearGlassKeepInner : LocalRoundedXl;
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in localPatch, M16FakeStyleProviders.SurfaceClass);
        Ravia.Style boxStyle = b.BuildStyle(in SurfaceCardBaseStyle, in resolved);
        uint boxIdx = b.OpenCol(in boxStyle, componentId: b.OwnerId.Value, stableKey: 70u);
        b.ApplyStyleChannels(boxIdx, in resolved);

        bool hasGlass = (resolved.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0;
        bool hasInner = (resolved.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0;
        float radius = boxStyle.BorderRadius.TopLeft;
        float borderW = boxStyle.BorderWidth;
        _ = b.Text(in CardHeadingStyle, $"Glass={(hasGlass ? "ON" : "OFF")}  Inner={(hasInner ? "ON" : "OFF")}  Radius={radius:0}px  Border={borderW:0}px", stableKey: 71u);
        _ = b.Text(in MonoLineStyle, "Switch Glass -> Compact above: stale Glass FX clears, rounded-xl stays 14px."u8, stableKey: 72u);
        b.CloseCol();
    }

    private void RenderToggleClearGlassButton(ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(M16FakeStyleProviders.ButtonTarget);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint nodeIdx = b.OpenButton(
            in btnStyle,
            componentId: b.OwnerId.Value,
            stableKey: ToggleClearGlassKey,
            interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12f, TextColor = btnStyle.TextColor };
        _ = b.Text(
            in lblStyle,
            _clearGlassLocally ? "Restore Glass"u8 : "backdrop-glass-none"u8,
            stableKey: ToggleClearGlassKey + 1u);
        b.CloseButton();
    }

    private static void RenderAcmeMeterPartPreview(ref FrameBuilder b)
    {
        ComponentStyleContext meterCtx = b.GetComponentStyle(M16FakeStyleProviders.AcmeMeterTarget);
        StyleOverride rootDefaults = StyleOverride.Empty
            .WithWidth(Dimension.Px(120f))
            .WithHeight(Dimension.Px(12f))
            .WithBorderRadius(Corners.All(6f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.AppBackground));
        StyleOverride resolvedRoot = meterCtx.ResolveRoot(in rootDefaults, StyleOverride.None);
        Ravia.Style rootStyle = b.BuildStyle(Ravia.Style.Default with { Direction = FlexDirection.Row, Overflow = OverflowMode.Clip }, in resolvedRoot);
        uint rootIdx = b.OpenRow(in rootStyle, componentId: b.OwnerId.Value, stableKey: 90u);
        b.ApplyStyleChannels(rootIdx, in resolvedRoot);

        StyleOverride fillDefaults = StyleOverride.Empty.WithBorderRadius(Corners.All(6f));
        StyleOverride resolvedFill = meterCtx.ResolvePart(M16FakeStyleProviders.MeterFillPart, in fillDefaults, StyleOverride.None);
        Ravia.Style fillStyle = b.BuildStyle(Ravia.Style.Default with { Width = Dimension.Percent(68f), Height = Dimension.Percent(100f) }, in resolvedFill);
        uint fillIdx = b.OpenBox(in fillStyle, componentId: b.OwnerId.Value, stableKey: 91u);
        b.ApplyStyleChannels(fillIdx, in resolvedFill);
        b.CloseBox();
        b.CloseRow();
    }

    private static void RenderStyledButtonPreview(
        ref FrameBuilder b,
        uint baseKey,
        StyleTargetId target,
        StyleVariantId variant,
        in StyleOverride localPatch,
        ReadOnlySpan<byte> labelUtf8)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(target, variant: variant);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in localPatch);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint nodeIdx = b.OpenButton(in btnStyle, componentId: b.OwnerId.Value, stableKey: baseKey);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        Ravia.Style lblStyle = Ravia.Style.Default with
        {
            FontSize = 12f,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in lblStyle, labelUtf8, stableKey: baseKey + 1u);
        b.CloseButton();
    }
}
