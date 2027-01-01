using Ravia.Gpu;
using Ravia.Samples.M14.A;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW7aSoftwareRendererTests
{
    private sealed class OpaqueBackdropWrapper<TChild> : RaviaComponent
        where TChild : RaviaComponent, new()
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style bg = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in bg, selfId.Value, 1u);
            bool mounted = b.TryGetChild(selfId, 1u, 1u, out TChild? child, out ComponentId childId);
            if (!mounted || child is null)
            {
                child = new TChild();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            b.RenderChild(child, childId, !mounted);
            b.CloseCol();
        }
    }

    // Must-Fail #8: RaviaOffscreenRenderer SoftwareOnly PNG export + CreateShared guard + LaneAShowcasePage smoke.
    [Fact]
    public async Task LaneAW7a_OptOutMobileOffscreenShowcaseAndSnippets()
    {
        // 1. RaviaOffscreenRenderer.CreateShared rejects SoftwareOnly with ArgumentException.
        using var dummySurface = new RaviaGpuSurface(0);
        var swOffscreenOpts = new OffscreenRenderOptions(
            width: 320u,
            height: 200u,
            dpiScale: 1f,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly);
        Assert.Throws<ArgumentException>(() => RaviaOffscreenRenderer.CreateShared(dummySurface, swOffscreenOpts));

        // 2. RaviaOffscreenRenderer.CreateStandalone(SoftwareOnly) exports valid lossless PNG with 0 wgpu init.
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(swOffscreenOpts);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, offscreen.RendererInfo.ActiveBackend);
        Assert.False(offscreen.RendererInfo.WgpuInitialized);
        Assert.Equal(320u, offscreen.PhysicalWidth);
        Assert.Equal(200u, offscreen.PhysicalHeight);

        using RaviaEncodedImage png = offscreen.RenderComponentToPng(new OpaqueBackdropWrapper<M14SharedFormScene>());
        ReadOnlySpan<byte> pngBytes = png.AsSpan();
        Assert.True(pngBytes.Length > 100);
        // PNG magic signature: 89 50 4E 47 0D 0A 1A 0A.
        Assert.Equal(0x89, pngBytes[0]);
        Assert.Equal(0x50, pngBytes[1]);
        Assert.Equal(0x4E, pngBytes[2]);
        Assert.Equal(0x47, pngBytes[3]);

        // Resize + re-render works cleanly on CPU offscreen renderer.
        offscreen.Resize(240u, 160u, 1f);
        Assert.Equal(240u, offscreen.PhysicalWidth);
        Assert.Equal(160u, offscreen.PhysicalHeight);
        byte[] resizedRgba = new byte[offscreen.RequiredRgba8ByteLength];
        _ = offscreen.RenderComponentToRgba8(new OpaqueBackdropWrapper<M14SharedFormScene>(), resizedRgba);
        Assert.True(CountNonTransparentPixels(resizedRgba) > 10_000);

        // 3. LaneAShowcasePage renders cleanly in RaviaTestHost SoftwareOnly with 0 VisualLinter issues & 0 idle frames.
        using RaviaTestHost showcaseHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });
        Assert.False(showcaseHost.RendererInfo.WgpuInitialized);
        Assert.NotNull(await showcaseHost.FindByKeyAsync("lane-a-status"));
        Assert.NotNull(await showcaseHost.FindByKeyAsync("lane-a-badge"));
        showcaseHost.AssertNoVisualIssues();

        await showcaseHost.TapAsync(UiTarget.ByKey("lane-a-fit-toggle"));
        await showcaseHost.TapAsync(UiTarget.ByKey("lane-a-capture-btn"));
        UiElementRef? readout = await showcaseHost.FindByKeyAsync("lane-a-snapshot-readout");
        Assert.NotNull(readout);
        Assert.Contains("Gen=1", readout.Text ?? string.Empty, StringComparison.Ordinal);

        await showcaseHost.WaitForSettledAsync();
        showcaseHost.AssertNoVisualIssues();
        showcaseHost.AssertIdleZeroRenders();
    }

    private static int CountNonTransparentPixels(ReadOnlySpan<byte> rgba)
    {
        int count = 0;
        for (int i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 0)
            {
                count++;
            }
        }

        return count;
    }
}
