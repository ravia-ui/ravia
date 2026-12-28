using System.Diagnostics;
using Ravia.Host;
using Ravia.Samples.M16.Web;
using Ravia.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Tests;

/// <summary>
/// Cost of a complete switch: request, render, layout and drawing through the real frame loop and headless GPU
/// renderer. Existing <c>M16</c> benchmarks stop after the managed render step. The headless renderer also waits for the
/// GPU and copies the 1280 × 800 image back (4,096,000 bytes). A window presents instead, which is not measured here.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM16E9cSwitchCostTests(ITestOutputHelper output)
{
    /// <summary><c>MAX_BLUR_PASSES_PER_FRAME</c> in <c>native/ravia_native/src/gpu/blur_pool.rs</c>. Later glass draws without a blur.</summary>
    private const int MaxNativeBlurPasses = 16;

    /// <summary>
    /// p95 limits in milliseconds: to Glass, steady Glass, to Compact, steady Compact, scheme, no-op. Each is twice the
    /// median p95 of three isolated runs (doc/benchmarks/m16.md). With 256 controls Glass is capped at two 120 Hz frames,
    /// because it misses 8.33 ms at p95 even without a switch.
    /// </summary>
    private static readonly double[] Limits256 = [16.67, 16.67, 3.55, 5.24, 4.94, 0.0020];

    private static readonly double[] Limits1000 = [28.36, 23.74, 6.14, 5.62, 4.95, 0.0022];

    [Theory]
    [InlineData(256)]
    [InlineData(1000)]
    public void CompleteSwitch_RendersOnce_KeepsSchemeSwitchLayoutFree_AndAllocatesNothing(int controls)
    {
        bool enforce = string.Equals(Environment.GetEnvironmentVariable("RAVIA_ENFORCE_BENCH_CEILINGS"), "1", StringComparison.Ordinal);
        int warmup = enforce ? 20 : 4;
        int samples = enforce ? 100 : 6;

        using RaviaTestHost host = CreateHost(controls);
        _ = host.PumpAndSettle();
        IAppearanceService appearance = host.Appearance!;
        FrameLoopController loop = host.Controller;
        DesignSystemId missing = DesignSystemId.FromName("missing");
        int nextScheme = 0;

        // A Glass frame costs more to draw, so each direction is compared with a steady frame of its own system.
        Measurement toGlass = MeasureSwitch(DesignSystems.Compact, DesignSystems.Glass);
        Measurement steadyGlass = Measure(host, warmup, samples, FrameStepKind.FullRender, loop.MarkDirty);
        int glassEffects = CountGlassEffects(host.Arena);
        Assert.Equal(Math.Min(controls, FrameArena.MaxFxDescriptors), glassEffects);
        output.WriteLine($"[M16 E9c] controls={controls} glass effects requested={glassEffects}, native GPU blur limit={MaxNativeBlurPasses} (executed passes are not measured)");
        Measurement toCompact = MeasureSwitch(DesignSystems.Glass, DesignSystems.Compact);
        Measurement steadyCompact = Measure(host, warmup, samples, FrameStepKind.FullRender, loop.MarkDirty);
        Measurement scheme = Measure(host, warmup, samples, FrameStepKind.CachedThemeRedraw, () =>
            Assert.True(appearance.SetColorScheme((nextScheme++ & 1) == 0 ? ColorScheme.Light : ColorScheme.Dark)));

        // A repeated or unknown selection presents nothing.
        DesignSystemId active = appearance.Current.EffectiveSystemId;
        int presented = loop.TotalPresentedFrames;
        Measurement noOp = Measure(host, warmup, samples, FrameStepKind.Idle, () =>
        {
            _ = appearance.SetDesignSystem(active);
            _ = appearance.SetColorScheme(appearance.Current.RequestedColorScheme);
            Assert.False(appearance.SetDesignSystem(DesignSystemId.None));
            Assert.False(appearance.SetDesignSystem(missing));
        });
        Assert.Equal(presented, loop.TotalPresentedFrames);
        Assert.Equal(active, appearance.Current.EffectiveSystemId);

        foreach ((string name, Measurement m) in new[]
        {
            ("to Glass", toGlass), ("steady Glass", steadyGlass), ("to Compact", toCompact), ("steady Compact", steadyCompact),
            ("scheme", scheme), ("no-op", noOp),
        })
        {
            output.WriteLine($"[M16 E9c] controls={controls} {name}: median={m.MedianMs:F4} ms, p95={m.P95Ms:F4} ms, max={m.MaxMs:F4} ms, gc={m.Bytes} B, layouts={m.LayoutSolves}, frames={m.Frames}");
            Assert.True(m.Bytes == 0, $"{name} with {controls} controls allocated {m.Bytes} B across {samples} frames.");
        }

        foreach (Measurement change in new[] { toGlass, toCompact })
        {
            Assert.Equal((ulong)samples, change.LayoutSolves);
            Assert.Equal(samples, change.Frames);
        }

        Assert.Equal(samples, scheme.Frames);
        Assert.Equal(0ul, scheme.LayoutSolves);
        Assert.Equal(0ul, noOp.LayoutSolves);

        if (enforce)
        {
            double[] limits = controls == 256 ? Limits256 : Limits1000;
            AssertWithin("to Glass", toGlass, limits[0]);
            AssertWithin("steady Glass", steadyGlass, limits[1]);
            AssertWithin("to Compact", toCompact, limits[2]);
            AssertWithin("steady Compact", steadyCompact, limits[3]);
            AssertWithin("scheme", scheme, limits[4]);
            AssertWithin("no-op", noOp, limits[5]);
        }

        Measurement MeasureSwitch(DesignSystemId from, DesignSystemId to) => Measure(
            host,
            warmup,
            samples,
            FrameStepKind.FullRender,
            () => Assert.True(appearance.SetDesignSystem(to)),
            prepare: () =>
            {
                _ = appearance.SetDesignSystem(from);
                _ = host.Pump();
            });
    }

    private static int CountGlassEffects(FrameArena arena)
    {
        int count = 0;
        for (uint i = 0; i < arena.ActiveNodes.Length; i++)
        {
            foreach (ref readonly GpuFxDescriptor effect in arena.GetNodeFxDescriptors(i))
            {
                count += effect.Kind == GpuFxKind.LiquidGlass ? 1 : 0;
            }
        }

        return count;
    }

    private static void AssertWithin(string name, Measurement measurement, double limitMs)
    {
        Assert.True(measurement.P95Ms <= limitMs, $"{name} took {measurement.P95Ms:F3} ms at p95, limit {limitMs} ms.");
    }

    private static RaviaTestHost CreateHost(int controls)
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark)
            .UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)
            .UseDesignSystem(DesignSystems.Compact)
            .UseColorScheme(ColorScheme.Dark)
            .UseRoot(_ => new StyledButtonGrid { Count = controls });
        return RaviaTestHost.Create(builder, RaviaTestHostOptions.ForHardwareOnly(1280f, 800f));
    }

    private static Measurement Measure(RaviaTestHost host, int warmup, int samples, FrameStepKind expected, Action request, Action? prepare = null)
    {
        double[] timings = new double[samples];
        long bytes = 0;
        ulong solves = 0;
        int frames = 0;
        for (int i = -warmup; i < samples; i++)
        {
            // Counted after prepare, so only the measured frame's own work is included.
            prepare?.Invoke();
            ulong solvesBefore = host.GpuContext.LayoutSolveCount;
            int framesBefore = host.Controller.TotalPresentedFrames;
            long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            request();
            FrameStepKind kind = host.Pump().Kind;
            long end = Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
            if (kind != expected)
            {
                throw new InvalidOperationException($"Expected {expected}, but the frame loop reported {kind}.");
            }

            if (i >= 0)
            {
                timings[i] = (end - start) * 1000.0 / Stopwatch.Frequency;
                bytes += allocated;
                solves += host.GpuContext.LayoutSolveCount - solvesBefore;
                frames += host.Controller.TotalPresentedFrames - framesBefore;
                if (host.Pump().Kind != FrameStepKind.Idle)
                {
                    throw new InvalidOperationException("The request needed more than one frame.");
                }
            }
        }

        Array.Sort(timings);
        return new Measurement(
            timings[samples / 2],
            timings[Math.Min(samples - 1, (int)Math.Ceiling(samples * 0.95) - 1)],
            timings[^1],
            bytes,
            solves,
            frames);
    }

    private readonly record struct Measurement(double MedianMs, double P95Ms, double MaxMs, long Bytes, ulong LayoutSolves, int Frames);

    private sealed class StyledButtonGrid : RaviaComponent
    {
        public int Count { get; init; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Ravia.Style grid = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                FlexWrap = FlexWrap.Wrap,
                AlignItems = AlignItems.FlexStart,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapRow = 2f,
                GapColumn = 2f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenRow(in grid, componentId: b.OwnerId.Value, stableKey: 1u);
            for (int i = 0; i < Count; i++)
            {
                ComponentStyleContext style = b.GetComponentStyle(
                    RaviaStyleTargets.Button,
                    variant: (i & 1) == 0 ? RaviaStyleVariants.Primary : StyleVariantId.None);
                StyleOverride resolved = style.ResolveRoot(StyleOverride.None, StyleOverride.None);
                Ravia.Style button = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolved);
                uint node = b.OpenButton(in button, componentId: b.OwnerId.Value, stableKey: (uint)(i + 10));
                b.ApplyStyleChannels(node, in resolved);
                b.CloseButton();
            }

            b.CloseRow();
        }
    }
}
