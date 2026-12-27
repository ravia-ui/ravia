using Ravia.Testing;
#if DEBUG || RAVIA_DIAGNOSTICS
using Ravia.Diagnostics;
#endif

namespace Ravia.Learn.Snippets;

public sealed partial class M16StyledExample : RaviaComponent
{
    private int _applyCount;
    private double _sliderValue = 50.0;

    [CascadingParameter]
    public IAppearanceService? Appearance { get; set; }

    public string ActiveSystemName
    {
        get
        {
            DesignSystemId id = Appearance?.Current.EffectiveSystemId ?? DesignSystems.Glass;
            if (id == DesignSystems.Default)
            {
                return "Default";
            }

            return id == DesignSystems.Compact ? "Compact" : "Glass";
        }
    }

    private void SelectDefault() => _ = Appearance?.SetDesignSystem(DesignSystems.Default);
    private void SelectGlass() => _ = Appearance?.SetDesignSystem(DesignSystems.Glass);
    private void SelectCompact() => _ = Appearance?.SetDesignSystem(DesignSystems.Compact);

    private void ToggleColorScheme()
    {
        if (Appearance is null)
        {
            return;
        }

        ColorScheme next = Appearance.Current.EffectiveColorScheme == SystemColorScheme.Dark
            ? ColorScheme.Light
            : ColorScheme.Dark;
        _ = Appearance.SetColorScheme(next);
    }

    private void ApplyChanges()
    {
        _applyCount++;
        StateHasChanged();
    }

    private void OnSliderChanged(double value)
    {
        _sliderValue = value;
        StateHasChanged();
    }
}

#region M16HandwrittenTargetsAndParts
/// <summary>Handwritten styleable container publishing <c>[RaviaStyleTarget("Panel")]</c>.</summary>
[RaviaStyleTarget("Panel")]
public sealed class Panel : RaviaComponent
{
    private static readonly StyleOverride s_visualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    public override StyleTargetId StyleTarget => RaviaStyleTargets.Panel;

    [Parameter] public RenderFragment ChildContent { get; set; }
    [Parameter] public StyleOverride Style { get; set; }
    [Parameter] public StyleVariantId StyleVariant { get; set; }
    [Parameter] public StyleClassId PublicClass { get; set; }
    [Parameter] public bool Unstyled { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(StyleVariant, Unstyled);
        StyleOverride resolved = ctx.ResolveRoot(s_visualDefaults, Style, PublicClass);

        Style structural = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 12f,
            Width = Dimension.Percent(100f),
        };
        Style finalStyle = b.BuildStyle(in structural, in resolved);
        uint idx = b.OpenCol(in finalStyle, componentId: b.OwnerId.Value, stableKey: 1u);
        b.MarkStyledRootNode(idx);
        b.ApplyStyleChannels(idx, in resolved);
        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseCol();
    }
}

/// <summary>Handwritten styleable toolbar publishing <c>[RaviaStyleTarget("Toolbar")]</c>.</summary>
[RaviaStyleTarget("Toolbar")]
public sealed class Toolbar : RaviaComponent
{
    private static readonly StyleOverride s_visualDefaults = StyleOverride.Empty
        .WithPadding(8f, 12f)
        .WithBorderRadius(Corners.All(8f))
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));

    public override StyleTargetId StyleTarget => RaviaStyleTargets.Toolbar;

    [Parameter] public RenderFragment ChildContent { get; set; }
    [Parameter] public StyleOverride Style { get; set; }
    [Parameter] public StyleVariantId StyleVariant { get; set; }
    [Parameter] public StyleClassId PublicClass { get; set; }
    [Parameter] public bool Unstyled { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(StyleVariant, Unstyled);
        StyleOverride resolved = ctx.ResolveRoot(s_visualDefaults, Style, PublicClass);

        Style structural = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Width = Dimension.Percent(100f),
        };
        Style finalStyle = b.BuildStyle(in structural, in resolved);
        uint idx = b.OpenRow(in finalStyle, componentId: b.OwnerId.Value, stableKey: 1u);
        b.MarkStyledRootNode(idx);
        b.ApplyStyleChannels(idx, in resolved);
        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseRow();
    }
}

