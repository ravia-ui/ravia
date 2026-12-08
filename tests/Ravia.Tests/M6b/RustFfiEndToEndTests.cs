using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Rust;
using Ravia.Samples.M6b.Native;
using Ravia.Samples.M6b.Native.HotPath;
using Xunit;

namespace Ravia.Tests.M6b;

public sealed class RustFfiEndToEndTests
{
    private sealed class RecordingCallbacks(bool failTile = false) : JobHostCallbacks
    {
        public List<string> Stages { get; } = [];
        public int TileCalls { get; private set; }

        public void OnProgress(double fraction, string stage)
        {
            lock (Stages)
            {
                Stages.Add(stage);
            }
        }

        public byte[] RenderTile(string tileId, uint width, uint height)
        {
            TileCalls++;
            if (failTile)
            {
                return [1, 2, 3];
            }

            byte[] rgba = new byte[checked((int)(width * height * 4))];
            Array.Fill(rgba, (byte)0xEE);
            return rgba;
        }
    }

    private sealed class ProgressBucket
    {
        public int Count;
        public double LastFraction;
    }

    private static readonly RustCallbackRegistry<ProgressBucket> s_progressRegistry = new(32);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeProgress(double fraction, uint step, ulong token)
    {
        if (s_progressRegistry.TryGet(token, out ProgressBucket? bucket))
        {
            bucket.Count++;
            bucket.LastFraction = fraction;
        }
    }

    [Fact]
    public async Task DomainLane_NestedStructsTaggedEnumsSessionAsyncCallbacks()
    {
        using var session = new EditorSession("Initial");
        Assert.Equal(0u, session.HistoryLen());

        TimelineSnapshot renamed = session.Apply(new EditCommand.Rename("Dolomites"));
        Assert.Equal("Dolomites", renamed.Title);
        Assert.Equal(1u, renamed.Revision);

        var photo = new TimelineItem(
            Id: "p-01",
            Kind: MediaKind.Photo,
            Title: "Tre Cime",
            Metrics: new ItemMetrics(0.92, 4000, 3000),
            Tags: ["alps", "hike"],
            CropX: 0.5,
            CropY: 0.5,
            CropZoom: 1.0);
        TimelineSnapshot added = session.Apply(new EditCommand.AddItem(photo));
        Assert.Single(added.Items);
        Assert.Equal(MediaKind.Photo, added.Items[0].Kind);
        Assert.NotNull(added.Items[0].Metrics);
        Assert.Equal(4000u, added.Items[0].Metrics!.WidthPx);
        Assert.Equal(2, added.Items[0].Tags.Length);

        TimelineSnapshot cropped = session.Apply(new EditCommand.SetCrop("p-01", 0.3, 0.7, 2.25));
        Assert.Equal(2.25, cropped.Items[0].CropZoom, precision: 6);

        Assert.Throws<DomainException.InvalidInput>(() => session.Apply(new EditCommand.Rename("")));
        Assert.Throws<DomainException.NotFound>(() => session.Apply(new EditCommand.RemoveItem("missing")));

        TimelineSnapshot undone = session.Undo();
        Assert.Equal(1.0, undone.Items[0].CropZoom, precision: 6);
        TimelineSnapshot redone = session.Redo();
        Assert.Equal(2.25, redone.Items[0].CropZoom, precision: 6);

        var cb = new RecordingCallbacks();
        JobSummary summary = await RaviaM6bFixtureMethods.RunExportJob(session, cb);
        Assert.Equal("Dolomites", summary.Title);
        Assert.Equal(1u, summary.TilesRendered);
        Assert.Equal(256UL, summary.TotalBytes);
        Assert.Equal(1, cb.TileCalls);
        Assert.Equal(2, cb.Stages.Count);

        await Assert.ThrowsAsync<DomainException.CallbackFailed>(
            () => RaviaM6bFixtureMethods.RunExportJob(session, new RecordingCallbacks(failTile: true)));
    }

    [Fact]
    public unsafe void HotPath_SliceLeaseAndProgressCallback_AllocatesZeroBytes()
    {
        var bucket = new ProgressBucket();
        ulong token = s_progressRegistry.Rent(bucket);
        try
        {
            delegate* unmanaged[Cdecl]<double, uint, ulong, void> cbPtr = &OnNativeProgress;

            // Warmup before GC measurement.
            RunOnce(0, cbPtr, token);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (uint i = 0; i < 1_000; i++)
            {
                RunOnce(i, cbPtr, token);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0, after - before);
            Assert.Equal(4_004, bucket.Count);
            Assert.Equal(1.0, bucket.LastFraction, precision: 6);
            Assert.Equal((nuint)0, NativeHotPath.m6b_live_allocations());
        }
        finally
        {
            Assert.True(s_progressRegistry.Return(token));
        }

        static void RunOnce(
            uint seed,
            delegate* unmanaged[Cdecl]<double, uint, ulong, void> cbPtr,
            ulong token)
        {
            nuint len = 0;
            int code = 0;
            byte* ptr = NativeHotPath.m6b_render_rgba_tile(16, 16, seed, &len, &code);
            RustFfiException.ThrowIfError(code, "m6b_render_rgba_tile");
            using var lease = new RustSliceLease(ptr, len, &NativeHotPath.m6b_free_bytes);
            if (lease.Span.Length != 1024 || lease.Span[3] != 0xFF)
            {
                throw new InvalidOperationException("Unexpected tile pixel output.");
            }

            int pCode = NativeHotPath.m6b_stream_progress(4, cbPtr, token);
            RustFfiException.ThrowIfError(pCode, "m6b_stream_progress");
        }
    }

    [Fact]
    public unsafe void HotPath_PanicGuardNullChecksAndDoubleDispose_AreSafe()
    {
        int panicCode = NativeHotPath.m6b_panic_guard();
        Assert.Equal(RustFfiStatus.Panic, RustFfiException.MapStatus(panicCode));

        nuint len = 0;
        int code = 0;
        byte* bad = NativeHotPath.m6b_render_rgba_tile(0, 8, 0, &len, &code);
        Assert.True(bad == null);
        Assert.Equal(RustFfiStatus.InvalidArgument, RustFfiException.MapStatus(code));

        byte* nullLen = NativeHotPath.m6b_render_rgba_tile(8, 8, 0, null, &code);
        Assert.True(nullLen == null);
        Assert.Equal(RustFfiStatus.NullPointer, RustFfiException.MapStatus(code));

        int nullCb = NativeHotPath.m6b_stream_progress(3, null, 0);
        Assert.Equal(RustFfiStatus.NullPointer, RustFfiException.MapStatus(nullCb));

        byte* ptr = NativeHotPath.m6b_render_rgba_tile(8, 8, 5, &len, &code);
        RustFfiException.ThrowIfError(code, "m6b_render_rgba_tile");
        using (var owned = new RustOwnedBuffer(ptr, len, &NativeHotPath.m6b_free_bytes))
        {
            Assert.Equal(256, owned.Length);
            using MemoryHandle h = owned.AsMemory().Pin();
            Assert.Equal(5, ((byte*)h.Pointer)[0]);
            ((IDisposable)owned).Dispose();
            // Still live until unpin!
            Assert.True(NativeHotPath.m6b_live_allocations() >= 1);
        }

        // Extra native double-free is safely ignored by Rust LIVE table.
        NativeHotPath.m6b_free_bytes(ptr, len);
        Assert.Equal((nuint)0, NativeHotPath.m6b_live_allocations());
    }
}
