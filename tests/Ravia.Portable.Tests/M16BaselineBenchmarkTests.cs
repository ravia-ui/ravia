using System.Diagnostics;
using System.Runtime.CompilerServices;
using Acme.Controls;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Portable.Tests;

/// <summary>
/// <c>M16.0</c> <c>prototype</c> baseline &amp; <c>0 B</c> steady-state GC benchmark suite measuring:
/// <list type="bullet">
/// <item><description><c>NoStylesheet</c>: 1,000 unstyled controls (no active provider fast path).</description></item>
/// <item><description><c>PaletteOnly</c>: 1,000 mounted controls with <c>InvalidateStyles(PaletteOnly)</c> + <c>FrameArena.SetActivePalette</c>, asserting zero geometry dirty marks.</description></item>
/// <item><description><c>GeometrySwitch_FullFx</c>: 256 Glass ↔ Compact buttons (100% FX &amp; inner-shadow capacity within <see cref="FrameArena.MaxFxDescriptors"/>).</description></item>
/// <item><description><c>GeometrySwitch_1000Controls</c>: 1,000 Glass ↔ Compact buttons exercising capacity-fallback saturation at 256 FX descriptors.</description></item>
/// </list>
/// Always enforces <c>0 B</c> GC and structural assertions; timed Release ceilings enforce when <c>RAVIA_ENFORCE_BENCH_CEILINGS=1</c>.
/// </summary>
public sealed class M16BaselineBenchmarkTests(ITestOutputHelper output)
{
    private const int FullFxControlCount = (int)FrameArena.MaxFxDescriptors; // 256
    private const int LargeControlCount = 1000;

    private sealed class ThousandButtonRoot : RaviaComponent
    {
        public StyleOverride LocalPx5 { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            StyleOverride px5 = LocalPx5;
            Ravia.Style rootCol = Ravia.Style.Default with { Direction = FlexDirection.Column };
            _ = b.OpenCol(in rootCol, componentId: b.OwnerId.Value, stableKey: 1u);
            for (int i = 0; i < LargeControlCount; i++)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(
                    M16FakeStyleProviders.ButtonTarget,
                    variant: (i & 1) == 0 ? M16FakeStyleProviders.PrimaryVariant : StyleVariantId.None);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in px5);
                Ravia.Style st = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
                uint idx = b.OpenButton(in st, componentId: b.OwnerId.Value, stableKey: (uint)(i + 10));
                b.ApplyStyleChannels(idx, in resolved);
                b.CloseButton();
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void MF7_M16Baseline_1000ControlsZeroGcAndPrototypeCeilings()
    {
        bool enforceCeilings = string.Equals(
            Environment.GetEnvironmentVariable("RAVIA_ENFORCE_BENCH_CEILINGS"),
            "1",
            StringComparison.Ordinal);

        int warmup = enforceCeilings ? 20 : 2;
        int samples = enforceCeilings ? 100 : 4;

        using var arena = new FrameArena();
        var noStyleHost = new ComponentHost();
        var styledHost = new ComponentHost();
        styledHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
        StyleOverride px5 = M16FakeStyleProviders.PaddingX(20f);
        ComponentId mountedRootId = styledHost.MountRoot(new ThousandButtonRoot { LocalPx5 = px5 });
        InteractionSnapshot snap = default;

        // 1. NoStylesheet (1,000 controls, no active provider).
        (double medNoStyle, double p95NoStyle, double maxNoStyle, long gcNoStyle) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                int emitted = RenderControls(arena, noStyleHost, LargeControlCount, in px5, in snap);
                if (emitted != LargeControlCount || arena.FxDescriptorCount != 0u)
                {
                    throw new InvalidOperationException("NoStylesheet invariant failed.");
                }

                return emitted;
            });

        // Establish the 1,000-control styled Glass frame IMMEDIATELY before measuring PaletteOnly
        // so the active arena frame holds the styled 1,000-control tree (not NoStylesheet).
        FrameBuilder initFb = arena.BeginFrame(1280f, 800f, 1f, in snap, styledHost);
        styledHost.RenderRoot(ref initFb, mountedRootId);
        Assert.Equal((uint)(LargeControlCount + 1), initFb.NodeCount);
        Assert.Equal((uint)FrameArena.MaxFxDescriptors, arena.FxDescriptorCount);
        Assert.False(styledHost.HasDirtyComponents);

        // 2. PaletteOnly (1,000 mounted controls: InvalidateStyles(PaletteOnly) + SetActivePalette swap, asserting 0 geometry dirty marks).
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
                if (styledHost.HasDirtyComponents)
                {
                    throw new InvalidOperationException("PaletteOnly unexpectedly dirtied component geometry.");
                }

