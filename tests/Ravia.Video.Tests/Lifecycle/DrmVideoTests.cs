using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>
/// The runtime side of DRM video: no texture, an underlay instead. The players are fakes, so this proves nothing
/// about FairPlay, Widevine or PlayReady.
/// </summary>
public sealed class DrmVideoTests
{
    [Theory]
    [InlineData(SeekSite.Render)]
    [InlineData(SeekSite.Tick)]
    [InlineData(SeekSite.CachedRedraw)]
    public void Seek_ReachesTheDrmPlayer_AndNoFrameReachesTheBackend(SeekSite site)
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(backend, factory, new VideoRoot(new VideoItem { Controller = controller, Drm = true }));
        stage.Settle();

        stage.SeekAt(site, controller, 5);

        Assert.True(factory.Last.Drm);
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(5, factory.Last.LastSeek);
        Assert.Equal(5, controller.PositionSeconds);

        stage.FinishFrame(site);
        Assert.Equal(site == SeekSite.Tick, stage.IsDirty); // Only the tick leaves a redraw request behind.
        Assert.Equal(StageStep.Idle, stage.Step());
        Assert.False(stage.IsDirty);
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(0, factory.Last.SubmitCount);
        Assert.Equal(0, backend.Creates);
        Assert.Equal(0, backend.Frames);
        Assert.Equal(1, stage.CountNodes(ElementKind.NativeHost));
        Assert.Equal(0, stage.CountNodes(ElementKind.Video));
    }

    [Fact]
    public void SeekBetweenRenderAndPrepare_WaitsForTheNextStep()
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller, Drm = true }));
        stage.Settle();

        stage.SeekAt(SeekSite.Prepare, controller, 5);
        Assert.Equal(0, factory.Last.SeekCount);
        Assert.True(controller.HasPendingSeek);
        Assert.True(stage.IsDirty);

        Assert.Equal(StageStep.Idle, stage.Step());
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.False(stage.IsDirty);
    }

    [Fact]
    public void DrmOnOffOn_SwapsUnderlayAndHandle_AndLeaksNeither()
    {
        var backend = new RecordingVideoBackend();
        var factory = new ThirdPartyFactory();
        var item = new VideoItem { Drm = true };
        var stage = new VideoStage(backend, factory, new VideoRoot(item));
        using (stage)
        {
            stage.Settle();
            Assert.Same(factory.Players[0].DrmUnderlaySurface, Assert.Single(stage.Underlays.Attached));
            Assert.Equal(0, backend.Creates);

            item.Drm = false;
            stage.Root.Changed();
            stage.Settle();
            Assert.Empty(stage.Underlays.Attached);
            Assert.Equal(1, backend.LiveCount);
            Assert.True(backend.IsLive(stage.NodeHandle));
            Assert.Equal(1, backend.Frames);

            item.Drm = true;
            stage.Root.Changed();
            stage.Settle();
            Assert.Same(factory.Players[2].DrmUnderlaySurface, Assert.Single(stage.Underlays.Attached));
            Assert.Equal(0, backend.LiveCount);
            Assert.Equal(1, backend.Destroys);
            Assert.Equal(1, backend.Frames);
            Assert.False(stage.IsDirty);
        }

        Assert.Equal(3, factory.Players.Count);
        Assert.All(factory.Players, static p => Assert.Equal(1, p.DisposeCount));
        Assert.Equal(2, stage.Underlays.AttachCount);
        Assert.Equal(2, stage.Underlays.DetachCount);
        backend.AssertBalanced();
    }
}
