using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// WebGPU <c>A9c</c> (<c>M16a.3</c>) blocking tests covering:
/// <list type="bullet">
/// <item><description><c>A9c-MF4</c>: <see cref="RaviaWebGpuHost"/> M16 <see cref="IAppearanceService"/> &amp; <see cref="IStyleInvalidationTarget"/> contracts (<c>T4</c>).</description></item>
/// <item><description><c>A9c-MF5</c>: WebGPU 1,000-control <c>MaxFxDescriptors == 256</c> saturation, <c>MaxBlurPassesPerFrame == 16</c>, <c>ReducedTransparency</c> (<c>&gt;= 240</c>), <c>HighContrast</c> (<c>255</c> opaque incl. translucent <c>BackdropFallbackColor</c>), and <c>RenderCapabilities.None</c> fallbacks (<c>T4</c>, <c>T6</c>).</description></item>
/// <item><description><c>A9c-MF6</c>: WebGPU repeated 1,000-control switch <c>0 B</c> steady-state GC and <c>0.0%</c> idle CPU after settlement (<c>T7</c>).</description></item>
/// </list>
/// </summary>
public sealed class LaneAM16WebGpuStylePerformanceTests
{
    private static readonly StyleTargetId ButtonTarget = PrimitiveStyleTargets.Button;
    private static readonly StyleVariantId PrimaryVariant = StyleVariantId.FromName("primary");
    private static readonly StyleOverride LocalPx5 = StyleOverride.Empty.WithPaddingX(20f);

