using Acme.Controls;

namespace Ravia.Samples.M16.LaneA;

/// <summary>
/// Interactive <c>M16a.1</c>–<c>M16a.3</c> (<c>A9a</c> + <c>A9b</c> + <c>A9c</c>) Typed Style Runtime, Context,
/// Selective Invalidation, Performance Profiling &amp; Reduced-Effects Fallback showcase rendered inside
/// <c>M16ShowcaseShell</c>'s <c>904 × 470</c> content area strictly over public APIs with live scope checkpoints,
/// cached fragment placement across scopes, invalidation triggers (<c>None</c> / <c>PaletteOnly</c> / <c>Layout</c>),
/// on-demand 1,000-control micro-benchmarking, fallback toggles, and <c>0 B</c> steady-state GC allocation.
/// </summary>
public sealed class LaneAShowcasePage : RaviaComponent, IDisposable
{
    private const uint ProviderKeyBase = 100u;
    private const uint HoverToggleKey = 200u;
    private const uint FocusToggleKey = 201u;
    private const uint ScopeToggleKey = 300u;
    private const uint NoOpTriggerKey = 301u;
    private const uint PaletteOnlyTriggerKey = 302u;
    private const uint LayoutSwitchTriggerKey = 303u;
    private const uint RunBenchTriggerKey = 500u;
    private const uint ReducedTransparencyToggleKey = 501u;
    private const uint HighContrastToggleKey = 502u;

    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleScopeId PortalScope = StyleScopeId.FromName("portal");
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;

    private static readonly StyleOverride PaddingAll16 = StyleOverride.Empty.WithPadding(Edges.All(16f));
    private static readonly StyleOverride PaddingX20 = StyleOverride.Empty.WithPaddingX(20f);
    private static readonly StyleOverride ClearGlassAndBorder = StyleOverride.Empty.ClearBackdropGlass().ClearBorder();
    private static readonly StyleOverride ClearGlassBorderInner = StyleOverride.Empty.ClearBackdropGlass().ClearBorder().ClearInnerShadow();

    private static readonly ImmutableStyleProvider DefaultProvider = CreateDefaultProvider();
    private static readonly ImmutableStyleProvider GlassProvider = CreateGlassProvider();
    private static readonly ImmutableStyleProvider CompactProvider = CreateCompactProvider();

    private readonly FrameArena _probeArena = new();
    private readonly ComponentHost _probeHost = new();
    private readonly InvalidationProbeRoot _probeRoot = new();
    private readonly LaneAPerformanceProbe _perfProbe = new();
    private readonly ComponentId _probeRootId;
    private bool _disposed;

    private int _selectedProviderIndex = 1; // 0=Default, 1=Glass, 2=Compact, 3=Null fast-path
    private bool _simulateHover;
    private bool _simulateFocus;
    private bool _wrapCachedFragmentInEditor;
    private int _lastScopePlacementCount;
    private long _observedNoOpCount;
    private long _observedPaletteOnlyCount;
    private long _observedLayoutInvalidationCount;

    private CachedFragmentSlot? _unscopedSlot;
    private CachedFragmentSlot? _scopedSlot;
    private CleanStaticCard? _cleanSibling;

