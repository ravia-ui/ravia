using System.Diagnostics;
using Acme.Controls;

namespace Ravia.Samples.M16.LaneA;

/// <summary>
/// Value-type snapshot of the most recent on-demand <c>A9c</c> 1,000-control &amp; 256-control micro-profile
/// run inside <see cref="LaneAShowcasePage"/> (0 B GC during steady-state render).
/// </summary>
public readonly record struct LaneAPerfSnapshot(
    bool HasRun,
    double NoStylesheetMs,
    double PaletteOnlyMs,
    double Switch256Ms,
    double Switch1000Ms,
    long LastGcBytes,
    uint SaturatedFxCount,
    uint SaturatedInnerShadowCount,
    bool ReducedTransparencyActive,
    bool HighContrastActive,
    int RunCount);

/// <summary>
/// Zero-extra-arena on-demand <c>A9c</c> (<c>M16a.3</c>) performance &amp; reduced-effects fallback probe
/// reusing <see cref="LaneAShowcasePage"/>'s shared <see cref="FrameArena"/> (saving 4 MB idle RSS).
/// Benchmarks real <see cref="ImmutableStyleProvider"/> instances across <c>NoStylesheet</c>,
/// <c>PaletteOnly</c>, <c>Glass ↔ Compact</c> (256 full-FX &amp; 1,000 capacity-saturated controls),
/// and fallback degradation flags with <c>0 B</c> steady-state GC.
/// </summary>
internal sealed class LaneAPerformanceProbe
{
    private const int FullFxCount = (int)FrameArena.MaxFxDescriptors; // 256
    private const int LargeCount = 1000;
    private const int WarmupIterations = 2;
    private const int SampleIterations = 6;

    private static readonly StyleTargetId ButtonTarget = M16FakeStyleProviders.ButtonTarget;
    private static readonly StyleVariantId PrimaryVariant = M16FakeStyleProviders.PrimaryVariant;
    private static readonly StyleOverride LocalPx5 = StyleOverride.Empty.WithPaddingX(20f);

    private readonly ComponentHost _noStyleHost = new();
    private readonly ComponentHost _styledHost = new();
    private bool _reducedTransparency;
    private bool _highContrast;
    private LaneAPerfSnapshot _snapshot;

    /// <summary>Current zero-GC telemetry snapshot.</summary>
    public LaneAPerfSnapshot Snapshot => _snapshot;

    /// <summary>True when simulated <see cref="AccessibilityPreferences.PrefersReducedTransparency"/> is active.</summary>
    public bool ReducedTransparency => _reducedTransparency;

    /// <summary>True when simulated <see cref="AccessibilityPreferences.PrefersHighContrast"/> is active.</summary>
    public bool HighContrast => _highContrast;

    /// <summary>Toggles simulated <see cref="AccessibilityPreferences.PrefersReducedTransparency"/> without allocating.</summary>
    public void ToggleReducedTransparency()
    {
        _reducedTransparency = !_reducedTransparency;
        _snapshot = _snapshot with
        {
            ReducedTransparencyActive = _reducedTransparency,
            HighContrastActive = _highContrast,
        };
    }

    /// <summary>Toggles simulated <see cref="AccessibilityPreferences.PrefersHighContrast"/> without allocating.</summary>
    public void ToggleHighContrast()
    {
        _highContrast = !_highContrast;
        _snapshot = _snapshot with
        {
            ReducedTransparencyActive = _reducedTransparency,
            HighContrastActive = _highContrast,
        };
    }

