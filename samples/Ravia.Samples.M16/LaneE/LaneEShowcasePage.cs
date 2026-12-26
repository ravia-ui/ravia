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
    private bool _stripDebugMetadata;

    /// <summary>Creates the interactive <c>E9a</c> Effective Style Inspector showcase page.</summary>
    public LaneEShowcasePage()
    {
        RebuildInspectorSummaryCache();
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

    /// <summary>True when simulated Release stripped-debug mode is active.</summary>
    public bool StripDebugMetadata => _stripDebugMetadata;

    /// <summary>Number of pre-formatted UTF-8 inspector summary lines currently cached.</summary>
    public int CachedLineCount => _cachedLineCount;

    /// <summary>Updates requested and effective color scheme from the hosting shell without allocating on unchanged frames.</summary>
    public bool SyncShellAppearance(ColorScheme requestedScheme, SystemColorScheme effectiveScheme)
    {
        if (_requestedColorScheme == requestedScheme && _effectiveColorScheme == effectiveScheme)
        {
            return false;
        }

        _requestedColorScheme = requestedScheme;
        _effectiveColorScheme = effectiveScheme;
        RebuildInspectorSummaryCache();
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
            GapRow = 8f,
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
            RebuildInspectorSummaryCache();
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
            RebuildInspectorSummaryCache();
        }
    }

    private ImmutableStyleProvider GetActiveInspectorProvider()
    {
        ImmutableStyleProvider[] table = _stripDebugMetadata ? ProvidersNoDebug : ProvidersWithDebug;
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
        RenderChip(ref b, "StripDebug"u8, _stripDebugMetadata, ToggleStripDebugKey, 259u);
        b.CloseRow();
    }

    private void RenderPreviewAndInspector(ref FrameBuilder b)
    {
        bool isGlassPreview = _selectedSystemIndex == 1 && !_simulateReducedTransparencyCpu && Shared.M16ShowcaseShell.IsGlassVisuallyEnabled(ref b);
        Ravia.Style previewCard = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            Padding = Edges.Symmetric(8f, 10f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = isGlassPreview
                ? ColorToken.FromThemeOpacity(ThemeColorId.Surface, 34)
                : ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenRow(in previewCard, stableKey: 20u);

        Ravia.Style previewLabel = Ravia.Style.Default with
        {
            FontSize = 13f,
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
        Ravia.Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
        uint previewIdx = b.OpenButton(in btnStyle, componentId: b.OwnerId.Value, stableKey: 300u);
        b.ApplyStyleChannels(previewIdx, in resolved);
        Ravia.Style btnTxt = Ravia.Style.Default with { FontSize = 14f, TextColor = btnStyle.TextColor };
        _ = b.Text(in btnTxt, "Inspected Button"u8, stableKey: 301u);
        b.CloseButton();
        b.CloseRow();

        Ravia.Style inspectorCard = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 3f,
            Padding = Edges.All(8f),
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
            FontSize = 12.5f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        Ravia.Style secondaryLineStyle = Ravia.Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };

        int count = _cachedLineCount;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> utf8 = _lineBuffers[i].AsSpan(0, _lineLengths[i]);
            if (_lineIsPrimary[i])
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
                _selectedSystemIndex = 0;
                break;
            case SystemGlassKey:
                _selectedSystemIndex = 1;
                break;
            case SystemCompactKey:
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
            case ToggleStripDebugKey:
                _stripDebugMetadata = !_stripDebugMetadata;
                break;
            default:
                changed = false;
                break;
        }

        if (changed)
        {
            RebuildInspectorSummaryCache();
            StateHasChanged();
        }
    }
}