    private static ImmutableStyleProvider CreateGlassProvider(
        string name = "Glass",
        ThemePalette? lightOverride = null,
        ThemePalette? darkOverride = null)
    {
        StyleOverride glassBtn = StyleOverride.Empty
            .WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithPadding(8f, 16f)
            .WithMinWidth(Dimension.Px(96f))
            .WithMinHeight(Dimension.Px(24f))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u))
            .WithBorderRadius(Corners.All(10f))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));

        return ImmutableStyleProvider.Create(
            DesignSystemId.FromName(name),
            name,
            version: 1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), in glassBtn),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x3B82F620u))),
            ],
            lightPaletteOverride: lightOverride,
            darkPaletteOverride: darkOverride);
    }

    private static ImmutableStyleProvider CreateCompactProvider(
        string name = "Compact",
        ThemePalette? lightOverride = null,
        ThemePalette? darkOverride = null)
    {
        StyleOverride compactBtn = StyleOverride.Empty
            .WithPadding(4f, 8f)
            .WithWidth(Dimension.Px(120f))
            .WithHeight(Dimension.Px(20f))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));

        return ImmutableStyleProvider.Create(
            DesignSystemId.FromName(name),
            name,
            version: 1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), in compactBtn),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            ],
            lightPaletteOverride: lightOverride,
            darkPaletteOverride: darkOverride);
    }

    private sealed class StyledButtonRoot : RaviaComponent
    {
        public int Count { get; set; } = 1;
        public bool IncludeThemeCanvas { get; set; }
        public bool IncludeTranslucentFallbackCard { get; set; }
        public bool IncludeThemeAlphaBackdropCard { get; set; }
        public ComponentId TrackedChildId { get; private set; }
        public uint FirstButtonNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Ravia.Style col = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                FlexWrap = FlexWrap.Wrap,
                AlignItems = AlignItems.FlexStart,
                Width = Dimension.Px(1280f),
                Height = Dimension.Px(800f),
            };
            _ = b.OpenCol(in col, componentId: b.OwnerId.Value, stableKey: 1u);

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out StyledLeafChild? child, out ComponentId childId))
            {
                child = new StyledLeafChild();
                childId = b.MountChild(b.OwnerId, 1u, 1u, child);
            }

            TrackedChildId = childId;
            b.RenderChild(child, childId, paramsChanged: false);
            FirstButtonNodeIndex = child.ButtonNodeIndex;

            if (IncludeTranslucentFallbackCard)
            {
                Ravia.Style card = Ravia.Style.Default with
                {
                    Width = Dimension.Px(100f),
                    Height = Dimension.Px(24f),
                    Background = ColorToken.FromHexRgba(0xFFFFFF20u),
                };
                uint cardIdx = b.Box(in card, componentId: b.OwnerId.Value, stableKey: 9000u);
                StyleOverride cardFx = StyleOverride.Empty
                    .WithBackdropBlur(12f)
                    .WithBackdropFallbackColor(ColorToken.FromHexRgba(0x10203080u));
                b.ApplyStyleChannels(cardIdx, in cardFx);
            }

            if (IncludeThemeAlphaBackdropCard)
            {
                Ravia.Style themeCard = Ravia.Style.Default with
                {
                    Width = Dimension.Px(100f),
                    Height = Dimension.Px(24f),
                    Background = ColorToken.FromTheme(ThemeColorId.Accent, 64),
                };
                uint themeCardIdx = b.Box(in themeCard, componentId: b.OwnerId.Value, stableKey: 9001u);
                StyleOverride themeCardFx = StyleOverride.Empty.WithBackdropBlur(12f);
                b.ApplyStyleChannels(themeCardIdx, in themeCardFx);
            }

            if (IncludeThemeCanvas)
            {
                Ravia.Style canvasStyle = Ravia.Style.Default with
                {
                    Width = Dimension.Px(80f),
                    Height = Dimension.Px(24f),
                };
                using CanvasScope cs = b.Canvas(in canvasStyle, key: 9100u);
                if (cs.IsOpen)
                {
                    cs.FillRect(4f, 4f, 40f, 20f, ColorToken.FromTheme(ThemeColorId.Accent), blendMode: CanvasBlendMode.Multiply);
                }
            }

            for (int i = 1; i < Count; i++)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(
                    ButtonTarget,
                    variant: (i & 1) == 0 ? PrimaryVariant : StyleVariantId.None);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in LocalPx5);
                Ravia.Style st = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
                uint idx = b.OpenButton(in st, componentId: b.OwnerId.Value, stableKey: (uint)(i + 10));
                b.ApplyStyleChannels(idx, in resolved);
                b.CloseButton();
            }

            b.CloseCol();
        }
    }

    private sealed class StyledLeafChild : RaviaComponent
    {
        public uint ButtonNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentStyleContext ctx = b.GetComponentStyle(ButtonTarget, variant: StyleVariantId.None);
            StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in LocalPx5);
            Ravia.Style st = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
            ButtonNodeIndex = b.OpenButton(in st, componentId: b.OwnerId.Value, stableKey: 1u);
            b.ApplyStyleChannels(ButtonNodeIndex, in resolved);
            b.CloseButton();
        }
    }

    private sealed class UnstyledStaticRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Ravia.Style box = Ravia.Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            _ = b.Box(in box, componentId: b.OwnerId.Value, stableKey: 1u);
        }
    }

    [Fact]
    public async Task A9c_MF4_WebGpuAppearanceAndInvalidationContracts()
    {
        ImmutableStyleProvider glass = CreateGlassProvider("Glass");
        ImmutableStyleProvider compact = CreateCompactProvider("Compact");
        ThemePalette customLight = ThemePalettes.Light;
        customLight.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.9f, 0.2f, 0.3f, 1f));
        ImmutableStyleProvider glassLightOverride = CreateGlassProvider("GlassLightAlt", lightOverride: customLight);

        // 1. ConfigureAppearance validation matches HostAppearanceCoordinator.
        using (var valBackend = new MockWebGpuBackend())
        using (var valHost = new RaviaWebGpuHost(valBackend))
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => valHost.ConfigureAppearance([glass], initialColorScheme: (ColorScheme)99));
            Assert.Throws<ArgumentException>(() => valHost.ConfigureAppearance(ReadOnlySpan<IStyleProvider>.Empty, initialSystem: glass.Id));
            Assert.Throws<ArgumentNullException>(() => valHost.ConfigureAppearance([null!]));
            Assert.Throws<ArgumentException>(() => valHost.ConfigureAppearance([glass, glass]));
            Assert.Throws<ArgumentException>(() => valHost.ConfigureAppearance([glass], initialSystem: compact.Id));
        }

        // 2. Pre-mount ConfigureAppearance, T4 no-op suppression, O(1) PaletteOnly redraws, OS scheme sync, reentrancy, and disposal.
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("a9c-mf4", 1280f, 800f, 1f));

        IAppearanceService appearance = host.ConfigureAppearance(
            [glass, glassLightOverride, compact],
            initialSystem: glass.Id,
            initialColorScheme: ColorScheme.Light,
            lightPalette: ThemePalettes.Light,
            darkPalette: ThemePalettes.Dark);

        // Pre-mount binding leaves StyleInvalidationStats cleanly at 0 and aligns initial StyleVersion == 1u.
        Assert.Equal(0L, host.Components.StyleInvalidationStats.NoOpInvalidations);
        Assert.Equal(0L, host.Components.StyleInvalidationStats.LayoutInvalidations);
        Assert.Equal(1u, appearance.Current.StyleVersion);
        Assert.Equal(1u, host.Components.StyleVersion);
        Assert.Same(glass, host.ActiveStyleProvider);
        Assert.Same(appearance, host.Appearance);
        Assert.True(appearance.TryGetProvider(compact.Id, out IStyleProvider? foundCompact));
        Assert.Same(compact, foundCompact);
        Assert.False(appearance.TryGetProvider(DesignSystemId.FromName("unknown"), out IStyleProvider? missingProvider));
        Assert.Null(missingProvider);

        // Direct AttachStyleProvider / SwitchStyleProvider throw while Appearance is configured.
        Assert.Throws<InvalidOperationException>(() => host.AttachStyleProvider(compact));
        Assert.Throws<InvalidOperationException>(() => host.SwitchStyleProvider(compact));

        var root = new StyledButtonRoot { Count = 4, IncludeThemeCanvas = true };
        _ = host.MountRoot(root);
        ComponentId initialChildId = root.TrackedChildId;
        Assert.Equal(1, host.LayoutPassCount);
        Assert.Equal(0, host.PaletteOnlyRedrawCount);
        Assert.False(host.NeedsFrame);

        // Unknown DesignSystemId -> false, zero mutation, 0 frames.
        Assert.False(appearance.SetDesignSystem(DesignSystemId.FromName("does-not-exist")));
        Assert.False(host.NeedsFrame);
        Assert.False(host.RenderFrame());

        // Same-value SetDesignSystem & SetColorScheme -> true, 0 invalidations (D9a parity), 0 frames.
        Assert.True(appearance.SetDesignSystem(glass.Id));
        Assert.True(appearance.SetColorScheme(ColorScheme.Light));
        Assert.Equal(0L, host.Components.StyleInvalidationStats.NoOpInvalidations);
        Assert.False(host.NeedsFrame);
        Assert.False(host.RenderFrame());

        // First real SetDesignSystem after pre-mount ConfigureAppearance + MountRoot MUST strictly advance StyleVersion (1u -> 2u)
        // while staying aligned with host.Components.StyleVersion.
        uint versionBeforeFirstSwitch = appearance.Current.StyleVersion;
        Assert.True(appearance.SetDesignSystem(compact.Id));
        Assert.True(appearance.Current.StyleVersion > versionBeforeFirstSwitch,
            $"Expected strictly monotonic StyleVersion after first SetDesignSystem ({versionBeforeFirstSwitch} -> {appearance.Current.StyleVersion}).");
        Assert.Equal(host.Components.StyleVersion, appearance.Current.StyleVersion);
        Assert.True(host.RenderFrame());
        Assert.Equal(2, host.LayoutPassCount);
        Assert.True(appearance.SetDesignSystem(glass.Id));
        Assert.True(host.RenderFrame());
        Assert.Equal(3, host.LayoutPassCount);

        // Light -> Dark switch: O(1) PaletteOnly redraw (0 relayouts!) even with a theme-dependent 2D <Canvas> active,
        // and NeedsPaletteRedraw MUST clear cleanly so NeedsFrame becomes false (no infinite spin!).
        Assert.True(appearance.SetColorScheme(ColorScheme.Dark));
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame());
        Assert.Equal(3, host.LayoutPassCount);
        Assert.Equal(1, host.PaletteOnlyRedrawCount);
        Assert.Equal(1L, host.Components.StyleInvalidationStats.PaletteOnlyInvalidations);
        Assert.False(host.NeedsFrame);
        Assert.False(host.RenderFrame());

        // Identical-rule different-ID switch (glass -> glassLightOverride) while in Dark mode:
        // only LightPaletteOverride differs (inactive scheme!), so 0 frames scheduled!
        Assert.True(appearance.SetDesignSystem(glassLightOverride.Id));
        Assert.Same(glassLightOverride, host.ActiveStyleProvider);
        Assert.False(host.NeedsFrame);
        Assert.False(host.RenderFrame());

        // Pinned Dark ignores OS Light scheme change (0 frames!).
        Assert.True(host.SetAccessibilityPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light)));
        Assert.Equal(SystemColorScheme.Dark, appearance.Current.EffectiveColorScheme);
        Assert.False(host.NeedsFrame);

        // Switch to ColorScheme.System -> adopts OS Light via O(1) PaletteOnly (0 relayouts!).
        Assert.True(appearance.SetColorScheme(ColorScheme.System));
        Assert.Equal(SystemColorScheme.Light, appearance.Current.EffectiveColorScheme);
        Assert.True(host.RenderFrame());
        Assert.Equal(3, host.LayoutPassCount);
        Assert.Equal(2, host.PaletteOnlyRedrawCount);
        Assert.False(host.NeedsFrame);

        // OS Dark-only change while following ColorScheme.System -> O(1) PaletteOnly (0 relayouts!).
        Assert.True(host.SetAccessibilityPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark)));
        Assert.Equal(SystemColorScheme.Dark, appearance.Current.EffectiveColorScheme);
        Assert.True(host.RenderFrame());
        Assert.Equal(3, host.LayoutPassCount);
        Assert.Equal(3, host.PaletteOnlyRedrawCount);
        Assert.False(host.NeedsFrame);

        // Combined OS Light + HighContrast change with synchronous reentrant RenderFrame inside _wakeupCallback:
        // MUST fire exactly 1 wakeup, run 1 full layout pass, 0 spurious PaletteOnlyRedrawCount increments, and 0 blur passes!
        int combinedWakeups = 0;
        int layoutBeforeCombined = host.LayoutPassCount;
        int paletteBeforeCombined = host.PaletteOnlyRedrawCount;
        host.SetWakeupCallback(() =>
        {
            combinedWakeups++;
            _ = host.RenderFrame();
        });
        Assert.True(host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true, systemColorScheme: SystemColorScheme.Light)));
        host.SetWakeupCallback(null);
        Assert.Equal(1, combinedWakeups);
        Assert.Equal(SystemColorScheme.Light, appearance.Current.EffectiveColorScheme);
        Assert.Equal(layoutBeforeCombined + 1, host.LayoutPassCount);
        Assert.Equal(paletteBeforeCombined, host.PaletteOnlyRedrawCount);
        Assert.Equal(0, host.GetM13Metrics().BackdropBlurCount);
        Assert.False(host.NeedsFrame);

        // Manual SetThemePalette override works cleanly; subsequent SetColorScheme(Dark) restores configured Dark palette.
        host.SetThemePalette(in customLight);
        Assert.True(host.RenderFrame());
        Assert.Equal(4, host.LayoutPassCount);
        Assert.Equal(4, host.PaletteOnlyRedrawCount);
        Assert.True(appearance.SetColorScheme(ColorScheme.Dark));
        Assert.True(host.RenderFrame());
        Assert.Equal(4, host.LayoutPassCount);
        Assert.Equal(5, host.PaletteOnlyRedrawCount);

        // Glass -> Compact preserves Dark scheme, updates layout width to 120pt, preserves mounted ComponentId, and updates StyleInvalidationStats.
        StyleInvalidationStats statsBeforeCompact = host.Components.StyleInvalidationStats;
        Assert.True(appearance.SetDesignSystem(compact.Id));
        Assert.True(host.RenderFrame());
        StyleInvalidationStats statsAfterCompact = host.Components.StyleInvalidationStats;
        Assert.Equal(SystemColorScheme.Dark, appearance.Current.EffectiveColorScheme);
        Assert.Equal(initialChildId, root.TrackedChildId);
        Assert.Equal(5, host.LayoutPassCount);
        Assert.True(statsAfterCompact.LayoutInvalidations > statsBeforeCompact.LayoutInvalidations);
        Assert.Equal(statsBeforeCompact.LayoutSolves + 1L, statsAfterCompact.LayoutSolves);
        Assert.Equal(statsBeforeCompact.PaintPasses + 1L, statsAfterCompact.PaintPasses);
        Assert.True(MathF.Abs(host.Arena.ActiveLayoutBoxes[(int)root.FirstButtonNodeIndex].Width - 120f) < 1f);
        Assert.False(host.NeedsFrame);

        // Post-mount ConfigureAppearance re-configuration: disposes prior service and keeps StyleVersion monotonic on no-op sync!
        uint verBeforeReconfig = appearance.Current.StyleVersion;
        IAppearanceService reconfigured = host.ConfigureAppearance(
            [compact, glass],
            initialSystem: compact.Id,
            initialColorScheme: ColorScheme.Dark,
            lightPalette: ThemePalettes.Light,
            darkPalette: ThemePalettes.Dark);
        Assert.False(appearance.SetDesignSystem(glass.Id)); // Prior service disposed!
        Assert.Equal(verBeforeReconfig, reconfigured.Current.StyleVersion); // No-op post-mount keeps version (never regresses to 1u)!
        Assert.False(host.NeedsFrame);

        // Reentrancy check: synchronous RenderFrame inside wakeup callback observes committed state.
        DesignSystemId observedInWakeup = DesignSystemId.None;
        bool wakeupRendered = false;
        host.SetWakeupCallback(() =>
        {
            observedInWakeup = reconfigured.Current.EffectiveSystemId;
            wakeupRendered = host.RenderFrame();
        });
        Assert.True(reconfigured.SetDesignSystem(glass.Id));
        Assert.Equal(glass.Id, observedInWakeup);
        Assert.True(wakeupRendered);
        Assert.False(host.NeedsFrame);
        host.SetWakeupCallback(null);

        // Dispose marks WebGpuAppearanceService disposed -> Set* returns false with 0 mutation and no throw.
        host.Dispose();
        Assert.False(reconfigured.SetDesignSystem(compact.Id));
        Assert.False(reconfigured.SetColorScheme(ColorScheme.Light));
        Assert.False(reconfigured.ClearDesignSystemOverride());
        Assert.False(reconfigured.ClearColorSchemeOverride());
        Assert.Equal(glass.Id, reconfigured.Current.EffectiveSystemId);

        // 3. Empty providers + initialSystem: default pre-mount ConfigureAppearance, plus direct AttachStyleProvider / SwitchStyleProvider on unconfigured host.
        using (var emptyBackend = new MockWebGpuBackend())
        using (var emptyHost = new RaviaWebGpuHost(emptyBackend))
        {
            IAppearanceService emptyApp = emptyHost.ConfigureAppearance(ReadOnlySpan<IStyleProvider>.Empty, initialSystem: default, initialColorScheme: ColorScheme.Dark);
            Assert.Equal(DesignSystemId.None, emptyApp.Current.EffectiveSystemId);
            Assert.Null(emptyApp.ActiveProvider);
            Assert.Equal(1u, emptyApp.Current.StyleVersion);
            Assert.Equal(1u, emptyHost.Components.StyleVersion);
        }

        using (var directBackend = new MockWebGpuBackend())
        using (var directHost = new RaviaWebGpuHost(directBackend))
        {
            Assert.True(await directHost.InitializeAsync("a9c-mf4-direct", 800f, 600f, 1f));
            ThemePalette basePalette = ThemePalettes.Dark;
            basePalette.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.2f, 0.3f, 0.9f, 1f));
            directHost.SetThemePalette(in basePalette);

            ThemePalette customDark = ThemePalettes.Dark;
            customDark.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.1f, 0.8f, 0.4f, 1f));
            ThemePalette directLight = ThemePalettes.Light;
            directLight.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.9f, 0.2f, 0.6f, 1f));
            ImmutableStyleProvider dualOverrideGlass = CreateGlassProvider("DirectGlassDual", lightOverride: directLight, darkOverride: customDark);
            ImmutableStyleProvider darkOnlyGlass = CreateGlassProvider("DirectGlassDarkOnly", darkOverride: customDark);

            directHost.AttachStyleProvider(glass, StyleImpact.Full);
            Assert.Same(glass, directHost.ActiveStyleProvider);
            directHost.MountRoot(new StyledButtonRoot { Count = 2 });
            Assert.False(directHost.NeedsFrame);
            Assert.Equal(basePalette.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));

            // SwitchStyleProvider with identical rules + dark palette override takes O(1) PaletteOnly (0 relayouts)!
            int layoutsBeforeDirect = directHost.LayoutPassCount;
            StyleImpact directImpact = directHost.SwitchStyleProvider(dualOverrideGlass);
            Assert.Equal(StyleImpact.PaletteOnly, directImpact);
            Assert.True(directHost.RenderFrame());
            Assert.Equal(layoutsBeforeDirect, directHost.LayoutPassCount);
            Assert.Equal(1, directHost.PaletteOnlyRedrawCount);
            Assert.Equal(customDark.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));

            // Repeat SwitchStyleProvider with same provider is strict no-op (StyleImpact.None, NeedsFrame == false).
            Assert.Equal(StyleImpact.None, directHost.SwitchStyleProvider(dualOverrideGlass));
            Assert.False(directHost.NeedsFrame);

            // M2 regression: OS scheme change under direct provider attachment swaps Dark <-> Light overrides.
            directHost.SetAccessibilityPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light));
            Assert.Equal(directLight.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
            Assert.True(directHost.RenderFrame());

            // M2 regression: switching to provider without Light override (darkOnlyGlass) restores base palette.
            _ = directHost.SwitchStyleProvider(darkOnlyGlass);
            Assert.Equal(basePalette.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
            Assert.True(directHost.RenderFrame());

            // Switching OS scheme back to Dark re-applies darkOnlyGlass.DarkPaletteOverride.
            directHost.SetAccessibilityPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark));
            Assert.Equal(customDark.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
            Assert.True(directHost.RenderFrame());

            // M2 regression: switching from override provider to non-override provider restores base palette.
            _ = directHost.SwitchStyleProvider(glass);
            Assert.Equal(basePalette.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
            Assert.True(directHost.RenderFrame());

            // M2 regression: clearing override provider via AttachStyleProvider(null) restores base palette cleanly.
            directHost.AttachStyleProvider(darkOnlyGlass, StyleImpact.Full);
            Assert.Equal(customDark.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
            Assert.True(directHost.RenderFrame());

            directHost.AttachStyleProvider(null, StyleImpact.Full);
            Assert.Null(directHost.ActiveStyleProvider);
            Assert.Equal(basePalette.GetColor(ThemeColorId.Accent), directHost.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
            Assert.True(directHost.RenderFrame());
            Assert.False(directHost.NeedsFrame);
        }

        // L3 regression: same-effective-scheme SetColorScheme preserves a manual SetThemePalette(custom).
        using (var l3Backend = new MockWebGpuBackend())
        using (var l3Host = new RaviaWebGpuHost(l3Backend))
        {
            Assert.True(await l3Host.InitializeAsync("a9c-l3-scheme", 800f, 600f, 1f));
            IAppearanceService l3Handle = l3Host.ConfigureAppearance(
                [glass, compact],
                glass.Id,
                ColorScheme.Dark);
            l3Host.MountRoot(new StyledButtonRoot { Count = 1 });
            Assert.False(l3Host.NeedsFrame);

            ThemePalette manual = ThemePalettes.Dark;
            manual.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.77f, 0.22f, 0.88f, 1f));
            l3Host.SetThemePalette(in manual);
            Assert.True(l3Host.RenderFrame());
            Assert.False(l3Host.NeedsFrame);

            Assert.True(l3Handle.SetColorScheme(ColorScheme.Dark));
            Assert.Equal(manual.GetColor(ThemeColorId.Accent), l3Host.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
            Assert.False(l3Host.NeedsFrame);

            // Switching to a different effective scheme (Light) DOES apply the Light palette.
            Assert.True(l3Handle.SetColorScheme(ColorScheme.Light));
            Assert.NotEqual(manual.GetColor(ThemeColorId.Accent), l3Host.Arena.ActivePalette.GetColor(ThemeColorId.Accent));
        }

        // 3. Direct IStyleInvalidationTarget integration with FakeAppearanceHostService & unstyled root no-spin check.
        using var extBackend = new MockWebGpuBackend();
        using var extHost = new RaviaWebGpuHost(extBackend);
        Assert.True(await extHost.InitializeAsync("a9c-mf4-ext", 800f, 600f, 1f));
        extHost.MountRoot<UnstyledStaticRoot>();
        Assert.False(extHost.NeedsFrame);

        var fakeCoordinator = new FakeAppearanceHostService(
            glass.Id, ColorScheme.Light, SystemColorScheme.Light, [glass, compact]);
        using IWindowAppearanceHandle win = fakeCoordinator.CreateWindow(extHost);
        // StyleImpact.None is strict no-op (0 frames).
        extHost.InvalidateStyles(99u, StyleImpact.None);
        Assert.False(extHost.NeedsFrame);
        // Non-palette invalidation on an unstyled root with 0 style consumers must NOT spin!
        Assert.True(win.SetDesignSystem(compact.Id));
        Assert.False(extHost.NeedsFrame);
        Assert.False(extHost.RenderFrame());
        // Pure PaletteOnly wakes host and completes with 0 relayouts!
        Assert.True(win.SetColorScheme(ColorScheme.Dark));
        Assert.True(extHost.NeedsFrame);
        Assert.True(extHost.RenderFrame());
        Assert.Equal(1, extHost.LayoutPassCount);
        Assert.Equal(1, extHost.PaletteOnlyRedrawCount);
        Assert.False(extHost.NeedsFrame);
    }

    [Fact]
    public async Task A9c_MF5_WebGpu1000ControlSaturationAndReducedEffectsHighContrastFallbackParity()
    {
        ImmutableStyleProvider glass = CreateGlassProvider();
        ImmutableStyleProvider compact = CreateCompactProvider();

        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("a9c-mf5", 1280f, 800f, 1f));

        IAppearanceService appearance = host.ConfigureAppearance([glass, compact], initialSystem: glass.Id, initialColorScheme: ColorScheme.Dark);
        var root = new StyledButtonRoot
        {
            Count = 1000,
            IncludeTranslucentFallbackCard = true,
            IncludeThemeAlphaBackdropCard = true,
        };
        _ = host.MountRoot(root);

        // 1. Standard GPU saturation: 256 FX descriptors, 256 inner shadows, 16 blur passes cap (matching emit_m6c.rs).
        Assert.Equal((uint)FrameArena.MaxFxDescriptors, host.Arena.FxDescriptorCount);
        Assert.Equal((uint)FrameArena.MaxInnerShadows, host.Arena.InnerShadowCount);
        WebGpuM13Metrics stdMetrics = host.GetM13Metrics();
        Assert.Equal(WebGpuBackdropBlurUpload.MaxBlurPassesPerFrame, stdMetrics.BackdropBlurCount);
        Assert.Equal(256, stdMetrics.InnerShadowInstanceCount);
        Assert.Equal(0, stdMetrics.DegradedBackdropCount);

        // 2. ReducedTransparency: 0 blur passes, all 256 glass buttons + 2 backdrop cards degrade (>= 240 alpha on baseBg & theme-alpha card).
        host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedTransparency: true));
        Assert.True(host.RenderFrame());
        WebGpuM13Metrics rtMetrics = host.GetM13Metrics();
        Assert.Equal(0, rtMetrics.BackdropBlurCount);
        Assert.Equal(258, rtMetrics.DegradedBackdropCount);
        bool sawBoosted240 = false;
        bool sawTranslucentFallback128 = false;
        bool sawThemeAlphaBoosted240 = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            if (kind is WebGpuPrimitiveInstance.KindQuad or WebGpuPrimitiveInstance.KindQuadAsymmetric)
            {
                if (inst.PackedFillColor == 0xFFFFFFF0u)
                {
                    sawBoosted240 = true;
                }

                if (inst.PackedFillColor == 0x10203080u)
                {
                    sawTranslucentFallback128 = true;
                }

                uint fillSlot = (inst.PackedMeta >> 8) & 0x7Fu;
                if (fillSlot == (uint)ThemeColorId.Accent && inst.PackedFillColor == (ColorToken.ThemeAlphaScaleFlag | 240u))
                {
                    sawThemeAlphaBoosted240 = true;
                }
            }
        }

        Assert.True(sawBoosted240, "ReducedTransparency must boost translucent literal glass background (#FFFFFF20) to 240 alpha (0xFFFFFFF0).");
        Assert.True(sawTranslucentFallback128, "ReducedTransparency preserves explicit BackdropFallbackColor (#10203080) verbatim.");
        Assert.True(sawThemeAlphaBoosted240, "ReducedTransparency must boost ThemeAlphaScaleFlag Accent(64) to 240 alpha.");

        // 3. HighContrast: 0 blur passes, translucent baseBg (#FFFFFF20), translucent explicit BackdropFallbackColor (#10203080),
        //    AND ThemeAlphaScaleFlag Accent(64) MUST all be forced to 255 opaque (matching software/effects.rs; native GPU emit_m6c.rs stays 240 in A9c).
        host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
        Assert.True(host.RenderFrame());
        WebGpuM13Metrics hcMetrics = host.GetM13Metrics();
        Assert.Equal(0, hcMetrics.BackdropBlurCount);
        Assert.Equal(258, hcMetrics.DegradedBackdropCount);
        bool sawOpaqueBase255 = false;
        bool sawOpaqueExplicitFallback255 = false;
        bool sawThemeAlphaOpaque255 = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            if (kind is WebGpuPrimitiveInstance.KindQuad or WebGpuPrimitiveInstance.KindQuadAsymmetric)
            {
                if (inst.PackedFillColor == 0xFFFFFFFFu)
                {
                    sawOpaqueBase255 = true;
                }

                if (inst.PackedFillColor == 0x102030FFu)
                {
                    sawOpaqueExplicitFallback255 = true;
                }

                uint fillSlot = (inst.PackedMeta >> 8) & 0x7Fu;
                if (fillSlot == (uint)ThemeColorId.Accent && inst.PackedFillColor == 0u)
                {
                    sawThemeAlphaOpaque255 = true;
                }
            }
        }

        Assert.True(sawOpaqueBase255, "HighContrast must boost translucent glass background (#FFFFFF20) to 255 opaque.");
        Assert.True(sawOpaqueExplicitFallback255, "HighContrast must boost explicit translucent BackdropFallbackColor (#10203080) to 255 opaque.");
        Assert.True(sawThemeAlphaOpaque255, "HighContrast must boost ThemeAlphaScaleFlag Accent(64) to 255 opaque.");

        // 4. RenderCapabilities.None (reduced-effects capability fallback): 0 blur, 0 inner shadows, 0 FX passes.
        host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        host.SetRenderCapabilities(RenderCapabilities.None);
        Assert.True(host.RenderFrame());
        WebGpuM13Metrics capNoneMetrics = host.GetM13Metrics();
        Assert.Equal(0, capNoneMetrics.BackdropBlurCount);
        Assert.Equal(0, capNoneMetrics.InnerShadowInstanceCount);
        Assert.Equal(0, capNoneMetrics.FxCoreInstanceCount);
        Assert.Equal(0, capNoneMetrics.FxProceduralInstanceCount);
        Assert.Equal(258, capNoneMetrics.DegradedBackdropCount);

        // 5. Switch to Compact: 0 FX descriptors, 0 liquid glass, 0 inner shadows (only the 2 explicit local-blur cards keep 2 backdrop blurs), button width updates to 120pt.
        host.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        Assert.True(appearance.SetDesignSystem(compact.Id));
        Assert.True(host.RenderFrame());
        Assert.Equal(0u, host.Arena.FxDescriptorCount);
        Assert.Equal(0, host.GetM13Metrics().LiquidGlassCount);
        Assert.Equal(2, host.GetM13Metrics().BackdropBlurCount);
        Assert.Equal(0, host.GetM13Metrics().InnerShadowInstanceCount);
        Assert.True(MathF.Abs(host.Arena.ActiveLayoutBoxes[(int)root.FirstButtonNodeIndex].Width - 120f) < 1f);
    }

    [Fact]
    public async Task A9c_MF6_WebGpu1000ControlRepeatedSwitchesZeroGcAndZeroIdleCpu()
    {
        ImmutableStyleProvider glass = CreateGlassProvider();
        ImmutableStyleProvider compact = CreateCompactProvider();

        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("a9c-mf6", 1280f, 800f, 1f));

        IAppearanceService appearance = host.ConfigureAppearance(
            [glass, compact],
            initialSystem: glass.Id,
            initialColorScheme: ColorScheme.Dark);
        var root = new StyledButtonRoot { Count = 1000 };
        _ = host.MountRoot(root);

        // Warm up all switch paths (Glass <-> Compact, Dark <-> Light PaletteOnly, HighContrast, RenderCapabilities.None).
        for (int w = 0; w < 3; w++)
        {
            RunRepeatedWebGpuSwitchCycle(host, appearance, glass.Id, compact.Id);
        }

        int layoutBefore = host.LayoutPassCount;
        int paletteBefore = host.PaletteOnlyRedrawCount;

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 6; i++)
        {
            RunRepeatedWebGpuSwitchCycle(host, appearance, glass.Id, compact.Id);
        }

        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, gcAfter - gcBefore);
        Assert.True(host.LayoutPassCount > layoutBefore);
        Assert.True(host.PaletteOnlyRedrawCount >= paletteBefore + 12);

        // Settled idle check: 0.0% idle CPU across 64 consecutive ticks.
        Assert.False(host.NeedsFrame);
        long idleGcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int t = 0; t < 64; t++)
        {
            Assert.False(host.NeedsFrame);
            Assert.False(host.RenderFrame());
        }

        long idleGcAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, idleGcAfter - idleGcBefore);
    }

    private static void RunRepeatedWebGpuSwitchCycle(
        RaviaWebGpuHost host,
        IAppearanceService appearance,
        DesignSystemId glassId,
        DesignSystemId compactId)
    {
        // PaletteOnly Dark -> Light -> Dark (0 layout passes!)
        int layoutSnap = host.LayoutPassCount;
        _ = appearance.SetColorScheme(ColorScheme.Light);
        _ = host.RenderFrame();
        _ = appearance.SetColorScheme(ColorScheme.Dark);
        _ = host.RenderFrame();
        if (host.LayoutPassCount != layoutSnap)
        {
            throw new InvalidOperationException("PaletteOnly unexpectedly triggered WebGPU relayout.");
        }

        // ReducedTransparency + HighContrast fallback
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
        _ = host.RenderFrame();
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        _ = host.RenderFrame();

        // Reduced capabilities fallback
        _ = host.SetRenderCapabilities(RenderCapabilities.None);
        _ = host.RenderFrame();
        _ = host.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        _ = host.RenderFrame();

        // Layout-changing Glass -> Compact -> Glass
        _ = appearance.SetDesignSystem(compactId);
        _ = host.RenderFrame();
        _ = appearance.SetDesignSystem(glassId);
        _ = host.RenderFrame();
    }
}