    /// <summary>Creates the interactive <c>A9a+A9b+A9c</c> showcase page and warms its isolated invalidation probe host.</summary>
    public LaneAShowcasePage()
    {
        _probeHost.AttachStyleProvider(GlassProvider, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
        _probeRootId = _probeHost.MountRoot(_probeRoot);
        StepProbeHost(recordLayout: true, recordRemeasure: true);
    }

    /// <summary>Currently selected provider slot (<c>0</c>=Default, <c>1</c>=Glass, <c>2</c>=Compact, <c>3</c>=Null).</summary>
    public int SelectedProviderIndex => _selectedProviderIndex;

    /// <summary>True when simulated <see cref="StyleConditionFlags.Hover"/> is active.</summary>
    public bool SimulateHover => _simulateHover;

    /// <summary>True when simulated <see cref="StyleConditionFlags.Focus"/> is active.</summary>
    public bool SimulateFocus => _simulateFocus;

    /// <summary>True when the movable cached fragment slot is wrapped inside <c>@scope editor</c>.</summary>
    public bool WrapCachedFragmentInEditor => _wrapCachedFragmentInEditor;

    /// <summary>Number of distinct visual scope placements exercised during the most recent render.</summary>
    public int LastScopePlacementCount => _lastScopePlacementCount;

    /// <summary>Observed <see cref="StyleImpact.None"/> invalidation count triggered from the showcase.</summary>
    public long ObservedNoOpCount => _observedNoOpCount;

    /// <summary>Observed <see cref="StyleImpact.PaletteOnly"/> invalidation count triggered from the showcase.</summary>
    public long ObservedPaletteOnlyCount => _observedPaletteOnlyCount;

    /// <summary>Observed layout-changing invalidation count triggered from the showcase.</summary>
    public long ObservedLayoutInvalidationCount => _observedLayoutInvalidationCount;

    /// <summary>Most recent on-demand <c>A9c</c> 1,000-control micro-profile and fallback snapshot.</summary>
    public LaneAPerfSnapshot LastPerfSnapshot => _perfProbe.Snapshot;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _probeHost.Clear();
        _probeArena.Dispose();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        IStyleProvider? activeProvider = GetSelectedProvider();

        StyleConditionFlags conditions = StyleConditionFlags.None;
        if (_simulateHover)
        {
            conditions |= StyleConditionFlags.Hover;
        }

        if (_simulateFocus)
        {
            conditions |= StyleConditionFlags.Focus;
        }

        Ravia.Style rootStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 8f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in rootStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        RenderHeaderBar(ref b);
        RenderOracleRow(ref b, activeProvider, conditions);
        RenderContextAndInvalidationSection(ref b, activeProvider, conditions);
        RenderPerformanceAndFallbackSection(ref b);

        b.CloseCol();
    }

    private IStyleProvider? GetSelectedProvider() => _selectedProviderIndex switch
    {
        0 => DefaultProvider,
        1 => GlassProvider,
        2 => CompactProvider,
        _ => null,
    };

    private void StepProbeHost(bool recordLayout, bool recordRemeasure)
    {
        if (_disposed)
        {
            return;
        }

        InteractionSnapshot snap = default;
        _probeHost.BeginRenderFrame();
        FrameBuilder fb = _probeArena.BeginFrame(400f, 200f, 1f, in snap, _probeHost);
        _probeHost.RenderRoot(ref fb, _probeRootId);
        _probeHost.PruneUnvisitedChildren();
        _ = _probeHost.ConsumeStyleInvalidationWork();
        if (recordLayout)
        {
            _probeHost.RecordLayoutSolve(textRemeasured: recordRemeasure);
        }

        _probeHost.RecordPaintPass();
    }

    private void RenderHeaderBar(ref FrameBuilder b)
    {
        Ravia.Style row = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 6f,
        };
        _ = b.OpenRow(in row, stableKey: 10u);

