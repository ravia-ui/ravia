using Acme.Controls;

namespace Ravia.Samples.M16.LaneB;

/// <summary>
/// Isolated Lane B (<c>B9e</c> — Styling Tooling, LSP &amp; Debug Hot Reload)
/// interactive showcase page fitting the <c>904 x 470</c> <see cref="Shared.M16ShowcaseShell"/> body with
/// <c>0 B</c> steady-state GC allocation and pre-allocated <see cref="ImmutableStyleProvider"/> reload snapshots.
/// </summary>
public sealed class LaneBShowcasePage : RaviaComponent
{
    /// <summary>Stable key for the local <c>backdrop-glass-none</c> toggle button.</summary>
    public const uint ToggleClearGlassKey = 80u;

    /// <summary>Stable key for the interactive nested-scope exception-rollback verification button.</summary>
    public const uint TestRollbackKey = 84u;

    /// <summary>Stable key for the interactive Reduced Transparency fallback toggle button.</summary>
    public const uint ToggleReducedTransparencyKey = 88u;

    /// <summary>Stable key for the interactive valid Debug Hot Reload preview button.</summary>
    public const uint ValidReloadKey = 92u;

    /// <summary>Stable key for the interactive failed Debug Hot Reload preview button.</summary>
    public const uint FailReloadKey = 94u;

    /// <summary>Stable key for the interactive manifest-shape-changed rebuild-required button.</summary>
    public const uint ShapeChangeReloadKey = 96u;

    private static readonly StyleScopeId InspectorScope = StyleScopeId.FromName("inspector");

    // Pre-allocated reload provider snapshots (zero runtime reflection, PublishAot-safe, 0 B steady-state GC).
    private static readonly ImmutableStyleProvider[] PreallocatedReloadProviders = BuildPreallocatedReloadProviders();

    private static readonly Ravia.Style RootColStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        GapRow = 6f,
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
        FontSize = 15.5f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Ravia.Style BadgeStyle = Ravia.Style.Default with
    {
        Padding = Edges.Symmetric(vertical: 2f, horizontal: 8f),
        BorderRadius = Corners.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
        Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
    };

    private static readonly Ravia.Style BadgeTextStyle = Ravia.Style.Default with
    {
        FontSize = 12.5f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
    };

