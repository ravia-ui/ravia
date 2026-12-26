using System.Diagnostics;
using System.Runtime.CompilerServices;
using Acme.Controls;
using Ravia.Gpu;
using Ravia.Samples.M16.LaneA;
using Ravia.Samples.M16.Shared;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Tests;

/// <summary>
/// Full-suite <c>A9c</c> (<c>M16a.3</c>) blocking tests covering:
/// <list type="bullet">
/// <item><description><c>A9c-MF2</c>: Real <see cref="ImmutableStyleProvider"/> 1,000-control &amp; 256-control profiling vs frozen <c>M16.0</c> Release ceilings + indexed-vs-unindexed responsive comparison (<c>T4</c>, <c>T7</c>).</description></item>
/// <item><description><c>A9c-MF3</c>: Direct <see cref="RaviaSoftwareRenderer"/> + <see cref="RaviaGpuContext"/> CPU fallback parity under <c>Glass ↔ Compact</c>, <c>ReducedTransparency</c>, <c>HighContrast</c> (<c>255</c> opaque), 1,000-control saturation, and <c>0 B</c> steady-state managed GC (<c>T4</c>, <c>T6</c>, <c>T7</c>).</description></item>
/// <item><description><c>A9c-MF7</c>: Upgraded <see cref="LaneAShowcasePage"/> A9c benchmark/fallback telemetry (<c>904 × 470</c>, <c>0 B</c> steady-state GC, <c>0</c> truncation, clean <see cref="IDisposable.Dispose"/>).</description></item>
/// <item><description><c>A9c-MF8</c>: Frozen ABI/value-type struct sizes and <c>&lt;= 1,000</c> LOC modularity gates.</description></item>
/// </list>
/// </summary>
public sealed class LaneAM16StylePerformanceTests(ITestOutputHelper output)
{
    private const int FullFxControlCount = (int)FrameArena.MaxFxDescriptors; // 256
    private const int LargeControlCount = 1000;

    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleScopeId EditorScope = M16FakeStyleProviders.EditorScope;
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleClassId SurfaceClass = M16FakeStyleProviders.SurfaceClass;
    private static readonly StyleClassId PillClass = StyleClassId.FromName("pill");

    private sealed class UnindexedForwardingProvider(ImmutableStyleProvider inner) : IStyleProvider
    {
        public DesignSystemId Id => inner.Id;
        public string Name => inner.Name;
        public uint Version => inner.Version;
        public ThemePalette? LightPaletteOverride => inner.LightPaletteOverride;
        public ThemePalette? DarkPaletteOverride => inner.DarkPaletteOverride;
        public bool HasTarget(StyleTargetId target) => inner.HasTarget(target);
        public bool HasPublicClass(StyleClassId classId) => inner.HasPublicClass(classId);
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyRule(in key, ref target, ref impact);
        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyPublicClass(classId, state, breakpoint, ref target, ref impact);
    }

