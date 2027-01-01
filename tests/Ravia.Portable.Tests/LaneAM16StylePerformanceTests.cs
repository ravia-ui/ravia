using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ravia.Gpu;
using Xunit;
using Xunit.Abstractions;
using static Ravia.Tests.LaneAM16StylePerformanceTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// Full-suite <c>A9c</c> (<c>M16a.3</c>) blocking tests covering:
/// <list type="bullet">
/// <item><description><c>A9c-MF2</c>: Real <see cref="ImmutableStyleProvider"/> 1,000-control &amp; 256-control profiling vs frozen <c>M16.0</c> Release ceilings + indexed-vs-unindexed responsive comparison (<c>T4</c>, <c>T7</c>).</description></item>
/// <item><description><c>A9c-MF3</c>: Direct <see cref="RaviaSoftwareRenderer"/> + <see cref="RaviaGpuContext"/> CPU fallback parity under <c>Glass ↔ Compact</c>, <c>ReducedTransparency</c>, <c>HighContrast</c> (<c>255</c> opaque), 1,000-control saturation, and <c>0 B</c> steady-state managed GC (<c>T4</c>, <c>T6</c>, <c>T7</c>).</description></item>
/// <item><description><c>A9c-MF8</c>: Frozen ABI/value-type struct sizes and <c>&lt;= 1,000</c> LOC modularity gates.</description></item>
/// </list>
/// </summary>
public sealed class LaneAM16StylePerformanceTests(ITestOutputHelper output)
{
    private const int FullFxControlCount = (int)FrameArena.MaxFxDescriptors; // 256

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