    private static readonly Ravia.Style ColumnsRowStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        FlexGrow = 1f,
        GapColumn = 10f,
    };

    private static readonly Ravia.Style CardStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Column,
        FlexGrow = 1f,
        FlexBasis = Dimension.Px(0f),
        Padding = Edges.All(8f),
        GapRow = 5f,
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
        FontSize = 13.5f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static readonly Ravia.Style MonoLineStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };

    private static readonly Ravia.Style DiagLineStyle = Ravia.Style.Default with
    {
        FontSize = 12f,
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
        Padding = Edges.Symmetric(vertical: 5f, horizontal: 8f),
        GapRow = 2f,
    };

    private static readonly Ravia.Style ReloadChipBaseStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        BorderRadius = Corners.All(6f),
        BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
        Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
    };

    private static readonly Ravia.Style FooterBarStyle = Ravia.Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.SpaceBetween,
        Padding = Edges.Symmetric(vertical: 4f, horizontal: 10f),
        BorderRadius = Corners.All(6f),
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
    };

    private static readonly Ravia.Style FooterTextStyle = Ravia.Style.Default with
    {
        FontSize = 12.5f,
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
    private int _reloadIndex;
    private uint _reloadCommitCount;
    private StyleReloadFailureKind _lastReloadFailure = StyleReloadFailureKind.None;

    /// <summary>True when local <c>backdrop-glass-none border-0</c> override is active on the public-class preview.</summary>
    public bool ClearGlassLocally => _clearGlassLocally;

    /// <summary>True when the Reduced Transparency opaque fallback preview is enabled.</summary>
    public bool ReducedTransparencyPreview => _reducedTransparencyPreview;

    /// <summary>True after a live caught nested-scope throw has been verified to unwind cleanly.</summary>
    public bool RollbackVerified => _rollbackVerified;

    /// <summary>Scope chain depth observed immediately after the caught nested-scope throw unwound.</summary>
    public byte RollbackRestoredDepth => _rollbackRestoredDepth;

    /// <summary>Active pre-allocated Hot Reload preview provider version (<c>1u..N</c>).</summary>
    public uint ActiveReloadVersion => PreallocatedReloadProviders[_reloadIndex].Version;

    /// <summary>Number of committed Hot Reload preview transitions triggered since mount.</summary>
    public uint ReloadCommitCount => _reloadCommitCount;

    /// <summary>Most recent simulated Hot Reload failure kind (<see cref="StyleReloadFailureKind.None"/> on success).</summary>
    public StyleReloadFailureKind LastReloadFailure => _lastReloadFailure;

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

    /// <summary>Advances to the next pre-allocated valid Hot Reload snapshot without remounting (<c>0 B</c> GC).</summary>
    public void TriggerValidReloadPreview()
    {
        _reloadIndex = (_reloadIndex + 1) % PreallocatedReloadProviders.Length;
        _reloadCommitCount++;
        _lastReloadFailure = StyleReloadFailureKind.None;
        StateHasChanged();
    }

    /// <summary>Simulates a failed Debug Hot Reload retaining the exact last-good provider and version (<c>0 B</c> GC).</summary>
    public void TriggerFailedReloadPreview()
    {
        _lastReloadFailure = StyleReloadFailureKind.BuildFailed;
        StateHasChanged();
    }

    /// <summary>Simulates a manifest-shape change requiring a rebuild while retaining last-good state (<c>0 B</c> GC).</summary>
    public void TriggerShapeChangePreview()
    {
        _lastReloadFailure = StyleReloadFailureKind.ManifestShapeChanged;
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
        _ = b.Text(in TitleStyle, "Lane B (B9e) — Styling Tooling, LSP & Debug Hot Reload"u8, stableKey: 11u);
        _ = b.OpenBox(in BadgeStyle, stableKey: 12u);
        _ = b.Text(in BadgeTextStyle, $"System: {systemLabel}", stableKey: 13u);
        b.CloseBox();
        b.CloseRow();

        // Main 2-column grid (fits 904 x 470 cleanly)
        _ = b.OpenRow(in ColumnsRowStyle, stableKey: 20u);
        bool isGlassMode = activeProvider?.Id == M16FakeStyleProviders.GlassId && !_reducedTransparencyPreview && Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        ref readonly Ravia.Style activeCardStyle = ref (isGlassMode ? ref GlassCardStyle : ref CardStyle);

        // Left card: Public Class Surface Preview + Debug Hot Reload Simulator
        _ = b.OpenCol(in activeCardStyle, stableKey: 30u);
        _ = b.Text(in CardHeadingStyle, "Public Class Switch & Debug Hot Reload (ClearCache -> Commit)"u8, stableKey: 31u);
        RenderPublicClassSurfacePreview(ref b, activeProvider);

        // Interactive Hot Reload buttons (92u Valid Reload, 94u Fail Reload, 96u Shape Change)
        _ = b.OpenRow(in PreviewRowStyle, stableKey: 32u);
        RenderReloadActionButton(ref b, ValidReloadKey, "Valid Reload"u8);
        RenderReloadActionButton(ref b, FailReloadKey, "Fail Reload"u8);
        RenderReloadActionButton(ref b, ShapeChangeReloadKey, "Shape Change"u8);
        b.CloseRow();

        RenderReloadPreviewStrip(ref b);

        string rtFlag = _reducedTransparencyPreview ? "1" : "0";
        string sysAttr = activeProvider is not null ? activeProvider.Name : "none";
        _ = b.Text(in MonoLineStyle, $"Web attrs: data-ravia-system=\"{sysAttr}\" RT={rtFlag} | LSP: RAV090-099, Def, Rename", stableKey: 34u);
        _ = b.Text(in DiagLineStyle, "RAV096: Variant/Scope quick fixes | RAV095: @part | 49 Schema Entries (46+3 @apply)"u8, stableKey: 35u);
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

        _ = b.Text(in MonoLineStyle, "T8 Precompiled Acme/Meter: completions, hover, RAV095 & null-safe def ready."u8, stableKey: 47u);
        b.CloseCol();

        b.CloseRow();

        // Footer status strip
        _ = b.OpenRow(in FooterBarStyle, stableKey: 60u);
        _ = b.Text(in FooterTextStyle, "Gates: B9e-MF1..MF8 | T3+T8+F5 | NativeAOT-safe | <= 1,000 LOC | 0 B GC"u8, stableKey: 61u);
        if (activeProvider is not null)
        {
            _ = b.Text(in FooterTextStyle, $"Provider v{activeProvider.Version} | Preview v{ActiveReloadVersion}", stableKey: 62u);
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
        else if (e.StableKey == ValidReloadKey)
        {
            TriggerValidReloadPreview();
        }
        else if (e.StableKey == FailReloadKey)
        {
            TriggerFailedReloadPreview();
        }
        else if (e.StableKey == ShapeChangeReloadKey)
        {
            TriggerShapeChangePreview();
        }
    }

    private void RenderReloadPreviewStrip(ref FrameBuilder b)
    {
        ImmutableStyleProvider reloadProvider = PreallocatedReloadProviders[_reloadIndex];
        var ctx = new ComponentStyleContext(
            reloadProvider,
            M16FakeStyleProviders.ButtonTarget,
            StyleVariantId.None,
            isUnstyled: false,
            StyleConditionFlags.None,
            StyleBreakpointBucket.None,
            StyleScopeChain.Empty);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
        Ravia.Style chipStyle = b.BuildStyle(in ReloadChipBaseStyle, in resolved);
        uint chipIdx = b.OpenRow(in chipStyle, componentId: b.OwnerId.Value, stableKey: 98u);
        b.ApplyStyleChannels(chipIdx, in resolved);

        float padX = chipStyle.Padding.Left;
        float borderW = chipStyle.BorderWidth;
        if (_lastReloadFailure == StyleReloadFailureKind.ManifestShapeChanged)
        {
            _ = b.Text(in DiagLineStyle, $"Reload v{reloadProvider.Version} retained | Rebuild required (pad={padX:0}px b={borderW:0}px)", stableKey: 99u);
        }
        else if (_lastReloadFailure == StyleReloadFailureKind.BuildFailed)
        {
            _ = b.Text(in DiagLineStyle, $"Reload FAILED -> Last-good v{reloadProvider.Version} kept (pad={padX:0}px b={borderW:0}px)", stableKey: 99u);
        }
        else
        {
            _ = b.Text(in MonoLineStyle, $"Hot Reload v{reloadProvider.Version} OK (commits={_reloadCommitCount}, pad={padX:0}px, b={borderW:0}px)", stableKey: 99u);
        }

        b.CloseRow();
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

    private static void RenderReloadActionButton(ref FrameBuilder b, uint key, ReadOnlySpan<byte> labelUtf8)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(M16FakeStyleProviders.ButtonTarget);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint nodeIdx = b.OpenButton(
            in btnStyle,
            componentId: b.OwnerId.Value,
            stableKey: key,
            interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);
        b.ApplyStyleChannels(nodeIdx, in resolved);
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12f, TextColor = btnStyle.TextColor };
        _ = b.Text(in lblStyle, labelUtf8, stableKey: key + 1u);
        b.CloseButton();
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
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12f, TextColor = btnStyle.TextColor };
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
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12f, TextColor = btnStyle.TextColor };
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
        Ravia.Style lblStyle = Ravia.Style.Default with { FontSize = 12f, TextColor = btnStyle.TextColor };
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
            FontSize = 12f,
            TextColor = btnStyle.TextColor,
        };
        _ = b.Text(in lblStyle, labelUtf8, stableKey: baseKey + 1u);
        b.CloseButton();
    }

    private static ImmutableStyleProvider[] BuildPreallocatedReloadProviders()
    {
        var key = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget);
        return
        [
            ImmutableStyleProvider.Create(
                M16FakeStyleProviders.GlassId,
                "Glass",
                version: 1u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.Symmetric(4f, 8f)).WithBorderWidth(1f))]),
            ImmutableStyleProvider.Create(
                M16FakeStyleProviders.GlassId,
                "Glass",
                version: 2u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.Symmetric(5f, 12f)).WithBorderWidth(2f))]),
            ImmutableStyleProvider.Create(
                M16FakeStyleProviders.GlassId,
                "Glass",
                version: 3u,
                rules: [new StyleRuleEntry(key, StyleOverride.Empty.WithPadding(Edges.Symmetric(6f, 16f)).WithBorderWidth(1f))]),
        ];
    }
}
