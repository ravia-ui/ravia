using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// iPhone memory delta F3: recovery from a purge re-opens the images of a scene one after another, so at most one
/// payload is in CPU memory; it finishes on the redraws the renderer asks for and then stays idle; failures, admission
/// limits, hidden textures, cancellation and disposal on the way neither block the other images nor leak a byte.
/// </summary>
public sealed class Ktx2PurgeTests
{
    private const int Size = 32, Images = 4;
    private static readonly int s_chain = Fixture(0).Chain().Length;

    private static Ktx2Fixture Fixture(int i) =>
        Ktx2Fixture.Solid(Ktx2Fixture.Astc, 64, 64, Ktx2Fixture.FullLevels(64, 64), (byte)(40 + (i * 50)), (byte)(200 - (i * 40)), 33);

    private static Mesh Quad(CompressedTexture map, int i)
    {
        var quad = new Mesh(new PlaneGeometry(1, 1), new MeshBasicMaterial { Map = map });
        quad.Position.Set((i % 2) - 0.5f, (i / 2) - 0.5f, 0);
        return quad;
    }

    /// <summary>Four images on four quadrants, uploaded and gone from CPU memory.</summary>
    private sealed class Rig : IDisposable
    {
        internal readonly DocumentTests.Loop Loop = new();
        internal readonly ThreeTestRig View = new(Size, Size);
        internal readonly Ktx2Tests.Store Store = new();
        internal readonly CompressedTexture[] Maps = new CompressedTexture[Images];
        internal readonly Mesh[] Quads = new Mesh[Images];
        internal readonly LoadingManager Manager;
        internal readonly Scene Scene = new();
        internal readonly ManualResetEventSlim Gate = new(true);
        internal readonly long Retained = AssetWorker.Retained.Used, Assets = F3Admission.Assets.Used, Live = ChainBytes.Live;
        private readonly CancellationTokenSource _shutdown = new();

        internal Rig()
        {
            Manager = Loop.NewManager(_shutdown.Token);
            var loader = new KTX2Loader(Open, Manager).DetectSupport(View.Renderer);
            for (int i = 0; i < Images; i++)
            {
                Store.Files[$"{i}.ktx2"] = Fixture(i).Bytes();
                Maps[i] = Ktx2Tests.Load(Loop, loader, $"{i}.ktx2");
                Quads[i] = Quad(Maps[i], i);
                Scene.Add(Quads[i]);
            }

            var camera = new OrthographicCamera(-1, 1, 1, -1, 0.1f, 10);
            camera.Position.Set(0, 0, 2);
            camera.UpdateProjectionMatrix();
            View.RenderWarm(Scene, camera);
            Assert.Equal(Images, View.Renderer.Info.Memory.Textures);
            Quiet();
        }

        /// <summary>Opens a file once the gate is open, so a test decides when an image in flight arrives.</summary>
        private Stream? Open(string package, string path)
        {
            if (!Gate.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return Store.Open(package, path);
        }

        /// <summary>Purges and draws one frame, which leaves the first image in flight behind the closed gate.</summary>
        internal void PurgeMidFlight()
        {
            Gate.Reset();
            View.Renderer.PurgeTextures();
            _ = View.Harness.Controller.StepIfDirty();
            Assert.Equal([true, false, false, false], Maps.Select(static m => m.Source.Compressed!.Reopening));
        }

        internal CompressedChain Chain(int i) => Maps[i].Source.Compressed!;

        internal byte[][] Pixels() => [.. Enumerable.Range(0, Images).Select(i =>
            View.Harness.Pixel((Size / 4) + (Size / 2 * (i % 2)), (Size * 3 / 4) - (Size / 2 * (i / 2))))];

        /// <summary>Delivers and draws only what was asked for, until nothing is asked for any more; returns the frames drawn.</summary>
        internal long Quiet()
        {
            long first = View.Renderer.Info.Frame;
            for (int idle = 0, i = 0; idle < 3; i++)
            {
                Assert.True(i < 400, "The recovery never went idle.");
                Loop.Wait(() => !Loop.HasPendingPost && !Maps.Any(m => m.Source.Compressed!.Reopening));
                long before = View.Renderer.Info.Frame;
                _ = View.Harness.Controller.StepIfDirty();
                idle = View.Renderer.Info.Frame == before ? idle + 1 : 0;
            }

            return View.Renderer.Info.Frame - first;
        }

        /// <summary>Runs the host loop, which draws only requested frames, until <paramref name="done"/>.</summary>
        internal void Idle(Func<bool> done)
        {
            long until = Environment.TickCount64 + 10_000;
            while (!done())
            {
                Assert.True(Environment.TickCount64 < until, "The scene did not recover without an outside frame.");
                Turn();
            }
        }

        /// <summary>Runs the host loop for <paramref name="ms"/> and returns the frames drawn.</summary>
        internal long IdleFor(int ms)
        {
            long first = View.Renderer.Info.Frame, until = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < until) Turn();
            return View.Renderer.Info.Frame - first;
        }