/// <summary>Composite control publishing a root target and a named <c>@part fill</c> sub-element.</summary>
[RaviaStyleTarget("Meter")]
[RaviaStylePart("fill")]
public sealed class Meter : RaviaComponent
{
    private static readonly StyleOverride s_trackDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(4f));

    private static readonly StyleOverride s_fillDefaults = StyleOverride.Empty
        .WithBackground(RaviaThemeTokens.Brand)
        .WithBorderRadius(Corners.All(4f));

    public override StyleTargetId StyleTarget => RaviaStyleTargets.Meter;

    [Parameter] public float Fraction { get; set; } = 0.5f;
    [Parameter] public StyleOverride Style { get; set; }
    [Parameter] public StyleVariantId StyleVariant { get; set; }
    [Parameter] public StyleClassId PublicClass { get; set; }
    [Parameter] public bool Unstyled { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentStyleContext ctx = b.GetComponentStyle(StyleVariant, Unstyled);
        StyleOverride trackResolved = ctx.ResolveRoot(s_trackDefaults, Style, PublicClass);
        StyleOverride fillResolved = ctx.ResolvePart(RaviaStyleParts.Fill, in s_fillDefaults, StyleOverride.None);

        Style trackStructural = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(8f),
        };
        Style trackStyle = b.BuildStyle(in trackStructural, in trackResolved);
        uint trackIdx = b.OpenBox(in trackStyle, componentId: b.OwnerId.Value, stableKey: 1u);
        b.MarkStyledRootNode(trackIdx);
        b.ApplyStyleChannels(trackIdx, in trackResolved);

        float pct = Math.Clamp(Fraction, 0f, 1f) * 100f;
        Style fillStructural = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(pct),
            Height = Dimension.Percent(100f),
        };
        Style fillStyle = b.BuildStyle(in fillStructural, in fillResolved);
        uint fillIdx = b.OpenBox(in fillStyle, componentId: b.OwnerId.Value, stableKey: 2u);
        b.ApplyStyleChannels(fillIdx, in fillResolved);
        b.CloseBox();
        b.CloseBox();
    }
}
#endregion

public static class M16Snippets
{
    #region M16TokenAdoption
    public static (float DefaultGap, float GlassGap, float CompactGap, float GlassRadius, float CompactBody, StyleClassId SurfaceClass) ReadGeneratedTokens()
    {
        // Consume generated non-color tokens as runtime float expressions (0 B GC, EnC-safe).
        float defaultGap = RaviaStyleTokens.Default.Spacing.Toolbar; // 8f
        float glassGap = RaviaStyleTokens.Glass.Spacing.Toolbar;     // 10f (re-resolved var(--spacing-control))
        float compactGap = RaviaStyleTokens.Compact.Spacing.Toolbar; // 4f
        float glassRadius = RaviaStyleTokens.Glass.Radius.Card;      // 14f
        float compactBody = RaviaStyleTokens.Compact.FontSize.Body;  // 13f
        StyleClassId surfaceClass = RaviaStyleClasses.Surface;

        return (defaultGap, glassGap, compactGap, glassRadius, compactBody, surfaceClass);
    }
    #endregion

    #region M16AppBuilderWiring
    public static void ConfigureStyledApp(RaviaAppBuilder builder)
    {
        builder
            .UseWindowTitle("Design Systems Showcase")
            .UseInitialSize(1024f, 680f)
            .UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark)
            .UseStyleProviders(
                RaviaStyleProviders.Default,
                RaviaStyleProviders.Glass,
                RaviaStyleProviders.Compact)
            .UseDesignSystem(DesignSystems.Glass)
            .UseColorScheme(ColorScheme.System)
            .UseRoot<M16StyledExample>();
    }
    #endregion

    #region M16RuntimeAppearance
    public static void SwitchAppearanceAtRuntime(IAppearanceService appearance)
    {
        // Switch design system without remounting components or losing focus:
        _ = appearance.SetDesignSystem(DesignSystems.Compact);

        // Toggle color scheme independently (O(1) cached GPU palette redraw, 0 layout solves):
        _ = appearance.SetColorScheme(ColorScheme.Dark);

        // Return a window override back to the application default:
        _ = appearance.ClearDesignSystemOverride();
        _ = appearance.ClearColorSchemeOverride();
    }
    #endregion

    #region M16EffectiveStyleInspector
    public static string SummarizeButtonCascade()
    {
#if DEBUG || RAVIA_DIAGNOSTICS
        // Cold-path inspection is compiled out to 0 B in standard Release NativeAOT builds.
        var scopes = StyleScopeChain.Empty.Push(RaviaStyleScopes.Editor);
        var request = new EffectiveStyleInspectionRequest
        {
            Provider = RaviaStyleProviders.Glass,
            Target = RaviaStyleTargets.Button,
            Scopes = scopes,
            Variant = RaviaStyleVariants.Primary,
            LocalClassOverride = StyleOverride.Empty.WithPaddingX(20f),
        };

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(request);
        if (report.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? padLeft) && padLeft is not null)
        {
            return $"{padLeft.PropertyName}: {padLeft.EffectiveValue} ({padLeft.Winner?.Origin})";
        }
#endif
        return "Diagnostics stripped in Release";
    }
    #endregion

    #region M16TestingAndZeroGc
    public static void VerifyStyledAppZeroGc()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        ConfigureStyledApp(builder);

        using RaviaTestHost host = RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                InitialAccessibilityPreferences = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light),
            });

        _ = host.PumpAndSettle();
        _ = host.Appearance!.SetDesignSystem(DesignSystems.Compact);
        _ = host.PumpAndSettle();
        _ = host.Appearance.SetColorScheme(ColorScheme.Dark);
        _ = host.PumpAndSettle();

        // Steady-state rendering and appearance switches stay strictly 0 B GC.
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "M16StyledExample");
    }
    #endregion
}
