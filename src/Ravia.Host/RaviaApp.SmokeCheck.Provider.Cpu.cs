using System.Diagnostics;
using Ravia.Gpu;
using Ravia.Host.Diagnostics;

namespace Ravia.Host;

public static partial class RaviaApp
{
    private static int RunProviderCpuBenchmarkAndGates(
        IDesktopHostProvider provider,
        WindowOptions options,
        SmokeCheckOptions? customSmoke,
        INativeWindowBackend backend,
        IDesktopWindowRendererSession session,
        ViewportMetrics metrics,
        FrameLoopController controller,
        double osBackendInitMs,
        double cpuInitMs,
        double firstFrameMs,
        FrameStepResult firstStep,
        int idleFrames,
        bool themeSwapOk)
    {
        if (provider.UsesNativeGpuContext && session.CpuRenderer is null)
        {
            Console.Error.WriteLine("FAIL: native CPU provider smoke check requires a live CpuFrameRenderer.");
            return 1;
        }

        for (int i = 0; i < CpuWarmupFrameCount; i++)
        {
            controller.MarkDirty();
            using (backend.EnterAutoreleasePool())
            {
                _ = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0)
                {
                    return 1;
                }
            }
        }

        double[] frameMs = new double[CpuBenchmarkFrameCount];
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < CpuBenchmarkFrameCount; i++)
        {
            long fStart = Stopwatch.GetTimestamp();
            controller.MarkDirty();
            using (backend.EnterAutoreleasePool())
            {
                _ = controller.StepIfDirty();
                if (controller.SurfaceTimeoutCount != 0)
                {
                    return 1;
                }
            }

            frameMs[i] = Stopwatch.GetElapsedTime(fStart).TotalMilliseconds;
        }

        long gcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        ComputeLatencyStats(frameMs, out double meanMs, out double p95Ms);

        ulong footprintBytes = provider.UsesNativeGpuContext ? ProcessMetrics.GetPhysicalFootprintBytes() : 0UL;
        double footprintMiB = footprintBytes / (1024.0 * 1024.0);
        ulong effectiveBudget = ResolveEffectiveCpuImageCacheBudget(options.MaxImageCacheBytes);

        bool verifyTrim = customSmoke?.VerifyAggressiveImageTrim ?? false;
        RaviaImageCacheStats imgBefore = default;
        bool hasBefore = session.CpuRenderer is not null && session.CpuRenderer.TryGetImageCacheStats(out imgBefore);
        ulong residentBefore = hasBefore ? imgBefore.ResidentBytes : 0UL;
        bool hasAfter = false;
        ulong residentAfter = 0UL;
        if (verifyTrim && session.CpuRenderer is not null)
        {
            session.CpuRenderer.TrimImageCache(aggressive: true);
            hasAfter = session.CpuRenderer.TryGetImageCacheStats(out RaviaImageCacheStats imgAfter);
            residentAfter = hasAfter ? imgAfter.ResidentBytes : ulong.MaxValue;
        }

        bool trimOk = session.CpuRenderer is null
            ? true
            : EvaluateAggressiveImageTrim(verifyTrim, hasBefore, hasAfter, residentAfter);
        bool hasMetalLayer = backend.SurfaceKind == RaviaSurfaceKind.CoreAnimationLayer &&
            backend.NativeSurfaceHandle != 0;

        bool isNativeMacCpu = provider.UsesNativeGpuContext &&
            string.Equals(provider.PlatformId, "macos", StringComparison.OrdinalIgnoreCase);
        string cpuModeLabel = isNativeMacCpu
            ? "MacOsCpuWindow"
            : $"ProviderCpuWindow ({provider.PlatformId})";

        RaviaRendererInfo info = session.RendererInfo;
        Console.WriteLine($"[Ravia M14 SmokeCheck] Mode={cpuModeLabel}");
        Console.WriteLine($"  Active Backend:        {info.ActiveBackend} (WgpuInitialized={info.WgpuInitialized}, HasMetalLayer={hasMetalLayer}, ActiveCapabilities={info.ActiveCapabilities})");
        if (isNativeMacCpu)
        {
            Console.WriteLine($"  OS AppKit IPC:         {osBackendInitMs:F2} ms (informational)");
            Console.WriteLine($"  CPU Renderer Init:     {cpuInitMs:F2} ms (informational)");
        }

        Console.WriteLine($"  Engine First Frame:    {firstFrameMs:F2} ms (kind={firstStep.Kind}, draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount})");
        Console.WriteLine($"  Live Idle Frames:      {idleFrames} over {CpuGuiIdleObserveMs:F0} ms (gate == 0)");
        Console.WriteLine($"  SW2 ThemeSwap:         {(themeSwapOk ? "PASS" : "FAIL")} (FullRender)");
        Console.WriteLine($"  {CpuBenchmarkFrameCount} Warm CPU Frames:   mean={meanMs:F3} ms, p95={p95Ms:F3} ms at {metrics.PhysicalWidth}x{metrics.PhysicalHeight} (SW3 informational goal <= {CpuInformationalFrameGoalMs:F1} ms @ 1x)");
        Console.WriteLine($"  GC Bytes/{CpuBenchmarkFrameCount}f:          {gcDeltaBytes} B (gate == 0 B)");
        if (provider.UsesNativeGpuContext)
        {
            Console.WriteLine($"  phys_footprint:        {footprintMiB:F2} MiB ({footprintBytes} B, informational)");
            if (hasBefore)
            {
                Console.WriteLine($"  CPU Image Cache:       {residentBefore} B / {effectiveBudget} B (trim={(trimOk ? "PASS" : "FAIL")})");
            }
        }

        return EvaluateCpuSmokeGates(
            info,
            hasMetalLayer,
            firstStep,
            idleFrames,
            themeSwapOk,
            gcDeltaBytes,
            residentBefore,
            effectiveBudget,
            trimOk);
    }
}
