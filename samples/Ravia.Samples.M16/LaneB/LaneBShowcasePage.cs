using Acme.Controls;

namespace Ravia.Samples.M16.LaneB;

/// <summary>
/// Isolated Lane B (<c>B9d</c> — Web Cascade, Multi-System CSS &amp; Atomic Switching)
/// interactive showcase page fitting the <c>904 x 470</c> <see cref="Shared.M16ShowcaseShell"/> body with
/// <c>0 B</c> steady-state GC allocation.
/// </summary>
public sealed class LaneBShowcasePage : RaviaComponent
{
    /// <summary>Stable key for the local <c>backdrop-glass-none</c> toggle button.</summary>
    public const uint ToggleClearGlassKey = 80u;

    /// <summary>Stable key for the interactive nested-scope exception-rollback verification button.</summary>
    public const uint TestRollbackKey = 84u;

    /// <summary>Stable key for the interactive Reduced Transparency fallback toggle button.</summary>
    public const uint ToggleReducedTransparencyKey = 88u;

    private static readonly StyleScopeId InspectorScope = StyleScopeId.FromName("inspector");

    private static readonly Ravia.Style RootColStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        GapRow = 8f,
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
        FontSize = 16f,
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
        FontSize = 13f,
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
        Padding = Edges.All(10f),
        GapRow = 6f,
        BorderRadius = Corners.All(8f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
    };

    private static readonly Ravia.Style GlassCardStyle = CardStyle with
    {
        Background = ColorToken.FromThemeOpacity(ThemeColorId.SurfaceElevated, 44),
    };

    private static readonly Ravia.Style CardHeadingStyle = Ravia.Style.Default with
    {
        FontSize = 14f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Ravia.Style MonoLineStyle = Ravia.Style.Default with
    {
        FontSize = 12.5f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };

    private static readonly Ravia.Style DiagLineStyle = Ravia.Style.Default with
    {
        FontSize = 12.5f,
        TextColor = ColorToken.FromTheme(ThemeColorId.Warning),
    };

    private static readonly Ravia.Style PreviewRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        GapColumn = 6f,
    };

