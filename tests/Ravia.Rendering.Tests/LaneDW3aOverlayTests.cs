using Ravia.Gpu;
using Ravia.Host;
using Ravia.Tests;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #1 (OverlayInputRouter) and #2 (frame math + occlusion).</summary>
public sealed class LaneDW3aOverlayTests
{
    // ---- Must-Fail #2: occlusion through the real arena/layout pipeline ------------------------------------------

    [Theory]
    [InlineData(OcclusionMode.None, false, 0)]
    [InlineData(OcclusionMode.Intersecting, true, 1)]
    [InlineData(OcclusionMode.NonIntersecting, false, 1)]
    [InlineData(OcclusionMode.ZeroSize, false, 0)]
    [InlineData(OcclusionMode.Transparent, false, 0)]
    [InlineData(OcclusionMode.Ancestor, false, 1)]
    [InlineData(OcclusionMode.Overflow, true, 16)]
    public void Occlusion_PortalRules(OcclusionMode mode, bool expectOccluded, int expectedBlockers)
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(400, 300);
        var surface = new TestOverlaySurface();
        var backend = new RecordingOverlayBackend();
        using var hosts = new NativeHostManager(backend);
        var comp = new OcclusionComponent { Surface = surface, Mode = mode };
        var scene = new ComponentScene<OcclusionComponent>(comp);
        scene.AttachNativeHostManager(hosts);
        var renderer = new SwapchainTrackingRenderer(ctx, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400, 300, 1f)) { NativeOverlaySink = backend };

        _ = loop.StepIfDirty();

        Assert.True(backend.SyncCount >= 1);
        Assert.Equal(1, backend.EntryCount);
        OverlayOcclusionEntry entry = backend.Entries[0];
        Assert.Equal(surface.LastPlacement.HostId, entry.HostId);
        Assert.Equal(expectOccluded, entry.Occluded);
        Assert.Equal(expectedBlockers, backend.BlockerCount);
        Assert.Equal(0, renderer.TransparentTrueRequests);
        scene.AttachNativeHostManager(null);
    }

    public enum OcclusionMode
    {
        None,
        Intersecting,
        NonIntersecting,
        ZeroSize,
        Transparent,
        Ancestor,
        Overflow,
    }

    internal sealed class OcclusionComponent : RaviaComponent
    {
        public INativeHostSurface? Surface { get; set; }

        public OcclusionMode Mode { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenCol(in root);
            Style header = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(20f),
                Direction = FlexDirection.Row,
                JustifyContent = JustifyContent.SpaceBetween,
            };
            _ = b.OpenRow(in header);
            Style anchor = Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(20f) };
            _ = b.OpenBox(in anchor);
            if (Mode is OcclusionMode.Intersecting or OcclusionMode.ZeroSize or OcclusionMode.Transparent)
            {
                float size = Mode == OcclusionMode.ZeroSize ? 0f : 60f;
                Style portal = Style.Default with
                {
                    Width = Dimension.Px(size * 2f),
                    Height = Dimension.Px(size),
                    Background = ColorToken.FromRgba(10, 10, 10, 255),
                };
                if (Mode == OcclusionMode.Transparent)
                {
                    b.AttachVisualEffect(ref portal, new VisualEffect(0f, 0f, 1f, 1f, 0f));
                }

                _ = b.OpenOverlay(in portal, OverlayPlacement.BottomStart, offsetPx: 6, dismissOnOutsideClick: false);
                b.CloseOverlay();
            }

            b.CloseBox();
            _ = b.OpenBox(in anchor);
            int count = Mode switch
            {
                OcclusionMode.NonIntersecting => 1,
                OcclusionMode.Overflow => 17,
                _ => 0,
            };
            Style small = Style.Default with
            {
                Width = Dimension.Px(10f),
                Height = Dimension.Px(10f),
                Background = ColorToken.FromRgba(10, 10, 10, 255),
            };
            for (int i = 0; i < count; i++)
            {
                _ = b.OpenOverlay(in small, OverlayPlacement.BottomStart, offsetPx: 4, dismissOnOutsideClick: false);
                b.CloseOverlay();
            }

            b.CloseBox();
            b.CloseRow();

            Style host = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(200f) };
            if (Mode == OcclusionMode.Ancestor)
            {
                _ = b.OpenBox(in anchor);
                Style sheet = Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(250f) };
                _ = b.OpenOverlay(in sheet, OverlayPlacement.BottomStart, offsetPx: 0, dismissOnOutsideClick: false);
                _ = b.OpenNativeHost(in host, Surface, selfId.Value, 1u, ariaLabel: "web");
                b.CloseNativeHost();
                b.CloseOverlay();
                b.CloseBox();
            }
            else
            {
                _ = b.OpenNativeHost(in host, Surface, selfId.Value, 1u, ariaLabel: "web");
                b.CloseNativeHost();
            }

            b.CloseCol();
        }
    }
}
