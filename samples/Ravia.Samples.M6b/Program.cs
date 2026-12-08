using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia;
using Ravia.Gpu;
using Ravia.Rust;
using Ravia.Samples.M6b;
using Ravia.Samples.M6b.Native;
using Ravia.Samples.M6b.Native.HotPath;

if (args.Any(static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal)))
{
    Console.WriteLine("M6b shader cache warmup skipped (no swapchain required).");
    return 0;
}

await RunVerificationAsync();
return 0;

static async Task RunVerificationAsync()
{
    // 1. Domain lane (UniFFI): nested structs, field-less + tagged enums, Arc session, typed error, async + callbacks.
    using var session = new EditorSession("Initial Trip");
    TimelineSnapshot renamed = session.Apply(new EditCommand.Rename("Alps 2026"));
    if (renamed.Title != "Alps 2026" || renamed.Revision != 1)
    {
        throw new InvalidOperationException($"Unexpected rename snapshot: {renamed}");
    }

    var item = new TimelineItem(
        Id: "photo-1",
        Kind: MediaKind.Photo,
        Title: "Summit",
        Metrics: new ItemMetrics(0.95, 1920, 1080),
        Tags: ["alpine", "sunrise"],
        CropX: 0.5,
        CropY: 0.5,
        CropZoom: 1.0);
    _ = session.Apply(new EditCommand.AddItem(item));
    TimelineSnapshot cropped = session.Apply(new EditCommand.SetCrop("photo-1", 0.4, 0.6, 1.5));
    if (cropped.Items.Length != 1 || Math.Abs(cropped.Items[0].CropZoom - 1.5) > 1e-9)
    {
        throw new InvalidOperationException("Crop edit did not persist.");
    }

    bool caughtTypedError = false;
    try
    {
        _ = session.Apply(new EditCommand.Rename("   "));
    }
    catch (DomainException.InvalidInput)
    {
        caughtTypedError = true;
    }

    if (!caughtTypedError)
    {
        throw new InvalidOperationException("Expected DomainException.InvalidInput.");
    }

    TimelineSnapshot undone = session.Undo();
    if (Math.Abs(undone.Items[0].CropZoom - 1.0) > 1e-9)
    {
        throw new InvalidOperationException("Undo failed.");
    }

    _ = session.Redo();

    var callbacks = new ExportCallbacks();
    JobSummary summary = await RaviaM6bFixtureMethods.RunExportJob(session, callbacks);
    if (summary.TilesRendered != 1 || summary.TotalBytes != 256 || callbacks.TilesRendered != 1)
    {
        throw new InvalidOperationException($"Unexpected export summary: {summary}");
    }

    // 2. Hot-path lane (csbindgen + Ravia.Rust): 0 B steady-state GC over 1,000 iterations.
    long steadyStateGc = MeasureZeroGcHotPath();
    if (steadyStateGc != 0)
    {
        throw new InvalidOperationException($"Expected 0 B steady-state GC on Rust hot path, measured {steadyStateGc} B.");
    }

    // 3. Owned zero-copy ReadOnlyMemory<byte> + panic guard + zero native leaks.
    VerifyOwnedBufferAndPanicGuard();

    // 4. Coexistence with statically linked libravia_native.a (Ravia.Gpu headless render).
    VerifyRaviaNativeCoexistence();

    Console.WriteLine(
        $"M6b smoke-check PASS: domainRev={summary.Revision}, tiles={summary.TilesRendered}, hotPathGc={steadyStateGc} B, liveAllocs={NativeHotPath.m6b_live_allocations()}");
}

static unsafe long MeasureZeroGcHotPath()
{
    var state = new ProgressCounter();
    ulong token = ProgressTrampoline.Registry.Rent(state);
    try
    {
        delegate* unmanaged[Cdecl]<double, uint, ulong, void> cbPtr = &ProgressTrampoline.OnTick;

        // Warmup JIT/AOT paths before measuring.
        RunHotPathIteration(1, cbPtr, token);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (uint i = 0; i < 1_000; i++)
        {
            RunHotPathIteration(i, cbPtr, token);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        if (state.Ticks != 4_004)
        {
            throw new InvalidOperationException($"Unexpected progress tick count: {state.Ticks}");
        }

        return after - before;
    }
    finally
    {
        ProgressTrampoline.Registry.Return(token);
    }
}

static unsafe void RunHotPathIteration(
    uint seed,
    delegate* unmanaged[Cdecl]<double, uint, ulong, void> cbPtr,
    ulong token)
{
    nuint len = 0;
    int code = 0;
    byte* ptr = NativeHotPath.m6b_render_rgba_tile(16, 16, seed, &len, &code);
    RustFfiException.ThrowIfError(code, "m6b_render_rgba_tile");
    using var lease = new RustSliceLease(ptr, len, &NativeHotPath.m6b_free_bytes);
    ReadOnlySpan<byte> rgba = lease.Span;
    if (rgba.Length != 1024 || rgba[3] != 0xFF)
    {
        throw new InvalidOperationException("Unexpected RGBA tile contents.");
    }

    int progressCode = NativeHotPath.m6b_stream_progress(4, cbPtr, token);
    RustFfiException.ThrowIfError(progressCode, "m6b_stream_progress");
}

static unsafe void VerifyOwnedBufferAndPanicGuard()
{
    nuint len = 0;
    int code = 0;
    byte* ptr = NativeHotPath.m6b_render_rgba_tile(8, 8, 12, &len, &code);
    RustFfiException.ThrowIfError(code, "m6b_render_rgba_tile");

    using (var owned = new RustOwnedBuffer(ptr, len, &NativeHotPath.m6b_free_bytes))
    {
        ReadOnlyMemory<byte> memory = owned.AsMemory();
        using var pin = memory.Pin();
        if (memory.Length != 256 || memory.Span[0] != 12)
        {
            throw new InvalidOperationException("RustOwnedBuffer content mismatch.");
        }
    }

    nuint live = NativeHotPath.m6b_live_allocations();
    if (live != 0)
    {
        throw new InvalidOperationException($"Rust LIVE buffer leak detected: {live} remaining.");
    }

    int panicCode = NativeHotPath.m6b_panic_guard();
    if (RustFfiException.MapStatus(panicCode) != RustFfiStatus.Panic)
    {
        throw new InvalidOperationException($"Expected RustFfiStatus.Panic (255), got {panicCode}.");
    }
}

static void VerifyRaviaNativeCoexistence()
{
    using var ctx = new RaviaGpuContext();
    using var renderer = new RaviaHeadlessRenderer(64, 64);
    using var arena = new FrameArena();
    FrameBuilder b = arena.BeginFrame(logicalWidth: 64f, logicalHeight: 64f, dpiScale: 1f);
    Style style = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
    _ = b.OpenBox(in style);
    b.CloseBox();
    _ = renderer.RenderFrame(ctx, arena);
}

internal sealed class ProgressCounter
{
    public int Ticks;
    public double LastFraction;
}

internal static class ProgressTrampoline
{
    public static readonly RustCallbackRegistry<ProgressCounter> Registry = new(16);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static void OnTick(double fraction, uint step, ulong token)
    {
        if (Registry.TryGet(token, out ProgressCounter? counter))
        {
            counter.Ticks++;
            counter.LastFraction = fraction;
        }
    }
}
