using System.Globalization;
using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>Runs one script with the fake player and with the synthetic YUV player. Both must show the same behavior.</summary>
public sealed class PlayerParityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FakeAndSyntheticPlayer_GiveTheSameTranscript(bool drm)
    {
        List<string> fake = Run(new ThirdPartyFactory(), drm);
        List<string> synthetic = Run(RaviaVideo.CreateSyntheticFactory(), drm);

        Assert.Equal(fake, synthetic);
        Assert.Contains(fake, static line => line.Contains("Ended", StringComparison.Ordinal));
    }

    private static List<string> Run(IVideoPlayerFactory inner, bool drm)
    {
        var log = new List<string>();
        var backend = new RecordingVideoBackend();
        var factory = new SeekCountingFactory(inner);
        var controller = new VideoController();
        var item = new VideoItem { Source = "synthetic://p010", Controller = controller, Drm = drm };
        using var stage = new VideoStage(backend, factory, new VideoRoot(item));

        controller.Seek(1);
        Note("seek before the first render", stage.Step());
        foreach (SeekSite site in Enum.GetValues<SeekSite>())
        {
            stage.SeekAt(site, controller, 2 + (int)site);
            stage.FinishFrame(site);
            Note($"paused seek at {site}", stage.Step());
        }

        item.Playing = true;
        stage.Root.Changed();
        Note("play", stage.Step());
        for (int i = 0; i < 4; i++)
        {
            _ = stage.Tick(0.25f);
            Note("tick", stage.Step());
        }

        foreach (SeekSite site in Enum.GetValues<SeekSite>())
        {
            stage.SeekAt(site, controller, 3 + (int)site);
            stage.FinishFrame(site);
            Note($"playing seek at {site}", stage.Step());
        }

        stage.SeekAt(SeekSite.Tick, controller, SyntheticYuvVideoPlayer.DefaultDurationSeconds - 0.01);
        Note("end", stage.Step());
        stage.SeekAt(SeekSite.CachedRedraw, controller, 6);
        Note("seek after the end", stage.Step());
        stage.Host.PurgeVideos(aggressive: true);
        Note("purge", stage.Step());
        stage.Host.NotifyVideoDeviceLost();
        Note("device loss", stage.Step());
        Note("idle", stage.Step());
        return log;

        void Note(string what, StageStep step) => log.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"{what}: {step}, {controller.State}, position {controller.PositionSeconds:F3}, seeks {factory.Seeks}, frames {backend.Frames}, handles {backend.Creates}-{backend.Destroys}, wakeups {stage.Wakeups}, dirty {stage.IsDirty}, events {item.StateEvents}/{item.EndedEvents}/{item.TimeEvents}/{item.ErrorEvents}"));
    }

    private sealed class SeekCountingFactory(IVideoPlayerFactory inner) : IVideoPlayerFactory
    {
        public int Seeks { get; private set; }

        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) =>
            new Player(inner.CreatePlayer(source, drmProtected), this);

        private sealed class Player(IVideoPlayer inner, SeekCountingFactory owner) : IVideoPlayer
        {
            public bool WantsTick => inner.WantsTick;
            public bool HasNewFrame => inner.HasNewFrame;
            public VideoPlaybackState State => inner.State;
            public double PositionSeconds => inner.PositionSeconds;
            public double DurationSeconds => inner.DurationSeconds;
            public uint VideoWidth => inner.VideoWidth;
            public uint VideoHeight => inner.VideoHeight;
            public int LastErrorCode => inner.LastErrorCode;
            public INativeHostSurface? DrmUnderlaySurface => inner.DrmUnderlaySurface;
            public void AttachInvalidationHost(IVideoInvalidationHost? host) => inner.AttachInvalidationHost(host);
            public void ApplyProps(in VideoProps props) => inner.ApplyProps(in props);
            public bool Tick(float deltaTimeSeconds) => inner.Tick(deltaTimeSeconds);
            public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle) => inner.SubmitLatestFrame(backend, handle);
            public void NotifySurfacePurged() => inner.NotifySurfacePurged();
            public void Dispose() => inner.Dispose();

            public void Seek(double positionSeconds)
            {
                owner.Seeks++;
                inner.Seek(positionSeconds);
            }
        }
    }
}
