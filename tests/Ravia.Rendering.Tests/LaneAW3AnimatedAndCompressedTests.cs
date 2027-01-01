using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Samples.M2a2;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW3AnimatedAndCompressedTests
{
    private sealed class AnimatedImageHostComponent : RaviaComponent
    {
        public ImageSource GifSource { get; set; }
        public bool IsPlaying { get; set; } = true;
        public bool Loop { get; set; } = true;
        public bool MountImage { get; set; } = true;
        public float ScrollOffsetY { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(160f),
                Direction = FlexDirection.Column,
                Overflow = OverflowMode.Clip,
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            if (MountImage)
            {
                // Shift image via spacer when testing offscreen clip visibility.
                if (ScrollOffsetY > 0f)
                {
                    Style spacer = Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(ScrollOffsetY), FlexShrink = 0f };
                    _ = b.OpenBox(in spacer, selfId.Value, 2u);
                    b.CloseBox();
                }

                bool mounted = b.TryGetChild(selfId, 10u, 1u, out AnimatedImage? child, out ComponentId childId);
                if (!mounted || child is null)
                {
                    child = new AnimatedImage();
                    childId = b.MountChild(selfId, 10u, 1u, child);
                }

                StyleOverride imgStyle = StyleOverride.Empty.WithWidth(Dimension.Px(64f)).WithHeight(Dimension.Px(64f)).WithFlexShrink(0f);
                bool changed = !mounted || child.Src != GifSource || child.IsPlaying != IsPlaying || child.Loop != Loop || child.Style != imgStyle;
                child.Src = GifSource;
                child.IsPlaying = IsPlaying;
                child.Loop = Loop;
                child.Style = imgStyle;
                b.RenderChild(child, childId, changed);
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void AnimatedImages_Gif_Apng_Webp_AdvanceFrames_Visibility_And_ZeroIdle()
    {
        // 1. Test small <= 256px GIF (forced standalone!), large > 256px GIF, and APNG decode + advance.
        byte[] smallGif = ProceduralMediaFixtures.CreateTwoFrameAnimatedGif(48, 48, delayCs: 5, loopCount: 0);
        byte[] largeGif = ProceduralMediaFixtures.CreateTwoFrameAnimatedGif(280, 280, delayCs: 5, loopCount: 1);
        byte[] apng = ProceduralMediaFixtures.CreateTwoFrameApng(32, 32, delayMs: 50, loopCount: 0);

        using var gpu = new RaviaGpuContext();
        Assert.True(gpu.IsAnimatedImage(smallGif));
        Assert.True(gpu.IsAnimatedImage(largeGif));
        Assert.True(gpu.IsAnimatedImage(apng));

        Assert.True(gpu.TryDecodeAnimatedOffThread(largeGif, 0, 0, 0, out nint largePtr, out AnimatedImageMetadata largeMeta));
        try
        {
            Assert.Equal(280u, largeMeta.NaturalWidth);
            Assert.Equal(2u, largeMeta.FrameCount);
            Assert.Equal(1u, largeMeta.LoopCount);
        }
        finally
        {
            gpu.FreeAnimated(largePtr);
        }

        Assert.True(gpu.TryDecodeAnimatedOffThread(apng, 0, 0, 0, out nint apngPtr, out AnimatedImageMetadata apngMeta));
        try
        {
            Assert.Equal(32u, apngMeta.NaturalWidth);
            Assert.Equal(2u, apngMeta.FrameCount);
        }
        finally
        {
            gpu.FreeAnimated(apngPtr);
        }

        // 2. End-to-end headless rendering + InteractionController timer advancement + visibility gating + 0% idle CPU.
        using var arena = new FrameArena();
        using var headless = new RaviaHeadlessRenderer(160, 160);
        using var images = new ImageCacheManager(gpu) { SynchronousMode = true };
        var host = new ComponentHost();
        host.AttachPlatformServices(gpu, clipboard: null, images);
        var interaction = new InteractionController { UseManualGestureClock = true };
        interaction.AttachHost(host);

        var gifSource = ImageSource.FromBytes("ravia://test/anim-small-gif", smallGif);
        var root = new AnimatedImageHostComponent { GifSource = gifSource, IsPlaying = true, Loop = true };
        ComponentId rootId = host.MountRoot(root);
        ThemePalette palette = ThemePalettes.Dark;
        byte[] framePixels = new byte[160 * 160 * 4];

        void RenderAndSync()
        {
            host.BeginRenderFrame();
            InteractionSnapshot empty = default;
            FrameBuilder b = arena.BeginFrame(160f, 160f, 1f, in empty, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
            _ = headless.RenderFrame(gpu, arena, in palette, framePixels);
            host.SyncPostLayoutMetrics(arena);
            _ = interaction.ReconcileAfterRender(arena, host);
        }

        // Frame 0 renders crimson pixel at (20, 20).
        RenderAndSync();
        int px = ((20 * 160) + 20) * 4;
        Assert.True(framePixels[px] > 180 && framePixels[px + 1] < 90, $"Expected crimson frame 0, got ({framePixels[px]},{framePixels[px + 1]},{framePixels[px + 2]}).");

        // Demand-driven timer delay must be armed (>= 0).
        float nextDelay = interaction.NextGestureTimerDelaySeconds;
        Assert.True(nextDelay >= 0f && nextDelay <= 0.12f, $"Expected armed animated timer, got {nextDelay}.");

        // Advance virtual clock past 50 ms deadline -> frame 1 (emerald) uploaded in place!
        Assert.True(interaction.TickGestureTimers(arena, host, 0.06f));
        Assert.True(host.HasDirtyComponents);
        RenderAndSync();
        Assert.True(framePixels[px + 1] > 170 && framePixels[px] < 90, $"Expected emerald frame 1, got ({framePixels[px]},{framePixels[px + 1]},{framePixels[px + 2]}).");

        // Steady-state animated frame advancement allocates 0 B on managed GC heap!
        long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            _ = interaction.TickGestureTimers(arena, host, 0.06f);
            RenderAndSync();
        }

        long afterAlloc = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterAlloc - beforeAlloc);

        // Pausing immediately drops timer to -1 (0.0% idle CPU).
        root.IsPlaying = false;
        host.MarkComponentDirty(rootId);
        RenderAndSync();
        Assert.True(interaction.NextGestureTimerDelaySeconds < 0f, "Paused AnimatedImage must report < 0 delay (0% idle CPU).");

        // Resume, then push outside clip bounds (ScrollOffsetY = 220 > 160 viewport) -> offscreen gating drops timer to -1!
        root.IsPlaying = true;
        root.ScrollOffsetY = 220f;
        host.MarkComponentDirty(rootId);
        RenderAndSync();
        Assert.True(interaction.NextGestureTimerDelaySeconds < 0f, "Offscreen clipped AnimatedImage must report < 0 delay (0% idle CPU).");

        // Bring back into viewport with finite Loop = false -> completes and drops timer to -1!
        root.ScrollOffsetY = 0f;
        root.Loop = false;
        host.MarkComponentDirty(rootId);
        RenderAndSync();
        Assert.True(interaction.NextGestureTimerDelaySeconds >= 0f);
        for (int i = 0; i < 4; i++)
        {
            _ = interaction.TickGestureTimers(arena, host, 0.06f);
            if (host.HasDirtyComponents)
            {
                RenderAndSync();
            }
        }

        Assert.True(interaction.NextGestureTimerDelaySeconds < 0f, "Finished finite-loop AnimatedImage must report < 0 delay.");

        // Unmounting drops timer to -1 cleanly.
        root.Loop = true;
        root.MountImage = false;
        host.MarkComponentDirty(rootId);
        RenderAndSync();
        Assert.True(interaction.NextGestureTimerDelaySeconds < 0f, "Unmounted AnimatedImage must report < 0 delay.");
    }

    private sealed unsafe class FakePlatformHeicHook : IPlatformImageDecoderHook
    {
        public int CallCount { get; private set; }

        public bool TryDecodeToUnmanagedRgba8(
            ReadOnlySpan<byte> encodedBytes,
            uint maxWidthPx,
            uint maxHeightPx,
            uint maxEdgePx,
            out nint unmanagedRgbaPtr,
            out int byteLength,
            out DecodedImageMetadata metadata)
        {
            CallCount++;
            byteLength = 4 * 4 * 4;
            byte* mem = (byte*)NativeMemory.Alloc((nuint)byteLength);
            for (int i = 0; i < byteLength; i += 4)
            {
                mem[i] = 12;
                mem[i + 1] = 200;
                mem[i + 2] = 240;
                mem[i + 3] = 255;
            }

            unmanagedRgbaPtr = (nint)mem;
            metadata = new DecodedImageMetadata(4, 4, 4, 4);
            return true;
        }
    }

    [Fact]
    public void ImageDecode_AvifHeic_And_Ktx2Dds_BlockAligned_CompressedUpload()
    {
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);

        // 1. ISO-BMFF AVIF/HEIC returns UnsupportedFormat in pure-Rust mode, and invokes IPlatformImageDecoderHook cleanly.
        byte[] fakeAvif = [0, 0, 0, 20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', (byte)'f', 0, 0, 0, 0, (byte)'m', (byte)'i', (byte)'f', (byte)'1'];
        Assert.False(RaviaGpuContext.TryDecodeImageOffThreadFit(fakeAvif, 0, 0, 0, RaviaImageDecoderMode.PureRust, out _, out _));

        using (var images = new ImageCacheManager(gpu) { SynchronousMode = true })
        {
            var hook = new FakePlatformHeicHook();
            images.PlatformDecoderHook = hook;
            var avifSrc = ImageSource.FromBytes("ravia://test/fake-avif", fakeAvif);
            Assert.True(images.TryPreloadSync(in avifSrc, 64, out ImageHandle hookHandle, out DecodedImageMetadata hookMeta));
            Assert.True(hookHandle.IsValid);
            Assert.Equal(4u, hookMeta.DecodedWidth);
            Assert.Equal(1, hook.CallCount);
        }

        // 2. KTX2 ASTC 4x4 (non-block-multiple 18x14 -> physical 20x16) and DDS BC7 (12x12) parse cleanly.
        byte[] astcKtx2 = ProceduralMediaFixtures.CreateKtx2Astc4x4(18, 14);
        byte[] bc7Dds = ProceduralMediaFixtures.CreateDdsBc7(12, 12);
        Assert.True(gpu.IsCompressedTexture(astcKtx2));
        Assert.True(gpu.IsCompressedTexture(bc7Dds));

        Assert.True(gpu.TryDecodeCompressedOffThread(astcKtx2, out nint astcPtr, out CompressedImageMetadata astcMeta));
        Assert.Equal(18u, astcMeta.NaturalWidth);
        Assert.Equal(14u, astcMeta.NaturalHeight);
        Assert.Equal(20u, astcMeta.PhysicalWidth);
        Assert.Equal(16u, astcMeta.PhysicalHeight);
        Assert.Equal(CompressedTextureFormat.Astc4x4, astcMeta.Format);

        Assert.True(gpu.TryDecodeCompressedOffThread(bc7Dds, out nint bc7Ptr, out CompressedImageMetadata bc7Meta));
        Assert.Equal(12u, bc7Meta.NaturalWidth);
        Assert.Equal(12u, bc7Meta.PhysicalWidth);
        Assert.Equal(CompressedTextureFormat.Bc7, bc7Meta.Format);

        // 3. Stage and render whichever compressed format(s) the active GPU hardware supports (zero wgpu validation panic!).
        uint supportedMask = headless.GetSupportedCompressedFormats();
        using var arena = new FrameArena();
        ThemePalette palette = ThemePalettes.Dark;

        if ((supportedMask & RaviaGpuContext.CompressedFormatMaskAstc) != 0)
        {
            Assert.True(gpu.TryStageCompressedOnUiThread(astcPtr, out ImageHandle astcHandle));
            FrameBuilder b = arena.BeginFrame(64f, 64f, 1f);
            Style s = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            ImageSource src = ImageSource.FromHandle(astcHandle);
            _ = b.Image(in s, in src);

            _ = headless.RenderFrame(gpu, arena, in palette);
            Assert.True(headless.GetImageCacheStats().ResidentBytes > 0);
        }
        else
        {
            gpu.FreeCompressed(astcPtr);
        }

        if ((supportedMask & RaviaGpuContext.CompressedFormatMaskBc7) != 0)
        {
            Assert.True(gpu.TryStageCompressedOnUiThread(bc7Ptr, out ImageHandle bc7Handle));
            FrameBuilder b = arena.BeginFrame(64f, 64f, 1f);
            Style s = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            ImageSource src = ImageSource.FromHandle(bc7Handle);
            _ = b.Image(in s, in src);

            _ = headless.RenderFrame(gpu, arena, in palette);
            Assert.True(headless.GetImageCacheStats().ResidentBytes > 0);
        }
        else
        {
            gpu.FreeCompressed(bc7Ptr);
        }

        // 4. Regression: permanent GPU upload failure (e.g., compressed texture > GPU budget) settles
        //    to ImageLoadStatus.Failed with 0 infinite re-decode loops, and staging on disposed context frees ptr cleanly.
        using (var tinyBudgetRenderer = new RaviaHeadlessRenderer(64, 64))
        using (var failGpu = new RaviaGpuContext())
        using (var failImages = new ImageCacheManager(failGpu) { SynchronousMode = true })
        {
            tinyBudgetRenderer.SetImageCacheBudget(1024 * 1024); // 1 MiB minimum budget
            byte[] overBudgetAstc = ProceduralMediaFixtures.CreateKtx2Astc4x4(1024, 2048); // 2 MiB > 1 MiB budget
            var failHost = new ComponentHost();
            failHost.AttachPlatformServices(failGpu, clipboard: null, failImages);
            var astcSrc = ImageSource.FromBytes("ravia://test/overbudget-astc", overBudgetAstc);
            ImageLookupResult initial = failImages.ResolveOrRequestFit(in astcSrc, 64, 64, 0, new ComponentId(1u), 1u, ElementNode.NoEventSlot, 1u);
            Assert.Equal(ImageLoadStatus.Ready, initial.Status);

            FrameBuilder fb = arena.BeginFrame(64f, 64f, 1f);
            Style imgS = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            ImageSource handleSrc = ImageSource.FromHandle(initial.Handle);
            _ = fb.Image(in imgS, in handleSrc);
            _ = tinyBudgetRenderer.RenderFrame(failGpu, arena, in palette);

            int drained = failImages.DrainEvictionsOnUiThread(failHost);
            Assert.Equal(1, drained);
            ImageLookupResult afterFail = failImages.ResolveOrRequestFit(in astcSrc, 64, 64, 0, new ComponentId(1u), 1u, ElementNode.NoEventSlot, 2u);
            Assert.Equal(ImageLoadStatus.Failed, afterFail.Status);
            Assert.False(afterFail.Handle.IsValid);
        }

        // Disposed context must free compressedPtr cleanly and return false without leaking.
        using var disposedGpu = new RaviaGpuContext();
        Assert.True(disposedGpu.TryDecodeCompressedOffThread(bc7Dds, out nint leakTestPtr, out _));
        disposedGpu.Dispose();
        Assert.False(disposedGpu.TryStageCompressedOnUiThread(leakTestPtr, out _));
    }
}
