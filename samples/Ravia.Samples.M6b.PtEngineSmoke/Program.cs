using Ravia.PtEngineSmoke.Native;
using Ravia.PtEngineSmoke.Native.HotPath;
using Ravia.Rust;

BuiltinTemplateSummary[] builtins = PtEngineSmokeMethods.ListBuiltinTemplates();
if (builtins.Length == 0)
{
    throw new InvalidOperationException("Expected pt-engine built-in templates.");
}

string tempBundle = Path.Combine(Path.GetTempPath(), $"ravia-pt-smoke-{Guid.NewGuid():N}");
Directory.CreateDirectory(tempBundle);
try
{
    ProjectSmokeSummary summary = PtEngineSmokeMethods.OpenAndIndexSmoke(tempBundle, 5);
    if (string.IsNullOrWhiteSpace(summary.ProjectId) || summary.PhotoCount != 5)
    {
        throw new InvalidOperationException($"Unexpected pt-engine smoke summary: {summary}");
    }

    long gcDelta = RunZeroGcSliceCheck();
    if (gcDelta != 0 || PtSmokeHotPath.pt_smoke_live_allocations() != 0)
    {
        throw new InvalidOperationException(
            $"Hot-path invariant failed: gcDelta={gcDelta}, live={PtSmokeHotPath.pt_smoke_live_allocations()}");
    }

    Console.WriteLine(
        $"PT_ENGINE_SMOKE_PASS: builtins={builtins.Length}, projectId={summary.ProjectId}, photos={summary.PhotoCount}, ranked={summary.RankedCount}, hotPathGc={gcDelta} B");
}
finally
{
    if (Directory.Exists(tempBundle))
    {
        Directory.Delete(tempBundle, recursive: true);
    }
}

static unsafe long RunZeroGcSliceCheck()
{
    RunOne();
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 200; i++)
    {
        RunOne();
    }

    return GC.GetAllocatedBytesForCurrentThread() - before;

    static void RunOne()
    {
        nuint len = 0;
        int code = 0;
        byte* ptr = PtSmokeHotPath.pt_smoke_render_rgba(16, 16, &len, &code);
        RustFfiException.ThrowIfError(code, "pt_smoke_render_rgba");
        using var lease = new RustSliceLease(ptr, len, &PtSmokeHotPath.pt_smoke_free_bytes);
        if (lease.Span.Length != 1024 || lease.Span[0] != 0x7F)
        {
            throw new InvalidOperationException("Unexpected RGBA slice content.");
        }
    }
}