        private void Turn()
        {
            Loop.Wait(() => !Loop.HasPendingPost);
            _ = View.Harness.Controller.StepIfDirty();
            Thread.Sleep(1);
        }

        internal void Shutdown() => _shutdown.Cancel();

        internal void NothingIsHeld()
        {
            Assert.Equal((Live, Retained, Assets), (ChainBytes.Live, AssetWorker.Retained.Used, F3Admission.Assets.Used));
        }

        public void Dispose()
        {
            View.Dispose();
            _shutdown.Dispose();
            Loop.Dispose();
            Gate.Dispose();
        }
    }

    [MacOsGoldenFact]
    public void APurgeHoldsOnePayloadAndRestoresEveryImage()
    {
        using var rig = new Rig();
        byte[][] before = rig.Pixels();
        rig.NothingIsHeld();
        for (int round = 0; round < 2; round++)
        {
            int opens = rig.Store.Opens;
            ChainBytes.ResetPeak();
            rig.View.Renderer.PurgeTextures();
            long frames = rig.Quiet();
            Assert.Equal(Images, rig.View.Renderer.Info.Memory.Textures);
            Assert.Equal(s_chain, ChainBytes.Peak - rig.Live);
            Assert.Equal(opens + Images, rig.Store.Opens);
            Assert.InRange(frames, 2, (2 * Images) + 2);
            Assert.Equal(before, rig.Pixels());
            rig.NothingIsHeld();
        }

        // Recovered: warm frames allocate nothing, and nothing asks for a frame.
        rig.View.Frame();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++) rig.View.Frame();
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - bytes);
        Assert.Equal(0, rig.Quiet());
    }

    [MacOsGoldenFact]
    public void AFailedImageDoesNotHoldBackTheOthers()
    {
        using var rig = new Rig();
        rig.Store.Files["0.ktx2"] = Fixture(3).Bytes();
        rig.Store.Files.Remove("2.ktx2");
        rig.View.Renderer.PurgeTextures();
        rig.Quiet();
        Assert.Equal(CompressedTextureFallback.ReopenFailed, rig.Maps[0].FallbackReason);
        Assert.Equal(CompressedTextureFallback.ReopenFailed, rig.Maps[2].FallbackReason);
        Assert.Equal(2, rig.View.Renderer.Info.Memory.Textures);
        rig.NothingIsHeld();
    }

    [MacOsGoldenFact]
    public void AHiddenTextureDoesNotHoldBackTheOthers()
    {
        using var rig = new Rig();
        rig.PurgeMidFlight();

        // Its bytes arrive when nothing draws it any more: they wait for it, and the other three recover.
        rig.Quads[0].Visible = false;
        rig.Gate.Set();
        rig.Quiet();
        Assert.Equal(3, rig.View.Renderer.Info.Memory.Textures);
        Assert.NotNull(rig.Chain(0).Data);
        rig.Quads[0].Visible = true;
        rig.View.Frame();
        Assert.Equal(Images, rig.View.Renderer.Info.Memory.Textures);
        rig.NothingIsHeld();
    }

    /// <summary>
    /// Nothing else draws a static Demand scene, so the renderer itself must come back after a Limit: the image that hit
    /// it and the three waiting behind it recover once memory is free, without a frame asked for by the test.
    /// </summary>
    [MacOsGoldenFact]
    public void AStaticSceneRecoversByItselfAfterALimit()
    {
        using var rig = new Rig();
        byte[][] before = rig.Pixels();
        long held = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
        Assert.True(AssetWorker.Transient.TryReserve(held));
        try
        {
            rig.View.Renderer.PurgeTextures();
            rig.Quiet();
            Assert.True(rig.View.Renderer.ReopenWakeArmed);

            // While the memory stays taken every image gets a turn, one frame per attempt at most, with growing delays.
            long frames = rig.IdleFor(1500);
            int attempts = rig.Maps.Sum(static m => m.Source.Compressed!.Deferrals);
            Assert.True(rig.Chain(1).Deferrals > 0, "The first image held back the second.");
            Assert.InRange(attempts, 2, 7);
            Assert.InRange(frames, 1, 2 * attempts);
            Assert.Equal(0, rig.View.Renderer.Info.Memory.Textures);
        }
        finally
        {
            AssetWorker.Transient.Release(held);
        }

        rig.Idle(() => rig.View.Renderer.Info.Memory.Textures == Images);
        Assert.All(rig.Maps, static m => Assert.Equal(CompressedTextureFallback.None, m.FallbackReason));
        Assert.Equal(before, rig.Pixels());
        rig.NothingIsHeld();

        // Recovered: no wake-up is left, so the scene draws nothing more.
        Assert.False(rig.View.Renderer.ReopenWakeArmed);
        Assert.Equal(0, rig.IdleFor(400));
    }

    public enum Stop
    {
        Dispose,
        Unmount,
        Background,
        DeviceLost,
    }

    /// <summary>The scheduled retry goes with whatever would have drawn it, and a scene that comes back still recovers.</summary>
    [MacOsGoldenTheory]
    [InlineData(Stop.Dispose)]
    [InlineData(Stop.Unmount)]
    [InlineData(Stop.Background)]
    [InlineData(Stop.DeviceLost)]
    public void AScheduledRetryIsCancelled(Stop stop)
    {
        using var rig = new Rig();
        WebGPURenderer renderer = rig.View.Renderer;
        long held = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
        Assert.True(AssetWorker.Transient.TryReserve(held));
        try
        {
            renderer.PurgeTextures();
            rig.Quiet();
            Assert.True(renderer.ReopenWakeArmed);
            switch (stop)
            {
                case Stop.Dispose: renderer.Dispose(); break;
                case Stop.Unmount: rig.View.Viewport.AttachInvalidationHost(null); break;
                case Stop.Background: TextureLifecycle.OnLifecycleChanged(renderer, AppLifecycleState.Background); break;
                default: rig.View.Viewport.OnGpuDeviceLost(); break;
            }

            // A refusal that arrives afterwards schedules nothing either, except on a new device, which keeps drawing.
            Assert.False(renderer.ReopenWakeArmed);
            if (stop != Stop.DeviceLost)
            {
                renderer.ReopenDeferred(Environment.TickCount64);
                Assert.False(renderer.ReopenWakeArmed);
                Assert.Equal(0, rig.IdleFor(400));
            }
        }
        finally
        {
            AssetWorker.Transient.Release(held);
        }

        if (stop == Stop.Background) TextureLifecycle.OnLifecycleChanged(renderer, AppLifecycleState.Active);
        else if (stop == Stop.DeviceLost) rig.View.View.Invalidate();
        else return;
        rig.Idle(() => renderer.Info.Memory.Textures == Images);
        rig.NothingIsHeld();
    }

    /// <summary>A retarget overtakes the re-open in flight, whose late bytes are the old format: the others still get their turn.</summary>
    [MacOsGoldenFact]
    public void AStaleDeliveryDoesNotHoldBackTheOthers()
    {
        using var rig = new Rig();
        rig.PurgeMidFlight();
        GltfResourceSet.Acquire(s_chain);
        var other = new ChainBytes(s_chain);
        other.Span.Clear();
        rig.Chain(0).Retarget(ThreeAbi.TexBc7, rig.Chain(0).Levels, other, s_chain);
        for (int i = 0; i < 3; i++) _ = rig.View.Harness.Controller.StepIfDirty();
        rig.Gate.Set();
        rig.Idle(() => rig.Maps.Skip(1).All(static m => m.Source.Compressed!.Data is null && !m.Source.Compressed.Reopening) &&
            rig.View.Renderer.Info.Memory.Textures == Images);
        rig.NothingIsHeld();
    }

    /// <summary>The dispatcher refuses the delivery of the image in flight: its bytes go and the waiting view is woken.</summary>
    [MacOsGoldenFact]
    public void ARejectedPostFreesTheImageAndWakesTheView()
    {
        using var rig = new Rig();
        rig.PurgeMidFlight();
        rig.Loop.RejectPosts = true;
        rig.Gate.Set();
        rig.Idle(() => rig.Maps.All(static m => m.FallbackReason == CompressedTextureFallback.ReopenFailed));
        rig.NothingIsHeld();
    }

    /// <summary>The owner of the image in flight goes: its late bytes are freed and the others still recover.</summary>
    [MacOsGoldenFact]
    public void ClosingTheImageInFlightFreesItAndTheOthersRecover()
    {
        using var rig = new Rig();
        rig.PurgeMidFlight();
        rig.Chain(0).Close();
        rig.Gate.Set();
        rig.Quiet();
        Assert.Equal(3, rig.View.Renderer.Info.Memory.Textures);
        rig.NothingIsHeld();
    }

    [MacOsGoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShutdownOrDisposeMidPurgeReturnsEveryByte(bool dispose)
    {
        using var rig = new Rig();
        rig.PurgeMidFlight();
        rig.Shutdown();
        if (dispose) rig.View.Renderer.Dispose();
        rig.Gate.Set();
        rig.Loop.Wait(() => !rig.Loop.HasPendingPost && !rig.Chain(0).Reopening);
        rig.NothingIsHeld();
        if (dispose) return;

        // The manager is gone, so nothing can be read again: every image fails closed on the next drawn frames.
        for (int i = 0; i < Images + 1; i++)
        {
            rig.View.Frame();
            rig.Loop.Wait(() => !rig.Loop.HasPendingPost && !rig.Maps.Any(m => m.Source.Compressed!.Reopening));
        }

        Assert.All(rig.Maps, static m => Assert.Equal(CompressedTextureFallback.ReopenFailed, m.FallbackReason));
        rig.NothingIsHeld();
    }

    [Fact]
    public unsafe void ALargeStagingBlockIsFreedUnlessGeometryStreams()
    {
        using var writer = new DrawListWriter();
        nuint records = writer.CapacityBytes;
        nuint large = DrawListWriter.StagingKeepBytes + 1;

        void Frame(nuint bytes)
        {
            writer.Reset();
            nuint at = writer.Stage(bytes);
            writer.StagingPointer(at)[bytes - 1] = 1;
            writer.TrimStaging();
        }

        // A one-off upload leaves nothing behind; small frames keep their block.
        Frame(large);
        Assert.Equal(records, writer.CapacityBytes);
        Frame(1000);
        Assert.Equal(records + 4096, writer.CapacityBytes);

        // Streamed geometry keeps its block from the second frame on, and frees it after the last one.
        Frame(large);
        Frame(large);
        nuint streaming = writer.CapacityBytes;
        Assert.True(streaming > records + large);
        Frame(large);
        Assert.Equal(streaming, writer.CapacityBytes);
        Frame(1000);
        Assert.Equal(records, writer.CapacityBytes);
    }

    [Fact]
    public void ChainBytesAreCountedAndFreedOnce()
    {
        long live = ChainBytes.Live;
        var bytes = new ChainBytes(16);
        bytes.Span.Fill(7);
        Assert.Equal((live + 16, false), (ChainBytes.Live, bytes.IsInvalid));
        Assert.All(bytes.ToArray(), static b => Assert.Equal(7, b));
        bytes.Dispose();
        bytes.Dispose();
        Assert.Equal(live, ChainBytes.Live);
        Assert.Throws<ObjectDisposedException>(() => bytes.Span.Length);
        Assert.Throws<ArgumentOutOfRangeException>(static () => new ChainBytes(0));
    }
}
