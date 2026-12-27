using Acme.Controls;

namespace Ravia.Samples.M16.LaneE;

/// <summary>
/// Interactive Wave 9C Lane E (<c>E9a</c> / <c>M16i</c>) Effective Style Inspector showcase page
/// rendered inside <c>M16ShowcaseShell</c>'s <c>904 × 470</c> content area with <c>0 B</c> steady-state GC.
/// </summary>
public sealed partial class LaneEShowcasePage : RaviaComponent
{
    /// <summary>Button key selecting the <c>Default</c> design system.</summary>
    public const uint SystemDefaultKey = 100u;

    /// <summary>Button key selecting the <c>Glass</c> design system.</summary>
    public const uint SystemGlassKey = 101u;

    /// <summary>Button key selecting the <c>Compact</c> design system.</summary>
    public const uint SystemCompactKey = 102u;

    /// <summary>Toggle key enabling or disabling <c>@scope editor</c>.</summary>
    public const uint ToggleEditorScopeKey = 200u;

    /// <summary>Toggle key enabling or disabling <c>Variant="primary"</c>.</summary>
    public const uint TogglePrimaryVariantKey = 201u;

    /// <summary>Toggle key enabling or disabling local <c>px-5</c>.</summary>
    public const uint TogglePx5Key = 202u;

    /// <summary>Toggle key enabling or disabling local <c>backdrop-glass-none border-0</c>.</summary>
    public const uint ToggleClearGlassBorderKey = 203u;

    /// <summary>Toggle key enabling or disabling local <c>shadow-inner-none</c>.</summary>
    public const uint ToggleClearInnerShadowKey = 204u;

    /// <summary>Toggle key enabling or disabling <c>Unstyled="true"</c>.</summary>
    public const uint ToggleUnstyledKey = 205u;

    /// <summary>Toggle key simulating <c>hover:</c> state.</summary>
    public const uint ToggleHoverKey = 206u;

    /// <summary>Toggle key simulating keyboard <c>focus:</c> state.</summary>
    public const uint ToggleFocusKey = 207u;

    /// <summary>Toggle key simulating CPU / reduced-transparency safety fallback.</summary>
    public const uint ToggleReducedTranspCpuKey = 208u;

    /// <summary>Toggle key simulating Release builds with stripped debug metadata.</summary>
    public const uint ToggleStripDebugKey = 209u;

    private DesignSystemId _lastObservedHostProviderId;
    private ColorScheme _requestedColorScheme = ColorScheme.System;
    private SystemColorScheme _effectiveColorScheme = SystemColorScheme.Dark;
    private int _selectedSystemIndex = 1; // 0=Default, 1=Glass, 2=Compact
    private bool _useEditorScope;
    private bool _usePrimaryVariant;
    private bool _useLocalPx5;
    private bool _useClearGlassAndBorder;
    private bool _useClearInnerShadow;
    private bool _useUnstyled;
    private bool _simulateHover;
    private bool _simulateFocus;
    private bool _simulateReducedTransparencyCpu;
#if DEBUG || RAVIA_DIAGNOSTICS
    private bool _stripDebugMetadata;
#else
    private readonly bool _stripDebugMetadata = true;
#endif

    /// <summary>Creates the interactive <c>E9a</c> Effective Style Inspector showcase page.</summary>
    public LaneEShowcasePage()
    {
        _inspectorLines = new byte[MaxInspectorLines][];
        for (int i = 0; i < MaxInspectorLines; i++)
        {
            _inspectorLines[i] = new byte[LineBufferCapacityBytes];
        }

        _inspectorLineLengths = new int[MaxInspectorLines];
        _inspectorLineIsPrimary = new bool[MaxInspectorLines];
        _scratchLayers = new InspectorLayer[MaxInspectorLayers];
        RefreshInspectorSummaryCacheIfNeeded();
    }

    /// <summary>Selected design system slot (<c>0</c>=Default, <c>1</c>=Glass, <c>2</c>=Compact).</summary>
    public int SelectedSystemIndex => _selectedSystemIndex;

    /// <summary>True when <c>@scope editor</c> is active.</summary>
    public bool UseEditorScope => _useEditorScope;

    /// <summary>True when <c>Variant="primary"</c> is active.</summary>
    public bool UsePrimaryVariant => _usePrimaryVariant;

    /// <summary>True when local <c>px-5</c> override is active.</summary>
    public bool UseLocalPx5 => _useLocalPx5;

    /// <summary>True when local <c>backdrop-glass-none border-0</c> clear is active.</summary>
    public bool UseClearGlassAndBorder => _useClearGlassAndBorder;

