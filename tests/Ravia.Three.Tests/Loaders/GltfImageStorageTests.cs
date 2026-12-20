using System.Runtime.InteropServices;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class GltfImageStorageTests
{
    private sealed class RegistrationFailure : GltfImageStorage
    {
        internal WaitHandle? Signal;

        internal override RegisteredWaitHandle RegisterRecovery(WaitHandle signal, WaitOrTimerCallback callback, object state)
        {
            Signal = signal;
            throw new OutOfMemoryException();
        }
    }

    [Fact]
    public void RegistrationFailureClosesSignalBeforeManagerDisposal()
    {
        using var loop = new DocumentTests.Loop();
        long baseline = F3Admission.Assets.Used;
        var probe = new RegistrationFailure();
        GltfImageStorage.OverrideForTests.Value = probe;
        try
        {
            var failure = Assert.Throws<GltfLoadException>(() => SceneTests.Load(loop, "bindings.glb"));
            Assert.Equal("Limit", failure.Code);
            Assert.NotNull(probe.Signal);
            Assert.Throws<ObjectDisposedException>(() => probe.Signal.WaitOne(0));
            Assert.Equal(baseline, F3Admission.Assets.Used);
        }
        finally
        {
            GltfImageStorage.OverrideForTests.Value = null;
        }
        using var retry = SceneTests.Load(loop, "bindings.glb");
        Assert.NotEmpty(retry.Materials);
    }

    private sealed class BlockingStorage(ManualResetEventSlim entered, ManualResetEventSlim resume) : GltfImageStorage
    {
        internal volatile bool Block;

        internal override nint Map(long bytes)
        {
            if (Block)
            {
                entered.Set();
                if (!resume.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            }
            return base.Map(bytes);
        }
    }

    [Fact]
    public async Task FinalRootKeepsRecoveryReservationUntilWorkerRetires()
    {
        using var loop = new DocumentTests.Loop();
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        byte[] bytes = SceneTests.Fixture("bindings.glb");
        var loader = new GLTFLoader((_, _) => new MemoryStream(bytes, writable: false), loop.Manager);
        var document = loader.ParseAsync("asset://Demo/models/bindings.glb");
        loop.Wait(() => document.IsCompleted);
        long documentBytes = AssetWorker.Retained.Used - retained;
        (await document).Dispose();
        Assert.Equal(retained, AssetWorker.Retained.Used);

        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        var probe = new BlockingStorage(entered, resume);
        GltfImageStorage.OverrideForTests.Value = probe;
        try
        {
            using var asset = SceneTests.LoadBytes(loop, "bindings.glb", bytes);
            var source = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;
            DecodeScheduler.FreeDecoded(source, true);
            probe.Block = true;
            DecodeScheduler.Request(source, null);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            asset.Dispose();
            Assert.Equal(retained + documentBytes + GltfResourceSet.OriginBytes, AssetWorker.Retained.Used);
        }
        finally
        {
            GltfImageStorage.OverrideForTests.Value = null;
            resume.Set();
        }
        loop.Wait(() => F3Admission.Assets.Used == assets);
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    private sealed class Permit : IDisposable
    {
        internal Permit() => Assert.True(AssetWorker.Worker.Wait(0));
        public void Dispose() => AssetWorker.Worker.Release();
    }

    private sealed class Probe : GltfImageStorage
    {
        internal nint CancelledOutput;
        internal bool Untouched;
        internal int Calls;
        internal int Fail;
        internal bool ThrowOnRelease;
        internal int ReturnFailure;
        internal int Returns;
        internal int Outstanding;
        internal CancellationTokenSource? Cancel;
        internal int CancelAt;
        internal int CancelAndThrowAt;

        internal override DecodedImageHandle Shell(int width, int height)
        {
            if (++Calls == Fail) throw new OutOfMemoryException();
            return base.Shell(width, height);
        }

        internal override nint Map(long bytes)
        {
            if (++Calls == Fail) return -1;
            if (Calls == CancelAndThrowAt)
            {
                Cancel!.Cancel();
                throw new EntryPointNotFoundException();
            }
            nint result = base.Map(bytes);
            if (result != -1) Outstanding++;
            if (Calls == CancelAt)
            {
                if (Calls > 1) CancelledOutput = result;
                Cancel?.Cancel();
            }
            return result;
        }

        internal override bool Unmap(nint address, long bytes)
        {
            if (address == CancelledOutput) Untouched = Marshal.ReadInt32(address) == 0;
            if (!base.Unmap(address, bytes)) return false;
            Outstanding--;
            Returns++;
            if (ThrowOnRelease) throw new EntryPointNotFoundException();
            return Returns != ReturnFailure;
        }
    }

    [Theory]
    [InlineData(4096, 36864)]
    [InlineData(16384, 49152)]
    [InlineData(65536, 65536)]
    [InlineData(131072, 131072)]
    public void FullTailIsReserved(int unit, long extent)
    {
        Assert.True(GltfImageStorage.Valid(unit));
        Assert.Equal(extent, GltfImageStorage.Round(33024, unit));
        Assert.Equal(unit, GltfImageStorage.Round(unit, unit));
        Assert.Equal(unit - 1, GltfImageStorage.Round(1, unit) - 1);
        Assert.Throws<OverflowException>(() => GltfImageStorage.Round(long.MaxValue, unit));
        foreach (int bad in new[] { -1, 0, 1, 2, 4095, 8193, 262144 }) Assert.False(GltfImageStorage.Valid(bad));
    }

    [Fact]
    public void EveryAcquisitionAndCancellationReturnsBothLedgers()
    {
        using var permit = new Permit();
        long transient = AssetWorker.Transient.Used;
        long assets = F3Admission.Assets.Used;
        long live = DecodedImageHandle.LiveBytes;
        GltfImageDecode[] images = [new(SceneTests.Fixture("transparent.png"), 0), new(SceneTests.Fixture("progressive.jpg"), 1)];
        for (int site = 1; site <= 5; site++)
        {
            var probe = new Probe { Fail = site };
            var failure = Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode(images, default, storage: probe));
            Assert.Equal(5, failure.Status);
            Assert.Contains(site <= 3 ? "/images/0" : "/images/1", failure.Message, StringComparison.Ordinal);
            Assert.Equal(site, probe.Calls);
            Verify(probe);
        }

        foreach (int site in new[] { 1, 3, 5 })
        {
            using var cancel = new CancellationTokenSource();
            var probe = new Probe { Cancel = cancel, CancelAt = site };
            Assert.Throws<OperationCanceledException>(() => GltfImageDecode.Decode(images, cancel.Token, storage: probe));
            if (site > 1) Assert.True(probe.Untouched);
            Verify(probe);
        }

        void Verify(Probe probe)
        {
            Assert.Equal(0, probe.Outstanding);
            Assert.Equal(0, DecodeScheduler.InFlight);
            Assert.Equal(transient, AssetWorker.Transient.Used);
            Assert.Equal(assets, F3Admission.Assets.Used);
            Assert.Equal(live, DecodedImageHandle.LiveBytes);
        }
    }

    [Fact]
    public void FaultLatchesAndUnreturnedTemporaryRangeStaysPaid()
    {
        using var permit = new Permit();
        long transient = AssetWorker.Transient.Used;
        long assets = F3Admission.Assets.Used;
        long live = DecodedImageHandle.LiveBytes;
        foreach (int site in new[] { 0, 3 })
        {
            using var cancel = new CancellationTokenSource();
            var probe = new Probe { ReturnFailure = 1, Cancel = cancel, CancelAt = site };
            using var image = new GltfImageDecode(SceneTests.Fixture("transparent.png"), 0);
            try
            {
                Assert.Equal(7, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], cancel.Token, storage: probe)).Status);
                Assert.True(probe.Faulted);
                Assert.Equal(2, probe.Returns);
                Assert.Equal(0, probe.Outstanding);
                long left = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
                AssetWorker.ReserveTransient(left);
                try
                {
                    Assert.Equal(7, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], default, storage: probe)).Status);
                }
                finally
                {
                    AssetWorker.ReleaseTransient(left);
                }

                Assert.Equal(3, probe.Calls);
                Assert.Equal(transient + GltfImageStorage.Granularity, AssetWorker.Transient.Used);
                Assert.Equal(assets + GltfImageStorage.Granularity, F3Admission.Assets.Used);
                Assert.Equal(live, DecodedImageHandle.LiveBytes);
            }
            finally
            {
                // The double actually unmapped both ranges. Only its synthetic lost debit remains.
                AssetWorker.ReleaseTransient(AssetWorker.Transient.Used - transient);
            }
        }
    }

    [Fact]
    public void ExactGrantAndHeldReaderAcrossRecovery()
    {
        using var permit = new Permit();
        long transient = AssetWorker.Transient.Used;
        long assets = F3Admission.Assets.Used;
        long live = DecodedImageHandle.LiveBytes;
        byte[] bytes = SceneTests.Fixture("transparent.png");
        using var image = new GltfImageDecode(bytes, 0);
        long charge = GltfImageStorage.Granularity + 256;
        long padding = AssetWorker.Transient.Limit - transient - charge - 262144 - Scratch(bytes);
        long held = padding + 1;
        AssetWorker.ReserveTransient(held);
        var probe = new Probe();
        try
        {
            Assert.Equal(5, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], default, storage: probe)).Status);
            Assert.Equal(0, probe.Calls);
            AssetWorker.ReleaseTransient(1);
            held--;
            GltfImageDecode.Decode([image], default, storage: probe);
        }
        finally
        {
            AssetWorker.ReleaseTransient(held);
        }

        using var first = image.Take();
        bool added = false;
        first.DangerousAddRef(ref added);
        try
        {
            Assert.True(first.TryGetPixels(out ulong address, out ulong count));
            Assert.Equal(16UL, count);
            first.Dispose();
            GltfImageDecode.Decode([image], default, storage: probe);
            using var next = image.Take();
            Assert.Equal(2, probe.Outstanding);
            Assert.Equal(transient + 2 * charge, AssetWorker.Transient.Used);
            Assert.Equal(assets + 2 * charge, F3Admission.Assets.Used);
            Assert.Equal(live + 32, DecodedImageHandle.LiveBytes);
            Assert.Equal(255, Marshal.ReadByte((nint)address));
            Assert.Equal(0, Marshal.ReadByte((nint)address, 3));
        }
        finally
        {
            if (added) first.DangerousRelease();
        }

        Assert.Equal(0, probe.Outstanding);
        Assert.Equal(transient, AssetWorker.Transient.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);
        Assert.Equal(live, DecodedImageHandle.LiveBytes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void LoaderAndRecoveryContainAcquisitionFailures(int site)
    {
        using var loop = new DocumentTests.Loop();
        long transient = AssetWorker.Transient.Used;
        long assets = F3Admission.Assets.Used;
        var probe = new Probe { Fail = site };
        GltfImageStorage.OverrideForTests.Value = probe;
        try
        {
            var failure = Assert.Throws<GltfLoadException>(() => SceneTests.Load(loop, "bindings.glb"));
            Assert.Equal("Limit", failure.Code);
            Assert.Equal(site, probe.Calls);
            Assert.Equal(0, probe.Outstanding);
            loop.Wait(() => F3Admission.Assets.Used == assets);
            using var asset = SceneTests.Load(loop, "bindings.glb");
            using var clone = asset.Scene.Clone();
            var source = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;
            asset.Dispose();
            DecodeScheduler.FreeDecoded(source, true);
            probe.Fail = probe.Calls + site;
            DecodeScheduler.Request(source, null);
            loop.Wait(() => source.LoadState == TextureLoadState.Failed);
            Assert.Equal(probe.Fail, probe.Calls);
            Assert.Null(source.DecodedImage);
        }
        finally
        {
            GltfImageStorage.OverrideForTests.Value = null;
        }

        loop.Wait(() => F3Admission.Assets.Used == assets);
        Assert.Equal(0, probe.Outstanding);
        Assert.Equal(transient, AssetWorker.Transient.Used);
    }

    [Fact]
    public void ReleaseExceptionsKeepBothLostDebitsAndOverrideCancellation()
    {
        using var permit = new Permit();
        long transient = AssetWorker.Transient.Used;
        long assets = F3Admission.Assets.Used;
        using var cancel = new CancellationTokenSource();
        var probe = new Probe { ThrowOnRelease = true, Cancel = cancel, CancelAt = 3 };
        using var image = new GltfImageDecode(SceneTests.Fixture("transparent.png"), 0);
        try
        {
            Assert.Equal(7, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], cancel.Token, storage: probe)).Status);
            Assert.True(probe.Faulted);
            Assert.Equal(2, probe.Returns);
            Assert.Equal(0, probe.Outstanding);
            Assert.Equal(transient + 2 * GltfImageStorage.Granularity, AssetWorker.Transient.Used);
            Assert.Equal(assets + 2 * GltfImageStorage.Granularity, F3Admission.Assets.Used);
            Assert.Equal(0, DecodeScheduler.InFlight);
        }
        finally
        {
            AssetWorker.ReleaseTransient(AssetWorker.Transient.Used - transient);
        }
    }

    [Fact]
    public void MalformedInspectionDefersIndexedDiagnosticsUntilSettlement()
    {
        using var permit = new Permit();
        using var image = new GltfImageDecode(new byte[] { 255, 216, 255, 217 }, 13);
        bool observed = false;
        long baseline = AssetWorker.Transient.Used;
        long transient = -1;
        int available = -1;
        void Observe(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
        {
            if (observed || args.Exception is not AssetFailure { Status: 3 } e ||
                !e.Message.Contains("/images/13", StringComparison.Ordinal)) return;
            observed = true;
            transient = AssetWorker.Transient.Used;
            available = F3Admission.Heavy.CurrentCount;
        }

        AppDomain.CurrentDomain.FirstChanceException += Observe;
        try
        {
            Assert.Equal(3, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], default)).Status);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Observe;
        }

        Assert.True(observed);
        Assert.Equal(baseline, transient);
        Assert.Equal(1, available);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FaultedRecoveryDrainsWithoutMapping(bool queuedBeforeFault)
    {
        using var loop = new DocumentTests.Loop();
        using var permit = new Permit();
        var probe = new Probe();
        using var image = Create();
        GltfImageDecode.Decode([image], default);
        using var origin = new GltfImageOrigin(image, new MemoryStream(), loop.Manager);
        DecodeScheduler.FreeDecoded(origin.Source, true);
        Assert.Equal(0, DecodeScheduler.BeginBatch(16, null, probe));
        bool batch = true;
        try
        {
            if (queuedBeforeFault)
            {
                DecodeScheduler.Request(origin.Source, null);
                Assert.NotNull(origin.Ticket.List);
            }

            long bytes = GltfImageStorage.Granularity;
            nint mapped = probe.Map(bytes);
            Assert.NotEqual(-1, mapped);
            probe.ReturnFailure = probe.Returns + 1;
            Assert.False(probe.Release(mapped, bytes));
            int calls = probe.Calls;
            if (queuedBeforeFault)
            {
                batch = false;
                DecodeScheduler.EndBatch();
                loop.Wait(() => origin.Source.LoadState == TextureLoadState.Failed);
            }
            else
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                DecodeScheduler.Request(origin.Source, null);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0, allocated);
            }

            Assert.Equal(TextureLoadState.Failed, origin.Source.LoadState);
            Assert.Null(origin.Ticket.List);
            _ = GltfImageOrigin.RetryFailed();
            Assert.Equal(TextureLoadState.Failed, origin.Source.LoadState);
            Assert.Equal(calls, probe.Calls);
        }
        finally
        {
            try { origin.Dispose(); }
            finally { if (batch) DecodeScheduler.EndBatch(); }
        }

        GltfImageDecode Create()
        {
            GltfImageStorage.OverrideForTests.Value = probe;
            try { return new GltfImageDecode(SceneTests.Fixture("transparent.png"), 0); }
            finally { GltfImageStorage.OverrideForTests.Value = null; }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void CancellationBeatsMappingErrorWhenCleanupSucceeded(int site)
    {
        using var permit = new Permit();
        using var cancel = new CancellationTokenSource();
        var probe = new Probe { Cancel = cancel, CancelAndThrowAt = site };
        using var image = new GltfImageDecode(SceneTests.Fixture("transparent.png"), 0);
        long transient = AssetWorker.Transient.Used;
        Assert.Throws<OperationCanceledException>(() => GltfImageDecode.Decode([image], cancel.Token, storage: probe));
        Assert.False(probe.Faulted);
        Assert.Equal(0, probe.Outstanding);
        Assert.Equal(transient, AssetWorker.Transient.Used);
    }

    [Fact]
    public void BatchRejectionDefersFailureUntilSettlement()
    {
        using var permit = new Permit();
        using var image = new GltfImageDecode(SceneTests.Fixture("transparent.png"), 0);
        long baseline = AssetWorker.Transient.Used;
        int available = -1;
        long transient = -1;
        int thread = Environment.CurrentManagedThreadId;
        void Observe(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
        {
            if (thread != Environment.CurrentManagedThreadId || args.Exception is not AssetFailure { Status: 5 }) return;
            available = F3Admission.Heavy.CurrentCount;
            transient = AssetWorker.Transient.Used;
        }

        var probe = new Probe();
        Assert.Equal(0, DecodeScheduler.BeginBatch(16, null, probe));
        try
        {
            AppDomain.CurrentDomain.FirstChanceException += Observe;
            Assert.Equal(5, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], default, storage: probe)).Status);
            Assert.Equal(0, probe.Calls);
            Assert.Equal(1, available);
            Assert.Equal(baseline, transient);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Observe;
            DecodeScheduler.EndBatch();
        }
    }

    [Fact]
    public void RepeatedImportsWithoutRenderingKeepOnlyLiveDecodedRegistrations()
    {
        using var loop = new DocumentTests.Loop();
        using var permit = new Permit();
        byte[] bytes = SceneTests.Fixture("transparent.png");
        using var origin = Publish();
        var source = origin.Source;
        int maximum = 0;
        for (int i = 0; i < 10; i++)
        {
            using var next = Publish();
            if (i == 0) maximum = DecodeScheduler.TrackedSources;
            Assert.True(DecodeScheduler.TrackedSources <= maximum);
            Assert.NotNull(source.DecodedImage);
        }

        Assert.True(DecodeScheduler.ReleaseUnclaimed() > 0);
        Assert.Null(source.DecodedImage);

        GltfImageOrigin Publish()
        {
            using var image = new GltfImageDecode(bytes, 0);
            GltfImageDecode.Decode([image], default);
            var result = new GltfImageOrigin(image, new MemoryStream(), loop.Manager);
            DecodeScheduler.PublishImported(result.Source);
            return result;
        }
    }

    private static unsafe long Scratch(byte[] data)
    {
        fixed (byte* p = data)
        {
            Assert.Equal(0, ThreeNative.AssetStep(2, 14, 0, 0, (ulong)p, (ulong)data.Length, out ulong quote));
            return (long)(quote >> 32);
        }
    }
}
