using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Plan m10c F3a-3 K14: views and clones of one compressed image drawn by one renderer use one GPU texture, each with its
/// own colour view. The bytes count once, stay counted while any view draws the texture, and no view reads the source
/// again while a sibling is resident. Checked for purge, device change, retarget, disposal, budget and warm frames.
/// </summary>
public sealed class Ktx2ShareTests
{
    private const int Size = 32;
    private const byte R = 201, G = 65, B = 33;

    /// <summary>Two quads: the image as data on the left and as colour on the right.</summary>
    private sealed class Rig : IDisposable
    {
        internal readonly DocumentTests.Loop Loop = new();
        internal readonly ThreeTestRig View = new(Size, Size);
        internal readonly Ktx2Tests.Store Store = new();
        internal readonly KTX2Loader Loader;
        internal readonly Scene Scene = new();
        internal readonly Mesh[] Quads = new Mesh[2];
        internal readonly CompressedTexture Linear, Srgb;
        internal readonly long Budget = Baseline();

        internal Rig(byte[] file, bool draw = true)
        {
            Loader = new KTX2Loader(Store.Open, Loop.Manager).DetectSupport(View.Renderer);
            Store.Files["a.ktx2"] = file;
            Linear = Ktx2Tests.Load(Loop, Loader, "a.ktx2");
            Chain = Linear.Source.Compressed!;
            Linear.ColorSpace = ColorSpace.NoColorSpace;
            Srgb = (CompressedTexture)Linear.Clone();
            Srgb.ColorSpace = ColorSpace.SRGB;
            for (int i = 0; i < 2; i++)
            {
                Quads[i] = new Mesh(new PlaneGeometry(1, 2), new MeshBasicMaterial { Map = i == 0 ? Linear : Srgb });
                Quads[i].Position.Set(i - 0.5f, 0, 0);
                Scene.Add(Quads[i]);
            }

            if (draw) Draw();
        }

        internal readonly CompressedChain Chain;
        internal RendererInfo Info => View.Renderer.Info;
        internal byte[] Left => View.Harness.Pixel(Size / 4, Size / 2);
        internal byte[] Right => View.Harness.Pixel(Size * 3 / 4, Size / 2);

        /// <summary>The bytes in use without those of renderers earlier tests dropped (an eviction would return them later).</summary>
        private static long Baseline()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            _ = TextureBudget.EvictIdle();
            return TextureBudget.UsedBytes;
        }

        internal void Draw()
        {
            var camera = new OrthographicCamera(-1, 1, 1, -1, 0.1f, 10);
            camera.Position.Set(0, 0, 2);
            camera.UpdateProjectionMatrix();
            View.RenderWarm(Scene, camera);
        }

        internal void Frame()
        {
            Loop.Wait(() => !Loop.HasPendingPost && !Chain.Reopening && !Chain.Retargeting);
            View.Frame();
        }

        /// <summary>One frame that fails before it reaches native.</summary>
        internal unsafe void LoseFrame()
        {
            bool lost = false;
            View.Renderer.TestBeforeSubmit = _ =>
            {
                lost = true;
                throw new InvalidOperationException("lost frame");
            };
            try
            {
                View.Frame();
            }
            catch (InvalidOperationException)
            {
                // The canvas may contain it.
            }

            View.Renderer.TestBeforeSubmit = null;
            Assert.True(lost);
        }

        internal void Settle(Func<bool> done)
        {
            for (int i = 0; i < 400 && !done(); i++)
            {
                Frame();
                Thread.Sleep(1);
            }

            Assert.True(done(), "Timed out waiting for the shared texture.");
        }

        /// <summary>One GPU texture per <paramref name="textures"/>, counted the same by native, the tracker and the budget.</summary>
        internal void Counted(int textures, long bytes)
        {
            Assert.Equal((textures, bytes), (Info.Memory.Textures, (long)Info.Memory.TextureBytes));
            Assert.Equal((bytes, bytes), (View.Renderer.Tracker.TextureBytes, TextureBudget.UsedBytes - Budget));
        }

        internal void Draws(byte[] left, byte[] right) =>
            Assert.True(Distance(left, Left) <= 4 && Distance(right, Right) <= 4,
                $"{string.Join(',', Left)} | {string.Join(',', Right)} vs {string.Join(',', left)} | {string.Join(',', right)}");