    /// <summary>True when local <c>shadow-inner-none</c> clear is active.</summary>
    public bool UseClearInnerShadow => _useClearInnerShadow;

    /// <summary>True when <c>Unstyled="true"</c> is active.</summary>
    public bool UseUnstyled => _useUnstyled;

    /// <summary>True when simulated or Release stripped-debug mode is active.</summary>
    public bool StripDebugMetadata => _stripDebugMetadata;

    /// <summary>Active style provider used by the Effective Style Inspector readout.</summary>
    public ImmutableStyleProvider ActiveInspectorProvider => GetActiveInspectorProvider();

    /// <summary>True when the active inspector provider carries compile-time debug metadata.</summary>
    public bool EffectiveHasDebugMetadata => GetActiveInspectorProvider().HasDebugMetadata;

    /// <summary>Number of pre-formatted UTF-8 inspector summary lines currently cached.</summary>
    public int CachedLineCount => _inspectorLineCount;

    /// <summary>Returns the pre-formatted UTF-8 bytes of cached inspector line <paramref name="index"/> (<c>0 B</c> GC).</summary>
    public ReadOnlySpan<byte> GetCachedInspectorLineUtf8(int index) =>
        _inspectorLines[index].AsSpan(0, _inspectorLineLengths[index]);

    /// <summary>Updates requested and effective color scheme from the hosting shell without allocating on unchanged frames.</summary>
    public bool SyncShellAppearance(ColorScheme requestedScheme, SystemColorScheme effectiveScheme)
    {
        if (_requestedColorScheme == requestedScheme && _effectiveColorScheme == effectiveScheme)
        {
            return false;
        }

        _requestedColorScheme = requestedScheme;
        _effectiveColorScheme = effectiveScheme;
        RefreshInspectorSummaryCacheIfNeeded();
        return true;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        SyncFromLiveAppearanceIfChanged(ref b);
        SyncFromHostProviderIfChanged(b.ActiveStyleProvider);

        Ravia.Style root = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 6f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in root, componentId: b.OwnerId.Value, stableKey: 1u);

        RenderControlsBar(ref b);
        RenderPreviewAndInspector(ref b);

        b.CloseCol();
    }

    private void SyncFromLiveAppearanceIfChanged(ref FrameBuilder b)
    {
        if (!b.TryReadCascadingValue(name: null, out IAppearanceService? liveAppearance) || liveAppearance is null)
        {
            return;
        }

        AppearanceSnapshot snap = liveAppearance.Current;
        if (_requestedColorScheme != snap.RequestedColorScheme ||
            _effectiveColorScheme != snap.EffectiveColorScheme)
        {
            _requestedColorScheme = snap.RequestedColorScheme;
            _effectiveColorScheme = snap.EffectiveColorScheme;
            RefreshInspectorSummaryCacheIfNeeded();
        }
    }

    private void SyncFromHostProviderIfChanged(IStyleProvider? hostProvider)
    {
        if (hostProvider is null)
        {
            return;
        }

        DesignSystemId hostId = hostProvider.Id;
        if (hostId == _lastObservedHostProviderId)
        {
            return;
        }

        _lastObservedHostProviderId = hostId;
        int mapped = hostId == DesignSystemId.Default
            ? 0
            : hostId == M16FakeStyleProviders.GlassId
                ? 1
                : hostId == M16FakeStyleProviders.CompactId
                    ? 2
                    : _selectedSystemIndex;
        if (mapped != _selectedSystemIndex)
        {
            _selectedSystemIndex = mapped;
            RefreshInspectorSummaryCacheIfNeeded();
        }
    }

    private ImmutableStyleProvider GetActiveInspectorProvider()
    {
#if DEBUG || RAVIA_DIAGNOSTICS
        ImmutableStyleProvider[] table = _stripDebugMetadata ? ProvidersNoDebug : ProvidersWithDebug;
#else
        ImmutableStyleProvider[] table = ProvidersNoDebug;
#endif
        return table[Math.Clamp(_selectedSystemIndex, 0, table.Length - 1)];
    }

    private StyleOverride BuildLocalOverride()
    {
        StyleOverride local = StyleOverride.None;
        if (_useLocalPx5)
        {
            local = StyleOverride.Merge(in local, in PaddingX20);
        }

        if (_useClearGlassAndBorder)
        {
            local = StyleOverride.Merge(in local, in ClearGlassAndBorder);
        }

        if (_useClearInnerShadow)
        {
            local = StyleOverride.Merge(in local, in ClearInnerShadowOnly);
        }

        return local;
    }

    private void RenderControlsBar(ref FrameBuilder b)
    {
        Ravia.Style topRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 6f,
        };
        _ = b.OpenRow(in topRow, stableKey: 10u);

        Ravia.Style title = Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in title, "E9a Effective Style Inspector — Winning / Discarded Layers, Scope & Lazy Debug Metadata"u8, stableKey: 11u);

        Ravia.Style sysRow = Ravia.Style.Default with { Direction = FlexDirection.Row, GapColumn = 4f };
        _ = b.OpenRow(in sysRow, stableKey: 12u);
        RenderChip(ref b, "Default"u8, _selectedSystemIndex == 0, SystemDefaultKey, 150u);
        RenderChip(ref b, "Glass"u8, _selectedSystemIndex == 1, SystemGlassKey, 151u);
        RenderChip(ref b, "Compact"u8, _selectedSystemIndex == 2, SystemCompactKey, 152u);
        b.CloseRow();
        b.CloseRow();

        Ravia.Style toggleRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            FlexWrap = FlexWrap.Wrap,
            GapColumn = 4f,
            GapRow = 4f,
        };
        _ = b.OpenRow(in toggleRow, stableKey: 14u);
        RenderChip(ref b, "@scope editor"u8, _useEditorScope, ToggleEditorScopeKey, 250u);
        RenderChip(ref b, "primary"u8, _usePrimaryVariant, TogglePrimaryVariantKey, 251u);
        RenderChip(ref b, "px-5"u8, _useLocalPx5, TogglePx5Key, 252u);
        RenderChip(ref b, "border-0+glass-none"u8, _useClearGlassAndBorder, ToggleClearGlassBorderKey, 253u);
        RenderChip(ref b, "+inner-none"u8, _useClearInnerShadow, ToggleClearInnerShadowKey, 254u);
        RenderChip(ref b, "Unstyled"u8, _useUnstyled, ToggleUnstyledKey, 255u);
        RenderChip(ref b, "hover:"u8, _simulateHover, ToggleHoverKey, 256u);
        RenderChip(ref b, "focus:"u8, _simulateFocus, ToggleFocusKey, 257u);
        RenderChip(ref b, "CPU/RedTransp"u8, _simulateReducedTransparencyCpu, ToggleReducedTranspCpuKey, 258u);
