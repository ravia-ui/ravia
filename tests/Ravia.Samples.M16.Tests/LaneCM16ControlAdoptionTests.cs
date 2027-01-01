using System.Reflection;
using Acme.Controls;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Samples.M16.LaneC;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M16.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlAdoptionTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint NumericRootKey = 0x4E55_4D52u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint TreeScrollKey = 0x5452_5356u;
    private const uint ChipBodyKey = 0x4348_5042u;
    private const uint SelectTriggerKey = 0x5345_4C54u;
    private const uint ComboTriggerKey = 0x4342_5452u;
    private const uint DateTriggerKey = 0x4454_5054u;
    private const uint ColorTriggerKey = 0x4350_5452u;
    private const uint AccordionHeaderKey = 0x4149_4844u;
    private const uint PagerViewportKey = 0x5047_5256u;
    private const uint TabBarRootKey = 0x5441_4254u;
    private const uint CalendarRootKey = 0x4341_4C52u;
    private const uint TimeSelectorRootKey = 0x544D_534Cu;
    private const uint TimeTriggerKey = 0x544D_5054u;

    [Fact]
    public void C9b_MF3_PrecedenceInteractiveConditionsAndEffectClears_T2()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(LaneCControlStyleProviders.Glass);
        var scene = new PrecedenceAndEffectsScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Glass base applied: NumericField has LiquidGlass + InnerShadow, plus automatic BackdropFallbackColor with BackdropFallbackSolid == false!
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        Assert.True(arena.TryGetNodeEffect((uint)nfIdx, out NodeEffectExt nfEff));
        Assert.True(HasBackdropFxKind(arena, in nfEff, GpuFxKind.LiquidGlass));
        Assert.True(nfEff.InnerShadowCount > 0);
        Assert.True(nfEff.BackdropFallbackColor.IsVisible);
        Assert.False(
            (nfEff.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0,
            "Capable GPUs must NOT have BackdropFallbackSolid forced true by ControlRootStyleHelper.");

        // 2. Local backdrop-glass-none clears LiquidGlass ONLY while keeping InnerShadow & border!
        scene.NumericStyle = StyleOverride.Empty.ClearBackdropGlass();
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfNoGlassIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        ref readonly ElementNode nfNoGlass = ref arena.ActiveNodes[nfNoGlassIdx];
        Assert.True(arena.TryGetNodeEffect((uint)nfNoGlassIdx, out NodeEffectExt nfNoGlassEff));
        Assert.False(HasBackdropFxKind(arena, in nfNoGlassEff, GpuFxKind.LiquidGlass));
        Assert.True(nfNoGlassEff.InnerShadowCount > 0);
        Assert.Equal(1f, nfNoGlass.Style.BorderWidth);

        // 3. Local shadow-inner-none clears InnerShadow ONLY while keeping LiquidGlass!
        scene.NumericStyle = StyleOverride.Empty.ClearInnerShadow();
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfNoShadowIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        Assert.True(arena.TryGetNodeEffect((uint)nfNoShadowIdx, out NodeEffectExt nfNoShadowEff));
        Assert.True(HasBackdropFxKind(arena, in nfNoShadowEff, GpuFxKind.LiquidGlass));
        Assert.Equal(0, nfNoShadowEff.InnerShadowCount);

        // 3b. Local border-0 on NumericField clears BorderWidth ONLY while keeping Background, Radius, LiquidGlass, & InnerShadow!
        scene.NumericStyle = StyleOverride.Empty.WithBorderWidth(0f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int nfBorder0Idx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        ref readonly ElementNode nfBorder0 = ref arena.ActiveNodes[nfBorder0Idx];
        Assert.Equal(0f, nfBorder0.Style.BorderWidth);
        Assert.Equal(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26), nfBorder0.Style.Background);
        Assert.Equal(Corners.All(12f), nfBorder0.Style.BorderRadius);
        Assert.True(arena.TryGetNodeEffect((uint)nfBorder0Idx, out NodeEffectExt nfBorder0Eff));
        Assert.True(HasBackdropFxKind(arena, in nfBorder0Eff, GpuFxKind.LiquidGlass));
        Assert.True(nfBorder0Eff.InnerShadowCount > 0);
        scene.NumericStyle = StyleOverride.None;
        scene.MarkDirty();

        // 4. Local px-5 on Slider preserves Glass vertical padding (2pt), md: MinWidth (140pt at 800f), & LiquidGlass while overriding left/right to 20pt.
        scene.SliderStyle = M16FakeStyleProviders.PaddingX(20f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int slIdx = FindParentOfKey(arena, scene.SliderId.Value, SliderTrackKey);
        ref readonly ElementNode slNode = ref arena.ActiveNodes[slIdx];
        Assert.Equal(new Edges(2f, 20f, 2f, 20f), slNode.Style.Padding);
        Assert.Equal(Dimension.Px(140f), slNode.Style.MinWidth);
        Assert.True(arena.TryGetNodeEffect((uint)slIdx, out NodeEffectExt slEff));
        Assert.True(HasBackdropFxKind(arena, in slEff, GpuFxKind.LiquidGlass));

        // 5. Interactive hover: condition on Chip, NumericField, Select, AccordionItem (.surface hover: -> SurfaceHover).
        var hoverChip = new InteractionSnapshot(hoveredComponentId: scene.ChipId.Value, hoveredStableKey: ChipBodyKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverChip, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindParentOfKey(arena, scene.ChipId.Value, ChipBodyKey)].Style.Background);

        var hoverNf = new InteractionSnapshot(hoveredComponentId: scene.NumericId.Value, hoveredStableKey: NumericInputKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverNf, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)].Style.Background);

        var hoverSelect = new InteractionSnapshot(hoveredComponentId: scene.SelectId.Value, hoveredStableKey: SelectTriggerKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverSelect, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindParentOfKey(arena, scene.SelectId.Value, SelectTriggerKey)].Style.Background);

        var hoverAccordion = new InteractionSnapshot(hoveredComponentId: scene.AccordionItemId.Value, hoveredStableKey: AccordionHeaderKey);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in hoverAccordion, InputModality.Pointer);
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.SurfaceHover),
            arena.ActiveNodes[FindParentOfKey(arena, scene.AccordionItemId.Value, AccordionHeaderKey)].Style.Background);

        // 6. StyleScope rollback isolation (T2): Chip inside @scope editor gets editor padding; sibling Chip outside does NOT!
        host.AttachStyleProvider(LaneCControlStyleProviders.Default);
        RenderHostFrame(arena, host, rootId, 800f, 480f, in snap, InputModality.Pointer);
        int scopedChipBodyIdx = FindNodeIndex(arena, scene.ScopedChipId.Value, ChipBodyKey);
        int outsideChipBodyIdx = FindNodeIndex(arena, scene.OutsideChipId.Value, ChipBodyKey);
        ref readonly ElementNode scopedChip = ref arena.ActiveNodes[FindParentIndex(arena, (uint)scopedChipBodyIdx)];
        ref readonly ElementNode outsideChip = ref arena.ActiveNodes[FindParentIndex(arena, (uint)outsideChipBodyIdx)];
        Assert.Equal(new Edges(4f, 0f, 4f, 0f), scopedChip.Style.Padding);
        Assert.Equal(new Edges(0f, 10f, 0f, 10f), arena.ActiveNodes[scopedChipBodyIdx].Style.Padding);
        Assert.Equal(Edges.Zero, outsideChip.Style.Padding);
        Assert.Equal(new Edges(4f, 12f, 4f, 12f), arena.ActiveNodes[outsideChipBodyIdx].Style.Padding);
    }

    [Fact]
    public void C9b_MF4_UnstyledTriggerStrippingAndPrivateChildIsolation_T2_T5()
    {
        StyleOverride poisoned = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Danger))
            .WithBorderWidth(4f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Danger))
            .WithBorderRadius(Corners.All(24f));

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Spinner), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TabBar), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TabView), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.PagerView), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Calendar), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.TimeSelector), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NavigationDrawer), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Select), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.ComboBox), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.DatePicker), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.ColorPicker), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.Chip), in poisoned),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField), in poisoned),
        ];
        ImmutableStyleProvider poisonProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Poison"),
            "Poison",
            rules: rules);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(poisonProvider);
        var scene = new UnstyledAndIsolationScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        RenderHostFrame(arena, host, rootId, 800f, 900f, in snap, InputModality.Pointer);

        // 1. Unstyled="true" strips root visual defaults & global rules AND strips inner trigger chrome on Select/ComboBox/DatePicker/ColorPicker Compact!
        ref readonly ElementNode selTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.SelectId.Value, SelectTriggerKey)];
        Assert.Equal(ColorToken.Transparent, selTrigger.Style.Background);
        Assert.Equal(0f, selTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, selTrigger.Style.BorderRadius);
        Assert.Equal(AccessibilityRole.ComboBox, FindAccessibilityRole(host, (uint)FindNodeIndex(arena, scene.SelectId.Value, SelectTriggerKey)));

        ref readonly ElementNode comboTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.ComboId.Value, ComboTriggerKey)];
        Assert.Equal(ColorToken.Transparent, comboTrigger.Style.Background);
        Assert.Equal(0f, comboTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, comboTrigger.Style.BorderRadius);

        ref readonly ElementNode dateTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.DateId.Value, DateTriggerKey)];
        Assert.Equal(ColorToken.Transparent, dateTrigger.Style.Background);
        Assert.Equal(0f, dateTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, dateTrigger.Style.BorderRadius);

        ref readonly ElementNode colorTrigger = ref arena.ActiveNodes[FindNodeIndex(arena, scene.ColorId.Value, ColorTriggerKey)];
        Assert.Equal(ColorToken.Transparent, colorTrigger.Style.Background);
        Assert.Equal(0f, colorTrigger.Style.BorderWidth);
        Assert.Equal(Corners.Zero, colorTrigger.Style.BorderRadius);

        // Local Style on Unstyled NumericField still applies while global poison & visual defaults are stripped!
        ref readonly ElementNode nfUnstyled = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)];
        Assert.Equal(ColorToken.Transparent, nfUnstyled.Style.Background);
        Assert.Equal(0f, nfUnstyled.Style.BorderWidth);
        Assert.Equal(new Edges(0f, 18f, 0f, 18f), nfUnstyled.Style.Padding);

        // Unstyled Chip strips outer & body padding/radius/border/bg completely.
        int unstyledChipBodyIdx = FindNodeIndex(arena, scene.ChipId.Value, ChipBodyKey);
        ref readonly ElementNode chipBody = ref arena.ActiveNodes[unstyledChipBodyIdx];
        ref readonly ElementNode chipOuter = ref arena.ActiveNodes[FindParentIndex(arena, (uint)unstyledChipBodyIdx)];
        Assert.Equal(ColorToken.Transparent, chipOuter.Style.Background);
        Assert.Equal(0f, chipOuter.Style.BorderWidth);
        Assert.Equal(Corners.Zero, chipOuter.Style.BorderRadius);
        Assert.Equal(Edges.Zero, chipOuter.Style.Padding);
        Assert.Equal(Edges.Zero, chipBody.Style.Padding);
        Assert.Equal(Corners.Zero, chipBody.Style.BorderRadius);

        // 2. Unstyled="true" on Tabs forwards Unstyled to private TabBar & TabView (no default Surface bg or poisoned Danger bg!).
        ComponentId privateTabBarId = FindMountedChildId<TabBar>(arena, host);
        ref readonly ElementNode privateTabBarRoot = ref arena.ActiveNodes[FindNodeIndex(arena, privateTabBarId.Value, TabBarRootKey)];
        Assert.Equal(ColorToken.Transparent, privateTabBarRoot.Style.Background);
        Assert.Equal(0f, privateTabBarRoot.Style.BorderWidth);
        Assert.True(host.TryGetComponent(privateTabBarId, out RaviaComponent? privateTabBarComp));
        Assert.True(Assert.IsType<TabBar>(privateTabBarComp).Unstyled);

        ComponentId privateTabViewId = FindMountedChildId<TabView>(arena, host);
        Assert.True(host.TryGetComponent(privateTabViewId, out RaviaComponent? privateTabViewComp));
        Assert.True(Assert.IsType<TabView>(privateTabViewComp).Unstyled);
        ref readonly ElementNode privateTabViewRoot = ref arena.ActiveNodes[FindFirstNodeOfComponent(arena, privateTabViewId.Value)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privateTabViewRoot.Style.Background);
        Assert.Equal(0f, privateTabViewRoot.Style.BorderWidth);

        // 3. Private child isolation (T2): SearchBar's loading Spinner, Carousel's PagerView, DatePicker's Calendar,
        //    TimePicker's TimeSelector, and AdaptiveScaffold's NavigationDrawer do NOT receive poisoned Danger color/border!
        int spinnerCount = 0;
        for (int i = 0; i < arena.ActiveNodes.Length; i++)
        {
            uint cid = arena.ActiveNodes[i].ComponentId;
            if (cid != 0u && host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) && comp is Spinner)
            {
                spinnerCount++;
                Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[i].Style.Background);
                Assert.Equal(0f, arena.ActiveNodes[i].Style.BorderWidth);
            }
        }

        Assert.True(spinnerCount >= 1, $"Expected SearchBar loading spinner to render (found {spinnerCount}).");

        // Private Carousel (Unstyled=true) -> PagerView receives Unstyled=true and zero poisoned Danger bg or 4px border.
        ComponentId privatePagerId = FindMountedChildId<PagerView>(arena, host);
        Assert.True(host.TryGetComponent(privatePagerId, out RaviaComponent? privatePagerComp));
        Assert.True(Assert.IsType<PagerView>(privatePagerComp).Unstyled);
        ref readonly ElementNode privatePager = ref arena.ActiveNodes[FindNodeIndex(arena, privatePagerId.Value, PagerViewportKey)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privatePager.Style.Background);
        Assert.Equal(0f, privatePager.Style.BorderWidth);

        // Open DatePicker & TimePicker popovers so private Calendar & TimeSelector mount and verify zero poison leakage!
        var openDateEvt = new UiEvent(UiEventKind.Click, stableKey: DateTriggerKey);
        var openTimeEvt = new UiEvent(UiEventKind.Click, stableKey: TimeTriggerKey);
        host.DispatchEvent(scene.DateId, slotId: 1, in openDateEvt);
        host.DispatchEvent(scene.TimeId, slotId: 1, in openTimeEvt);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in snap, InputModality.Pointer);

        ComponentId privateCalId = FindMountedChildId<Calendar>(arena, host);
        ref readonly ElementNode privateCalRoot = ref arena.ActiveNodes[FindNodeIndex(arena, privateCalId.Value, CalendarRootKey)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privateCalRoot.Style.Background);
        Assert.Equal(1f, privateCalRoot.Style.BorderWidth);

        ComponentId privateTimeSelId = FindMountedChildId<TimeSelector>(arena, host);
        ref readonly ElementNode privateTimeSelRoot = ref arena.ActiveNodes[FindNodeIndex(arena, privateTimeSelId.Value, TimeSelectorRootKey)];
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), privateTimeSelRoot.Style.Background);
        Assert.Equal(1f, privateTimeSelRoot.Style.BorderWidth);

        // AdaptiveScaffold compact drawer -> private NavigationDrawer receives zero poison leakage!
        using (var compactArena = new FrameArena())
        {
            var compactHost = new ComponentHost();
            compactHost.AttachStyleProvider(poisonProvider);
            var scaffold = new AdaptiveScaffold
            {
                CompactNavigationMode = CompactNavigationMode.Drawer,
                IsDrawerOpen = true,
                Destinations = [new AdaptiveDestination("home", "Home", RaviaIcon.Home)],
            };
            ComponentId scaffoldId = compactHost.MountRoot(scaffold);
            RenderHostFrame(compactArena, compactHost, scaffoldId, 390f, 844f, in snap, InputModality.Pointer);

            ComponentId privateDrawerId = FindMountedChildId<NavigationDrawer>(compactArena, compactHost);
            bool checkedDrawerNode = false;
            for (int i = 0; i < compactArena.ActiveNodes.Length; i++)
            {
                if (compactArena.ActiveNodes[i].ComponentId == privateDrawerId.Value)
                {
                    checkedDrawerNode = true;
                    Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.Danger), compactArena.ActiveNodes[i].Style.Background);
                    Assert.NotEqual(4f, compactArena.ActiveNodes[i].Style.BorderWidth);
                }
            }

            Assert.True(checkedDrawerNode, "Expected AdaptiveScaffold private NavigationDrawer to render on compact viewport.");
        }

        // 4. Provider-free fast path (Major #4): Unstyled control with no PublicClass records ZERO ReadsStyle dependency!
        using (var unstyledArena = new FrameArena())
        {
            var unstyledHost = new ComponentHost();
            unstyledHost.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var soloUnstyled = new NumericField { Value = 5, Unstyled = true };
            ComponentId soloId = unstyledHost.MountRoot(soloUnstyled);
            RenderHostFrame(unstyledArena, unstyledHost, soloId, 400f, 200f, in snap, InputModality.Pointer);

            unstyledHost.ResetStyleInvalidationStats();
            _ = unstyledHost.SwitchStyleProvider(LaneCControlStyleProviders.Glass);
            StyleInvalidationStats unstyledStats = unstyledHost.StyleInvalidationStats;
            Assert.Equal(0L, unstyledStats.InvalidatedSubtrees);
            Assert.True(
                unstyledStats.PreservedCleanSubtrees >= 1L,
                "Unstyled control with PublicClass=None must not record ReadsStyle dependency.");

            var styledHost = new ComponentHost();
            styledHost.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var soloStyled = new NumericField { Value = 5, Unstyled = false };
            ComponentId styledId = styledHost.MountRoot(soloStyled);
            RenderHostFrame(unstyledArena, styledHost, styledId, 400f, 200f, in snap, InputModality.Pointer);
            styledHost.ResetStyleInvalidationStats();
            _ = styledHost.SwitchStyleProvider(LaneCControlStyleProviders.Glass);
            Assert.True(styledHost.StyleInvalidationStats.InvalidatedSubtrees >= 1L);
        }

        // 5. Focused trigger on Unstyled Select still preserves 1.5f FocusRing border!
        var focusSelect = new InteractionSnapshot(
            focusedComponentId: scene.SelectId.Value,
            focusedStableKey: SelectTriggerKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 800f, 900f, in focusSelect, InputModality.Pointer);
        ref readonly ElementNode focusedSelTrig = ref arena.ActiveNodes[FindNodeIndex(arena, scene.SelectId.Value, SelectTriggerKey)];
        Assert.Equal(1.5f, focusedSelTrig.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedSelTrig.Style.BorderColor);
    }

    [Fact]
    public async Task C9b_MF7_VisualLinterThemesTouchAndGlassBlurReducedTransparencyFallback_T5()
    {
        IStyleProvider[] providers = [LaneCControlStyleProviders.Default, LaneCControlStyleProviders.Glass, LaneCControlStyleProviders.Compact];
        ThemePalette[] palettes =
        [
            ThemePalettes.Light,
            ThemePalettes.Dark,
            CreateHighContrastDarkPalette(),
            CreateHighContrastLightPalette(),
        ];

        var shellSafeOptions = new VisualLintOptions
        {
            Rules = VisualLintRule.All,
            IgnoreNode = static n => n.Bounds.Bottom < 96f && n.Text is "Default" or "Glass" or "Compact" or "System" or "Light" or "Dark" or "Overview" or "Lane A" or "Lane B" or "Lane C" or "Lane D" or "Lane E",
        };
        var layoutOnlyAllNodes = new VisualLintOptions
        {
            Rules = VisualLintRule.ChildOverflow | VisualLintRule.TextTruncation | VisualLintRule.InteractiveOverlap,
        };

        var shell = new M16ShowcaseShell(initialTab: 3);
        using (RaviaTestHost<M16ShowcaseShell> shellHost = RaviaTestHost.Create(
            shell,
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
            }))
        {
            shell.AttachHost(shellHost.ComponentHost);
            foreach (IStyleProvider provider in providers)
            {
                shellHost.ComponentHost.AttachStyleProvider(provider);
                for (int p = 0; p < palettes.Length; p++)
                {
                    shellHost.SetTheme(palettes[p]);
                    shellHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: p >= 2));
                    shellHost.PumpAndSettle();

                    VisualLintReport layoutReport = shellHost.RunVisualLint(layoutOnlyAllNodes);
                    Assert.False(layoutReport.HasViolations, $"Layout violation on {provider.Name}/palette#{p}:\n{layoutReport.FormatSummary()}");

                    VisualLintReport fullReport = shellHost.RunVisualLint(shellSafeOptions);
                    Assert.False(fullReport.HasViolations, $"VisualLint violation on {provider.Name}/palette#{p}:\n{fullReport.FormatSummary()}");
                }
            }
        }

        var touchScene = new TouchAdoptionScene();
        using (RaviaTestHost<TouchAdoptionScene> touchHost = RaviaTestHost.Create(
            touchScene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 520f,
                LogicalHeight = 820f,
                DpiScale = 1f,
                InputModality = InputModality.Touch,
            }))
        {
            foreach (IStyleProvider provider in providers)
            {
                touchHost.ComponentHost.AttachStyleProvider(provider);
                touchHost.PumpAndSettle();

                var touchOpts = new VisualLintOptions
                {
                    Rules = VisualLintRule.All,
                    IgnoreNode = n => n.ComponentId == touchScene.NumericId.Value &&
                        n.Bounds.Height is >= 41.9f and <= 42.1f,
                };
                touchHost.AssertNoVisualIssues(touchOpts);
            }
        }

        using (RaviaTestHost<GlassAndBlurFallbackScene> fxHost = RaviaTestHost.Create(
            new GlassAndBlurFallbackScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 520f,
                LogicalHeight = 260f,
                DpiScale = 1f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            }))
        {
            fxHost.ComponentHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            fxHost.PumpAndSettle();

            int treeIdx = FindNodeIndex(fxHost.Arena, FindMountedChildId<TreeView<string>>(fxHost.Arena, fxHost.ComponentHost).Value, TreeScrollKey);
            Assert.True(fxHost.Arena.TryGetNodeEffect((uint)treeIdx, out NodeEffectExt treeEff));
            Assert.True(treeEff.BackdropBlurPx > 0f);
            Assert.True(treeEff.BackdropFallbackColor.IsVisible);
            Assert.False((treeEff.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0);

            CapabilityFallbackReport capReport = await fxHost.AssertCapabilityDisabledFallbackAsync(
                RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow | RenderCapabilities.BackdropBlur,
                interactiveControlTarget: UiTarget.ByKey("glass-chip-target"));
            Assert.True(capReport.InteractiveControlHitTestable);
            Assert.Equal(0, capReport.IdleFramesSubmitted);

            ReducedTransparencyReport rtReport = await fxHost.AssertReducedTransparencyFallbackAsync();
            Assert.Equal(0, rtReport.IdleFramesSubmitted);
        }
    }

    [Fact]
    public void C9b_MF8_ZeroGcSteadyStateSystemSwitchesAndFileLocGates()
    {
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(LaneCControlStyleProviders.Default);
            var shell = new M16ShowcaseShell(initialTab: 3);
            shell.AttachHost(host);
            ComponentId rootId = host.MountRoot(shell);
            InteractionSnapshot snap = default;

            foreach (IStyleProvider prov in LaneCControlStyleProviders.All)
            {
                host.AttachStyleProvider(prov);
                host.BeginRenderFrame();
                FrameBuilder warmFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref warmFb, rootId);
                host.PruneUnvisitedChildren();
                gpu.ComputeLayout(arena);
                host.SyncPostLayoutMetrics(arena);
            }

            ComponentId laneCId = FindMountedChildId<LaneCShowcasePage>(arena, host);
            Assert.True(host.TryGetComponent(laneCId, out RaviaComponent? pageComp));
            var page = Assert.IsType<LaneCShowcasePage>(pageComp);

            var togglePx5 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.TogglePx5Key);
            var toggleBorder0 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleBorder0Key);
            var toggleGlassNone = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleGlassNoneKey);
            var toggleUnstyled = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleUnstyledKey);

            foreach (UiEvent evt in new[] { togglePx5, toggleBorder0, toggleGlassNone, toggleUnstyled })
            {
                host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in evt);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            foreach (UiEvent evt in new[] { togglePx5, toggleBorder0, toggleGlassNone, toggleUnstyled })
            {
                host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in evt);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int iter = 0; iter < 3; iter++)
            {
                host.AttachStyleProvider(LaneCControlStyleProviders.All[iter]);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                Assert.True(fb.NodeCount > 0u);
                Assert.False(fb.Truncated);
            }

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in togglePx5);
            host.BeginRenderFrame();
            FrameBuilder fbPx5 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbPx5, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleBorder0);
            host.BeginRenderFrame();
            FrameBuilder fbBorder0 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbBorder0, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleGlassNone);
            host.BeginRenderFrame();
            FrameBuilder fbGlass = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbGlass, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleUnstyled);
            host.BeginRenderFrame();
            FrameBuilder fbUnstyled = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fbUnstyled, rootId);
            host.PruneUnvisitedChildren();
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.True(page.ApplyPx5);
            Assert.True(page.ApplyBorder0);
            Assert.True(page.ApplyGlassNone);
            Assert.True(page.ApplyUnstyled);
            Assert.Equal(0L, after - before);
        }

        using (var bpArena = new FrameArena())
        {
            var bpHost = new ComponentHost();
            bpHost.AttachStyleProvider(LaneCControlStyleProviders.Glass);
            var bpScene = new BreakpointMemoizationScene();
            ComponentId bpRootId = bpHost.MountRoot(bpScene);
            InteractionSnapshot snap = default;

            RenderHostFrame(bpArena, bpHost, bpRootId, 400f, 300f, in snap, InputModality.Pointer);
            Assert.Equal(Dimension.Px(80f), bpArena.ActiveNodes[FindParentOfKey(bpArena, bpScene.StyledSliderId.Value, SliderTrackKey)].Style.MinWidth);
            Assert.Equal(1, bpScene.UnstyledChildRenderCount);
            Assert.Equal(1, bpScene.StyledChildRenderCount);

            RenderHostFrame(bpArena, bpHost, bpRootId, 900f, 300f, in snap, InputModality.Pointer);
            Assert.Equal(Dimension.Px(140f), bpArena.ActiveNodes[FindParentOfKey(bpArena, bpScene.StyledSliderId.Value, SliderTrackKey)].Style.MinWidth);
            Assert.Equal(1, bpScene.UnstyledChildRenderCount);
            Assert.Equal(2, bpScene.StyledChildRenderCount);
        }

        string repoRoot = FindRepoRoot();
        string[] dirsToAudit =
        [
            Path.Combine(repoRoot, "src", "Ravia.Controls"),
            Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "LaneC"),
        ];
        foreach (string dir in dirsToAudit)
        {
            foreach (string csFile in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (csFile.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                    csFile.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                int loc = File.ReadLines(csFile).Count();
                Assert.True(loc <= 1000, $"Non-test source file '{Path.GetRelativePath(repoRoot, csFile)}' has {loc} LOC (limit: 1,000).");
            }
        }
    }

    [Fact]
    public void C9b_Smoke_All55ConcreteControlsRenderCleanlyUnderNullGlassAndUnstyled()
    {
        Assembly controlsAsm = typeof(Slider).Assembly;
        Type[] reflectedControls = controlsAsm
            .GetTypes()
            .Where(static t => t.IsPublic && !t.IsAbstract && typeof(RaviaComponent).IsAssignableFrom(t))
            .OrderBy(static t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(55, reflectedControls.Length);

        IStyleProvider?[] providers = [null, LaneCControlStyleProviders.Glass];
        foreach (Type t in reflectedControls)
        {
            foreach (IStyleProvider? provider in providers)
            {
                for (int u = 0; u < 2; u++)
                {
                    bool unstyled = u == 1;
                    RaviaComponent comp = InstantiateControl(t);
                    comp.GetType().GetProperty("Unstyled")!.SetValue(comp, unstyled);
                    if (comp is ValidationMessage vm)
                    {
                        var fctx = new FormContext();
                        fctx.SetError("field", "Sample error");
                        vm.Context = fctx;
                        vm.Field = "field";
                        vm.OnlyWhenTouchedOrSubmitted = false;
                    }
                    else if (comp is BottomSheet bs)
                    {
                        bs.IsVisible = true;
                    }
                    else if (comp is NavigationDrawer nd)
                    {
                        nd.IsOpen = true;
                    }
                    else if (comp is Menu menu)
                    {
                        menu.Items = [new RaviaMenuItem("a", "Item")];
                        menu.IsOpen = true;
                    }

                    using var arena = new FrameArena();
                    var host = new ComponentHost();
                    if (provider is not null)
                    {
                        host.AttachStyleProvider(provider);
                    }

                    ComponentId id = host.MountRoot(comp);
                    InteractionSnapshot snap = default;
                    host.BeginRenderFrame();
                    FrameBuilder fb = arena.BeginFrame(800f, 600f, 1f, in snap, host, InputModality.Pointer);
                    host.RenderRoot(ref fb, id);
                    host.PruneUnvisitedChildren();
                    Assert.True(fb.NodeCount > 0u, $"Control '{t.Name}' (provider={provider?.Name ?? "null"}, unstyled={unstyled}) emitted 0 nodes.");
                }
            }
        }
    }

    // ── Helpers & Scenes ─────────────────────────────────────────────────────────────────────

    private static RaviaComponent InstantiateControl(Type type)
    {
        Type concrete = type.IsGenericTypeDefinition
            ? type.MakeGenericType(Enumerable.Repeat(typeof(string), type.GetGenericArguments().Length).ToArray())
            : type;
        return (RaviaComponent)(Activator.CreateInstance(concrete)
            ?? throw new InvalidOperationException($"Failed to instantiate {concrete.FullName}."));
    }

    private static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float w,
        float h,
        in InteractionSnapshot snap,
        InputModality modality)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(w, h, 1f, in snap, host, modality);
        host.RenderRoot(ref fb, rootId);
        host.PruneUnvisitedChildren();
    }

    private static int FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node not found for ComponentId={componentId}, StableKey=0x{stableKey:X8}.");
    }

    private static int FindParentIndex(FrameArena arena, uint childIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint c = nodes[i].FirstChildIndex;
            while (c != ElementNode.NoneIndex)
            {
                if (c == childIndex)
                {
                    return i;
                }

                c = nodes[(int)c].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent node not found for childIndex={childIndex}.");
    }

    private static int FindParentOfKey(FrameArena arena, uint componentId, uint childStableKey)
    {
        int childIdx = FindNodeIndex(arena, componentId, childStableKey);
        return FindParentIndex(arena, (uint)childIdx);
    }

    private static int FindFirstNodeOfComponent(FrameArena arena, uint componentId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"No nodes found for ComponentId={componentId}.");
    }

    private static ComponentId FindMountedChildId<TComponent>(FrameArena arena, ComponentHost host)
        where TComponent : RaviaComponent
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid != 0u && host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) && comp is TComponent)
            {
                return new ComponentId(cid);
            }
        }

        throw new Xunit.Sdk.XunitException($"No mounted component of type {typeof(TComponent).Name} found.");
    }

    private static AccessibilityRole FindAccessibilityRole(ComponentHost host, uint nodeIndex)
    {
        return host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap) && snap.HasRoleOverride
            ? snap.RoleOverride
            : default;
    }

    private static bool HasBackdropFxKind(FrameArena arena, in NodeEffectExt eff, GpuFxKind kind)
    {
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.ActiveFxDescriptors;
        int start = eff.FxDescriptorStart;
        int end = start + eff.FxDescriptorCount;
        for (int i = start; i < end && i < fxs.Length; i++)
        {
            if (fxs[i].Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    private static ThemePalette CreateHighContrastDarkPalette()
    {
        ThemePalette p = ThemePalettes.Dark;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0x0B0E14FF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0x141923FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0xE2E8F0FF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x38E8FFFF));
        return p;
    }

    private static ThemePalette CreateHighContrastLightPalette()
    {
        ThemePalette p = ThemePalettes.Light;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0xF1F5F9FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0x111827FF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x0033CCFF));
        return p;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing RaviaUi.slnx.");
    }

    private sealed class PrecedenceAndEffectsScene : RaviaComponent
    {
        private static readonly SelectOption[] s_options = [new("a", "Alpha"), new("b", "Beta")];
        public StyleOverride NumericStyle { get; set; }
        public StyleOverride SliderStyle { get; set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SliderId { get; private set; }
        public ComponentId ChipId { get; private set; }
        public ComponentId SelectId { get; private set; }
        public ComponentId AccordionItemId { get; private set; }
        public ComponentId ScopedChipId { get; private set; }
        public ComponentId OutsideChipId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 10, PublicClass = M16FakeStyleProviders.SurfaceClass };
                nfId = b.MountChild(selfId, 1u, 1u, nf);
            }

            nf.Style = NumericStyle;
            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50 };
                slId = b.MountChild(selfId, 2u, 1u, sl);
            }

            sl.Style = SliderStyle;
            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "HoverChip", PublicClass = M16FakeStyleProviders.SurfaceClass, OnClick = new RaviaCallback(this, static _ => { }) };
                chId = b.MountChild(selfId, 3u, 1u, ch);
            }

            ChipId = chId;
            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Select? sel, out ComponentId selId))
            {
                sel = new Select { Options = s_options, Value = "a", PublicClass = M16FakeStyleProviders.SurfaceClass };
                selId = b.MountChild(selfId, 4u, 1u, sel);
            }

            SelectId = selId;
            b.RenderChild(sel, selId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out AccordionItem? acc, out ComponentId accId))
            {
                acc = new AccordionItem { Key = "s1", Header = "Section", PublicClass = M16FakeStyleProviders.SurfaceClass };
                accId = b.MountChild(selfId, 5u, 1u, acc);
            }

            AccordionItemId = accId;
            b.RenderChild(acc, accId, paramsChanged: true);

            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            {
                if (!b.TryGetChild(selfId, 6u, 1u, out Chip? scopedCh, out ComponentId scopedChId))
                {
                    scopedCh = new Chip { Label = "Scoped" };
                    scopedChId = b.MountChild(selfId, 6u, 1u, scopedCh);
                }

                ScopedChipId = scopedChId;
                b.RenderChild(scopedCh, scopedChId, paramsChanged: true);
            }

            if (!b.TryGetChild(selfId, 7u, 1u, out Chip? outCh, out ComponentId outChId))
            {
                outCh = new Chip { Label = "Outside" };
                outChId = b.MountChild(selfId, 7u, 1u, outCh);
            }

            OutsideChipId = outChId;
            b.RenderChild(outCh, outChId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class UnstyledAndIsolationScene : RaviaComponent
    {
        private static readonly SelectOption[] s_options = [new("a", "Alpha")];
        private static readonly string[] s_items = ["One", "Two"];
        private static readonly TabItem[] s_tabs = [new("t1", "Tab 1"), new("t2", "Tab 2")];

        public ComponentId SelectId { get; private set; }
        public ComponentId ComboId { get; private set; }
        public ComponentId DateId { get; private set; }
        public ComponentId TimeId { get; private set; }
        public ComponentId ColorId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId ChipId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out Select? sel, out ComponentId selId))
            {
                sel = new Select { Options = s_options, Value = "a", Unstyled = true };
                selId = b.MountChild(selfId, 1u, 1u, sel);
            }

            SelectId = selId;
            b.RenderChild(sel, selId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out ComboBox<string>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<string> { Items = s_items, Value = "One", Unstyled = true };
                cbId = b.MountChild(selfId, 2u, 1u, cb);
            }

            ComboId = cbId;
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out DatePicker? dp, out ComponentId dpId))
            {
                dp = new DatePicker { Value = new DateOnly(2026, 6, 15), Unstyled = true };
                dpId = b.MountChild(selfId, 3u, 1u, dp);
            }

            DateId = dpId;
            b.RenderChild(dp, dpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out ColorPicker? cp, out ComponentId cpId))
            {
                cp = new ColorPicker { Variant = ColorPickerVariant.Compact, Unstyled = true };
                cpId = b.MountChild(selfId, 4u, 1u, cp);
            }

            ColorId = cpId;
            b.RenderChild(cp, cpId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 5, Unstyled = true, Style = M16FakeStyleProviders.PaddingX(18f) };
                nfId = b.MountChild(selfId, 5u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 6u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "Bare", Unstyled = true };
                chId = b.MountChild(selfId, 6u, 1u, ch);
            }

            ChipId = chId;
            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 7u, 1u, out Tabs? tabs, out ComponentId tabsId))
            {
                tabs = new Tabs { Items = s_tabs, SelectedId = "t1", Unstyled = true };
                tabsId = b.MountChild(selfId, 7u, 1u, tabs);
            }

            b.RenderChild(tabs, tabsId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 8u, 1u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar { IsLoading = true };
                sbId = b.MountChild(selfId, 8u, 1u, sb);
            }

            b.RenderChild(sb, sbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 10u, 1u, out Carousel? car, out ComponentId carId))
            {
                car = new Carousel { ItemCount = 2, Unstyled = true };
                carId = b.MountChild(selfId, 10u, 1u, car);
            }

            b.RenderChild(car, carId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 11u, 1u, out TimePicker? tp, out ComponentId tpId))
            {
                tp = new TimePicker { Value = new TimeOnly(10, 30), Unstyled = true };
                tpId = b.MountChild(selfId, 11u, 1u, tp);
            }

            TimeId = tpId;
            b.RenderChild(tp, tpId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class BreakpointMemoizationScene : RaviaComponent
    {
        private static readonly ViewportInfo s_fixedViewport = ViewportInfo.Create(500f, 300f, 1f, SafeAreaInsets.Zero);

        public ComponentId StyledSliderId { get; private set; }
        public int UnstyledChildRenderCount { get; private set; }
        public int StyledChildRenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            ViewportInfo fixedVp = s_fixedViewport;
            using (b.PushCascadingValue(selfId, 10u, 0u, in fixedVp, name: null, isFixed: true))
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out BreakpointCountingHost? unstyledHost, out ComponentId uId))
                {
                    unstyledHost = new BreakpointCountingHost(unstyled: true, () => UnstyledChildRenderCount++);
                    uId = b.MountChild(selfId, 1u, 1u, unstyledHost);
                }

                b.RenderChild(unstyledHost, uId, paramsChanged: false);

                if (!b.TryGetChild(selfId, 2u, 1u, out BreakpointCountingHost? styledHost, out ComponentId sId))
                {
                    styledHost = new BreakpointCountingHost(unstyled: false, () => StyledChildRenderCount++);
                    sId = b.MountChild(selfId, 2u, 1u, styledHost);
                }

                b.RenderChild(styledHost, sId, paramsChanged: false);
                StyledSliderId = styledHost.SliderId;
            }

            b.CloseCol();
        }
    }

    private sealed class BreakpointCountingHost(bool unstyled, Action onRender) : RaviaComponent
    {
        public ComponentId SliderId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            onRender();
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50, Unstyled = unstyled };
                slId = b.MountChild(selfId, 1u, 1u, sl);
            }

            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: false);
        }
    }

    private sealed class TouchAdoptionScene : RaviaComponent
    {
        private static readonly float[] s_colWidths = [140f, 140f];
        private static readonly string[] s_roots = ["Primitives", "Controls"];
        private static readonly string[] s_children = ["Button", "Text"];

        public ComponentId NumericId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "Touch Chip", Variant = ChipVariant.Outlined, OnClick = new RaviaCallback(this, static _ => { }) };
                chId = b.MountChild(selfId, 1u, 1u, ch);
            }

            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch { Label = "Touch Switch", Value = true };
                swId = b.MountChild(selfId, 2u, 1u, sw);
            }

            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50, ShowValueLabel = true, AriaLabel = "Touch slider" };
                slId = b.MountChild(selfId, 3u, 1u, sl);
            }

            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 24, ShowSteppers = true, AriaLabel = "Touch numeric" };
                nfId = b.MountChild(selfId, 4u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out DataGrid? dg, out ComponentId dgId))
            {
                dg = new DataGrid
                {
                    RowCount = 2,
                    ColumnCount = 2,
                    ColumnWidths = s_colWidths,
                    RowHeight = 44f,
                    HeaderHeight = 44f,
                    AriaLabel = "Touch grid",
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(140f)),
                };
                dgId = b.MountChild(selfId, 5u, 1u, dg);
            }

            b.RenderChild(dg, dgId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>
                {
                    Items = s_roots,
                    KeySelector = static s => s,
                    ItemTextSelector = static s => s,
                    ChildrenSelector = static s => s == "Primitives" ? s_children : null,
                    ExpandedKeys = ["Primitives"],
                    AriaLabel = "Touch tree",
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(190f)),
                };
                tvId = b.MountChild(selfId, 6u, 1u, tv);
            }

            b.RenderChild(tv, tvId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class GlassAndBlurFallbackScene : RaviaComponent
    {
        private static readonly string[] s_roots = ["NodeA", "NodeB"];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip
                {
                    Label = "Glass Chip",
                    TestId = "glass-chip-target",
                    OnClick = new RaviaCallback(this, static _ => { }),
                    PublicClass = M16FakeStyleProviders.SurfaceClass,
                };
                chId = b.MountChild(selfId, 1u, 1u, ch);
            }

            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>
                {
                    Items = s_roots,
                    KeySelector = static s => s,
                    ItemTextSelector = static s => s,
                    AriaLabel = "Blur tree",
                    Style = StyleOverride.Merge(
                        StyleOverride.Empty.WithHeight(Dimension.Px(140f)),
                        StyleOverride.Empty.WithBackdropBlur(12f)),
                };
                tvId = b.MountChild(selfId, 2u, 1u, tv);
            }

            b.RenderChild(tv, tvId, paramsChanged: true);

            b.CloseCol();
        }
    }
}