    private sealed class ThousandStyledButtonsRoot : RaviaComponent
    {
        public StyleOverride LocalPx5 { get; set; }
        public int Count { get; set; } = LargeControlCount;
        public uint FirstButtonNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            StyleOverride px5 = LocalPx5;
            Ravia.Style rootCol = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                AlignItems = AlignItems.FlexStart,
                Width = Dimension.Px(320f),
                Height = Dimension.Px(240f),
                Background = ColorToken.FromHexRgba(0x101828FFu),
            };
            _ = b.OpenCol(in rootCol, componentId: b.OwnerId.Value, stableKey: 1u);
            for (int i = 0; i < Count; i++)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(
                    ButtonTarget,
                    variant: (i & 1) == 0 ? PrimaryVariant : StyleVariantId.None);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in px5);
                Ravia.Style st = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
                uint idx = b.OpenButton(in st, componentId: b.OwnerId.Value, stableKey: (uint)(i + 10));
                if (i == 0)
                {
                    FirstButtonNodeIndex = idx;
                }

                b.ApplyStyleChannels(idx, in resolved);
                b.CloseButton();
            }

            b.CloseCol();
        }
    }

    private static ImmutableStyleProvider CreateGlassImmutableProvider()
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithLiquidGlass(14f, 0.35f, 0.12f, 0.45f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u));

        StyleOverride buttonBase = StyleOverride.Merge(
            in glassSurface,
            StyleOverride.Empty
                .WithPadding(8f, 16f)
                .WithBorderRadius(Corners.All(12f))
                .WithMinWidth(Dimension.Px(96f))
                .WithMinHeight(Dimension.Px(32f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));

        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), in buttonBase),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(4f, 8f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x3B82F640u))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(14f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in glassSurface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(8f)),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface),
                new(PillClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(999f))),
            ]);
    }

    private static ImmutableStyleProvider CreateCompactImmutableProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(0f);
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.CompactId,
            "Compact",
            1u,
            rules: [
                new(new StyleRuleLookupKey(ButtonTarget), StyleOverride.Empty.WithPadding(4f, 8f).WithWidth(Dimension.Px(120f)).WithMinHeight(Dimension.Px(28f)).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(2f, 6f)),
                new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(13f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in surface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(4f)),
            ],
            publicClasses: [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
                new(PillClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(999f))),
            ]);
    }

    [Fact]
    public void A9c_MF2_RealImmutableStyleProvider1000ControlProfilingAndCeilings()
    {
        bool enforceCeilings = string.Equals(
            Environment.GetEnvironmentVariable("RAVIA_ENFORCE_BENCH_CEILINGS"),
            "1",
            StringComparison.Ordinal);

        int warmup = enforceCeilings ? 20 : 3;
        int samples = enforceCeilings ? 100 : 8;

        ImmutableStyleProvider glass = CreateGlassImmutableProvider();
        ImmutableStyleProvider compact = CreateCompactImmutableProvider();
        var unindexedGlass = new UnindexedForwardingProvider(glass);
        StyleOverride px5 = StyleOverride.Empty.WithPaddingX(20f);
        StyleClassId[] twoClasses = [SurfaceClass, PillClass];
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(EditorScope);

        using var arena = new FrameArena();
        var noStyleHost = new ComponentHost();
        var styledHost = new ComponentHost();
        styledHost.AttachStyleProvider(glass);
        var mountedRoot = new ThousandStyledButtonsRoot { LocalPx5 = px5, Count = LargeControlCount };
        ComponentId mountedRootId = styledHost.MountRoot(mountedRoot);
        InteractionSnapshot snap = default;

        // 1. NoStylesheet (1,000 unstyled controls).
        (double medNoStyle, double p95NoStyle, double maxNoStyle, long gcNoStyle) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                int emitted = RenderButtons(arena, noStyleHost, LargeControlCount, in px5, in snap, StyleBreakpointBucket.None, StyleConditionFlags.None);
                if (emitted != LargeControlCount || arena.FxDescriptorCount != 0u)
                {
                    throw new InvalidOperationException("NoStylesheet invariant failed.");
                }

                return emitted;
            });

        // Establish 1,000-control styled Glass frame before PaletteOnly.
        styledHost.BeginRenderFrame();
        FrameBuilder initFb = arena.BeginFrame(1280f, 800f, 1f, in snap, styledHost);
        styledHost.RenderRoot(ref initFb, mountedRootId);
        styledHost.PruneUnvisitedChildren();
        Assert.Equal((uint)(LargeControlCount + 1), initFb.NodeCount);
        Assert.Equal((uint)FrameArena.MaxFxDescriptors, arena.FxDescriptorCount);
        Assert.False(styledHost.HasDirtyComponents);

        // 2. PaletteOnly (1,000 mounted controls: 0 geometry dirty marks).
        bool useLight = false;
        uint paletteVer = styledHost.StyleVersion;
        (double medPalette, double p95Palette, double maxPalette, long gcPalette) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                useLight = !useLight;
                paletteVer++;
                styledHost.InvalidateStyles(paletteVer, StyleImpact.PaletteOnly);
                arena.SetActivePalette(useLight ? ThemePalettes.Light : ThemePalettes.Dark);
                styledHost.CompletePaletteOnlyRedraw();
                if (styledHost.HasDirtyComponents)
                {
                    throw new InvalidOperationException("PaletteOnly unexpectedly dirtied component geometry.");
                }

                return 0;
            });

        // 3. GeometrySwitch_FullFx (256 Glass <-> Compact real ImmutableStyleProvider controls).
        bool compact256 = false;
        (double medFullFx, double p95FullFx, double maxFullFx, long gcFullFx) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                compact256 = !compact256;
                styledHost.AttachStyleProvider(compact256 ? compact : glass);
                int emitted = RenderButtons(arena, styledHost, FullFxControlCount, in px5, in snap, StyleBreakpointBucket.None, StyleConditionFlags.None);
                uint expectedFx = compact256 ? 0u : (uint)FullFxControlCount;
                if (emitted != FullFxControlCount ||
                    arena.FxDescriptorCount != expectedFx ||
                    arena.InnerShadowCount != expectedFx)
                {
                    throw new InvalidOperationException("GeometrySwitch_FullFx FX descriptor count mismatch.");
                }

                return emitted;
            });

        // 4. GeometrySwitch_1000 (1,000 Glass <-> Compact real ImmutableStyleProvider controls with 256 saturation).
        bool compact1000 = false;
        (double medLarge, double p95Large, double maxLarge, long gcLarge) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                compact1000 = !compact1000;
                styledHost.AttachStyleProvider(compact1000 ? compact : glass);
                int emitted = RenderButtons(arena, styledHost, LargeControlCount, in px5, in snap, StyleBreakpointBucket.None, StyleConditionFlags.None);
                uint expectedFx = compact1000 ? 0u : (uint)FrameArena.MaxFxDescriptors;
                uint expectedShadow = compact1000 ? 0u : (uint)FrameArena.MaxInnerShadows;
                if (emitted != LargeControlCount ||
                    arena.FxDescriptorCount != expectedFx ||
                    arena.InnerShadowCount != expectedShadow)
                {
                    throw new InvalidOperationException("GeometrySwitch_1000 saturation descriptor count mismatch.");
                }

                return emitted;
            });

        // 5. Indexed ImmutableStyleProvider vs unindexed forwarding wrapper under Breakpoint.Xl + Hover|Focus + @scope + 2 public classes (1,000 resolutions).
        StyleOverride indexedSample = default;
        StyleOverride unindexedSample = default;
        (double medIndexed, double p95Indexed, _, long gcIndexed) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                int accCount = 0;
                for (int i = 0; i < LargeControlCount; i++)
                {
                    var ctx = new ComponentStyleContext(
                        glass, ButtonTarget, (i & 1) == 0 ? PrimaryVariant : StyleVariantId.None,
                        isUnstyled: false, StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.Xl, in editorScope);
                    StyleOverride res = ctx.ResolveRoot(StyleOverride.None, in px5, twoClasses, out _);
                    if (i == 0)
                    {
                        indexedSample = res;
                    }

                    accCount += res.HasAny ? 1 : 0;
                }

                return accCount;
            });

        (double medUnindexed, double p95Unindexed, _, long gcUnindexed) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                int accCount = 0;
                for (int i = 0; i < LargeControlCount; i++)
                {
                    var ctx = new ComponentStyleContext(
                        unindexedGlass, ButtonTarget, (i & 1) == 0 ? PrimaryVariant : StyleVariantId.None,
                        isUnstyled: false, StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.Xl, in editorScope);
                    StyleOverride res = ctx.ResolveRoot(StyleOverride.None, in px5, twoClasses, out _);
                    if (i == 0)
                    {
                        unindexedSample = res;
                    }

                    accCount += res.HasAny ? 1 : 0;
                }

                return accCount;
            });

        Assert.Equal(unindexedSample, indexedSample);

        double speedup = medIndexed > 0.0 ? medUnindexed / medIndexed : 1.0;
        output.WriteLine(FormattableString.Invariant(
            $"A9c NoStylesheet             (1000 ctrls): median={medNoStyle:F4}ms p95={p95NoStyle:F4}ms max={maxNoStyle:F4}ms gc={gcNoStyle}B (M16.0 ceiling<=2.50ms)"));
        output.WriteLine(FormattableString.Invariant(
            $"A9c PaletteOnly              (1000 ctrls): median={medPalette:F4}ms p95={p95Palette:F4}ms max={maxPalette:F4}ms gc={gcPalette}B (M16.0 ceiling<=0.10ms)"));
        output.WriteLine(FormattableString.Invariant(
            $"A9c GeometrySwitch_FullFx    ( 256 ctrls): median={medFullFx:F4}ms p95={p95FullFx:F4}ms max={maxFullFx:F4}ms gc={gcFullFx}B (M16.0 ceiling<=1.25ms)"));
        output.WriteLine(FormattableString.Invariant(
            $"A9c GeometrySwitch_1000      (1000 ctrls): median={medLarge:F4}ms p95={p95Large:F4}ms max={maxLarge:F4}ms gc={gcLarge}B (M16.0 ceiling<=3.50ms)"));
        output.WriteLine(FormattableString.Invariant(
            $"A9c ResponsiveXl_HoverFocus  (1000 ctrls): indexed={medIndexed:F4}ms (p95={p95Indexed:F4}ms, gc={gcIndexed}B) vs unindexed={medUnindexed:F4}ms (p95={p95Unindexed:F4}ms, gc={gcUnindexed}B) speedup={speedup:F2}x"));

        Assert.Equal(0L, gcNoStyle);
        Assert.Equal(0L, gcPalette);
        Assert.Equal(0L, gcFullFx);
        Assert.Equal(0L, gcLarge);
        Assert.Equal(0L, gcIndexed);
        Assert.Equal(0L, gcUnindexed);

        if (enforceCeilings)
        {
            Assert.True(p95NoStyle <= 2.50, $"NoStylesheet p95 {p95NoStyle:F4}ms exceeded 2.50ms ceiling.");
            Assert.True(p95Palette <= 0.10, $"PaletteOnly p95 {p95Palette:F4}ms exceeded 0.10ms ceiling.");
            Assert.True(p95FullFx <= 1.25, $"GeometrySwitch_FullFx p95 {p95FullFx:F4}ms exceeded 1.25ms ceiling.");
            Assert.True(p95Large <= 3.50, $"GeometrySwitch_1000 p95 {p95Large:F4}ms exceeded 3.50ms ceiling.");
        }
    }

    [Fact]
    public void A9c_MF3_NativeTaffyAndSoftwareRendererFallbackParitySaturationAndZeroGc()
    {
        const uint Width = 320u;
        const uint Height = 240u;

        ImmutableStyleProvider glass = CreateGlassImmutableProvider();
        ImmutableStyleProvider compact = CreateCompactImmutableProvider();
        StyleOverride px5 = StyleOverride.Empty.WithPaddingX(20f);

        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var options = new RaviaSoftwareRendererOptions
        {
            Width = Width,
            Height = Height,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
        };
        using var software = new RaviaSoftwareRenderer(in options);
        byte[] rgbaBuffer = new byte[software.RequiredRgba8ByteLength];

        var host = new ComponentHost();
        var root = new ThousandStyledButtonsRoot { LocalPx5 = px5, Count = 1 };
        host.AttachStyleProvider(glass);
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot snap = default;

        // 1. Render single Glass button on CPU under Standard, ReducedTransparency, and HighContrast (alpha == 255).
        void RenderSoftwarePass(in AccessibilityPreferences prefs, in ThemePalette palette)
        {
            host.SetAccessibilityPreferences(in prefs);
            arena.SetAccessibilityPreferences(in prefs);
            arena.SetActivePalette(in palette);

            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(Width, Height, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            gpu.ComputeLayout(arena);
            RaviaStatus renderStatus = software.RenderFrame(gpu, arena, in palette, out _);
            if (renderStatus != RaviaStatus.Ok)
            {
                throw new InvalidOperationException($"Software render failed: {renderStatus}");
            }

            RaviaStatus copyStatus = software.CopyRgba8Straight(rgbaBuffer, out uint outW, out uint outH);
            if (copyStatus != RaviaStatus.Ok || outW != Width || outH != Height)
            {
                throw new InvalidOperationException($"CopyRgba8Straight failed: {copyStatus} ({outW}x{outH})");
            }
        }

        // Standard Glass on dark background.
        RenderSoftwarePass(AccessibilityPreferences.Default, ThemePalettes.Dark);
        LayoutBox glassBox = arena.ActiveLayoutBoxes[(int)root.FirstButtonNodeIndex];
        Assert.True(glassBox.Width >= 95.5f && glassBox.Width < 118f, $"Expected Glass button width ~96pt, got {glassBox.Width}.");
        int sampleX = Math.Clamp((int)(glassBox.X + (glassBox.Width * 0.5f)), 1, (int)Width - 2);
        int sampleY = Math.Clamp((int)(glassBox.Y + (glassBox.Height * 0.5f)), 1, (int)Height - 2);
        int pixelOffset = ((sampleY * (int)Width) + sampleX) * 4;
        byte stdR = rgbaBuffer[pixelOffset];
        byte stdG = rgbaBuffer[pixelOffset + 1];
        byte stdB = rgbaBuffer[pixelOffset + 2];

        // HighContrast Glass on dark background: degraded translucent fill (#3B82F640) boosted to 255 opaque (#3B82F6)!
        RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        byte hcR = rgbaBuffer[pixelOffset];
        byte hcG = rgbaBuffer[pixelOffset + 1];
        byte hcB = rgbaBuffer[pixelOffset + 2];
        byte hcA = rgbaBuffer[pixelOffset + 3];
        Assert.Equal((byte)255, hcA);
        Assert.True(Math.Abs(hcR - 0x3B) <= 1 && Math.Abs(hcG - 0x82) <= 1 && Math.Abs(hcB - 0xF6) <= 1,
            $"Expected HighContrast opaque #3B82F6 (±1), got ({hcR},{hcG},{hcB}) (standard was {stdR},{stdG},{stdB}).");

        // ReducedTransparency Glass blends 240-alpha #3B82F6 over #101828 (dimmer than HighContrast 255-alpha: ~234 B).
        RenderSoftwarePass(new AccessibilityPreferences(prefersReducedTransparency: true), ThemePalettes.Dark);
        byte rtR = rgbaBuffer[pixelOffset];
        byte rtG = rgbaBuffer[pixelOffset + 1];
        byte rtB = rgbaBuffer[pixelOffset + 2];
        Assert.Equal((byte)255, rgbaBuffer[pixelOffset + 3]);
        Assert.True(rtB < hcB && rtB >= 225,
            $"Expected ReducedTransparency 240-alpha blend ({rtR},{rtG},{rtB}) strictly dimmer than HighContrast 255-alpha ({hcR},{hcG},{hcB}) with rtB in [225, {hcB - 1}].");

        // 2. Switch Glass -> Compact: layout width updates to 120pt and FX count drops to 0.
        host.AttachStyleProvider(compact, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
        RenderSoftwarePass(AccessibilityPreferences.Default, ThemePalettes.Dark);
        LayoutBox compactBox = arena.ActiveLayoutBoxes[(int)root.FirstButtonNodeIndex];
        Assert.True(MathF.Abs(compactBox.Width - 120f) < 1f, $"Expected Compact button width 120pt, got {compactBox.Width}.");
        Assert.Equal(0u, arena.FxDescriptorCount);

        // 3. 1,000-control saturation + repeated Glass <-> Compact switches on RaviaSoftwareRenderer with 0 B steady-state managed GC.
        root.Count = LargeControlCount;
        host.AttachStyleProvider(glass, StyleImpact.Full);
        RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        Assert.Equal((uint)FrameArena.MaxFxDescriptors, arena.FxDescriptorCount);

        // Warmup repeated switches + CopyRgba8Straight.
        bool useCompact = false;
        for (int w = 0; w < 2; w++)
        {
            useCompact = !useCompact;
            host.AttachStyleProvider(useCompact ? compact : glass, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4; i++)
        {
            useCompact = !useCompact;
            host.AttachStyleProvider(useCompact ? compact : glass, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            RenderSoftwarePass(new AccessibilityPreferences(prefersHighContrast: true), ThemePalettes.Dark);
        }

        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, gcAfter - gcBefore);
    }

    [Fact]
    public void A9c_MF7_UpgradedLaneAShowcasePageBenchmarkFallbacksZeroGcAndDispose()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var shellHost = new ComponentHost();
        try
        {
            host.AttachStyleProvider(CreateGlassImmutableProvider());
            var page = new LaneAShowcasePage();
            ComponentId pageId = host.MountRoot(page);
            InteractionSnapshot snap = default;

            // Initial render before running benchmark.
            host.BeginRenderFrame();
            FrameBuilder fb0 = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb0, pageId);
            host.PruneUnvisitedChildren();
            Assert.False(fb0.Truncated);
            Assert.False(page.LastPerfSnapshot.HasRun);

            // Trigger A9c controls: Red.Transp (501), HighContrast (502), Run 1k Bench (500).
            uint[] a9cClicks = [501u, 502u, 500u, 502u, 501u, 500u];
            foreach (uint key in a9cClicks)
            {
                var click = new UiEvent(UiEventKind.Click, stableKey: key);
                host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in click);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
                Assert.True(fb.NodeCount > 15u);
                Assert.False(fb.Truncated);
            }

            LaneAPerfSnapshot perf = page.LastPerfSnapshot;
            Assert.True(perf.HasRun);
            Assert.Equal(2, perf.RunCount);
            Assert.Equal(0L, perf.LastGcBytes);
            Assert.Equal((uint)FrameArena.MaxFxDescriptors, perf.SaturatedFxCount);
            Assert.Equal((uint)FrameArena.MaxInnerShadows, perf.SaturatedInnerShadowCount);
            Assert.False(perf.ReducedTransparencyActive);
            Assert.False(perf.HighContrastActive);

            // Verify existing A9a/A9b triggers remain intact.
            uint[] existingClicks = [100u, 102u, 300u, 301u, 302u, 303u];
            foreach (uint key in existingClicks)
            {
                var click = new UiEvent(UiEventKind.Click, stableKey: key);
                host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, in click);
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
                Assert.False(fb.Truncated);
            }

            // Warmup + 0 B steady-state GC proof for upgraded LaneAShowcasePage.
            for (int w = 0; w < 8; w++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
            }

            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
                host.RenderRoot(ref fb, pageId);
                host.PruneUnvisitedChildren();
            }

            long gcAfter = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, gcAfter - gcBefore);

            // Verify inside M16ShowcaseShell at 960 x 620.
            shellHost.AttachStyleProvider(CreateGlassImmutableProvider());
            var shell = new M16ShowcaseShell(initialTab: 1);
            shell.AttachHost(shellHost);
            ComponentId shellId = shellHost.MountRoot(shell);
            shellHost.BeginRenderFrame();
            FrameBuilder shellFb = arena.BeginFrame(960f, 620f, 1f, in snap, shellHost);
            shellHost.RenderRoot(ref shellFb, shellId);
            shellHost.PruneUnvisitedChildren();
            Assert.False(shellFb.Truncated);

            host.Clear();
            page.Dispose();
            page.Dispose(); // Idempotent double-dispose.
        }
        finally
        {
            host.Clear();
            shellHost.Clear();
        }
    }

    [Fact]
    public void A9c_MF8_AbiSizesAndTouchedNonTestFilesStayWithinLocLimits()
    {
        Assert.Equal(256, Unsafe.SizeOf<ElementNode>());
        Assert.Equal(32, Unsafe.SizeOf<NodeEffectExt>());
        Assert.Equal(12, Unsafe.SizeOf<NodeLayoutExt>());
        Assert.Equal(8, Unsafe.SizeOf<StyleTargetId>());
        Assert.Equal(80, Unsafe.SizeOf<StyleScopeChain>());
        Assert.Equal(112, Unsafe.SizeOf<ComponentStyleContext>());
        Assert.Equal(552, Unsafe.SizeOf<StyleOverride>());

        string repoRoot = FindRepoRoot();
        (string Path, int MaxLoc)[] files =
        [
            ("src/Ravia/Styling/ImmutableStyleProvider.cs", 1000),
            ("src/Ravia/Styling/ImmutableStyleProvider.Indexing.cs", 1000),
            ("src/Ravia/Styling/ComponentStyleContext.cs", 580),
            ("src/Ravia/Styling/ComponentStyleContext.Cascade.cs", 1000),
            ("src/Ravia/Styling/ComponentStyleContext.Indexed.cs", 1000),
            ("src/Ravia.WebGpu/RaviaWebGpuHost.cs", 1000),
            ("src/Ravia.WebGpu/RaviaWebGpuHost.Styling.cs", 1000),
            ("src/Ravia.WebGpu/WebGpuInstanceEmitter.M13.cs", 1000),
            ("src/Ravia.WebGpu/WebGpuInstanceEmitter.Helpers.cs", 1000),
            ("samples/Ravia.Samples.M16/LaneA/LaneAPerformanceProbe.cs", 1000),
            ("samples/Ravia.Samples.M16/LaneA/LaneAShowcasePage.cs", 1000),
        ];

        foreach ((string rel, int maxLoc) in files)
        {
            string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), $"Expected A9c file '{rel}' to exist.");
            int loc = File.ReadLines(full).Count();
            Assert.True(loc <= maxLoc, $"Non-test file '{rel}' has {loc} lines (max allowed: {maxLoc}).");
        }
    }

    private static int RenderButtons(
        FrameArena arena,
        ComponentHost host,
        int controlCount,
        in StyleOverride px5,
        in InteractionSnapshot snap,
        StyleBreakpointBucket breakpoint,
        StyleConditionFlags conditions)
    {
        FrameBuilder fb = arena.BeginFrame(1280f, 800f, 1f, in snap, host);
        Ravia.Style rootCol = Ravia.Style.Default with { Direction = FlexDirection.Column };
        _ = fb.OpenCol(in rootCol, stableKey: 1u);
        int emitted = 0;
        for (int i = 0; i < controlCount; i++)
        {
            ComponentStyleContext ctx = fb.GetComponentStyle(
                ButtonTarget,
                variant: (i & 1) == 0 ? PrimaryVariant : StyleVariantId.None,
                conditions: conditions,
                breakpoint: breakpoint);
            StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in px5);
            Ravia.Style st = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
            uint idx = fb.OpenButton(in st, componentId: 1u, stableKey: (uint)(i + 10));
            fb.ApplyStyleChannels(idx, in resolved);
            fb.CloseButton();
            emitted++;
        }

        fb.CloseCol();
        if (fb.Truncated || fb.NodeCount != (uint)(controlCount + 1))
        {
            throw new InvalidOperationException("Benchmark frame truncated or emitted unexpected node count.");
        }

        return emitted;
    }

    private static (double MedianMs, double P95Ms, double MaxMs, long TotalGcBytes) MeasureWorkload(
        int warmup,
        int samples,
        Func<int> work)
    {
        for (int i = 0; i < warmup; i++)
        {
            _ = work();
        }

        double[] timings = new double[samples];
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            _ = work();
            long t1 = Stopwatch.GetTimestamp();
            timings[i] = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
        }

        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        Array.Sort(timings);
        double median = timings[samples / 2];
        double p95 = timings[Math.Min(samples - 1, (int)Math.Ceiling(samples * 0.95) - 1)];
        double max = timings[samples - 1];
        return (median, p95, max, gcAfter - gcBefore);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
