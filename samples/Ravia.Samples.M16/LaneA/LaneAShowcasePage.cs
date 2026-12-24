using Acme.Controls;

namespace Ravia.Samples.M16.LaneA;

/// <summary>
/// Interactive <c>M16a.1</c> (<c>A9a</c>) Typed Style Runtime showcase rendered inside
/// <c>M16ShowcaseShell</c>'s <c>904 × 470</c> content area with cached <see cref="ImmutableStyleProvider"/>
/// instances and <c>0 B</c> steady-state GC allocation.
/// </summary>
public sealed class LaneAShowcasePage : RaviaComponent
{
    private const uint ProviderKeyBase = 100u;
    private const uint HoverToggleKey = 200u;
    private const uint FocusToggleKey = 201u;

    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;

    private static readonly StyleOverride PaddingAll16 = StyleOverride.Empty.WithPadding(Edges.All(16f));
    private static readonly StyleOverride PaddingX20 = StyleOverride.Empty.WithPaddingX(20f);
    private static readonly StyleOverride ClearGlassAndBorder = StyleOverride.Empty.ClearBackdropGlass().ClearBorder();
    private static readonly StyleOverride ClearGlassBorderInner = StyleOverride.Empty.ClearBackdropGlass().ClearBorder().ClearInnerShadow();
    private static readonly StyleOverride NullFastPathLocal = StyleOverride.Empty.WithPadding(6f, 12f).WithBorderRadius(Corners.All(6f)).WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));

    private static readonly ImmutableStyleProvider DefaultProvider = CreateDefaultProvider();
    private static readonly ImmutableStyleProvider GlassProvider = CreateGlassProvider();
    private static readonly ImmutableStyleProvider CompactProvider = CreateCompactProvider();

    private int _selectedProviderIndex = 1; // 0=Default, 1=Glass, 2=Compact, 3=Null fast-path
    private bool _simulateHover;
    private bool _simulateFocus;

    /// <summary>Currently selected provider slot (<c>0</c>=Default, <c>1</c>=Glass, <c>2</c>=Compact, <c>3</c>=Null).</summary>
    public int SelectedProviderIndex => _selectedProviderIndex;

    /// <summary>True when simulated <see cref="StyleConditionFlags.Hover"/> is active.</summary>
    public bool SimulateHover => _simulateHover;

    /// <summary>True when simulated <see cref="StyleConditionFlags.Focus"/> is active.</summary>
    public bool SimulateFocus => _simulateFocus;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        IStyleProvider? activeProvider = _selectedProviderIndex switch
        {
            0 => DefaultProvider,
            1 => GlassProvider,
            2 => CompactProvider,
            _ => null,
        };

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
            GapRow = 10f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in rootStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        RenderHeaderBar(ref b);
        RenderOracleRow(ref b, activeProvider, conditions);
        RenderResetIsolationRow(ref b, activeProvider, conditions);

        b.CloseCol();
    }

    private void RenderHeaderBar(ref FrameBuilder b)
    {
        Ravia.Style row = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in row, stableKey: 10u);

        Ravia.Style title = Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in title, "A9a Typed Style Runtime (SoA ImmutableStyleProvider, 0 B GC)"u8, stableKey: 11u);

        Ravia.Style controls = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            GapColumn = 6f,
        };
        _ = b.OpenRow(in controls, stableKey: 12u);

        RenderToggleChip(ref b, "Default"u8, _selectedProviderIndex == 0, ProviderKeyBase + 0u, 150u);
        RenderToggleChip(ref b, "Glass"u8, _selectedProviderIndex == 1, ProviderKeyBase + 1u, 151u);
        RenderToggleChip(ref b, "Compact"u8, _selectedProviderIndex == 2, ProviderKeyBase + 2u, 152u);
        RenderToggleChip(ref b, "Null Fast-Path"u8, _selectedProviderIndex == 3, ProviderKeyBase + 3u, 153u);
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
            Padding = Edges.Symmetric(4f, 8f),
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
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in txt, labelUtf8, stableKey: textKey);
        b.CloseButton();
    }

    private static void RenderOracleRow(ref FrameBuilder b, IStyleProvider? provider, StyleConditionFlags conditions)
    {
        Ravia.Style card = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 8f,
            Padding = Edges.All(10f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in card, stableKey: 20u);

        Ravia.Style heading = Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in heading, "4-Button Cascade Oracle (base / primary / p-4 + px-5 / @scope editor + primary + px-5)"u8, stableKey: 21u);

        Ravia.Style row = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
        };
        _ = b.OpenRow(in row, stableKey: 22u);

        StyleScopeChain noneScope = StyleScopeChain.Empty;
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(EditorScope);

        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, StyleOverride.None, StyleOverride.None, "Cancel (base)"u8, 30u, 31u);
        RenderStyledButton(ref b, provider, PrimaryVariant, in noneScope, conditions, StyleOverride.None, StyleOverride.None, "Save (primary)"u8, 32u, 33u);
        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, in PaddingAll16, in PaddingX20, "Settings (p-4 + px-5)"u8, 34u, 35u);
        RenderStyledButton(ref b, provider, PrimaryVariant, in editorScope, conditions, StyleOverride.None, in PaddingX20, "Apply (editor+px-5)"u8, 36u, 37u);

        b.CloseRow();
        b.CloseCol();
    }

    private static void RenderResetIsolationRow(ref FrameBuilder b, IStyleProvider? provider, StyleConditionFlags conditions)
    {
        Ravia.Style card = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 8f,
            Padding = Edges.All(10f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in card, stableKey: 40u);

        Ravia.Style heading = Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in heading, "Exact Clears & Isolation (border-0, backdrop-glass-none, shadow-inner-none, Provider == null)"u8, stableKey: 41u);

        Ravia.Style row = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
        };
        _ = b.OpenRow(in row, stableKey: 42u);

        StyleScopeChain noneScope = StyleScopeChain.Empty;
        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, StyleOverride.None, in ClearGlassAndBorder, "border-0 + glass-none"u8, 50u, 51u, SurfaceClass);
        RenderStyledButton(ref b, provider, StyleVariantId.None, in noneScope, conditions, StyleOverride.None, in ClearGlassBorderInner, "+ shadow-inner-none"u8, 52u, 53u, SurfaceClass);

        // Explicit Provider is null fast path proof.
        var nullCtx = new ComponentStyleContext(null, ButtonTarget, StyleVariantId.None, false, conditions, StyleBreakpointBucket.None, in noneScope);
        StyleOverride nullResolved = nullCtx.ResolveRoot(StyleOverride.None, in NullFastPathLocal, StyleClassId.None, out StyleImpact nullImpact);
        Ravia.Style nullStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in nullResolved);
        uint nullIdx = b.OpenButton(in nullStyle, componentId: b.OwnerId.Value, stableKey: 54u);
        b.ApplyStyleChannels(nullIdx, in nullResolved);
        Ravia.Style nullTxt = Ravia.Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in nullTxt, $"Null Fast-Path (impact={(uint)nullImpact})", stableKey: 55u);
        b.CloseButton();

        b.CloseRow();

        // Compact live metrics readout using zero-GC ArenaInterpolatedStringHandler.
        var probeCtx = new ComponentStyleContext(provider, ButtonTarget, StyleVariantId.None, false, conditions, StyleBreakpointBucket.None, in noneScope);
        StyleOverride sample = probeCtx.ResolveRoot(in PaddingAll16, in PaddingX20, StyleClassId.None, out StyleImpact sampleImpact);
        Ravia.Style meta = Ravia.Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(
            in meta,
            $"p-4+px-5 => T:{sample.Values.Padding.Top:F0} R:{sample.Values.Padding.Right:F0} B:{sample.Values.Padding.Bottom:F0} L:{sample.Values.Padding.Left:F0} | border:{sample.Values.BorderWidth:F0} | impact:0x{(uint)sampleImpact:X}",
            stableKey: 60u);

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
            FontSize = 12f,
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
            .WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u));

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