    /// <summary>
    /// Executes an on-demand repeated-switch micro-benchmark strictly on <paramref name="sharedArena"/>
    /// (zero extra 4 MB <see cref="FrameArena"/> allocation) using real <see cref="ImmutableStyleProvider"/> instances.
    /// </summary>
    public void RunMicroBenchmark(
        FrameArena sharedArena,
        ImmutableStyleProvider glassProvider,
        ImmutableStyleProvider compactProvider)
    {
        ArgumentNullException.ThrowIfNull(sharedArena);
        ArgumentNullException.ThrowIfNull(glassProvider);
        ArgumentNullException.ThrowIfNull(compactProvider);

        var prefs = new AccessibilityPreferences(
            prefersReducedTransparency: _reducedTransparency,
            prefersHighContrast: _highContrast);
        sharedArena.SetAccessibilityPreferences(in prefs);
        _styledHost.SetAccessibilityPreferences(in prefs);

        InteractionSnapshot snap = default;
        long totalGc = 0L;

        // 1. NoStylesheet (1,000 unstyled controls).
        (double noStyleMs, long gcNoStyle) = MeasureAverageMs(
            WarmupIterations,
            SampleIterations,
            () => RenderBatch(sharedArena, _noStyleHost, LargeCount, in snap));
        totalGc += gcNoStyle;

        // Establish 1,000-control styled Glass frame before measuring PaletteOnly.
        _styledHost.AttachStyleProvider(glassProvider, StyleImpact.Full);
        RenderBatch(sharedArena, _styledHost, LargeCount, in snap);
        uint saturatedFx = sharedArena.FxDescriptorCount;
        uint saturatedShadows = sharedArena.InnerShadowCount;

        // 2. PaletteOnly (1,000 controls: InvalidateStyles(PaletteOnly) + SetActivePalette, 0 dirty marks).
        bool useLight = false;
        uint ver = _styledHost.StyleVersion;
        (double paletteMs, long gcPalette) = MeasureAverageMs(
            WarmupIterations,
            SampleIterations,
            () =>
            {
                useLight = !useLight;
                ver++;
                _styledHost.InvalidateStyles(ver, StyleImpact.PaletteOnly);
                sharedArena.SetActivePalette(useLight ? ThemePalettes.Light : ThemePalettes.Dark);
                _styledHost.CompletePaletteOnlyRedraw();
            });
        totalGc += gcPalette;

        // 3. GeometrySwitch_FullFx (256 Glass <-> Compact buttons).
        bool compact256 = false;
        (double switch256Ms, long gc256) = MeasureAverageMs(
            WarmupIterations,
            SampleIterations,
            () =>
            {
                compact256 = !compact256;
                _styledHost.AttachStyleProvider(compact256 ? compactProvider : glassProvider, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
                RenderBatch(sharedArena, _styledHost, FullFxCount, in snap);
            });
        totalGc += gc256;

        // 4. GeometrySwitch_1000 (1,000 Glass <-> Compact buttons exercising 256 FX saturation).
        bool compact1000 = false;
        (double switch1000Ms, long gc1000) = MeasureAverageMs(
            WarmupIterations,
            SampleIterations,
            () =>
            {
                compact1000 = !compact1000;
                _styledHost.AttachStyleProvider(compact1000 ? compactProvider : glassProvider, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
                RenderBatch(sharedArena, _styledHost, LargeCount, in snap);
            });
        totalGc += gc1000;

        // Reset sharedArena accessibility preferences back to default before caller restores its probe frame.
        sharedArena.SetAccessibilityPreferences(in AccessibilityPreferences.Default);

        _snapshot = new LaneAPerfSnapshot(
            HasRun: true,
            NoStylesheetMs: noStyleMs,
            PaletteOnlyMs: paletteMs,
            Switch256Ms: switch256Ms,
            Switch1000Ms: switch1000Ms,
            LastGcBytes: totalGc,
            SaturatedFxCount: saturatedFx,
            SaturatedInnerShadowCount: saturatedShadows,
            ReducedTransparencyActive: _reducedTransparency,
            HighContrastActive: _highContrast,
            RunCount: _snapshot.RunCount + 1);
    }

    private static void RenderBatch(
        FrameArena arena,
        ComponentHost host,
        int count,
        in InteractionSnapshot snap)
    {
        FrameBuilder fb = arena.BeginFrame(1280f, 800f, 1f, in snap, host);
        Ravia.Style rootCol = Ravia.Style.Default with { Direction = FlexDirection.Column };
        _ = fb.OpenCol(in rootCol, stableKey: 1u);
        for (int i = 0; i < count; i++)
        {
            ComponentStyleContext ctx = fb.GetComponentStyle(
                ButtonTarget,
                variant: (i & 1) == 0 ? PrimaryVariant : StyleVariantId.None,
                breakpoint: StyleBreakpointBucket.Xl);
            StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, in LocalPx5);
            Ravia.Style st = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
            uint idx = fb.OpenButton(in st, componentId: 1u, stableKey: (uint)(i + 10));
            fb.ApplyStyleChannels(idx, in resolved);
            fb.CloseButton();
        }

        fb.CloseCol();
    }

    private static (double AverageMs, long GcBytes) MeasureAverageMs(int warmup, int samples, Action work)
    {
        for (int i = 0; i < warmup; i++)
        {
            work();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++)
        {
            work();
        }

        long t1 = Stopwatch.GetTimestamp();
        long gcAfter = GC.GetAllocatedBytesForCurrentThread();
        double avgMs = (t1 - t0) * 1000.0 / (Stopwatch.Frequency * samples);
        return (avgMs, gcAfter - gcBefore);
    }
}