                return 0;
            });

        // 3. GeometrySwitch_FullFx (256 Glass <-> Compact buttons: 100% FX & inner-shadow capacity without saturation).
        bool toggleFullFxCompact = false;
        (double medFullFx, double p95FullFx, double maxFullFx, long gcFullFx) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                toggleFullFxCompact = !toggleFullFxCompact;
                styledHost.AttachStyleProvider(toggleFullFxCompact ? M16FakeStyleProviders.Compact : M16FakeStyleProviders.Glass);
                int emitted = RenderControls(arena, styledHost, FullFxControlCount, in px5, in snap);
                uint expectedFx = toggleFullFxCompact ? 0u : (uint)FullFxControlCount;
                if (emitted != FullFxControlCount ||
                    arena.FxDescriptorCount != expectedFx ||
                    arena.InnerShadowCount != expectedFx)
                {
                    throw new InvalidOperationException("GeometrySwitch_FullFx FX descriptor count mismatch.");
                }

                return emitted;
            });

        // 4. GeometrySwitch_1000Controls (1,000 Glass <-> Compact buttons exercising capacity-fallback saturation at 256 FX).
        bool toggleLargeCompact = false;
        (double medLargeSwitch, double p95LargeSwitch, double maxLargeSwitch, long gcLargeSwitch) = MeasureWorkload(
            warmup,
            samples,
            () =>
            {
                toggleLargeCompact = !toggleLargeCompact;
                styledHost.AttachStyleProvider(toggleLargeCompact ? M16FakeStyleProviders.Compact : M16FakeStyleProviders.Glass);
                int emitted = RenderControls(arena, styledHost, LargeControlCount, in px5, in snap);
                uint expectedFx = toggleLargeCompact ? 0u : (uint)FrameArena.MaxFxDescriptors;
                uint expectedShadow = toggleLargeCompact ? 0u : (uint)FrameArena.MaxInnerShadows;
                if (emitted != LargeControlCount ||
                    arena.FxDescriptorCount != expectedFx ||
                    arena.InnerShadowCount != expectedShadow)
                {
                    throw new InvalidOperationException("GeometrySwitch_1000 saturation descriptor count mismatch.");
                }

                return emitted;
            });

        int szTargetId = Unsafe.SizeOf<StyleTargetId>();
        int szScopeChain = Unsafe.SizeOf<StyleScopeChain>();
        int szContext = Unsafe.SizeOf<ComponentStyleContext>();
        int szOverride = Unsafe.SizeOf<StyleOverride>();

        output.WriteLine(FormattableString.Invariant(
            $"M16.0 Storage: StyleTargetId={szTargetId}B, StyleScopeChain={szScopeChain}B, ComponentStyleContext={szContext}B, StyleOverride={szOverride}B"));
        output.WriteLine(FormattableString.Invariant(
            $"M16.0 NoStylesheet          (1000 ctrls): median={medNoStyle:F4}ms p95={p95NoStyle:F4}ms max={maxNoStyle:F4}ms gc={gcNoStyle}B"));
        output.WriteLine(FormattableString.Invariant(
            $"M16.0 PaletteOnly           (1000 ctrls): median={medPalette:F4}ms p95={p95Palette:F4}ms max={maxPalette:F4}ms gc={gcPalette}B"));
        output.WriteLine(FormattableString.Invariant(
            $"M16.0 GeometrySwitch_FullFx ( 256 ctrls): median={medFullFx:F4}ms p95={p95FullFx:F4}ms max={maxFullFx:F4}ms gc={gcFullFx}B"));
        output.WriteLine(FormattableString.Invariant(
            $"M16.0 GeometrySwitch_1000   (1000 ctrls): median={medLargeSwitch:F4}ms p95={p95LargeSwitch:F4}ms max={maxLargeSwitch:F4}ms gc={gcLargeSwitch}B"));

        // Always assert 0 B steady-state GC across all 4 workloads.
        Assert.Equal(0L, gcNoStyle);
        Assert.Equal(0L, gcPalette);
        Assert.Equal(0L, gcFullFx);
        Assert.Equal(0L, gcLargeSwitch);
        Assert.Equal(8, szTargetId);

        if (enforceCeilings)
        {
            Assert.True(p95NoStyle <= 2.50, $"NoStylesheet p95 {p95NoStyle:F4}ms exceeded 2.50ms ceiling.");
            Assert.True(p95Palette <= 0.10, $"PaletteOnly p95 {p95Palette:F4}ms exceeded 0.10ms ceiling.");
            Assert.True(p95FullFx <= 1.25, $"GeometrySwitch_FullFx p95 {p95FullFx:F4}ms exceeded 1.25ms ceiling.");
            Assert.True(p95LargeSwitch <= 3.50, $"GeometrySwitch_1000 p95 {p95LargeSwitch:F4}ms exceeded 3.50ms ceiling.");
        }
    }

    private static int RenderControls(
        FrameArena arena,
        ComponentHost host,
        int controlCount,
        in StyleOverride px5,
        in InteractionSnapshot snap)
    {
        FrameBuilder fb = arena.BeginFrame(1280f, 800f, 1f, in snap, host);
        Ravia.Style rootCol = Ravia.Style.Default with { Direction = FlexDirection.Column };
        _ = fb.OpenCol(in rootCol, stableKey: 1u);
        int emitted = 0;
        for (int i = 0; i < controlCount; i++)
        {
            ComponentStyleContext ctx = fb.GetComponentStyle(
                M16FakeStyleProviders.ButtonTarget,
                variant: (i & 1) == 0 ? M16FakeStyleProviders.PrimaryVariant : StyleVariantId.None);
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
}
