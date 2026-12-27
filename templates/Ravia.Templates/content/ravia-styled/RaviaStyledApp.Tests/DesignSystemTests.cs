using Ravia;
using Ravia.Testing;
using __RAVIA_SAFE_NAMESPACE__;
using Xunit;

namespace __RAVIA_SAFE_NAMESPACE__.Tests;

public sealed class DesignSystemTests
{
    [Fact]
    public void GeneratedTokens_MatchCanonicalThreeSystemValues()
    {
        // Root @theme non-color tokens (consumed as runtime float expressions for EnC safety)
        float rootSpacingControl = RaviaThemeTokens.Spacing.Control;
        float rootSpacingCard = RaviaThemeTokens.Spacing.Card;
        float rootSpacingToolbar = RaviaThemeTokens.Spacing.Toolbar;
        float rootRadiusControl = RaviaThemeTokens.Radius.Control;
        float rootRadiusCard = RaviaThemeTokens.Radius.Card;
        float rootFontBody = RaviaThemeTokens.FontSize.Body;
        float rootFontTitle = RaviaThemeTokens.FontSize.Title;

        Assert.Equal(8f, rootSpacingControl);
        Assert.Equal(16f, rootSpacingCard);
        Assert.Equal(8f, rootSpacingToolbar);
        Assert.Equal(8f, rootRadiusControl);
        Assert.Equal(12f, rootRadiusCard);
        Assert.Equal(14f, rootFontBody);
        Assert.Equal(18f, rootFontTitle);

        // Per-system Default / Glass / Compact resolved tokens (including var(--spacing-control) re-resolution)
        Assert.Equal(8f, RaviaStyleTokens.Default.Spacing.Toolbar);
        Assert.Equal(10f, RaviaStyleTokens.Glass.Spacing.Toolbar);
        Assert.Equal(4f, RaviaStyleTokens.Compact.Spacing.Toolbar);
        Assert.Equal(12f, RaviaStyleTokens.Glass.Radius.Control);
        Assert.Equal(14f, RaviaStyleTokens.Glass.Radius.Card);
        Assert.Equal(4f, RaviaStyleTokens.Compact.Radius.Control);
        Assert.Equal(6f, RaviaStyleTokens.Compact.Radius.Card);
        Assert.Equal(13f, RaviaStyleTokens.Compact.FontSize.Body);
        Assert.Equal(16f, RaviaStyleTokens.Compact.FontSize.Title);

        // Custom color slots (24/25/26) differ across Light & Dark palettes
        Assert.Equal((ushort)24, RaviaThemeTokens.BrandSlot);
        Assert.Equal((ushort)25, RaviaThemeTokens.ContentSlot);
        Assert.Equal((ushort)26, RaviaThemeTokens.OnBrandSlot);
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x2563EBFFu), RaviaThemeTokens.Light.GetColor(RaviaThemeTokens.BrandSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x60A5FAFFu), RaviaThemeTokens.Dark.GetColor(RaviaThemeTokens.BrandSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x18181BFFu), RaviaThemeTokens.Light.GetColor(RaviaThemeTokens.ContentSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0xF4F4F5FFu), RaviaThemeTokens.Dark.GetColor(RaviaThemeTokens.ContentSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0xFFFFFFFFu), RaviaThemeTokens.Light.GetColor(RaviaThemeTokens.OnBrandSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x09090BFFu), RaviaThemeTokens.Dark.GetColor(RaviaThemeTokens.OnBrandSlot));
    }

    [Fact]
    public async Task LiveDesignSystemSwitching_PreservesPx5AndCustomThemeSlotsWithZeroGc()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        App.Configure(builder);

        using RaviaTestHost host = RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                DpiScale = 1f,
                InitialAccessibilityPreferences = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light),
            });

        await host.WaitForSettledAsync();
        Assert.NotNull(host.Appearance);
        Assert.Equal(DesignSystems.Glass, host.Appearance!.Current.EffectiveSystemId);
        Assert.Equal(ColorScheme.System, host.Appearance.Current.RequestedColorScheme);
        Assert.Equal(SystemColorScheme.Light, host.Appearance.Current.EffectiveColorScheme);

        // Verify custom theme slots (24/25/26) are loaded into the active palette and OS System switches update the label.
        ThemePalette lightPalette = host.Controller.ActivePalette;
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x2563EBFFu), lightPalette.GetColor(RaviaThemeTokens.BrandSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x18181BFFu), lightPalette.GetColor(RaviaThemeTokens.ContentSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0xFFFFFFFFu), lightPalette.GetColor(RaviaThemeTokens.OnBrandSlot));

        UiElementRef? initialStatus = await host.FindByKeyAsync("active-status");
        Assert.NotNull(initialStatus);
        Assert.Contains("Scheme: System (Light)", initialStatus!.Text ?? string.Empty, StringComparison.Ordinal);

        UiElementRef? glassReadout = await host.FindByKeyAsync("token-readout");
        Assert.NotNull(glassReadout);
        Assert.Equal("Glass: toolbar=10px · radius=14px · body=14px", glassReadout!.Text);

        // OS-driven Light -> Dark -> Light switch while in ColorScheme.System updates both palette and displayed label.
        var osDark = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark);
        _ = host.SetAccessibilityPreferences(in osDark);
        _ = host.PumpAndSettle();
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x60A5FAFFu), host.Controller.ActivePalette.GetColor(RaviaThemeTokens.BrandSlot));
        UiElementRef? osDarkStatus = await host.FindByKeyAsync("active-status");
        Assert.NotNull(osDarkStatus);
        Assert.Contains("Scheme: System (Dark)", osDarkStatus!.Text ?? string.Empty, StringComparison.Ordinal);

        var osLight = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light);
        _ = host.SetAccessibilityPreferences(in osLight);
        _ = host.PumpAndSettle();
        UiElementRef? osLightStatus = await host.FindByKeyAsync("active-status");
        Assert.NotNull(osLightStatus);
        Assert.Contains("Scheme: System (Light)", osLightStatus!.Text ?? string.Empty, StringComparison.Ordinal);

        // Clicking scheme buttons updates both the active GPU palette and the rendered Scheme: readout.
        await host.TapAsync(UiTarget.ByKey("scheme-dark"));
        _ = host.PumpAndSettle();
        ThemePalette darkPalette = host.Controller.ActivePalette;
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x60A5FAFFu), darkPalette.GetColor(RaviaThemeTokens.BrandSlot));
        Assert.Equal(ThemeColorRgba.FromHexRgba(0xF4F4F5FFu), darkPalette.GetColor(RaviaThemeTokens.ContentSlot));
        UiElementRef? darkStatus = await host.FindByKeyAsync("active-status");
        Assert.NotNull(darkStatus);
        Assert.Contains("Scheme: Dark", darkStatus!.Text ?? string.Empty, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("scheme-light"));
        _ = host.PumpAndSettle();
        ThemePalette backToLight = host.Controller.ActivePalette;
        Assert.Equal(ThemeColorRgba.FromHexRgba(0x2563EBFFu), backToLight.GetColor(RaviaThemeTokens.BrandSlot));
        UiElementRef? lightStatus = await host.FindByKeyAsync("active-status");
        Assert.NotNull(lightStatus);
        Assert.Contains("Scheme: Light", lightStatus!.Text ?? string.Empty, StringComparison.Ordinal);

        // Verify local px-5 wins on the editor Apply button under Glass (padding-y=4, padding-x=20).
        UiElementRef? applyGlass = await host.FindByKeyAsync("editor-apply-btn");
        Assert.NotNull(applyGlass);
        ElementNode applyGlassNode = host.Arena.ActiveNodes[(int)applyGlass!.NodeIndex];
        Assert.Equal(20f, applyGlassNode.Style.Padding.Left);
        Assert.Equal(20f, applyGlassNode.Style.Padding.Right);
        Assert.Equal(4f, applyGlassNode.Style.Padding.Top);

        // Switch Glass -> Compact: button width becomes 120px, vertical padding becomes 2px, local px-5 stays 20px!
        Assert.True(host.Appearance.SetDesignSystem(DesignSystems.Compact));
        _ = host.PumpAndSettle();
        UiElementRef? applyCompact = await host.FindByKeyAsync("editor-apply-btn");
        Assert.NotNull(applyCompact);
        ElementNode applyCompactNode = host.Arena.ActiveNodes[(int)applyCompact!.NodeIndex];
        Assert.Equal(120f, applyCompactNode.Style.Width.Value);
        Assert.Equal(20f, applyCompactNode.Style.Padding.Left);
        Assert.Equal(20f, applyCompactNode.Style.Padding.Right);
        Assert.Equal(2f, applyCompactNode.Style.Padding.Top);

        // Switch Compact -> Default: toolbar gap resolves to 8px and vertical editor padding becomes 6px.
        Assert.True(host.Appearance.SetDesignSystem(DesignSystems.Default));
        _ = host.PumpAndSettle();
        UiElementRef? toolbar = await host.FindByKeyAsync("main-toolbar");
        Assert.NotNull(toolbar);
        ElementNode toolbarNode = host.Arena.ActiveNodes[(int)toolbar!.NodeIndex];
        Assert.Equal(8f, toolbarNode.Style.GapColumn);

        UiElementRef? defaultReadout = await host.FindByKeyAsync("token-readout");
        Assert.NotNull(defaultReadout);
        Assert.Equal("Default: toolbar=8px · radius=12px · body=14px", defaultReadout!.Text);

        // Steady-state 0 B GC gate.
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "RaviaStyledAppSteadyState");
    }
}
