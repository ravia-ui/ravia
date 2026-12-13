using Ravia.Gpu;
using Ravia.Host;
using Ravia.NativeModules.Generated;

namespace Ravia.Samples.M3a;

/// <summary>
/// Release NativeAOT-compatible self-check for Slice B5 (<c>[RaviaNativeModule]</c>): verifies macOS
/// <c>libSystem.B.dylib</c> <c>getpid()</c> round-trip and <c>0 B</c> steady-state GC across native calls
/// and pooled <c>RaviaNativeAsyncPool&lt;int&gt;</c> / <c>RaviaNativeEventTable</c> operations.
/// </summary>
public static class M11eNativeModuleSelfCheck
{
    /// <summary>Result summary from running <see cref="Verify"/>.</summary>
    public readonly record struct SelfCheckResult(
        bool Passed,
        int ProcessId,
        long SyncAllocBytes,
        long PoolAllocBytes,
        long EventAllocBytes,
        int EntryPointCount);

    /// <summary>Executes the NativeAOT-compatible self-check and returns structured metrics.</summary>
    public static SelfCheckResult RunAotSelfCheck() => Verify();

    /// <summary>Executes the native module self-check and returns structured metrics.</summary>
    public static SelfCheckResult Verify()
    {
        var module = new M11eSystemNativeModule();
        int pid = Environment.ProcessId;
        long syncAlloc = 0;

        if (OperatingSystem.IsMacOS())
        {
            // Warmup JIT/AOT resolver and P/Invoke stub.
            for (int w = 0; w < 8; w++)
            {
                pid = module.GetProcessId();
            }

            long beforeSync = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 500; i++)
            {
                int current = module.GetProcessId();
                if (current <= 0)
                {
                    return new SelfCheckResult(false, current, -1, -1, -1, M11eSystemNativeModule.GeneratedEntryPoints.Length);
                }

                pid = current;
            }

            syncAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeSync;
        }

        // Verify 0 B steady-state GC on generated RaviaNativeAsyncPool<int>.
        var pool = new RaviaNativeAsyncPool<int>(capacity: 8);
        for (int w = 0; w < 16; w++)
        {
            ValueTask<int> warmVt = pool.Rent(CancellationToken.None, out ulong warmToken);
            _ = pool.TrySetResult(warmToken, w);
            _ = warmVt.Result;
        }

        long beforePool = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
        {
            ValueTask<int> vt = pool.Rent(CancellationToken.None, out ulong token);
            _ = pool.TrySetResult(token, i);
            int res = vt.Result;
            if (res != i)
            {
                return new SelfCheckResult(false, pid, syncAlloc, -1, -1, M11eSystemNativeModule.GeneratedEntryPoints.Length);
            }
        }

        long poolAlloc = GC.GetAllocatedBytesForCurrentThread() - beforePool;

        // Verify 0 B steady-state GC on generated RaviaNativeEventTable<TSlot>.
        var eventTable = new RaviaNativeEventTable<SelfCheckEventSlot>(capacity: 8);
        var slot = new SelfCheckEventSlot();
        ulong evToken = eventTable.Register(slot);
        for (int w = 0; w < 8; w++)
        {
            if (eventTable.TryEnterInvoke(evToken, out SelfCheckEventSlot? warmSlot))
            {
                try
                {
                    warmSlot.Hits++;
                }
                finally
                {
                    warmSlot.ExitInvoke();
                }
            }
        }

        long beforeEv = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
        {
            if (eventTable.TryEnterInvoke(evToken, out SelfCheckEventSlot? liveSlot))
            {
                try
                {
                    liveSlot.Hits++;
                }
                finally
                {
                    liveSlot.ExitInvoke();
                }
            }
        }

        long evAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeEv;
        if (eventTable.TryRemove(evToken, out SelfCheckEventSlot? removed))
        {
            removed.MarkDisposed();
        }

        bool passed = pid > 0 &&
            syncAlloc == 0 &&
            poolAlloc == 0 &&
            evAlloc == 0 &&
            M11eSystemNativeModule.GeneratedEntryPoints.Length >= 4;

        return new SelfCheckResult(passed, pid, syncAlloc, poolAlloc, evAlloc, M11eSystemNativeModule.GeneratedEntryPoints.Length);
    }

    /// <summary>CLI entry point for <c>--check-native-module</c>.</summary>
    public static int RunCli()
    {
        SelfCheckResult res = Verify();

        // Also verify M3a App with the Native Module (B5) strip stays strictly within the <= 3 draw-call budget.
        const uint Width = 1024;
        const uint Height = 680;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(Width, Height);
        byte[] rgba = new byte[Width * Height * 4];
        var renderer = new SelfCheckHeadlessRenderer(ctx, headless, rgba);
        var scene = new ComponentScene<App>(new App());
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(Width, Height, 1f));
        FrameStepResult step = controller.StepIfDirty();
        bool drawCallsOk = step.Kind == FrameStepKind.FullRender && step.Stats.DrawCalls <= 3u;
        bool passed = res.Passed && drawCallsOk;

        Console.WriteLine(
            $"native-module-check={(passed ? "ok" : "failed")} pid={res.ProcessId} syncAlloc={res.SyncAllocBytes}B poolAlloc={res.PoolAllocBytes}B eventAlloc={res.EventAllocBytes}B entryPoints={res.EntryPointCount} drawCalls={step.Stats.DrawCalls} drawCallsOk={(drawCallsOk ? "true" : "false")}");
        return passed ? 0 : 1;
    }

    private sealed class SelfCheckHeadlessRenderer(RaviaGpuContext context, RaviaHeadlessRenderer headless, byte[] rgba) : IFrameRenderer
    {
        private ThemePalette _palette;
        private bool _hasPalette;

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette)
        {
            _palette = palette;
            _hasPalette = true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) =>
            _hasPalette
                ? headless.RenderFrame(context, arena, in _palette, out cachedFrameGeneration, rgba)
                : headless.RenderFrame(context, arena, out cachedFrameGeneration, rgba);

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            _hasPalette = true;
            return headless.RenderFrame(context, arena, in palette, out cachedFrameGeneration, rgba);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            context.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => headless.SetThemeAndRedraw(in _palette, rgba);

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            stats = headless.SetThemeAndRedraw(in _palette, rgba);
            return true;
        }
    }

    private sealed class SelfCheckEventSlot : RaviaNativeEventSlotBase
    {
        public int Hits;

        internal override void ReturnToPool()
        {
        }
    }
}