#if DEBUG || RAVIA_DIAGNOSTICS
        RenderChip(ref b, "StripDebug"u8, _stripDebugMetadata, ToggleStripDebugKey, 259u);
#else
        RenderStatusPill(ref b, "Release (No DebugMeta)"u8, ToggleStripDebugKey, 259u);
#endif
        b.CloseRow();
    }

    private void RenderPreviewAndInspector(ref FrameBuilder b)
    {
        bool isGlassPreview = _selectedSystemIndex == 1 && !_simulateReducedTransparencyCpu && Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        RenderTokenAdoptionStrip(ref b, isGlassPreview);

        SystemTokenSpec activeTokens = ActiveTokenSpec;
        Ravia.Style previewCard = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = activeTokens.SpacingToolbar,
            Padding = Edges.Symmetric(6f, 10f),
            BorderRadius = Corners.All(activeTokens.RadiusCard),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = isGlassPreview
                ? ColorToken.FromThemeOpacity(ThemeColorId.Surface, 34)
                : ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenRow(in previewCard, stableKey: 20u);

        Ravia.Style previewLabel = Ravia.Style.Default with
        {
            FontSize = activeTokens.FontSizeBody,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in previewLabel, "Inspected Target (<Button>)"u8, stableKey: 21u);

        ImmutableStyleProvider provider = GetActiveInspectorProvider();
        StyleScopeChain scopes = _useEditorScope ? StyleScopeChain.Empty.Push(EditorScope) : StyleScopeChain.Empty;
        StyleVariantId variant = _usePrimaryVariant ? PrimaryVariant : StyleVariantId.None;
        StyleConditionFlags conditions = StyleConditionFlags.None;
        if (_simulateHover)
        {
            conditions |= StyleConditionFlags.Hover;
        }

        if (_simulateFocus)
        {
            conditions |= StyleConditionFlags.Focus;
        }

        StyleOverride local = BuildLocalOverride();
        var ctx = new ComponentStyleContext(provider, ButtonTarget, variant, _useUnstyled, conditions, StyleBreakpointBucket.None, in scopes);
        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in local, StyleClassId.None, out _);
        ThemePalette activePalette = GetActivePalette(provider);
        SafetyDegradationResult safety = EvaluateSafetyDegradation(in resolved, in activePalette);
        StyleOverride previewResolved = ApplySafetyDegradation(in resolved, in safety);
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in previewResolved);
        btnStyle = btnStyle with
        {
            Background = ResolveCustomSlotTokenIfNeeded(btnStyle.Background, in activePalette),
            TextColor = ResolveCustomSlotTokenIfNeeded(btnStyle.TextColor, in activePalette),
        };
        uint previewIdx = b.OpenButton(in btnStyle, componentId: b.OwnerId.Value, stableKey: 300u);
        b.ApplyStyleChannels(previewIdx, in previewResolved);
        Ravia.Style btnTxt = Ravia.Style.Default with { FontSize = 14f, TextColor = btnStyle.TextColor };
        _ = b.Text(in btnTxt, "Inspected Button"u8, stableKey: 301u);
        b.CloseButton();
        b.CloseRow();

        Ravia.Style inspectorCard = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 2f,
            Padding = Edges.All(6f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = isGlassPreview
                ? ColorToken.FromThemeOpacity(ThemeColorId.Surface, 58)
                : ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in inspectorCard, stableKey: 30u);

        Ravia.Style primaryLineStyle = Ravia.Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        Ravia.Style secondaryLineStyle = Ravia.Style.Default with
        {
            FontSize = 11.5f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };

        int count = _inspectorLineCount;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> utf8 = _inspectorLines[i].AsSpan(0, _inspectorLineLengths[i]);
            if (_inspectorLineIsPrimary[i])
            {
                _ = b.Text(in primaryLineStyle, utf8, stableKey: 400u + (uint)i);
            }
            else
            {
                _ = b.Text(in secondaryLineStyle, utf8, stableKey: 400u + (uint)i);
            }
        }

        b.CloseCol();
    }

    private static void RenderChip(
        ref FrameBuilder b,
        ReadOnlySpan<byte> labelUtf8,
        bool active,
        uint btnKey,
        uint txtKey)
    {
        Ravia.Style btn = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = Edges.Symmetric(3f, 6f),
            BorderRadius = Corners.All(5f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.Surface),
        };
        _ = b.OpenButton(
            in btn,
            componentId: b.OwnerId.Value,
            stableKey: btnKey,
            interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);

        Ravia.Style txt = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in txt, labelUtf8, stableKey: txtKey);
        b.CloseButton();
    }