        public void Dispose()
        {
            View.Dispose();
            Chain.Drop();
            Loop.Dispose();
        }
    }

    private static int Distance(byte[] a, byte[] b) =>
        System.Math.Max(System.Math.Abs(a[0] - b[0]), System.Math.Max(System.Math.Abs(a[1] - b[1]), System.Math.Abs(a[2] - b[2])));

    private static byte[] Reference(ColorSpace space)
    {
        using var rig = new ThreeTestRig(16, 16);
        var data = new DataTexture(new byte[] { R, G, B, 255 }, 1, 1) { ColorSpace = space, NeedsUpdate = true };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = data });
        rig.RenderWarm(scene, camera);
        return rig.Centre;
    }

    private static readonly byte[] s_astc = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, R, G, B).Bytes();
    private const long AstcBytes = 16 * (16 + 4 + 1 + 1 + 1);

    [MacOsGoldenFact]
    public void BothViewsUseOneUploadAndALaterCloneReadsNothing()
    {
        byte[] linear = Reference(ColorSpace.NoColorSpace), srgb = Reference(ColorSpace.SRGB);
        using var rig = new Rig(s_astc);
        rig.Counted(1, AstcBytes);
        rig.Draws(linear, srgb);
        Assert.Null(rig.Chain.Data);

        // A clone that appears after the CPU bytes went shares the resident texture too.
        var late = (CompressedTexture)rig.Linear.Clone();
        ((MeshBasicMaterial)rig.Quads[1].Material).Map = late;
        rig.Quads[1].Material.NeedsUpdate = true;
        for (int i = 0; i < 3; i++) rig.Frame();
        rig.Draws(linear, linear);
        Assert.Equal((1, 0), (rig.Store.Opens, rig.View.Renderer.Tracker.CompressedReopens));
        rig.Counted(1, AstcBytes);

        // Its colour space and sampler are its own.
        late.ColorSpace = ColorSpace.SRGB;
        late.WrapS = ThreeConstants.ClampToEdgeWrapping;
        late.NeedsUpdate = true;
        rig.Frame();
        rig.Draws(linear, srgb);

        for (int i = 0; i < 10; i++) rig.View.Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) rig.View.Frame();
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1, rig.Store.Opens);
        rig.Counted(1, AstcBytes);
    }

    [MacOsGoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void APurgeOrANewDeviceReadsTheSourceOnce(bool device)
    {
        using var rig = new Rig(s_astc);
        byte[] left = rig.Left, right = rig.Right;
        for (int round = 1; round <= 2; round++)
        {
            if (device)
            {
                rig.View.Viewport.OnGpuDeviceLost();
                rig.View.View.Invalidate();
            }
            else
            {
                rig.View.Renderer.PurgeTextures();
                rig.Counted(0, 0);
            }

            rig.Settle(() => rig.Store.Opens == 1 + round && rig.Info.Memory.Textures == 1 && rig.Chain.Data is null);
            for (int i = 0; i < 5; i++) rig.Frame();
            Assert.Equal(1 + round, rig.Store.Opens);
            rig.Counted(1, AstcBytes);
            rig.Draws(left, right);
        }
    }

    [MacOsGoldenTheory]
    [InlineData(0)]
    [InlineData(1)]
    public void TheBytesStayCountedUntilTheLastViewGoes(int first)
    {
        using var rig = new Rig(s_astc);
        byte[] left = rig.Left, right = rig.Right;
        CompressedTexture[] maps = [rig.Linear, rig.Srgb];
        rig.Scene.Remove(rig.Quads[first]);
        maps[first].Dispose();
        rig.Counted(1, AstcBytes);
        rig.Frame();
        rig.Counted(1, AstcBytes);
        Assert.True(Distance(first == 0 ? right : left, first == 0 ? rig.Right : rig.Left) <= 1);

        // The view that went can come back, and still reads nothing.
        rig.Scene.Add(rig.Quads[first]);
        rig.Frame();
        rig.Counted(1, AstcBytes);
        rig.Draws(left, right);
        Assert.Equal(1, rig.Store.Opens);

        rig.Scene.Remove(rig.Quads[0]);
        rig.Scene.Remove(rig.Quads[1]);
        maps[first].Dispose();
        maps[1 - first].Dispose();
        rig.Frame();
        rig.Counted(0, 0);
    }

    [MacOsGoldenFact]
    public void ThreeViewsPassTheBytesOn()
    {
        using var rig = new Rig(s_astc);
        var third = (CompressedTexture)rig.Srgb.Clone();
        var quad = new Mesh(new PlaneGeometry(2, 1), new MeshBasicMaterial { Map = third });
        rig.Scene.Add(quad);
        rig.Frame();
        CompressedTexture[] maps = [rig.Linear, rig.Srgb, third];
        Mesh[] quads = [rig.Quads[0], rig.Quads[1], quad];
        for (int i = 0; i < 3; i++)
        {
            rig.Counted(1, AstcBytes);
            rig.Scene.Remove(quads[i]);
            maps[i].Dispose();
            rig.Frame();
        }

        rig.Counted(0, 0);
    }

    [MacOsGoldenFact]
    public void ARetargetMovesEveryViewAndAnUndrawnOneKeepsItsOldTextureCounted()
    {
        using var rig = new Rig(BasisFixture.Uastc(16, 16, 5, 2, R, G, B), draw: false);
        const long Rgba = 4 * (256 + 64 + 16 + 4 + 1);
        Assert.Equal(ThreeAbi.TexRgba8Chain, rig.Chain.Format);
        AssetWorker.Worker.Wait();
        try
        {
            rig.Draw();
            for (int i = 0; i < 3; i++) rig.View.Frame();
            Assert.True(rig.Chain.Retargeting);
            rig.Counted(1, Rgba);
            rig.Quads[0].Visible = false;
        }
        finally
        {
            AssetWorker.Worker.Release();
        }

        // Only the right view is drawn: it takes the new chain, and the left one still holds the RGBA8 texture.
        uint target = ResourceTracker.BasisTarget(rig.View.Renderer.AssetMask, rig.Chain);
        rig.Settle(() => rig.Chain.Format == target && rig.Chain.Data is null);
        rig.Counted(2, Rgba + AstcBytes);
        int opens = rig.Store.Opens;
        rig.Quads[0].Visible = true;
        rig.Frame();
        rig.Counted(1, AstcBytes);
        Assert.Equal(opens, rig.Store.Opens);
        rig.Draws(Reference(ColorSpace.NoColorSpace), Reference(ColorSpace.SRGB));
    }

    [MacOsGoldenFact]
    public void TwoViewsFitABudgetOfOneTextureAndAreEvictedTogether()
    {
        long cap = TextureBudget.MaxBytes;
        using var rig = new Rig(s_astc, draw: false);
        try
        {
            TextureBudget.MaxBytes = rig.Budget + AstcBytes - 1;
            rig.Draw();
            rig.Counted(0, 0);
            Assert.True(rig.View.Renderer.Tracker.TexturesOverBudget);
            TextureBudget.MaxBytes = rig.Budget + AstcBytes;
            rig.Settle(() => rig.Info.Memory.Textures == 1);
            rig.Counted(1, AstcBytes);
            Assert.False(rig.View.Renderer.Tracker.TexturesOverBudget);

            // One view alone keeps the texture from going idle, whichever of them holds its bytes.
            for (int hidden = 0; hidden < 2; hidden++)
            {
                rig.Quads[hidden].Visible = false;
                rig.Quads[1 - hidden].Visible = true;
                for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
                Assert.Equal(0, TextureBudget.EvictIdle());
            }

            // Neither is drawn: another texture gets their room, in this very frame.
            rig.Quads[0].Visible = rig.Quads[1].Visible = false;
            for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
            rig.Store.Files["b.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Bc7, 16, 16, 5, 1, 2, 3).Bytes();
            CompressedTexture other = Ktx2Tests.Load(rig.Loop, rig.Loader, "b.ktx2");
            var quad = new Mesh(new PlaneGeometry(1, 1), new MeshBasicMaterial { Map = other });
            rig.Scene.Add(quad);
            rig.View.Frame();
            rig.Counted(1, AstcBytes);

            // It goes again, and both views come back as one texture. A memory warning releases them as one too.
            rig.Scene.Remove(quad);
            other.Dispose();
            rig.Quads[0].Visible = rig.Quads[1].Visible = true;
            rig.Settle(() => rig.Info.Memory.Textures == 1 && rig.Chain.Data is null && rig.Store.Opens == 3);
            rig.Counted(1, AstcBytes);
            rig.Quads[0].Visible = rig.Quads[1].Visible = false;
            for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
            Assert.Equal(1, TextureBudget.EvictIdle());
            rig.View.Frame();
            rig.Counted(0, 0);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
        }
    }

    /// <summary>A view that stops using the image leaves the others with the texture.</summary>
    [MacOsGoldenTheory]
    [InlineData(0)]
    [InlineData(1)]
    public void AViewThatChangesItsImageOrFailsLeavesTheOthers(int which)
    {
        using var rig = new Rig(s_astc);
        byte[][] before = [rig.Left, rig.Right];
        CompressedTexture[] maps = [rig.Linear, rig.Srgb];
        byte[] Other() => which == 0 ? rig.Right : rig.Left;

        // An invalid sampler drops this view alone.
        maps[which].WrapS = 12345;
        maps[which].NeedsUpdate = true;
        rig.Frame();
        rig.Counted(1, AstcBytes);
        Assert.True(Distance(before[1 - which], Other()) <= 1);
        maps[which].WrapS = ThreeConstants.RepeatWrapping;
        maps[which].NeedsUpdate = true;
        rig.Frame();
        rig.Counted(1, AstcBytes);
        rig.Draws(before[0], before[1]);

        // Another image of the same size and format must not be written into the shared texture.
        rig.Store.Files["b.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, 10, 200, 90).Bytes();
        CompressedTexture other = Ktx2Tests.Load(rig.Loop, rig.Loader, "b.ktx2");
        TextureSource shared = maps[which].Source;
        maps[which].Source = other.Source;
        maps[which].NeedsUpdate = true;
        rig.Frame();
        rig.Counted(2, 2 * AstcBytes);
        Assert.True(Distance(before[1 - which], Other()) <= 1);
        maps[which].Source = shared;
        maps[which].NeedsUpdate = true;
        rig.Frame();
        rig.Counted(1, AstcBytes);
        rig.Draws(before[0], before[1]);
        Assert.Equal(2, rig.Store.Opens);
    }

    /// <summary>
    /// A view that moves to an ordinary image of the same size and GPU format leaves the shared texture, which keeps its
    /// pixels and its count.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(0)]
    [InlineData(1)]
    public void AViewThatMovesToAnOrdinaryImageLeavesTheSharedTextureAlone(int which)
    {
        const long OneLevel = 16 * 16 * 4;
        using var rig = new Rig(Ktx2Fixture.Solid(Ktx2Fixture.Rgba8, 16, 16, 1, R, G, B).Bytes());
        Assert.Equal(ThreeAbi.TexRgba8Chain, rig.Chain.Format);
        rig.Counted(1, OneLevel);
        byte[] kept = which == 0 ? rig.Right : rig.Left;
        byte[] pixels = new byte[OneLevel];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (i % 4) switch { 0 => 10, 1 => 200, 2 => 90, _ => 255 };
        CompressedTexture moved = which == 0 ? rig.Linear : rig.Srgb;
        TextureSource shared = moved.Source;
        moved.Source = new DataTexture(pixels, 16, 16).Source;
        moved.NeedsUpdate = true;
        rig.View.Frame();
        rig.View.Frame();
        Assert.True(Distance(kept, which == 0 ? rig.Right : rig.Left) <= 1, "The shared texture was overwritten.");
        rig.Counted(2, 2 * OneLevel);
        moved.Source = shared;
        moved.NeedsUpdate = true;
        rig.View.Frame();
        rig.Counted(1, OneLevel);
    }

    /// <summary>
    /// A format change under a budget that only holds one of the two textures at a time: the view that had to wait shares
    /// the new one in a frame the renderer asks for itself. A texture that never fits asks for nothing.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARetargetUnderATightBudgetReachesEveryViewOfAStaticScene(bool full)
    {
        byte[] linear = Reference(ColorSpace.NoColorSpace), srgb = Reference(ColorSpace.SRGB);
        long cap = TextureBudget.MaxBytes;
        using var rig = new Rig(BasisFixture.Uastc(16, 16, 5, 2, R, G, B), draw: false);
        CompressedTexture? large = null;
        if (full)
        {
            rig.Store.Files["large.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 64, 64, 7, 1, 2, 3).Bytes();
            large = Ktx2Tests.Load(rig.Loop, rig.Loader, "large.ktx2");
            var quad = new Mesh(new PlaneGeometry(0.1f, 0.1f), new MeshBasicMaterial { Map = large });
            quad.Position.Set(0, 0.9f, -1);
            rig.Scene.Add(quad);
        }

        // Runs the host loop, which draws only requested frames.
        long Idle(int ms, Func<bool>? done = null)
        {
            long first = rig.Info.Frame;
            for (long until = Environment.TickCount64 + ms; Environment.TickCount64 < until && done?.Invoke() != true; Thread.Sleep(1))
            {
                rig.Loop.Wait(() => !rig.Loop.HasPendingPost && !rig.Chain.Retargeting);
                _ = rig.View.Harness.Controller.StepIfDirty();
            }

            return rig.Info.Frame - first;
        }

        try
        {
            TextureBudget.MaxBytes = rig.Budget + (4 * (256 + 64 + 16 + 4 + 1));
            rig.Draw();
            uint target = ResourceTracker.BasisTarget(rig.View.Renderer.AssetMask, rig.Chain);
            _ = Idle(5000, () => rig.Chain.Format == target && rig.Chain.Data is null);
            _ = Idle(200);
            Assert.Equal(0, Idle(300));
            rig.Counted(1, AstcBytes);
            Assert.Equal(full, rig.View.Renderer.Tracker.TexturesOverBudget);
            rig.Draws(linear, srgb);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
            large?.Source.Compressed!.Drop();
        }
    }

    /// <summary>A view that leaves the group does not make the idle view it hands the bytes to look recently drawn.</summary>
    /// <param name="later">Whether another texture of the same frame needs the room, not the one that left.</param>
    [MacOsGoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHiddenViewGivesUpTheBytesOfTheViewThatLeft(bool later)
    {
        const long Ordinary = 16 * 16 * 4;
        long cap = TextureBudget.MaxBytes;
        using var rig = new Rig(s_astc);
        rig.Quads[1].Visible = false;
        for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
        try
        {
            // Room for the ordinary image only once the hidden view's texture is evicted.
            int uploads = later ? 2 : 1;
            TextureBudget.MaxBytes = rig.Budget + (uploads * Ordinary) + (AstcBytes / 2);
            rig.Linear.Source = new DataTexture(new byte[Ordinary], 16, 16).Source;
            rig.Linear.NeedsUpdate = true;
            var second = new DataTexture(new byte[Ordinary], 16, 16) { NeedsUpdate = true };
            if (later) rig.Scene.Add(new Mesh(new PlaneGeometry(1, 1), new MeshBasicMaterial { Map = second }));
            rig.View.Frame();
            Assert.True(rig.View.Renderer.Tracker.GetTextureSlot(rig.Linear).Resident);
            Assert.Equal(later, rig.View.Renderer.Tracker.GetTextureSlot(second).Resident);
            Assert.False(rig.View.Renderer.Tracker.GetTextureSlot(rig.Srgb).Resident);
            rig.Counted(uploads, uploads * Ordinary);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
        }
    }

    /// <summary>The slot that takes over the bytes takes over how recently the group was drawn.</summary>
    [MacOsGoldenFact]
    public void ATextureASiblingDrewLastFrameIsNotEvictedAfterItsOwnerWent()
    {
        long cap = TextureBudget.MaxBytes;
        using var rig = new Rig(s_astc);
        var third = (CompressedTexture)rig.Linear.Clone();
        var quad = new Mesh(new PlaneGeometry(2, 1), new MeshBasicMaterial { Map = third });
        rig.Scene.Add(quad);
        rig.Frame();
        rig.Quads[0].Visible = rig.Quads[1].Visible = false;
        for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
        rig.Store.Files["b.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Bc7, 16, 16, 5, 1, 2, 3).Bytes();
        CompressedTexture other = Ktx2Tests.Load(rig.Loop, rig.Loader, "b.ktx2");
        try
        {
            // The owner goes, the undrawn view takes over, and a texture prepared before the drawn view needs room.
            TextureBudget.MaxBytes = rig.Budget + AstcBytes;
            rig.Linear.Dispose();
            rig.Scene.Remove(quad);
            rig.Scene.Add(new Mesh(new PlaneGeometry(1, 1), new MeshBasicMaterial { Map = other }));
            rig.Scene.Add(quad);
            rig.View.Frame();
            Assert.True(rig.View.Renderer.Tracker.GetTextureSlot(third).Resident);
            Assert.False(rig.View.Renderer.Tracker.GetTextureSlot(other).Resident);
            Assert.Equal((2, 0), (rig.Store.Opens, rig.View.Renderer.Tracker.CompressedReopens));
            rig.Counted(1, AstcBytes);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
            other.Source.Compressed!.Drop();
        }
    }

    /// <summary>A frame that never reached native changes nothing: neither a new sharer, nor a purge, nor a released owner.</summary>
    [MacOsGoldenFact]
    public unsafe void AFrameThatIsNotSubmittedKeepsEveryCount()
    {
        using var rig = new Rig(s_astc);
        byte[] left = rig.Left, right = rig.Right;
        void Fails()
        {
            rig.View.Renderer.TestBeforeSubmit = static _ => throw new InvalidOperationException("lost frame");
            try
            {
                rig.View.Frame();
            }
            catch (InvalidOperationException)
            {
                // The canvas may contain it.
            }

            rig.View.Renderer.TestBeforeSubmit = null;
        }

        rig.Srgb.Dispose();
        Fails();
        rig.Counted(1, AstcBytes);
        rig.Frame();
        rig.Counted(1, AstcBytes);
        rig.Linear.Dispose();
        Fails();
        rig.Counted(1, AstcBytes);
        rig.Frame();
        rig.Counted(1, AstcBytes);
        rig.Draws(left, right);
        Assert.Equal(1, rig.Store.Opens);
    }

    /// <summary>
    /// The frame that evicts a shared texture for the image replacing one of its views is lost, and that view is hidden or
    /// goes back to its old image before the retry: it holds the texture natively, so it counts the bytes.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ALostEvictionLeavesTheBytesWithTheViewThatStillHoldsThem(bool later, bool back)
    {
        const long Ordinary = 16 * 16 * 4;
        long cap = TextureBudget.MaxBytes;
        using var rig = new Rig(s_astc);
        rig.Quads[1].Visible = false;
        for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
        try
        {
            TextureBudget.MaxBytes = rig.Budget + ((later ? 2 : 1) * Ordinary) + (AstcBytes / 2);
            TextureSource shared = rig.Linear.Source;
            rig.Linear.Source = new DataTexture(new byte[Ordinary], 16, 16).Source;
            rig.Linear.NeedsUpdate = true;
            var second = new Mesh(new PlaneGeometry(1, 1), new MeshBasicMaterial
            {
                Map = new DataTexture(new byte[Ordinary], 16, 16) { NeedsUpdate = true },
            });
            if (later) rig.Scene.Add(second);
            // Two in a row: the second one replays the release of the first.
            for (int i = 0; i < 2; i++)
            {
                rig.LoseFrame();
                rig.Counted(1, AstcBytes);
            }

            rig.Scene.Remove(second);
            if (back)
            {
                rig.Linear.Source = shared;
                rig.Linear.NeedsUpdate = true;
            }
            else rig.Quads[0].Visible = false;

            for (int i = 0; i < 3; i++)
            {
                rig.View.Frame();
                rig.Counted(1, AstcBytes);
            }

            // The bytes can be freed again, and the replacement still gets its room.
            if (back) return;
            rig.Quads[0].Visible = true;
            rig.View.Frame();
            rig.Counted(1, Ordinary);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
        }
    }

    /// <summary>
    /// Two of three views get new images in a frame that is lost, and one of them goes back to the shared one: it keeps the
    /// texture in use, and the bytes stay counted until it goes idle itself.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(0)]
    [InlineData(1)]
    public void ALostFrameThatReplacesTwoOfThreeViewsKeepsTheGroupTogether(int back)
    {
        using var rig = new Rig(s_astc);
        var third = (CompressedTexture)rig.Linear.Clone();
        var quad = new Mesh(new PlaneGeometry(1, 1), new MeshBasicMaterial { Map = third });
        rig.Scene.Add(quad);
        rig.Frame();
        quad.Visible = false;
        TextureSource shared = rig.Linear.Source;
        CompressedTexture[] maps = [rig.Linear, rig.Srgb];
        foreach (CompressedTexture map in maps)
        {
            map.Source = new DataTexture(new byte[16 * 16 * 4], 16, 16).Source;
            map.NeedsUpdate = true;
        }

        rig.LoseFrame();
        rig.Counted(1, AstcBytes);
        maps[back].Source = shared;
        maps[back].NeedsUpdate = true;
        rig.Quads[1 - back].Visible = false;
        for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
        Assert.Equal(0, TextureBudget.EvictIdle());
        rig.View.Frame();
        rig.Counted(1, AstcBytes);

        rig.Quads[back].Visible = false;
        for (int i = 0; i < TextureBudget.IdleRenders + 5; i++) rig.View.Frame();
        Assert.Equal(1, TextureBudget.EvictIdle());
        rig.View.Frame();
        rig.Counted(0, 0);
    }

    /// <summary>
    /// The view that counts the bytes is dropped in a lost frame in which the other one gets a new image. The other one
    /// stays, so it counts the bytes once the release is replayed.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void ALostFrameThatDropsTheOwnerLeavesTheBytesWithTheOtherView(int replaced, bool back)
    {
        using var rig = new Rig(s_astc);
        CompressedTexture[] maps = [rig.Linear, rig.Srgb];
        TextureSource shared = maps[replaced].Source;
        maps[replaced].Source = new DataTexture(new byte[16 * 16 * 4], 16, 16).Source;
        maps[replaced].NeedsUpdate = true;
        maps[1 - replaced].WrapS = 12345;
        maps[1 - replaced].NeedsUpdate = true;
        rig.LoseFrame();
        rig.Counted(1, AstcBytes);
        if (back)
        {
            maps[replaced].Source = shared;
            maps[replaced].NeedsUpdate = true;
        }
        else rig.Quads[replaced].Visible = false;

        rig.View.Frame();
        rig.Counted(1, AstcBytes);
    }

    /// <summary>
    /// One of two views is disposed while the frame is being prepared, so native holds its texture until the next submit.
    /// The other view leaves in that same frame: refused, replaced or evicted. The bytes stay counted until both are gone.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(0, "refuse")]
    [InlineData(1, "refuse")]
    [InlineData(0, "replace")]
    [InlineData(1, "replace")]
    [InlineData(0, "evict")]
    [InlineData(1, "evict")]
    public void AViewDisposedDuringTheFrameKeepsTheBytesUntilTheNextOne(int disposed, string other)
    {
        using var rig = new Rig(s_astc);
        using var hook = new FrameHook(rig);
        CompressedTexture[] maps = [rig.Linear, rig.Srgb];
        CompressedTexture gone = maps[disposed], left = maps[1 - disposed];
        long cap = TextureBudget.MaxBytes;
        try
        {
            rig.Quads[disposed].Visible = false;
            switch (other)
            {
                case "refuse":
                    left.WrapS = 12345;
                    left.NeedsUpdate = true;
                    break;
                case "replace":
                    left.Source = new DataTexture(new byte[16 * 16 * 4], 16, 16).Source;
                    left.NeedsUpdate = true;
                    break;
                default:
                    for (int t = 0; t <= TextureBudget.IdleRenders; t++) TextureBudget.Tick();
                    ((MeshBasicMaterial)rig.Quads[1 - disposed].Material).Map = new DataTexture(new byte[16 * 16 * 4], 16, 16) { NeedsUpdate = true };
                    TextureBudget.MaxBytes = TextureBudget.UsedBytes + TextureBudget.WorkBytes + 1024 - 1;
                    break;
            }

            hook.During(gone.Dispose);
            rig.View.Frame();
            Assert.True(gone.IsDisposed);
            Same(rig, other);
            rig.View.Frame();
            Same(rig, other);
            rig.View.Frame();
            Same(rig, other);
            Assert.Equal(hook.Bytes + (other == "refuse" ? 0 : 1024), (long)rig.Info.Memory.TextureBytes);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
        }
    }

    /// <summary>
    /// Many views of one texture are disposed at once, before a frame or while it is being prepared (with the view that
    /// counts the bytes refused in it). The bytes stay right, and releasing the group does not take time cubic in its size.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyViewsDisposedAtOnceAreReleasedQuickly(bool during)
    {
        const int Views = 1500;
        using var rig = new Rig(s_astc);
        using var hook = new FrameHook(rig);
        var plane = new PlaneGeometry(0.01f, 0.01f);
        var maps = new List<CompressedTexture> { rig.Srgb };
        var group = new Group();
        rig.Scene.Add(group);
        for (int i = 0; i < Views; i++)
        {
            maps.Add((CompressedTexture)rig.Srgb.Clone());
            group.Add(new Mesh(plane, new MeshBasicMaterial { Map = maps[^1] }));
        }

        rig.View.Frame();
        rig.View.Frame();
        rig.Counted(2, AstcBytes + hook.Bytes);
        group.Visible = rig.Quads[1].Visible = false;
        void DisposeAll()
        {
            foreach (CompressedTexture map in maps) map.Dispose();
        }

        if (during)
        {
            rig.Linear.WrapS = 12345;
            rig.Linear.NeedsUpdate = true;
            hook.During(DisposeAll);
            rig.View.Frame();
            Same(rig, "disposed during the frame");
        }
        else
        {
            rig.Linear.Dispose();
            rig.Quads[0].Visible = false;
            DisposeAll();
        }

        var time = System.Diagnostics.Stopwatch.StartNew();
        rig.View.Frame();
        time.Stop();
        rig.Counted(1, hook.Bytes);
        Assert.True(time.ElapsedMilliseconds < 500, $"{time.ElapsedMilliseconds} ms");
    }

    private static void Same(Rig rig, string what)
    {
        long native = (long)rig.Info.Memory.TextureBytes, tracked = rig.View.Renderer.Tracker.TextureBytes;
        long budget = TextureBudget.UsedBytes - rig.Budget;
        Assert.True(native == tracked && native == budget, $"native {native}, tracker {tracked}, budget {budget}: {what}");
    }

    /// <summary>A small canvas in the scene whose callback runs an action while the next frame is being prepared.</summary>
    private sealed class FrameHook : IDisposable
    {
        private readonly CanvasTexture _canvas;
        private readonly Rig _rig;
        private Action? _action;

        internal FrameHook(Rig rig)
        {
            _rig = rig;
            _canvas = new CanvasTexture(4, 4, (ref CanvasDrawContext c) =>
            {
                c.FillRect(0, 0, 4, 4, ColorToken.FromRgba(255, 0, 0));
                (Action? run, _action) = (_action, null);
                run?.Invoke();
            });
            Quad = new Mesh(new PlaneGeometry(0.1f, 0.1f), new MeshBasicMaterial { Map = _canvas });
            Quad.Position.Set(0, -0.9f, 0.1f);
            Place(0);
            long before = TextureBudget.UsedBytes;
            rig.View.Frame();
            Bytes = TextureBudget.UsedBytes - before;
        }

        private Mesh Quad { get; }
        internal long Bytes { get; }

        /// <summary>Moves the canvas in the scene, which is the order in which textures are prepared.</summary>
        internal void Place(int index)
        {
            _rig.Scene.Remove(Quad);
            Object3D[] others = [.. _rig.Scene.Children];
            foreach (Object3D other in others) _rig.Scene.Remove(other);
            for (int i = 0; i <= others.Length; i++)
            {
                if (i == System.Math.Min(index, others.Length)) _rig.Scene.Add(Quad);
                if (i < others.Length) _rig.Scene.Add(others[i]);
            }
        }

        internal void During(Action action)
        {
            _action += action;
            _canvas.NeedsUpdate = true;
        }

        public void Dispose()
        {
            _action = null;
            _rig.Scene.Remove(Quad);
            _canvas.Dispose();
        }
    }

    /// <summary>
    /// Random image changes, refused samplers, disposals, evictions, tight budgets, lost frames and disposals inside a frame over
    /// two to four views of two shared images: after every frame native took, both sides count the same bytes. Each episode starts from one
    /// shared texture, so all views must come back to it. A failure names its seed, its episode and its steps.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void RandomChangesAndLostFramesKeepBothCountsEqual(int seed)
    {
        const int Episodes = 400;
        long cap = TextureBudget.MaxBytes;
        using var rig = new Rig(s_astc);
        try
        {
            RandomEpisodes(rig, new Random(seed), Episodes, cap);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
        }
    }

    private static void RandomEpisodes(Rig rig, Random random, int episodes, long cap)
    {
        rig.Store.Files["b.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, 10, 200, 90).Bytes();
        CompressedTexture second = Ktx2Tests.Load(rig.Loop, rig.Loader, "b.ktx2");
        CompressedChain other = second.Source.Compressed!;
        TextureSource first = rig.Linear.Source;
        CompressedTexture[] maps = [rig.Linear, rig.Srgb, (CompressedTexture)rig.Linear.Clone(), (CompressedTexture)rig.Srgb.Clone()];
        var quads = new Mesh[4];
        (quads[0], quads[1]) = (rig.Quads[0], rig.Quads[1]);
        for (int i = 2; i < 4; i++)
        {
            quads[i] = new Mesh(new PlaneGeometry(0.2f, 0.2f), new MeshBasicMaterial { Map = maps[i] });
            quads[i].Position.Set(i - 2.5f, 0.8f, 0.1f);
            rig.Scene.Add(quads[i]);
        }

        var hook = new FrameHook(rig);
        long evicting = TextureBudget.EvictingBytes;
        var log = new System.Text.StringBuilder();
        void Draw()
        {
            rig.Loop.Wait(() => !rig.Loop.HasPendingPost && !rig.Chain.Reopening && !other.Reopening);
            rig.View.Frame();
            Same(rig, log.ToString());
        }

        void Set(int i, TextureSource source)
        {
            maps[i].Source = source;
            maps[i].NeedsUpdate = true;
        }

        // Views that are not drawn in the next frame can be evicted.
        static void Age()
        {
            for (int t = 0; t <= TextureBudget.IdleRenders; t++) TextureBudget.Tick();
        }

        for (int episode = 0; episode < episodes; episode++)
        {
            int views = random.Next(2, 5);
            string last = log.ToString();
            _ = log.Clear().Append($"episode {episode}, {views} views:");
            TextureBudget.MaxBytes = cap;
            rig.View.Renderer.PurgeTextures();
            for (int i = 0; i < 4; i++)
            {
                maps[i].WrapS = ThreeConstants.RepeatWrapping;
                Set(i, first);
                quads[i].Visible = i < views;
            }

            for (int i = 0; i < 4; i++) Draw();
            rig.Counted(2, AstcBytes + hook.Bytes);
            Assert.True(evicting == TextureBudget.EvictingBytes, $"{TextureBudget.EvictingBytes - evicting} bytes still marked as leaving: {last}");
            for (int step = random.Next(2, 7); step > 0; step--)
            {
                for (int n = random.Next(1, 5); n > 0; n--)
                {
                    int i = random.Next(views);
                    switch (random.Next(18))
                    {
                        case < 3:
                            _ = log.Append($" first({i})");
                            Set(i, first);
                            break;
                        case 3:
                            _ = log.Append($" second({i})");
                            Set(i, second.Source);
                            break;
                        case < 7:
                            _ = log.Append($" ordinary({i})");
                            Set(i, new DataTexture(new byte[16 * 16 * 4], 16, 16).Source);
                            break;
                        case < 10:
                            quads[i].Visible = !quads[i].Visible;
                            _ = log.Append($" {(quads[i].Visible ? "show" : "hide")}({i})");
                            break;
                        case < 12:
                            maps[i].WrapS = maps[i].WrapS == 12345 ? ThreeConstants.RepeatWrapping : 12345;
                            maps[i].NeedsUpdate = true;
                            _ = log.Append($" {(maps[i].WrapS == 12345 ? "refuse" : "accept")}({i})");
                            break;
                        case 12:
                            _ = log.Append($" dispose({i})");
                            maps[i].Dispose();
                            break;
                        case 16 or 17:
                            // The views are prepared in scene order: some before the callback, some after it.
                            int place = random.Next(5);
                            hook.Place(place);
                            _ = log.Append($" during({i}, at {place})");
                            hook.During(maps[i].Dispose);
                            break;
                        case 13:
                            int room = random.Next((int)AstcBytes, 3000);
                            _ = log.Append($" idle budget({room})");
                            Age();
                            TextureBudget.MaxBytes = rig.Budget + hook.Bytes + TextureBudget.WorkBytes + room;
                            break;
                        case 14:
                            _ = log.Append(" idle");
                            Age();
                            break;
                        default:
                            _ = log.Append(" evict");
                            _ = TextureBudget.EvictIdle();
                            break;
                    }
                }

                bool lost = random.Next(5) < 2;
                _ = log.Append(lost ? " LOST |" : " drawn |");
                if (lost) rig.LoseFrame();
                else Draw();
            }
        }

        foreach (Mesh quad in quads) quad.Visible = false;
        foreach (CompressedTexture map in maps) map.Dispose();
        hook.Dispose();
        TextureBudget.MaxBytes = cap;
        _ = log.Clear().Append("end");
        Draw();
        rig.Counted(0, 0);
        other.Drop();
    }

    /// <summary>An ordinary image that replaces an explicit RGBA8 chain gets generated mipmaps, and a clone keeps that image.</summary>
    [MacOsGoldenFact]
    public void AnOrdinaryImageReplacesAnExplicitChainAndCanBeCloned()
    {
        using var rig = new Rig(Ktx2Fixture.Solid(Ktx2Fixture.Rgba8, 16, 16, 5, R, G, B).Bytes());
        rig.Srgb.Dispose();
        rig.Scene.Remove(rig.Quads[1]);
        rig.Frame();
        byte[] pixels = new byte[16 * 16 * 4];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (i % 4) switch { 0 => 10, 1 => 200, 2 => 90, _ => 255 };
        rig.Linear.Source = new DataTexture(pixels, 16, 16).Source;
        rig.Linear.GenerateMipmaps = true;
        rig.Linear.NeedsUpdate = true;
        rig.View.Frame();
        rig.View.Frame();
        rig.Counted(1, TextureBudget.BytesOf(16, 16, 4, true));
        byte[] shown = rig.Left;

        var clone = Assert.IsType<CompressedTexture>(rig.Linear.Clone());
        Assert.Same(rig.Linear.Source, clone.Source);
        Assert.Equal((0, true, rig.Linear.MinFilter), (clone.LevelCount, clone.GenerateMipmaps, clone.MinFilter));
        ((MeshBasicMaterial)rig.Quads[0].Material).Map = clone;
        rig.Quads[0].Material.NeedsUpdate = true;
        rig.Linear.Dispose();
        rig.View.Frame();
        rig.View.Frame();
        Assert.True(Distance(shown, rig.Left) <= 1);
        rig.Counted(1, TextureBudget.BytesOf(16, 16, 4, true));
    }

    /// <summary>A sharer native refuses is dropped alone, and the next frame that draws it shares again.</summary>
    [MacOsGoldenFact]
    public unsafe void ARefusedShareRecordDropsOnlyThatView()
    {
        using var rig = new Rig(s_astc);
        rig.Srgb.Dispose();
        rig.View.Renderer.TestBeforeSubmit = static writer =>
        {
            for (int i = 0; i < writer.TextureCount; i++)
            {
                if ((writer.Textures[i].Flags & ThreeAbi.TexfShare) != 0) writer.Textures[i].Data = 999;
            }
        };
        rig.Frame();
        rig.View.Renderer.TestBeforeSubmit = null;
        rig.Counted(1, AstcBytes);
        Assert.False(rig.View.Renderer.Tracker.GetTextureSlot(rig.Srgb).Resident);
        rig.Frame();
        rig.Counted(1, AstcBytes);
        Assert.True(rig.View.Renderer.Tracker.GetTextureSlot(rig.Srgb).Resident);
        Assert.Equal(1, rig.Store.Opens);
    }

    /// <summary>The documented exception: a one-level RGBA8 file has generated mipmaps, and each view uploads its own.</summary>
    [MacOsGoldenFact]
    public void AOneLevelRgba8FileUploadsPerViewAndSettles()
    {
        using var rig = new Rig(Ktx2Fixture.Solid(Ktx2Fixture.Rgba8, 16, 16, 0, R, G, B).Bytes());
        Assert.Equal(ThreeAbi.TexRgba8, rig.Chain.Format);
        rig.Counted(2, 2 * TextureBudget.BytesOf(16, 16, 4, true));
        rig.View.Renderer.PurgeTextures();
        rig.Settle(() => rig.Info.Memory.Textures == 2 && rig.Chain.Data is null);
        int opens = rig.Store.Opens;
        for (int i = 0; i < 10; i++) rig.Frame();
        Assert.Equal(opens, rig.Store.Opens);
        rig.Draws(Reference(ColorSpace.NoColorSpace), Reference(ColorSpace.SRGB));
    }
}
