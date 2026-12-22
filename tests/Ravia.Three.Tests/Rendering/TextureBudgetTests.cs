using Ravia.Three.Interop;
using Ravia.Three.Tests.Textures;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #8 (plan m10b F2b D10): the process-wide texture budget — LRU eviction of idle textures (also another
/// renderer's), over-budget skips with the C#-synthesised flag, purge on Background/Critical with lazy re-upload,
/// Warning eviction, device-loss resync, failed re-fetch retried on Active, and C# bytes == native bytes.
/// </summary>
[Collection("ProcessBudget")]
public sealed class TextureBudgetTests : IDisposable
{
    private const int Edge = 16;
    private const long Bytes = Edge * Edge * 4; // RGBA8, no mips

    private static readonly string Dir = Path.Combine(GoldenScenes.Directory, "textures");

    private readonly long _savedMax = WebGPURenderer.MaxTextureBytes;

    public TextureBudgetTests()
    {
        // Renderers that earlier tests leaked undisposed: collect them so their budget bytes are reclaimed.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        _ = TextureBudget.EvictIdle();
    }

    public void Dispose() => WebGPURenderer.MaxTextureBytes = _savedMax;

    [Fact]
    public void Defaults_AndValidation()
    {
        Assert.Equal(256L * 1024 * 1024, TextureBudget.DefaultMaxBytes(mobile: false));
        Assert.Equal(96L * 1024 * 1024, TextureBudget.DefaultMaxBytes(mobile: true));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => WebGPURenderer.MaxTextureBytes = 0);
        using var renderer = new WebGPURenderer();
        Assert.Equal(16, renderer.GetMaxAnisotropy());
        Assert.Equal(1, TextureBudget.MipLevels(1, 1));
        Assert.Equal(9, TextureBudget.MipLevels(256, 100));
        Assert.Equal((256 + 64 + 16 + 4 + 1) * 4, TextureBudget.BytesOf(16, 16, 4, mipmaps: true));
        Assert.Equal(16 * 16 * 2, TextureBudget.BytesOf(16, 16, ResourceTracker.GpuBpp(ThreeAbi.TexRgba16F) / 4, mipmaps: false));
        Assert.Equal(8, ResourceTracker.GpuBpp(ThreeAbi.TexRgba32F));
        Assert.Equal(2, ResourceTracker.GpuBpp(ThreeAbi.TexR32F));
        Assert.Equal(16L * 4 * 4, ResourceTracker.InputBytes(ThreeAbi.TexRgba32F, 4, 4));
    }

    [Fact]
    public void OverBudget_EvictsOnlyIdleTextures_ThenSkips_AndRetriesWhenOneTurnsIdle()
    {
        using var rig = new ThreeTestRig(32, 32);
        WebGPURenderer.MaxTextureBytes = TextureBudget.UsedBytes + (2 * Bytes);
        Texture a = Solid(255, 0, 0), b = Solid(0, 255, 0), c = Solid(0, 0, 255);
        var material = new MeshBasicMaterial { Map = a };
        var second = new MeshBasicMaterial { Map = b };
        (Scene scene, Camera camera) = TwoPlanes(material, second);
        rig.RenderWarm(scene, camera);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        AssertBytesMirror(rig.Renderer);

        // Both resident textures were drawn recently: the third upload is skipped and samples the white default.
        second.Map = c;
        rig.Frame();
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(ThreeAbi.InfoTexturesOverBudget, rig.Renderer.Info.Flags & ThreeAbi.InfoTexturesOverBudget);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        byte[] right = rig.Harness.Pixel(24, 16);
        Assert.Equal((255, 255, 255), (right[0], right[1], right[2]));

        // b stays undrawn: after 120 renders it is evictable and the skipped upload goes through.
        for (int i = 0; i < TextureBudget.IdleRenders + 2; i++)
        {
            rig.Frame();
        }

        Assert.False(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(0u, rig.Renderer.Info.Flags & ThreeAbi.InfoTexturesOverBudget);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        right = rig.Harness.Pixel(24, 16);
        Assert.True(right[2] > 200 && right[0] < 50 && right[1] < 50);
        byte[] left = rig.Harness.Pixel(8, 16);
        Assert.True(left[0] > 200 && left[1] < 50, "the recently drawn texture stays resident");
        AssertBytesMirror(rig.Renderer);
    }

    /// <summary>
    /// A disposed idle texture makes room once its release applied, a frame later, and its slot id is recycled once: two
    /// later textures never share an id.
    /// </summary>
    [Fact]
    public void DisposedIdleTexture_MakesRoomOnceReleased_AndItsSlotIsRecycledOnce()
    {
        using var rig = new ThreeTestRig(32, 32);
        long free = TextureBudget.UsedBytes;
        WebGPURenderer.MaxTextureBytes = free + (2 * Bytes);
        Texture old = Solid(255, 0, 0);
        var material = new MeshBasicMaterial { Map = old };
        var second = new MeshBasicMaterial { Map = Solid(0, 255, 0) };
        (Scene scene, Camera camera) = TwoPlanes(material, second);
        rig.RenderWarm(scene, camera);
        material.Map = null;
        material.NeedsUpdate = true;
        for (int i = 0; i <= TextureBudget.IdleRenders; i++) rig.Frame();

        old.Dispose();
        Texture third = Solid(0, 0, 255), fourth = Solid(255, 255, 0);
        material.Map = third;
        material.NeedsUpdate = true;
        int redraws = 0;
        rig.Renderer.RedrawRequested += _ => redraws++;
        rig.Frame();
        AssertBytesMirror(rig.Renderer);
        Assert.True(redraws > 0);
        rig.Frame();
        Assert.False(rig.Renderer.Info.Memory.TexturesOverBudget);
        AssertBytesMirror(rig.Renderer);

        WebGPURenderer.MaxTextureBytes = free + (8 * Bytes);
        material.Map = fourth;
        second.Map = Solid(0, 255, 255);
        rig.Frame();
        rig.Frame();
        Assert.Equal(4, rig.Renderer.Info.Memory.Textures);
        byte[] left = rig.Harness.Pixel(8, 16), right = rig.Harness.Pixel(24, 16);
        Assert.True(left[0] > 200 && left[1] > 200 && left[2] < 50, $"left {string.Join(',', left)}");
        Assert.True(right[0] < 50 && right[1] > 200 && right[2] > 200, $"right {string.Join(',', right)}");
        AssertBytesMirror(rig.Renderer);
    }

    /// <summary>
    /// A texture disposed while a frame is being prepared (in a canvas callback) is released by the next submit. When the
    /// same frame needs its room, its bytes stay counted until then, and its slot id is recycled once.
    /// </summary>
    [Fact]
    public void TextureDisposedDuringTheFrame_KeepsItsBytesUntilItsReleaseApplies()
    {
        using var rig = new ThreeTestRig(32, 32);
        long free = TextureBudget.UsedBytes;
        Texture old = Solid(255, 0, 0);
        bool dispose = false;
        var canvas = new CanvasTexture(4, 4, (ref CanvasDrawContext c) =>
        {
            c.FillRect(0, 0, 4, 4, ColorToken.FromRgba(255, 0, 0));
            if (dispose) old.Dispose();
        });
        var left = new MeshBasicMaterial { Map = canvas };
        var right = new MeshBasicMaterial { Map = old };
        (Scene scene, Camera camera) = TwoPlanes(left, right);
        rig.RenderWarm(scene, camera);
        long small = TextureBudget.UsedBytes - free - Bytes;
        right.Map = null;
        right.NeedsUpdate = true;
        for (int i = 0; i <= TextureBudget.IdleRenders; i++) rig.Frame();

        WebGPURenderer.MaxTextureBytes = free + small + Bytes + TextureBudget.WorkBytes; // (the canvas keeps scratch memory)
        dispose = true;
        canvas.NeedsUpdate = true;
        right.Map = Solid(0, 0, 255);
        right.NeedsUpdate = true;
        rig.Frame();
        Assert.True(old.IsDisposed);
        Assert.Equal((ulong)(small + Bytes), (ulong)rig.Renderer.Info.Memory.TextureBytes);
        Assert.Equal(small + Bytes, TextureBudget.UsedBytes - free);
        AssertBytesMirror(rig.Renderer);

        rig.Frame();
        rig.Frame();
        Assert.False(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        AssertBytesMirror(rig.Renderer);

        WebGPURenderer.MaxTextureBytes = free + (8 * Bytes) + TextureBudget.WorkBytes;
        dispose = false;
        left.Map = Solid(255, 255, 0);
        right.Map = Solid(0, 255, 255);
        rig.Frame();
        rig.Frame();
        Assert.Equal(4, rig.Renderer.Info.Memory.Textures);
        AssertBytesMirror(rig.Renderer);
        canvas.Dispose();
    }

    /// <summary>The bytes of a texture queued for release stop counting as leaving when a texture that stays takes them over.</summary>
    [Fact]
    public void MovingTheBytesOfALeavingTexture_KeepsThemWithTheOneThatStays()
    {
        using var rig = new ThreeTestRig(32, 32);
        Texture leaving = Solid(255, 0, 0);
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = leaving }, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        long used = TextureBudget.UsedBytes, evicting = TextureBudget.EvictingBytes;
        TextureSlot from = rig.Renderer.Tracker.GetTextureSlot(leaving), to = rig.Renderer.Tracker.GetTextureSlot(Solid(0, 0, 255));
        TextureBudget.MarkEvicting(from);
        Assert.Equal(evicting + Bytes, TextureBudget.EvictingBytes);
        TextureBudget.Move(from, to);
        Assert.Equal((used, evicting), (TextureBudget.UsedBytes, TextureBudget.EvictingBytes));
        Assert.False(from.Evicting || to.Evicting || from.BytesCounted);
        Assert.Equal((true, Bytes), (to.BytesCounted, to.Bytes));
    }

    [Fact]
    public void CrossRendererEviction_InvalidatesTheOwner_AndKeepsBytesCountedUntilItsReleaseApplies()
    {
        using var other = new ThreeTestRig(16, 16);
        Texture idle = Solid(10, 20, 30);
        (Scene otherScene, Camera otherCamera) = TwoPlanes(new MeshBasicMaterial { Map = idle }, new MeshBasicMaterial());
        other.RenderWarm(otherScene, otherCamera);
        other.Renderer.ClearAnimationLoopQuiet();
        Assert.Equal(1, other.Renderer.Info.Memory.Textures);
        int redraws = 0;
        other.Renderer.RedrawRequested += _ => redraws++;

        using var rig = new ThreeTestRig(32, 32);
        WebGPURenderer.MaxTextureBytes = TextureBudget.UsedBytes + Bytes;
        Texture first = Solid(255, 0, 0);
        var material = new MeshBasicMaterial { Map = first };
        (Scene scene, Camera camera) = TwoPlanes(material, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);

        // Let the other renderer's texture turn idle, then ask for one more texture than fits.
        for (int i = 0; i < TextureBudget.IdleRenders + 1; i++)
        {
            rig.Frame();
        }

        long used = TextureBudget.UsedBytes;
        long evicting = TextureBudget.EvictingBytes;
        material.Map = Solid(0, 255, 0);
        rig.Frame();
        Assert.Equal(1, redraws);
        Assert.Equal(used, TextureBudget.UsedBytes);
        Assert.Equal(evicting + Bytes, TextureBudget.EvictingBytes);
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);

        // The owner renders (its release applies): the bytes return and the waiting renderer is asked to redraw.
        int waiterRedraws = 0;
        rig.Renderer.RedrawRequested += _ => waiterRedraws++;
        other.Renderer.Render(otherScene, otherCamera);
        Assert.Equal(evicting, TextureBudget.EvictingBytes);
        Assert.Equal(1, waiterRedraws);
        Assert.Equal(0, other.Renderer.Info.Memory.Textures);
        rig.Frame();
        Assert.False(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures); // the first one, drawn a frame ago, is not idle
        AssertBytesMirror(rig.Renderer);
        AssertBytesMirror(other.Renderer);
    }

    [Fact]
    public void OverBudgetSkip_FreesTheDecodedHandle_AndTheRetryReDecodes()
    {
        TextureLoaderTests.ResetDecodes();
        using var rig = new ThreeTestRig(32, 32);
        Texture blocker = Solid(1, 2, 3);
        var material = new MeshBasicMaterial { Map = blocker };
        (Scene scene, Camera camera) = TwoPlanes(material, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        WebGPURenderer.MaxTextureBytes = TextureBudget.UsedBytes + 1024;

        Texture loaded = TextureLoaderTests.LoadSettled(ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png")));
        ((MeshBasicMaterial)((Mesh)scene.Children[1]).Material).Map = loaded;
        rig.Frame();
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(0, DecodedImageHandle.Live);
        Assert.Equal(TextureLoadState.Unloaded, loaded.Source.LoadState);

        WebGPURenderer.MaxTextureBytes = _savedMax;
        rig.Frame();
        DecodeWait.Settled(loaded);
        rig.Frame();
        Assert.False(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(0, DecodedImageHandle.Live);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void NativeRejectedOversizeTexture_IsNotResident_AndBytesMirrorNative()
    {
        using var rig = new ThreeTestRig(32, 32);
        var left = new MeshBasicMaterial();
        var right = new MeshBasicMaterial();
        (Scene scene, Camera camera) = TwoPlanes(left, right);
        rig.RenderWarm(scene, camera);
        ResourceTracker tracker = rig.Renderer.Tracker;

        // C# does not know the device limit yet: a 65536-wide record reaches native, which rejects it.
        tracker.MaxTextureDimension = int.MaxValue;
        DataTexture oversize = Red(65536);
        left.Map = oversize;
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);
        Assert.False(tracker.GetTextureSlot(oversize).Resident);
        AssertBytesMirror(rig.Renderer);
        Assert.Equal(32768, tracker.MaxTextureDimension); // the largest power of two below the rejected edge

        // From now on C# rejects it (one C# error) and native sees nothing.
        rig.Frame();
        Assert.Equal(1, tracker.FrameErrors);
        Assert.False(tracker.GetTextureSlot(oversize).Resident);
        AssertBytesMirror(rig.Renderer);

        // One rejection among two suspects (a good 4096-wide texture too): both are evicted, their bytes stay counted
        // (budget-safe) until the next submit releases them; then the good one re-uploads and the bytes mirror again.
        tracker.MaxTextureDimension = int.MaxValue;
        DataTexture wide = Red(4096);
        left.Map = Red(65536);
        right.Map = wide;
        rig.Frame();
        Assert.True(tracker.TextureBytes >= rig.Renderer.Info.Memory.TextureBytes);
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.True(tracker.GetTextureSlot(wide).Resident);
        Assert.False(tracker.GetTextureSlot(left.Map!).Resident);
        Assert.Equal(4096L, tracker.TextureBytes);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void StateOnlyRejection_BesideAnAcceptedLargeUpload_KeepsTheTextureLimit()
    {
        TextureLoaderTests.ResetDecodes();
        using var rig = new ThreeTestRig(32, 32);
        Texture loaded = TextureLoaderTests.LoadSettled(ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png")));
        var right = new MeshBasicMaterial();
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = loaded }, right);
        rig.RenderWarm(scene, camera);
        ResourceTracker tracker = rig.Renderer.Tracker;

        // One state-only rejection (native dropped the loaded texture behind C#'s back) and an accepted 4096-wide
        // upload: the one rejection may be the state-only record, so the device limit must not be lowered.
        RejectStateOnlyBeside(rig, loaded, right, Red(4096));
        Assert.Equal(ResourceTracker.DefaultMaxTextureDimension, tracker.MaxTextureDimension);

        rig.Frame();
        DecodeWait.Settled(loaded);
        rig.Frame();
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(ResourceTracker.DefaultMaxTextureDimension, tracker.MaxTextureDimension);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void DroppedDecodedRecord_EndsItsClaimWithoutMarkingTheImageUploaded()
    {
        TextureLoaderTests.ResetDecodes();
        using var rig = new ThreeTestRig(32, 32);
        Texture loaded = TextureLoaderTests.LoadSettled(ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png")));
        Texture wide = TextureLoaderTests.LoadSettled(ImageSource.FromSvgMarkup(
            "wide-4096",
            "<svg xmlns='http://www.w3.org/2000/svg' width='4096' height='4'><rect width='4096' height='4' fill='#00ff00'/></svg>"));
        Assert.Equal(4096, wide.Image!.Width);
        var right = new MeshBasicMaterial();
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = loaded }, right);
        rig.RenderWarm(scene, camera);

        // The decoded 4096-wide record is a suspect of the ambiguous rejection: evicted, native holds nothing for it.
        RejectStateOnlyBeside(rig, loaded, right, wide);
        Assert.False(rig.Renderer.Tracker.GetTextureSlot(wide).Resident);
        Assert.False(wide.Source.UploadedOnce);
        Assert.Equal(TextureLoadState.Unloaded, wide.Source.LoadState); // nobody uploaded it: re-fetched when drawn
        Assert.Null(wide.Source.DecodedImage);

        rig.Frame();
        DecodeWait.Settled(loaded, wide);
        rig.Frame();
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        Assert.True(wide.Source.UploadedOnce);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void OverBudgetSkip_WithAnIdleTextureTooSmall_StaysGatedUntilAnotherTurnsIdle()
    {
        using var rig = new ThreeTestRig(32, 32);
        Texture drawn = Solid(255, 0, 0), small = Solid(0, 255, 0);
        var right = new MeshBasicMaterial { Map = small };
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = drawn }, right);
        rig.RenderWarm(scene, camera);
        WebGPURenderer.MaxTextureBytes = TextureBudget.UsedBytes;

        // A 32² upload (4 KiB) cannot fit: skipped. Once `small` (1 KiB) turns idle the gate re-checks, finds it too
        // small, and must then wait for `drawn` to turn idle (or bytes to be freed), not re-check every render.
        DataTexture big = Solid(0, 0, 255, 32);
        right.Map = big;
        rig.Frame();
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
        TextureSlot slot = rig.Renderer.Tracker.GetTextureSlot(big);
        TextureSlot smallSlot = rig.Renderer.Tracker.GetTextureSlot(small);
        for (int i = 0; i < TextureBudget.IdleRenders + 2; i++)
        {
            rig.Frame();
        }

        Assert.True(TextureBudget.RenderCounter - smallSlot.LastUsed >= TextureBudget.IdleRenders, "small is idle");
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(TextureBudget.FreedEpoch, slot.OverBudgetEpoch);
        Assert.True(slot.RetryAt > TextureBudget.RenderCounter, $"gated until render {slot.RetryAt} (now {TextureBudget.RenderCounter})");
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void OverBudgetSkip_StaysGated_WhenTooFewBytesAreFreed()
    {
        TextureLoaderTests.ResetDecodes();
        using var rig = new ThreeTestRig(32, 32);
        Texture blocker = Solid(1, 2, 3);
        DataTexture tiny = new([9, 9, 9, 255], 1, 1) { NeedsUpdate = true };
        var right = new MeshBasicMaterial { Map = tiny };
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = blocker }, right);
        rig.RenderWarm(scene, camera);
        WebGPURenderer.MaxTextureBytes = TextureBudget.UsedBytes;

        // The loaded 256² image does not fit: skipped, its decoded image freed.
        Texture loaded = TextureLoaderTests.LoadSettled(ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png")));
        right.Map = loaded;
        rig.Frame();
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(TextureLoadState.Unloaded, loaded.Source.LoadState);

        // Freeing the 4-byte texture moves the freed epoch, but 4 bytes cannot fit the image: no re-fetch, no decode.
        tiny.Dispose();
        rig.Frame();
        rig.Frame();
        rig.Frame();
        Assert.Equal(TextureLoadState.Unloaded, loaded.Source.LoadState);
        Assert.True(DecodeScheduler.IsIdle);
        Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
        AssertBytesMirror(rig.Renderer);

        // Enough room: the image is fetched and decoded again, then uploaded.
        WebGPURenderer.MaxTextureBytes = _savedMax;
        rig.Frame();
        DecodeWait.Settled(loaded);
        rig.Frame();
        Assert.False(rig.Renderer.Info.Memory.TexturesOverBudget);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void ThrowBeforeSubmit_ReturnsTheReservedBytes_AndTheNextRenderUploads()
    {
        using var rig = new ThreeTestRig(32, 32);
        var material = new MeshBasicMaterial();
        (Scene scene, Camera camera) = TwoPlanes(material, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        rig.Renderer.SetAnimationLoop(null);
        long used = TextureBudget.UsedBytes;
        material.Map = Solid(255, 0, 0);
        rig.Renderer.TestBeforeSubmit = _ => throw new InvalidOperationException("callback");
        _ = Assert.Throws<InvalidOperationException>(() => rig.Renderer.Render(scene, camera));
        Assert.Equal(used, TextureBudget.UsedBytes);
        Assert.Equal(0L, rig.Renderer.Tracker.TextureBytes);
        Assert.False(rig.Renderer.Tracker.GetTextureSlot(material.Map).Resident);

        rig.Renderer.TestBeforeSubmit = null;
        rig.Renderer.Render(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(used + Bytes, TextureBudget.UsedBytes);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void Purge_ReturnsTheBytesOfTexturesQueuedForRelease()
    {
        using var rig = new ThreeTestRig(32, 32);
        Texture disposed = Solid(3, 3, 3);
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = disposed }, new MeshBasicMaterial { Map = Solid(4, 4, 4) });
        rig.RenderWarm(scene, camera);
        long used = TextureBudget.UsedBytes;
        disposed.Dispose(); // queued: its bytes stay counted until the release applies
        Assert.Equal(2 * Bytes, rig.Renderer.Tracker.TextureBytes);
        rig.Renderer.PurgeTextures();
        Assert.Equal(0L, rig.Renderer.Tracker.TextureBytes);
        Assert.Equal(used - (2 * Bytes), TextureBudget.UsedBytes);
        AssertBytesMirror(rig.Renderer);
        rig.Frame();
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void Purge_ThenAFailedSubmit_DoesNotReCountTheBytesOfQueuedReleases()
    {
        using var rig = new ThreeTestRig(32, 32);
        Texture disposed = Solid(3, 3, 3);
        var left = new MeshBasicMaterial { Map = disposed };
        (Scene scene, Camera camera) = TwoPlanes(left, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        rig.Renderer.SetAnimationLoop(null);
        long used = TextureBudget.UsedBytes;
        left.Map = null;
        disposed.Dispose(); // queued for release, bytes counted until it applies
        rig.Renderer.PurgeTextures(); // native dropped it: bytes returned at once
        Assert.Equal(used - Bytes, TextureBudget.UsedBytes);

        // The submit carrying the release fails: the release is requeued, but native still holds nothing for it.
        rig.Renderer.TestBeforeSubmit = _ => throw new InvalidOperationException("callback");
        _ = Assert.Throws<InvalidOperationException>(() => rig.Renderer.Render(scene, camera));
        Assert.Equal(used - Bytes, TextureBudget.UsedBytes);
        Assert.Equal(0L, rig.Renderer.Tracker.TextureBytes);

        rig.Renderer.TestBeforeSubmit = null;
        rig.Renderer.Render(scene, camera);
        Assert.Equal(used - Bytes, TextureBudget.UsedBytes);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void ExplicitPurge_RequestsARedraw_LifecyclePurgeWaitsForActive()
    {
        using var rig = new ThreeTestRig(32, 32);
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = Solid(1, 1, 1) }, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        rig.Renderer.ClearAnimationLoopQuiet();
        int redraws = 0;
        rig.Renderer.RedrawRequested += _ => redraws++;

        rig.Renderer.PurgeTextures();
        Assert.Equal(1, redraws);
        AssertBytesMirror(rig.Renderer);

        rig.Harness.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Background);
        Assert.Equal(1, redraws);
        rig.Harness.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Active);
        Assert.Equal(2, redraws);
        rig.Harness.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Active);
        Assert.Equal(2, redraws);
    }

    [Theory]
    [InlineData("background")]
    [InlineData("critical")]
    public void Purge_DropsEveryTexture_AndReUploadsLazily(string trigger)
    {
        TextureLoaderTests.ResetDecodes();
        using var rig = new ThreeTestRig(32, 32);
        Texture data = Solid(255, 0, 0);
        Texture loaded = TextureLoaderTests.LoadSettled(ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png")));
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = data }, new MeshBasicMaterial { Map = loaded });
        rig.RenderWarm(scene, camera);
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        byte[] before = (byte[])rig.Harness.Pixels.Clone();

        if (trigger == "background")
        {
            rig.Harness.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Background);
        }
        else
        {
            rig.Harness.Scene.Host.NotifyMemoryPressure(MemoryPressureLevel.Critical);
        }

        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(0L, rig.Renderer.Tracker.TextureBytes);

        // Next draw: the data texture re-stages at once, the loaded one re-fetches and re-decodes.
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(TextureLoadState.Reloading, loaded.Source.LoadState);
        DecodeWait.Settled(loaded);
        rig.Frame();
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(before, rig.Harness.Pixels);
        Assert.Equal(0, DecodedImageHandle.Live);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void Warning_EvictsIdleTexturesOnly()
    {
        using var rig = new ThreeTestRig(32, 32);
        Texture used = Solid(255, 0, 0), idle = Solid(0, 255, 0);
        var second = new MeshBasicMaterial { Map = idle };
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = used }, second);
        rig.RenderWarm(scene, camera);
        second.Map = null;
        for (int i = 0; i < TextureBudget.IdleRenders + 1; i++)
        {
            rig.Frame();
        }

        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
        rig.Harness.Scene.Host.NotifyMemoryPressure(MemoryPressureLevel.Warning);
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        AssertBytesMirror(rig.Renderer);

        // A re-used evicted texture uploads again.
        second.Map = idle;
        rig.Frame();
        Assert.Equal(2, rig.Renderer.Info.Memory.Textures);
    }

    [Fact]
    public void DeviceLossResync_ReUploadsTextures()
    {
        using var rig = new ThreeTestRig(32, 32);
        Texture texture = Solid(255, 0, 0);
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = texture }, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        uint epoch = rig.Renderer.ResyncEpoch;
        rig.Renderer.ResetGpuState();
        for (int i = 0; i < 3; i++)
        {
            rig.Frame();
        }

        Assert.NotEqual(epoch, rig.Renderer.ResyncEpoch);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        byte[] left = rig.Harness.Pixel(8, 16);
        Assert.True(left[0] > 200 && left[1] < 50);
        AssertBytesMirror(rig.Renderer);
    }

    [Fact]
    public void FailedReFetch_RetriesOnActive()
    {
        TextureLoaderTests.ResetDecodes();
        var fetcher = new FlakyFetcher(Path.Combine(Dir, "uv_grid.png"));
        Texture texture = new TextureLoader(fetcher).Load(ImageSource.FromUri("https://example.invalid/grid.png"));
        DecodeWait.Settled(texture);
        using var rig = new ThreeTestRig(32, 32);
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = texture }, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);

        fetcher.Offline = true;
        rig.Renderer.PurgeTextures();
        rig.Frame();
        DecodeWait.Settled(texture);
        Assert.Equal(TextureLoadState.Failed, texture.Source.LoadState);
        rig.Frame();
        Assert.Equal(TextureLoadState.Failed, texture.Source.LoadState);
        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);

        fetcher.Offline = false;
        rig.Harness.Scene.Host.NotifyLifecycleChanged(AppLifecycleState.Active);
        rig.Frame();
        DecodeWait.Settled(texture);
        rig.Frame();
        Assert.Equal(TextureLoadState.Ready, texture.Source.LoadState);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(3, fetcher.Calls);
    }

    [Fact]
    public void DisposedRenderer_ReturnsItsBytes()
    {
        long before = TextureBudget.UsedBytes;
        var rig = new ThreeTestRig(16, 16);
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = Solid(1, 1, 1) }, new MeshBasicMaterial { Map = Solid(2, 2, 2) });
        rig.RenderWarm(scene, camera);
        Assert.Equal(before + (2 * Bytes), TextureBudget.UsedBytes);
        rig.Dispose();
        Assert.Equal(before, TextureBudget.UsedBytes);
    }

    [Fact]
    public void UndisposedCollectedRenderer_BytesAreReclaimed()
    {
        long before = TextureBudget.UsedBytes;
        LeakRenderer();
        Assert.Equal(before + Bytes, TextureBudget.UsedBytes);
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        _ = TextureBudget.EvictIdle();
        Assert.Equal(before, TextureBudget.UsedBytes);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void LeakRenderer()
    {
        var rig = new ThreeTestRig(16, 16);
        (Scene scene, Camera camera) = TwoPlanes(new MeshBasicMaterial { Map = Solid(9, 9, 9) }, new MeshBasicMaterial());
        rig.RenderWarm(scene, camera);
        rig.Renderer.SetAnimationLoop(null);
        rig.Harness.Dispose();
    }

    private static void AssertBytesMirror(WebGPURenderer renderer) =>
        Assert.Equal(renderer.Tracker.TextureBytes, renderer.Info.Memory.TextureBytes);

    /// <summary>
    /// Native drops every texture behind C#'s back, then one submit carries a state-only record of
    /// <paramref name="resident"/> (rejected: not resident natively) and a full record of <paramref name="large"/>
    /// (accepted) on <paramref name="material"/>: one rejection for two suspects.
    /// </summary>
    private static void RejectStateOnlyBeside(ThreeTestRig rig, Texture resident, MeshBasicMaterial material, Texture large)
    {
        Assert.True(rig.Renderer.Tracker.GetTextureSlot(resident).Resident);
        Assert.Equal(ThreeNativeStatus.Ok, rig.Renderer.Native!.PurgeTextures());
        resident.NeedsUpdate = true; // a loader texture: a sampler-only change sends a state-only record
        material.Map = large;
        rig.Frame();
    }

    private static DataTexture Solid(byte r, byte g, byte b, int edge = Edge)
    {
        byte[] pixels = new byte[edge * edge * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = r;
            pixels[i + 1] = g;
            pixels[i + 2] = b;
            pixels[i + 3] = 255;
        }

        return new DataTexture(pixels, edge, edge) { NeedsUpdate = true };
    }

    private static DataTexture Red(int width) =>
        new(new byte[width], width, 1, ThreeConstants.RedFormat) { NeedsUpdate = true };

    private static (Scene Scene, Camera Camera) TwoPlanes(Material left, Material right)
    {
        var scene = new Scene();
        var a = new Mesh(new PlaneGeometry(1, 2), left);
        a.Position.Set(-0.5f, 0, 0);
        var b = new Mesh(new PlaneGeometry(1, 2), right);
        b.Position.Set(0.5f, 0, 0);
        scene.Add(a);
        scene.Add(b);
        var camera = new OrthographicCamera(-1, 1, 1, -1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        camera.UpdateProjectionMatrix();
        return (scene, camera);
    }

    private sealed class FlakyFetcher(string path) : IImageFetcher
    {
        public bool Offline { get; set; }

        public int Calls { get; private set; }

        public ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
        {
            Calls++;
            if (Offline)
            {
                return ValueTask.FromResult<UnmanagedByteBuffer?>(null);
            }

            byte[] bytes = File.ReadAllBytes(path);
            var buffer = new UnmanagedByteBuffer(bytes.Length);
            _ = buffer.TryAppend(bytes, maxBytes);
            return ValueTask.FromResult<UnmanagedByteBuffer?>(buffer);
        }
    }
}
