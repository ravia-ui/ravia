using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Plan m10c F3a-3 step 3b (headless pixels): a Basis file loaded before the device is ready draws as RGBA8, is
/// re-transcoded once for the device's best block format and samples its colour; a purge re-opens it in that format; a
/// missing source keeps the RGBA8 upload; warm frames allocate 0 bytes.
/// </summary>
public sealed class Ktx2BasisRenderTests
{
    private const byte R = 201, G = 65, B = 33;

    private static void Settle(ThreeTestRig rig, DocumentTests.Loop loop, Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++)
        {
            loop.Wait(() => !loop.HasPendingPost);
            rig.Frame();
            Thread.Sleep(1);
        }

        Assert.True(done(), "Timed out waiting for the Basis texture.");
    }

    private static byte[] Reference(ColorSpace space)
    {
        using var rig = new ThreeTestRig(16, 16);
        var data = new DataTexture(new byte[] { R, G, B, 255 }, 1, 1) { ColorSpace = space, NeedsUpdate = true };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = data });
        rig.RenderWarm(scene, camera);
        return rig.Centre;
    }

    private static int Distance(byte[] a, byte[] b) =>
        System.Math.Max(System.Math.Abs(a[0] - b[0]), System.Math.Max(System.Math.Abs(a[1] - b[1]), System.Math.Abs(a[2] - b[2])));

    [MacOsGoldenFact]
    public void PreReadyBasisUpgradesOnceThenReopensInTheDeviceFormat()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var store = new Ktx2Tests.Store();
        var loader = new KTX2Loader(store.Open, loop.Manager).DetectSupport(rig.Renderer);
        store.Files["a.ktx2"] = BasisFixture.Uastc(16, 16, 5, 2, R, G, B);
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        Assert.Equal(CompressedTextureFormat.Rgba8, texture.CompressedFormat);
        Assert.True(chain.UpgradePending);

        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        Assert.True(rig.Renderer.DeviceReady);
        uint target = ResourceTracker.BasisTarget(rig.Renderer.AssetMask, chain);
        Assert.NotEqual(ThreeAbi.TexRgba8Chain, target);
        Settle(rig, loop, () => chain.Format == target && rig.Renderer.Info.Memory.Textures == 1 && chain.Data is null);
        Assert.Equal((5, false, CompressedTextureFallback.None), (texture.LevelCount, texture.IsUpgrading, texture.FallbackReason));
        byte[] expected = Reference(texture.ColorSpace);
        Assert.True(Distance(expected, rig.Centre) <= 4, $"{string.Join(',', rig.Centre)} vs {string.Join(',', expected)}");

        int reopens = rig.Renderer.Tracker.CompressedReopens;
        rig.Renderer.PurgeTextures();
        Settle(rig, loop, () => rig.Renderer.Info.Memory.Textures == 1 && chain.Data is null && rig.Renderer.Tracker.CompressedReopens > reopens);
        Assert.Equal(target, chain.Format);
        Assert.True(Distance(expected, rig.Centre) <= 4);

        // Warm frames after the upgrade allocate nothing.
        for (int i = 0; i < 10; i++) rig.Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) rig.Frame();
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        texture.Dispose();
    }

    [MacOsGoldenFact]
    public void AMissingSourceKeepsTheRgba8UploadAndAReadyLoaderTranscodesDirectly()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var store = new Ktx2Tests.Store();
        var loader = new KTX2Loader(store.Open, loop.Manager).DetectSupport(rig.Renderer);
        store.Files["a.ktx2"] = BasisFixture.Uastc(16, 16, 5, 0, R, G, B);
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        store.Files.Remove("a.ktx2");
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        Settle(rig, loop, () => !chain.Retargeting && !chain.UpgradePending && rig.Renderer.Info.Memory.Textures == 1);
        for (int i = 0; i < 5; i++)
        {
            loop.Wait(() => !loop.HasPendingPost);
            rig.Frame();
        }

        Assert.Equal((ThreeAbi.TexRgba8Chain, 1), (chain.Format, rig.Renderer.Info.Memory.Textures));
        Assert.True(Distance(Reference(texture.ColorSpace), rig.Centre) <= 3);

        // A loader whose device is ready transcodes for it at once (no retarget owed).
        store.Files["b.ktx2"] = BasisFixture.Etc1s();
        CompressedTexture direct = Ktx2Tests.Load(loop, loader, "b.ktx2");
        Assert.NotEqual(CompressedTextureFormat.Rgba8, direct.CompressedFormat);
        Assert.False(direct.Source.Compressed!.UpgradePending);
        Assert.Equal(1, direct.LevelCount);
        direct.Dispose();
        direct.Source.Compressed!.Drop();
        texture.Dispose();
    }

    [MacOsGoldenFact]
    public void FramesAllocateNothingWhileAnUpgradeIsInFlightAndADeviceChangeRetargets()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var store = new Ktx2Tests.Store();
        var loader = new KTX2Loader(store.Open, loop.Manager).DetectSupport(rig.Renderer);
        store.Files["a.ktx2"] = BasisFixture.Uastc(16, 16, 5, 2, R, G, B);
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });

        // Hold the asset worker: the upgrade the first ready frame requests stays in flight while RGBA8 draws.
        AssetWorker.Worker.Wait();
        try
        {
            rig.RenderWarm(scene, camera);
            Assert.True(chain.Retargeting);
            for (int i = 0; i < 10; i++) rig.Frame();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) rig.Frame();
            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(chain.Retargeting);
        }
        finally
        {
            AssetWorker.Worker.Release();
        }

        uint target = ResourceTracker.BasisTarget(rig.Renderer.AssetMask, chain);
        Settle(rig, loop, () => chain.Format == target && chain.Data is null);

        // A device that cannot sample the upgraded format: the chain is transcoded once more for it.
        uint other = target == ThreeAbi.TexAstc4x4 ? 2u : 1u;
        rig.Renderer.AssetMask = other | WebGPURenderer.AssetCapsRgba8;
        uint next = ResourceTracker.BasisTarget(rig.Renderer.AssetMask, chain);
        Assert.NotEqual(target, next);
        Settle(rig, loop, () => chain.Format == next && !chain.Retargeting);
        Assert.Equal(rig.Renderer.AssetMask, chain.RetargetedFor);
        texture.Dispose();
    }

    /// <summary>
    /// The device upgrade is refused while other work holds the memory: the RGBA8 upload keeps drawing, the static scene
    /// comes back by itself once memory is free, and nothing polls meanwhile or afterwards.
    /// </summary>
    [MacOsGoldenFact]
    public void ARefusedUpgradeRecoversByItselfInAStaticScene()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var store = new Ktx2Tests.Store();
        var loader = new KTX2Loader(store.Open, loop.Manager).DetectSupport(rig.Renderer);
        store.Files["a.ktx2"] = BasisFixture.Uastc(16, 16, 5, 2, R, G, B);
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });

        // The host loop draws only requested frames.
        long Idle(int ms, Func<bool>? done = null)
        {
            long first = rig.Renderer.Info.Frame, until = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < until && done?.Invoke() != true)
            {
                loop.Wait(() => !loop.HasPendingPost && !chain.Retargeting);
                _ = rig.Harness.Controller.StepIfDirty();
                Thread.Sleep(1);
            }

            return rig.Renderer.Info.Frame - first;
        }

        long held = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
        Assert.True(AssetWorker.Transient.TryReserve(held));
        try
        {
            rig.RenderWarm(scene, camera);
            Assert.InRange(Idle(1000), 1, 12);
            Assert.True(rig.Renderer.ReopenWakeArmed);
            Assert.Equal((ThreeAbi.TexRgba8Chain, 1), (chain.Format, rig.Renderer.Info.Memory.Textures));
        }
        finally
        {
            AssetWorker.Transient.Release(held);
        }

        uint target = ResourceTracker.BasisTarget(rig.Renderer.AssetMask, chain);
        _ = Idle(10_000, () => chain.Format == target && chain.Data is null);
        Assert.Equal((target, (ChainBytes?)null, 1), (chain.Format, chain.Data, rig.Renderer.Info.Memory.Textures));
        _ = Idle(50);
        Assert.False(rig.Renderer.ReopenWakeArmed);
        Assert.Equal(0, Idle(400));
    }

    /// <summary>Two devices without a common block format settle on RGBA8 instead of transcoding against each other.</summary>
    [MacOsGoldenFact]
    public void TwoRenderersWithDisjointFormatsSettle()
    {
        using var loop = new DocumentTests.Loop();
        using var a = new ThreeTestRig(16, 16);
        using var b = new ThreeTestRig(16, 16);
        var store = new Ktx2Tests.Store();
        var loader = new KTX2Loader(store.Open, loop.Manager).DetectSupport(a.Renderer);
        store.Files["warm.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Rgba8, 16, 16, 5, R, G, B).Bytes();
        store.Files["a.ktx2"] = BasisFixture.Uastc(16, 16, 5, 2, R, G, B);
        CompressedTexture warm = Ktx2Tests.Load(loop, loader, "warm.ktx2");
        var material = new MeshBasicMaterial { Map = warm };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(material);
        a.RenderWarm(scene, camera);
        b.RenderWarm(scene, camera);
        a.Renderer.AssetMask = 1u | WebGPURenderer.AssetCapsRgba8;
        b.Renderer.AssetMask = 2u | WebGPURenderer.AssetCapsRgba8;

        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        Assert.Equal(ThreeAbi.TexAstc4x4, chain.Format);
        material.Map = texture;
        material.NeedsUpdate = true;
        void Turn()
        {
            loop.Wait(() => !loop.HasPendingPost && !chain.Retargeting && !chain.Reopening);
            a.Frame();
            b.Frame();
        }

        for (int i = 0; i < 40; i++) Turn();
        int opens = store.Opens;
        for (int i = 0; i < 40; i++) Turn();
        Assert.Equal((ThreeAbi.TexRgba8Chain, opens), (chain.Format, store.Opens));
        Assert.InRange(opens, 1, 8);
        Assert.Null(chain.Data);
        byte[] expected = Reference(texture.ColorSpace);
        Assert.True(Distance(expected, a.Centre) <= 4 && Distance(expected, b.Centre) <= 4);
        warm.Source.Compressed!.Drop();
    }

    /// <summary>
    /// A renderer that draws while another one's retarget is in flight waits for it too: both static views come back in
    /// frames they ask for themselves. When that retarget fails, or its delivery is refused, the waiting one asks for its
    /// own format.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ARendererThatFindsARetargetInFlightIsWokenByIt(bool fails, bool refused)
    {
        using var loop = new DocumentTests.Loop();
        using var a = new ThreeTestRig(16, 16);
        using var b = new ThreeTestRig(16, 16);
        var store = new Ktx2Tests.Store();
        var loader = new KTX2Loader(store.Open, loop.Manager).DetectSupport(a.Renderer);
        store.Files["warm.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Rgba8, 16, 16, 5, 1, 2, 3).Bytes();
        byte[] file = BasisFixture.Uastc(16, 16, 5, 2, R, G, B);
        store.Files["a.ktx2"] = file;
        CompressedTexture warm = Ktx2Tests.Load(loop, loader, "warm.ktx2");
        var material = new MeshBasicMaterial { Map = warm };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(material);
        a.RenderWarm(scene, camera);
        b.RenderWarm(scene, camera);
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        Assert.Equal(ThreeAbi.TexAstc4x4, chain.Format);
        a.Renderer.AssetMask = (fails ? 4u : 2u) | WebGPURenderer.AssetCapsRgba8;
        b.Renderer.AssetMask = 2u | WebGPURenderer.AssetCapsRgba8;
        material.Map = texture;
        material.NeedsUpdate = true;
        AssetWorker.Worker.Wait();
        try
        {
            a.Frame();
            Assert.True(chain.Retargeting);
            b.Frame();
            for (int i = 0; i < 20; i++)
            {
                _ = a.Harness.Controller.StepIfDirty();
                _ = b.Harness.Controller.StepIfDirty();
            }

            if (refused) loop.RejectPosts = true;
            else if (fails) store.Files.Remove("a.ktx2");
        }
        finally
        {
            AssetWorker.Worker.Release();
        }

        loop.Wait(() => !chain.Retargeting && !loop.HasPendingPost);
        loop.RejectPosts = false;
        store.Files["a.ktx2"] = file;
        byte[] expected = Reference(texture.ColorSpace);
        bool Shown() => Distance(expected, b.Centre) <= 4 && (fails || Distance(expected, a.Centre) <= 4);

        // The host loops draw only requested frames.
        long until = Environment.TickCount64 + 5000;
        void Idle()
        {
            loop.Wait(() => !loop.HasPendingPost && !chain.Retargeting && !chain.Reopening);
            _ = a.Harness.Controller.StepIfDirty();
            _ = b.Harness.Controller.StepIfDirty();
            Thread.Sleep(1);
        }

        while (Environment.TickCount64 < until && !Shown()) Idle();
        Assert.True(Shown(), $"{string.Join(',', a.Centre)} | {string.Join(',', b.Centre)} vs {string.Join(',', expected)}");
        Assert.Equal(ThreeAbi.TexBc7, chain.Format);
        for (int i = 0; i < 50; i++) Idle();
        long frames = a.Renderer.Info.Frame + b.Renderer.Info.Frame;
        for (int i = 0; i < 100; i++) Idle();
        Assert.Equal(frames, a.Renderer.Info.Frame + b.Renderer.Info.Frame);
        warm.Source.Compressed!.Drop();
        chain.Drop();
    }
}
