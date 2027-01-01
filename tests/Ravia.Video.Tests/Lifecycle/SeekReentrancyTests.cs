using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>What happens to a redraw request or a second seek that arrives while the runtime calls <c>Seek</c>.</summary>
public sealed class SeekReentrancyTests
{
    [Theory]
    [InlineData(SeekSite.Render, 1)]
    [InlineData(SeekSite.Tick, 1)]
    [InlineData(SeekSite.Prepare, 0)]
    [InlineData(SeekSite.CachedRedraw, 0)]
    public void RedrawRequestOfThePlayer_WakesTheHostOnlyBeforeTheFrame(SeekSite site, int expectedWakeups)
    {
        var factory = new ThirdPartyFactory();
        var controller = new MinimalController(); // Causes no wakeup itself.
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        int wakeups = stage.Wakeups;

        stage.SeekAt(site, controller, 2);

        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(expectedWakeups, stage.Wakeups - wakeups);
        Assert.Equal(expectedWakeups == 1, stage.Manager.HasPendingRedraws);
    }

    [Theory]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void SecondSeekFromInsideSeek_RunsInTheNextFrame_WithoutAnExtraWakeup(SeekSite site)
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        ThirdPartyPlayer player = factory.Last;
        int wakeupsInside = -1;
        player.DuringSeek = _ =>
        {
            player.DuringSeek = null;
            int before = stage.Wakeups;
            controller.Seek(9);
            wakeupsInside = stage.Wakeups - before;
        };

        stage.SeekAt(site, controller, 2);

        Assert.Equal(0, wakeupsInside);
        Assert.Equal(1, player.SeekCount);
        Assert.Equal(2, player.LastSubmittedPosition);
        Assert.True(controller.HasPendingSeek);
        Assert.True(stage.IsDirty);

        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(2, player.SeekCount);
        Assert.Equal(9, player.LastSubmittedPosition);
        Assert.Equal(StageStep.Idle, stage.Step());
        Assert.False(stage.IsDirty);
    }

    /// <summary>Current limit: the suppression covers the whole thread, so it also swallows the request of another player.</summary>
    [Theory]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void RedrawRequestOfAnotherPlayerInsideSeek_IsSwallowed(SeekSite site)
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        var first = new VideoItem { Source = "third://a", Key = 1 };
        var second = new VideoItem { Source = "third://b", Key = 2, Controller = controller };
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(first, second));
        stage.Settle();
        ThirdPartyPlayer other = factory.Players[0];
        int wakeupsInside = -1;
        factory.Players[1].DuringSeek = _ =>
        {
            int before = stage.Wakeups;
            other.Host!.RequestVideoRedraw();
            wakeupsInside = stage.Wakeups - before;
        };

        stage.SeekAt(site, controller, 2);

        Assert.Equal(1, factory.Players[1].SeekCount);
        Assert.Equal(0, wakeupsInside);
        Assert.False(stage.Manager.HasPendingRedraws);
        Assert.False(stage.IsDirty);
    }

    [Fact]
    public void RedrawRequestFromAnotherThreadDuringSeek_StillWakesTheHost()
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        int wakeupsInside = -1;
        factory.Last.DuringSeek = _ =>
        {
            int before = stage.Wakeups;
            var decoder = new Thread(stage.Manager.RequestVideoRedraw);
            decoder.Start();
            decoder.Join();
            wakeupsInside = stage.Wakeups - before;
        };

        controller.Seek(2);
        Assert.Equal(StageStep.CachedRedraw, stage.Step());

        Assert.Equal(1, wakeupsInside);
        Assert.Equal(StageStep.CachedRedraw, stage.Step());
        Assert.Equal(1, factory.Last.SeekCount);
        Assert.Equal(StageStep.Idle, stage.Step());
    }

    [Theory]
    [InlineData(SeekSite.Prepare)]
    [InlineData(SeekSite.CachedRedraw)]
    public void ExceptionInsideSeek_EndsTheSuppression(SeekSite site)
    {
        var factory = new ThirdPartyFactory();
        var controller = new VideoController();
        using var stage = new VideoStage(new RecordingVideoBackend(), factory, new VideoRoot(new VideoItem { Controller = controller }));
        stage.Settle();
        factory.Last.DuringSeek = static _ => throw new InvalidOperationException("decoder");

        _ = Assert.Throws<InvalidOperationException>(() => stage.SeekAt(site, controller, 2));
        int wakeups = stage.Wakeups;
        stage.Manager.RequestVideoRedraw();

        Assert.Equal(wakeups + 1, stage.Wakeups);
        Assert.False(controller.HasPendingSeek);
        Assert.Equal(1, factory.Last.SeekCount);
    }
}