#if !(DEBUG || RAVIA_DIAGNOSTICS)
    private static void RenderStatusPill(
        ref FrameBuilder b,
        ReadOnlySpan<byte> labelUtf8,
        uint pillKey,
        uint txtKey)
    {
        Ravia.Style pill = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = Edges.Symmetric(3f, 6f),
            BorderRadius = Corners.All(5f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        _ = b.OpenBox(
            in pill,
            componentId: b.OwnerId.Value,
            stableKey: pillKey,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot);

        Ravia.Style txt = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in txt, labelUtf8, stableKey: txtKey);
        b.CloseBox();
    }
#endif

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        bool changed = true;
        switch (e.StableKey)
        {
            case SystemDefaultKey:
                changed = _selectedSystemIndex != 0;
                _selectedSystemIndex = 0;
                break;
            case SystemGlassKey:
                changed = _selectedSystemIndex != 1;
                _selectedSystemIndex = 1;
                break;
            case SystemCompactKey:
                changed = _selectedSystemIndex != 2;
                _selectedSystemIndex = 2;
                break;
            case ToggleEditorScopeKey:
                _useEditorScope = !_useEditorScope;
                break;
            case TogglePrimaryVariantKey:
                _usePrimaryVariant = !_usePrimaryVariant;
                break;
            case TogglePx5Key:
                _useLocalPx5 = !_useLocalPx5;
                break;
            case ToggleClearGlassBorderKey:
                _useClearGlassAndBorder = !_useClearGlassAndBorder;
                break;
            case ToggleClearInnerShadowKey:
                _useClearInnerShadow = !_useClearInnerShadow;
                break;
            case ToggleUnstyledKey:
                _useUnstyled = !_useUnstyled;
                break;
            case ToggleHoverKey:
                _simulateHover = !_simulateHover;
                break;
            case ToggleFocusKey:
                _simulateFocus = !_simulateFocus;
                break;
            case ToggleReducedTranspCpuKey:
                _simulateReducedTransparencyCpu = !_simulateReducedTransparencyCpu;
                break;
#if DEBUG || RAVIA_DIAGNOSTICS
            case ToggleStripDebugKey:
                _stripDebugMetadata = !_stripDebugMetadata;
                break;
#endif
            default:
                changed = false;
                break;
        }

        if (changed)
        {
            RefreshInspectorSummaryCacheIfNeeded();
            StateHasChanged();
        }
    }
}