    private static readonly Ravia.Style SurfaceCardBaseStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Padding = Edges.Symmetric(vertical: 6f, horizontal: 10f),
        GapRow = 3f,
    };

    private static readonly Ravia.Style FooterBarStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.SpaceBetween,
        Padding = Edges.Symmetric(vertical: 5f, horizontal: 10f),
        BorderRadius = Corners.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
    };

    private static readonly Ravia.Style FooterTextStyle = Ravia.Style.Default with
    {
        FontSize = 13f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
    };

    private static readonly StyleOverride LocalRoundedXl = StyleOverride.Empty.WithBorderRadius(Corners.All(14f));
    private static readonly StyleOverride LocalRoundedXlGlass = StyleOverride.Empty
        .WithBorderRadius(Corners.All(14f))
        .WithBackdropBlur(12f)
        .WithBackdropSaturation(1.35f)
        .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: false);
    private static readonly StyleOverride ClearGlassKeepInner = StyleOverride.Empty
        .WithBorderRadius(Corners.All(14f))
        .ClearBackdropGlass()
        .WithBorderWidth(0f);

    private bool _clearGlassLocally;
    private bool _reducedTransparencyPreview;
    private bool _pendingRollbackCheck;
    private bool _rollbackVerified;
    private byte _rollbackRestoredDepth;

    /// <summary>True when local <c>backdrop-glass-none border-0</c> override is active on the public-class preview.</summary>
    public bool ClearGlassLocally => _clearGlassLocally;

    /// <summary>True when the Reduced Transparency opaque fallback preview is enabled.</summary>
    public bool ReducedTransparencyPreview => _reducedTransparencyPreview;

    /// <summary>True after a live caught nested-scope throw has been verified to unwind cleanly.</summary>
    public bool RollbackVerified => _rollbackVerified;

    /// <summary>Scope chain depth observed immediately after the caught nested-scope throw unwound.</summary>
    public byte RollbackRestoredDepth => _rollbackRestoredDepth;

    /// <summary>Toggles the interactive Reduced Transparency fallback preview (<c>0 B</c> steady-state GC).</summary>
    public void ToggleReducedTransparencyPreview()
    {
        _reducedTransparencyPreview = !_reducedTransparencyPreview;
        StateHasChanged();
    }

    /// <summary>Schedules a one-shot caught exception rollback check on the next render frame (steady-state frames stay 0 B GC).</summary>
    public void TriggerScopeRollbackCheck()
    {
        _pendingRollbackCheck = true;
        StateHasChanged();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        IStyleProvider? activeProvider = b.ActiveStyleProvider;
        string systemLabel = activeProvider is not null ? activeProvider.Name : "None (Unstyled)";

        if (_pendingRollbackCheck)
        {
            _pendingRollbackCheck = false;
            ExecuteOneShotRollbackVerification(ref b);
        }

        _ = b.OpenCol(in RootColStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        // Header bar
        _ = b.OpenRow(in HeaderRowStyle, stableKey: 10u);
        _ = b.Text(in TitleStyle, "Lane B (B9d) — Web Cascade, Multi-System CSS & Atomic Switching"u8, stableKey: 11u);
        _ = b.OpenBox(in BadgeStyle, stableKey: 12u);
        _ = b.Text(in BadgeTextStyle, $"System: {systemLabel}", stableKey: 13u);
        b.CloseBox();
        b.CloseRow();

        // Main 2-column grid (fits 904 x 470 cleanly)
        _ = b.OpenRow(in ColumnsRowStyle, stableKey: 20u);
        bool isGlassMode = activeProvider?.Id == M16FakeStyleProviders.GlassId && !_reducedTransparencyPreview && Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        ref readonly Ravia.Style activeCardStyle = ref (isGlassMode ? ref GlassCardStyle : ref CardStyle);

        // Left card: Public Class Surface Preview + Web Cascade & Atomic Root Attributes
        _ = b.OpenCol(in activeCardStyle, stableKey: 30u);
        _ = b.Text(in CardHeadingStyle, "Public Class Switch: <Box Class=\"surface rounded-xl\" />"u8, stableKey: 31u);
        RenderPublicClassSurfacePreview(ref b, activeProvider);
        _ = b.Text(in CardHeadingStyle, "Web Cascade (State-Outer, Breakpoint-Inner) & Diagnostics"u8, stableKey: 32u);
        _ = b.Text(in MonoLineStyle, "Order: Base[None..Xl] < Hover[None..Xl] < Focus < Active < Disabled < a11y"u8, stableKey: 33u);
        string rtFlag = _reducedTransparencyPreview ? "1" : "0";
        string sysAttr = activeProvider is not null ? activeProvider.Name : "none";
        _ = b.Text(in MonoLineStyle, $"Root attrs: data-ravia-system=\"{sysAttr}\"  RT={rtFlag}  (0 remounts)", stableKey: 34u);
        _ = b.Text(in DiagLineStyle, "RAV096: Variant/StyleScope typo suggestions | RAV098: Unstyled+Variant guard"u8, stableKey: 35u);
        _ = b.Text(in MonoLineStyle, "RTL: logical props + :where(:dir(ltr|rtl)) | Reduced-Transp: var(--ravia-bg-solid)"u8, stableKey: 36u);
        b.CloseCol();

        // Right card: Live Variants, Unstyled, Nested Scope Restoration & Exception Rollback
        _ = b.OpenCol(in activeCardStyle, stableKey: 40u);
        _ = b.Text(in CardHeadingStyle, "Live Variants, Unstyled, Nested Scopes & Acme/* Targets"u8, stableKey: 41u);

        // Row 1: ravia/Button vs Acme/Button vs Unstyled="true"
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 42u);
        RenderStyledButtonPreview(ref b, 50u, M16FakeStyleProviders.ButtonTarget, StyleVariantId.None, unstyled: false, StyleOverride.None, "ravia/Button"u8);
        RenderStyledButtonPreview(ref b, 52u, M16FakeStyleProviders.AcmeButtonTarget, StyleVariantId.None, unstyled: false, StyleOverride.None, "Acme/Button"u8);
        RenderStyledButtonPreview(ref b, 56u, M16FakeStyleProviders.ButtonTarget, StyleVariantId.None, unstyled: true, M16FakeStyleProviders.PaddingX(20f), "Unstyled"u8);
        b.CloseRow();

        // Row 2: Nested <StyleScope> (0 -> editor(1) -> inspector(2) -> 1 -> 0) + glass-clear & rollback buttons
        byte d0 = b.CaptureStyleScopeCheckpoint().ScopeChain.Count;
        byte d1;
        byte d2;
        byte d3;
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 43u);
        using (StyleScopeHandle outer = b.PushStyleScope(M16FakeStyleProviders.EditorScope))
        {
            d1 = b.CaptureStyleScopeCheckpoint().ScopeChain.Count;
            using (StyleScopeHandle inner = b.PushStyleScope(InspectorScope))
            {
                d2 = b.CaptureStyleScopeCheckpoint().ScopeChain.Count;
                RenderStyledButtonPreview(ref b, 54u, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, unstyled: false, M16FakeStyleProviders.PaddingX(20f), "@scope+primary"u8);
            }

            d3 = b.CaptureStyleScopeCheckpoint().ScopeChain.Count;
        }

        byte d4 = b.CaptureStyleScopeCheckpoint().ScopeChain.Count;
        RenderToggleClearGlassButton(ref b);
        RenderToggleReducedTransparencyButton(ref b);
        RenderTestRollbackButton(ref b);
        b.CloseRow();

        _ = b.Text(in MonoLineStyle, $"Scopes: {d0}->{d1}->{d2}->{d3}->{d4}  |  Rollback: {(_rollbackVerified ? "OK" : "Ready")} (depth={_rollbackRestoredDepth})", stableKey: 46u);

        // Row 3: Prebuilt Acme/Meter with opt-in @part fill
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 44u);
        _ = b.Text(in MonoLineStyle, "Acme/Meter (@part fill):"u8, stableKey: 45u);
        RenderAcmeMeterPartPreview(ref b);
        b.CloseRow();

        _ = b.Text(in MonoLineStyle, "Multi-system Web CSS: Default + Glass + Compact + F4 Slider parts ready."u8, stableKey: 47u);
        b.CloseCol();

        b.CloseRow();

        // Footer status strip
        _ = b.OpenRow(in FooterBarStyle, stableKey: 60u);
        _ = b.Text(in FooterTextStyle, "Gates: B9d-MF1..MF8 | T1+T6+F4 | NativeAOT-safe | <= 1,000 LOC | 0 B GC"u8, stableKey: 61u);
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
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == ToggleClearGlassKey)
        {
            _clearGlassLocally = !_clearGlassLocally;
            StateHasChanged();
        }
        else if (e.StableKey == ToggleReducedTransparencyKey)
        {
            ToggleReducedTransparencyPreview();
        }
        else if (e.StableKey == TestRollbackKey)
        {
            TriggerScopeRollbackCheck();
        }
    }

    private void ExecuteOneShotRollbackVerification(ref FrameBuilder b)
    {
        byte beforeDepth = b.CaptureStyleScopeCheckpoint().ScopeChain.Count;
        try
        {
            using StyleScopeHandle outer = b.PushStyleScope(M16FakeStyleProviders.EditorScope);
            using StyleScopeHandle inner = b.PushStyleScope(InspectorScope);
            throw new InvalidOperationException("Simulated nested scope failure for rollback verification.");
        }
        catch (InvalidOperationException)
        {
            // Expected rollback verification path; never runs during steady-state frames.
        }

        _rollbackRestoredDepth = b.CaptureStyleScopeCheckpoint().ScopeChain.Count;
        _rollbackVerified = _rollbackRestoredDepth == beforeDepth;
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
        bool useGlassBlur = activeProvider?.Id == M16FakeStyleProviders.GlassId &&
            !_reducedTransparencyPreview &&
            Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        StyleOverride localPatch = _clearGlassLocally
            ? ClearGlassKeepInner
            : useGlassBlur
                ? LocalRoundedXlGlass
                : LocalRoundedXl;
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in localPatch, M16FakeStyleProviders.SurfaceClass);
        Ravia.Style boxStyle = b.BuildStyle(in SurfaceCardBaseStyle, in resolved);
        uint boxIdx = b.OpenCol(in boxStyle, componentId: b.OwnerId.Value, stableKey: 70u);
        b.ApplyStyleChannels(boxIdx, in resolved);

        bool hasGlass = !_reducedTransparencyPreview && (resolved.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0;
        bool hasInner = (resolved.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0;
        float radius = boxStyle.BorderRadius.TopLeft;
        float borderW = boxStyle.BorderWidth;
        _ = b.Text(in CardHeadingStyle, $"Glass={(hasGlass ? "ON" : "OFF")}  Inner={(hasInner ? "ON" : "OFF")}  Radius={radius:0}px  Border={borderW:0}px", stableKey: 71u);
        _ = b.Text(in MonoLineStyle, _reducedTransparencyPreview
            ? "Reduced Transparency ON: translucent glass -> var(--ravia-surface), inner intact."u8
            : "Switch Glass -> Compact above: stale Glass FX clears, rounded-xl stays 14px."u8, stableKey: 72u);
        b.CloseCol();
    }

    private void RenderToggleReducedTransparencyButton(ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(M16FakeStyleProviders.ButtonTarget);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint nodeIdx = b.OpenButton(
            in btnStyle,
            componentId: b.OwnerId.Value,
            stableKey: ToggleReducedTransparencyKey,
            interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12.5f, TextColor = btnStyle.TextColor };
        _ = b.Text(
            in lblStyle,
            _reducedTransparencyPreview ? "RT: ON"u8 : "RT: OFF"u8,
            stableKey: ToggleReducedTransparencyKey + 1u);
        b.CloseButton();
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
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12.5f, TextColor = btnStyle.TextColor };
        _ = b.Text(
            in lblStyle,
            _clearGlassLocally ? "Restore Glass"u8 : "backdrop-glass-none"u8,
            stableKey: ToggleClearGlassKey + 1u);
        b.CloseButton();
    }

    private static void RenderTestRollbackButton(ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(M16FakeStyleProviders.ButtonTarget);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint nodeIdx = b.OpenButton(
            in btnStyle,
            componentId: b.OwnerId.Value,
            stableKey: TestRollbackKey,
            interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12.5f, TextColor = btnStyle.TextColor };
        _ = b.Text(in lblStyle, "Test Rollback"u8, stableKey: TestRollbackKey + 1u);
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
        bool unstyled,
        in StyleOverride localPatch,
        ReadOnlySpan<byte> labelUtf8)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(target, variant: variant, unstyled: unstyled);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in localPatch);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint nodeIdx = b.OpenButton(in btnStyle, componentId: b.OwnerId.Value, stableKey: baseKey);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        Ravia.Style lblStyle = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in lblStyle, labelUtf8, stableKey: baseKey + 1u);
        b.CloseButton();
    }
}