        Ravia.Style title = Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in title, "A9a+A9b Style Context, Scope Checkpoints & Selective Invalidation (0 B GC)"u8, stableKey: 11u);

        Ravia.Style controls = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            GapColumn = 4f,
        };
        _ = b.OpenRow(in controls, stableKey: 12u);

        RenderToggleChip(ref b, "Default"u8, _selectedProviderIndex == 0, ProviderKeyBase + 0u, 150u);
        RenderToggleChip(ref b, "Glass"u8, _selectedProviderIndex == 1, ProviderKeyBase + 1u, 151u);
        RenderToggleChip(ref b, "Compact"u8, _selectedProviderIndex == 2, ProviderKeyBase + 2u, 152u);
        RenderToggleChip(ref b, "Null"u8, _selectedProviderIndex == 3, ProviderKeyBase + 3u, 153u);
        RenderToggleChip(ref b, "hover:"u8, _simulateHover, HoverToggleKey, 250u);
        RenderToggleChip(ref b, "focus:"u8, _simulateFocus, FocusToggleKey, 251u);

        b.CloseRow();
        b.CloseRow();
    }

    private static void RenderToggleChip(
        ref FrameBuilder b,
        ReadOnlySpan<byte> labelUtf8,
        bool active,
        uint buttonKey,
        uint textKey)
    {
        Ravia.Style btn = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = Edges.Symmetric(4f, 7f),
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.Surface),
        };
        _ = b.OpenButton(
            in btn,
            componentId: b.OwnerId.Value,
            stableKey: buttonKey,
            interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);

        Ravia.Style txt = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in txt, labelUtf8, stableKey: textKey);
        b.CloseButton();
    }

    private static void RenderOracleRow(ref FrameBuilder b, IStyleProvider? provider, StyleConditionFlags conditions)
    {
        bool isGlass = provider?.Id == M16FakeStyleProviders.GlassId && Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        Ravia.Style card = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 6f,
            Padding = Edges.All(8f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = isGlass
                ? ColorToken.FromThemeOpacity(ThemeColorId.Surface, 36)
                : ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in card, stableKey: 20u);

        Ravia.Style heading = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in heading, "T2 Cascade & Exact Clears (base / primary / p-4+px-5 / editor+px-5 / border-0+glass-none / +shadow-inner-none)"u8, stableKey: 21u);

        Ravia.Style row = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in row, stableKey: 22u);

        StyleScopeChain noneScope = StyleScopeChain.Empty;
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(EditorScope);

        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, StyleOverride.None, StyleOverride.None, "Cancel"u8, 30u, 31u);
        RenderStyledButton(ref b, provider, PrimaryVariant, in noneScope, conditions, StyleOverride.None, StyleOverride.None, "Save"u8, 32u, 33u);
        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, in PaddingAll16, in PaddingX20, "Settings (px-5)"u8, 34u, 35u);
        RenderStyledButton(ref b, provider, PrimaryVariant, in editorScope, conditions, StyleOverride.None, in PaddingX20, "Apply (editor)"u8, 36u, 37u);
        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, StyleOverride.None, in ClearGlassAndBorder, "border-0+glass-none"u8, 50u, 51u, SurfaceClass);
        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, StyleOverride.None, in ClearGlassBorderInner, "+inner-none"u8, 52u, 53u, SurfaceClass);

        b.CloseRow();
        b.CloseCol();
    }

    private void RenderContextAndInvalidationSection(ref FrameBuilder b, IStyleProvider? provider, StyleConditionFlags conditions)
    {
        bool isGlass = provider?.Id == M16FakeStyleProviders.GlassId && Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        Ravia.Style card = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 8f,
            Padding = Edges.All(8f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = isGlass
                ? ColorToken.FromThemeOpacity(ThemeColorId.Surface, 42)
                : ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in card, stableKey: 40u);

        // Action row for A9b scope & invalidation triggers.
        Ravia.Style actionRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in actionRow, stableKey: 41u);

        Ravia.Style heading = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in heading, "A9b Cached Fragment Placement, Deferred Overlay Scope & Selective Invalidation"u8, stableKey: 42u);

        Ravia.Style triggerRow = Ravia.Style.Default with { Direction = FlexDirection.Row, GapColumn = 5f };
        _ = b.OpenRow(in triggerRow, stableKey: 43u);
        RenderToggleChip(ref b, "Toggle @scope"u8, _wrapCachedFragmentInEditor, ScopeToggleKey, 350u);
        RenderToggleChip(ref b, "Inv: None"u8, false, NoOpTriggerKey, 351u);
        RenderToggleChip(ref b, "Inv: PaletteOnly"u8, false, PaletteOnlyTriggerKey, 352u);
        RenderToggleChip(ref b, "Inv: Layout"u8, false, LayoutSwitchTriggerKey, 353u);
        b.CloseRow();
        b.CloseRow();

        // Cached fragment placed at two different visual scopes + clean sibling + deferred overlay isolation.
        Ravia.Style demoRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
        };
        _ = b.OpenRow(in demoRow, stableKey: 44u);

        // 1. Clean unstyled sibling (ReadsStyle == false): hits memoization across style switches!
        if (!b.TryGetChild(b.OwnerId, 400u, 400u, out CleanStaticCard? clean, out ComponentId cleanId))
        {
            clean = new CleanStaticCard();
            cleanId = b.MountChild(b.OwnerId, 400u, 400u, clean);
        }

        _cleanSibling = clean;
        b.RenderChild(clean, cleanId, paramsChanged: false);

        // 2. Cached fragment host #1 (movable between unscoped and @scope editor).
        var movableFrag = new RenderFragment(this, b.OwnerId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
        {
            _ = fb.Button("Cached Slot A"u8, key: 410u, in PaddingX20, PrimaryVariant);
        });
        StyleScopeChain capturedOrigin;
        using (StyleScopeHandle h = _wrapCachedFragmentInEditor ? b.PushStyleScope(EditorScope) : default)
        {
            if (!b.TryGetChild(b.OwnerId, 401u, 401u, out CachedFragmentSlot? slotA, out ComponentId slotAId))
            {
                slotA = new CachedFragmentSlot { ChildContent = movableFrag };
                slotAId = b.MountChild(b.OwnerId, 401u, 401u, slotA);
            }

            _unscopedSlot = slotA;
            b.RenderChild(slotA, slotAId, paramsChanged: false);
            capturedOrigin = b.CaptureStyleScopeChain();
        }

        // 3. Cached fragment host #2 (permanently placed inside @scope editor).
        var editorFrag = new RenderFragment(this, b.OwnerId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
        {
            _ = fb.Button("Cached Slot B (editor)"u8, key: 411u, in PaddingX20, PrimaryVariant);
        });
        using (StyleScopeHandle editor = b.PushStyleScope(EditorScope))
        {
            if (!b.TryGetChild(b.OwnerId, 402u, 402u, out CachedFragmentSlot? slotB, out ComponentId slotBId))
            {
                slotB = new CachedFragmentSlot { ChildContent = editorFrag };
                slotBId = b.MountChild(b.OwnerId, 402u, 402u, slotB);
            }

            _scopedSlot = slotB;
            b.RenderChild(slotB, slotBId, paramsChanged: false);
        }

        // 4. Deferred overlay rendered inside PortalScope but restoring ONLY capturedOrigin!
        using (StyleScopeHandle portal = b.PushStyleScope(PortalScope))
        using (StyleScopeHandle isolated = b.EnterStyleScopeChain(in capturedOrigin))
        {
            _ = b.Button("Deferred Overlay"u8, key: 412u, in PaddingX20, PrimaryVariant);
        }

        _lastScopePlacementCount = 2;
        b.CloseRow();

        // Live zero-GC telemetry readout from the isolated A9b invalidation probe host + live slots.
        StyleInvalidationStats stats = _probeHost.StyleInvalidationStats;
        var probeCtx = new ComponentStyleContext(provider, ButtonTarget, StyleVariantId.None, false, conditions, StyleBreakpointBucket.None, StyleScopeChain.Empty);
        StyleOverride sample = probeCtx.ResolveRoot(in PaddingAll16, in PaddingX20, StyleClassId.None, out _);
        Ravia.Style meta = Ravia.Style.Default with { FontSize = 12.5f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(
            in meta,
            $"CacheHits:{stats.SubtreeCacheHits} Rebuilds:{stats.SubtreeRebuilds} ScopeMiss:{stats.StyleScopeInvalidationMisses} VerMiss:{stats.StyleVersionInvalidationMisses} | Clean:{_cleanSibling?.RenderCount ?? 0} SlotA:{_unscopedSlot?.RenderCount ?? 0} SlotB:{_scopedSlot?.RenderCount ?? 0}",
            stableKey: 60u);
        _ = b.Text(
            in meta,
            $"NoOp:{stats.NoOpInvalidations} PaletteOnly:{stats.PaletteOnlyInvalidations} LayoutInv:{stats.LayoutInvalidations} | Remeasures:{stats.TextRemeasures} LayoutSolves:{stats.LayoutSolves} Paints:{stats.PaintPasses} | px-5 T:{sample.Values.Padding.Top:F0} L:{sample.Values.Padding.Left:F0}",
            stableKey: 61u);

        b.CloseCol();
    }

    private void RenderPerformanceAndFallbackSection(ref FrameBuilder b)
    {
        Ravia.Style card = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 5f,
            Padding = Edges.Symmetric(6f, 8f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in card, stableKey: 70u);

        Ravia.Style headerRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in headerRow, stableKey: 71u);

        Ravia.Style heading = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in heading, "A9c Style Performance (1k Controls, Repeated Switches & Reduced-Effects Fallbacks)"u8, stableKey: 72u);

        Ravia.Style triggers = Ravia.Style.Default with { Direction = FlexDirection.Row, GapColumn = 5f };
        _ = b.OpenRow(in triggers, stableKey: 73u);
        RenderToggleChip(ref b, "Run 1k Bench"u8, _perfProbe.Snapshot.HasRun, RunBenchTriggerKey, 550u);
        RenderToggleChip(ref b, "Red.Transp"u8, _perfProbe.ReducedTransparency, ReducedTransparencyToggleKey, 551u);
        RenderToggleChip(ref b, "HighContrast"u8, _perfProbe.HighContrast, HighContrastToggleKey, 552u);
        b.CloseRow();
        b.CloseRow();

        LaneAPerfSnapshot perf = _perfProbe.Snapshot;
        Ravia.Style meta = Ravia.Style.Default with { FontSize = 12.5f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        if (perf.HasRun)
        {
            _ = b.Text(
                in meta,
                $"Run#{perf.RunCount} | NoStyle:{perf.NoStylesheetMs:F3}ms Palette:{perf.PaletteOnlyMs:F4}ms Sw256:{perf.Switch256Ms:F3}ms Sw1k:{perf.Switch1000Ms:F3}ms | GC:{perf.LastGcBytes}B FX:{perf.SaturatedFxCount}/256",
                stableKey: 74u);
        }
        else
        {
            _ = b.Text(
                in meta,
                "Bench idle (click Run 1k Bench) | Ceilings p95: NoStyle<=2.50ms Palette<=0.10ms Sw256<=1.25ms Sw1k<=3.50ms | GC:0B"u8,
                stableKey: 74u);
        }

        ReadOnlySpan<byte> fallbackLabel = perf.HighContrastActive
            ? "Fallback: HighContrast (opaque 255 / 0 blur passes)"u8
            : perf.ReducedTransparencyActive
                ? "Fallback: ReducedTransparency (solid >=240 / 0 blur passes)"u8
                : "Fallback: Standard GPU/WebGPU (16 blur cap, 256 FX cap)"u8;
        _ = b.Text(in meta, fallbackLabel, stableKey: 75u);

        b.CloseCol();
    }

    private static void RenderStyledButton(
        ref FrameBuilder b,
        IStyleProvider? provider,
        StyleVariantId variant,
        in StyleScopeChain scopes,
        StyleConditionFlags conditions,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        ReadOnlySpan<byte> labelUtf8,
        uint btnKey,
        uint txtKey,
        StyleClassId publicClass = default)
    {
        var ctx = new ComponentStyleContext(provider, ButtonTarget, variant, false, conditions, StyleBreakpointBucket.None, in scopes);
        StyleOverride resolved = ctx.ResolveRoot(in visualDefaults, in localOverride, publicClass, out _);
        Ravia.Style style = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint idx = b.OpenButton(in style, componentId: b.OwnerId.Value, stableKey: btnKey);
        b.ApplyStyleChannels(idx, in resolved);
        Ravia.Style txtStyle = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            TextColor = style.TextColor,
        };
        _ = b.Text(in txtStyle, labelUtf8, stableKey: txtKey);
        b.CloseButton();
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        uint key = e.StableKey;
        if (key >= ProviderKeyBase && key < ProviderKeyBase + 4u)
        {
            _selectedProviderIndex = (int)(key - ProviderKeyBase);
            _probeHost.AttachStyleProvider(GetSelectedProvider(), StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            StepProbeHost(recordLayout: true, recordRemeasure: true);
            StateHasChanged();
            return;
        }

        if (key == HoverToggleKey)
        {
            _simulateHover = !_simulateHover;
            StateHasChanged();
            return;
        }

        if (key == FocusToggleKey)
        {
            _simulateFocus = !_simulateFocus;
            StateHasChanged();
            return;
        }

        if (key == ScopeToggleKey)
        {
            _wrapCachedFragmentInEditor = !_wrapCachedFragmentInEditor;
            _probeRoot.WrapInEditor = _wrapCachedFragmentInEditor;
            StepProbeHost(recordLayout: true, recordRemeasure: false);
            StateHasChanged();
            return;
        }

        if (key == NoOpTriggerKey)
        {
            _probeHost.InvalidateStyles(_probeHost.StyleVersion, StyleImpact.None);
            _observedNoOpCount = _probeHost.StyleInvalidationStats.NoOpInvalidations;
            StateHasChanged();
            return;
        }

        if (key == PaletteOnlyTriggerKey)
        {
            _probeHost.InvalidateStyles(_probeHost.StyleVersion + 1u, StyleImpact.PaletteOnly);
            _probeHost.CompletePaletteOnlyRedraw();
            _observedPaletteOnlyCount = _probeHost.StyleInvalidationStats.PaletteOnlyInvalidations;
            StateHasChanged();
            return;
        }

        if (key == LayoutSwitchTriggerKey)
        {
            _selectedProviderIndex = _selectedProviderIndex == 1 ? 2 : 1;
            _probeHost.AttachStyleProvider(GetSelectedProvider(), StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            StepProbeHost(recordLayout: true, recordRemeasure: true);
            _observedLayoutInvalidationCount = _probeHost.StyleInvalidationStats.LayoutInvalidations;
            StateHasChanged();
            return;
        }

        if (key == RunBenchTriggerKey)
        {
            if (!_disposed)
            {
                _perfProbe.RunMicroBenchmark(_probeArena, GlassProvider, CompactProvider);
                StepProbeHost(recordLayout: false, recordRemeasure: false);
            }

            StateHasChanged();
            return;
        }

        if (key == ReducedTransparencyToggleKey)
        {
            _perfProbe.ToggleReducedTransparency();
            StateHasChanged();
            return;
        }

        if (key == HighContrastToggleKey)
        {
            _perfProbe.ToggleHighContrast();
            StateHasChanged();
        }
    }

    private sealed class InvalidationProbeRoot : RaviaComponent
    {
        public bool WrapInEditor { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default, componentId: b.OwnerId.Value, stableKey: 1u);

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out CleanStaticCard? clean, out ComponentId cleanId))
            {
                clean = new CleanStaticCard();
                cleanId = b.MountChild(b.OwnerId, 1u, 1u, clean);
            }

            b.RenderChild(clean, cleanId, paramsChanged: false);

            var frag = new RenderFragment(this, b.OwnerId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            {
                _ = fb.Button("Probe"u8, key: 10u, in PaddingX20, PrimaryVariant);
            });

            using (StyleScopeHandle h = WrapInEditor ? b.PushStyleScope(EditorScope) : default)
            {
                if (!b.TryGetChild(b.OwnerId, 2u, 2u, out CachedFragmentSlot? slot, out ComponentId slotId))
                {
                    slot = new CachedFragmentSlot { ChildContent = frag };
                    slotId = b.MountChild(b.OwnerId, 2u, 2u, slot);
                }

                b.RenderChild(slot, slotId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class CleanStaticCard : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Ravia.Style box = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Padding = Edges.Symmetric(6f, 10f),
                BorderRadius = Corners.All(6f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenRow(in box, componentId: b.OwnerId.Value, stableKey: 1u);
            Ravia.Style txt = Ravia.Style.Default with { FontSize = 12.5f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
            _ = b.Text(in txt, "Unstyled Sibling (Memo)"u8, stableKey: 2u);
            b.CloseRow();
        }
    }

    private sealed class CachedFragmentSlot : RaviaComponent
    {
        public RenderFragment ChildContent { get; set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Ravia.Style col = Ravia.Style.Default with { Direction = FlexDirection.Row };
            _ = b.OpenRow(in col, componentId: b.OwnerId.Value, stableKey: 1u);
            ChildContent.Invoke(ref b);
            b.CloseRow();
        }
    }

    private static ImmutableStyleProvider CreateDefaultProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(1f).WithBorderRadius(Corners.All(8f));
        return ImmutableStyleProvider.Create(
            DesignSystemId.Default,
            "Default",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), StyleOverride.Empty.WithPadding(8f, 16f).WithBorderWidth(1f).WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle)).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(6f, 12f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Focus), StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.FocusRing))),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
            ]);
    }

    private static ImmutableStyleProvider CreateGlassProvider()
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithBackdropBlur(12f)
            .WithBackdropSaturation(1.35f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: false)
            .WithLiquidGlass(18f, 0.55f, 0.28f, 0.78f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF48u)))
            .WithBackground(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong));

        return ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Glass"),
            "Glass",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), StyleOverride.Merge(in glassSurface, StyleOverride.Empty.WithPadding(8f, 16f).WithBorderRadius(Corners.All(12f)).WithMinWidth(Dimension.Px(96f)).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)))),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(4f, 8f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Focus), StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.FocusRing))),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface),
            ]);
    }

    private static ImmutableStyleProvider CreateCompactProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(0f);
        return ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Compact"),
            "Compact",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), StyleOverride.Empty.WithPadding(4f, 8f).WithWidth(Dimension.Px(120f)).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(2f, 6f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Focus), StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.FocusRing))),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
            ]);
    }
}
