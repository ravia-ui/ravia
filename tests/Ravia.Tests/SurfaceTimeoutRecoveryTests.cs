using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SurfaceTimeoutRecoveryTests
{
    internal sealed class Display : TimeProvider, IFrameRenderer, ISurfaceFramePresenter, IRaviaScene
    {
        internal long Now;
        internal long Ticket;
        internal int Posts;
        internal int Attempts;
        internal int Builds;
        internal int Committed;
        internal int HeroRestores;
        internal int RestoredVideos;
        internal int RestoredViewports;
        internal int Readbacks;
        internal bool FullProducers;
        public bool HasVideos => FullProducers;
        public bool HasGpuViewports => FullProducers;
        internal bool Video;
        internal bool Viewport;
        internal bool Hero;
        internal bool CacheMiss;
        internal Action? DuringBuild;
        internal Action? DuringPresent;
        internal RaviaGpuContext? Layout;
        public bool ComputeLayoutOnly(FrameArena arena)
        {
            Layout?.ComputeLayout(arena);
            return Layout is not null;
        }
        public bool HasCurrentFrameHeroTargets => Hero;
        public bool HasPendingVideoRedraws => Video;
        public bool HasPendingViewportRedraws => Viewport;
        public bool SubmitDirtyVideosOnly() { Video = false; return true; }
        public bool RenderDirtyGpuViewportsOnly() { Viewport = false; return true; }
        internal Action? DuringViewportRestore;
        internal Action? DuringRestore;
        public void RestoreVideoDirtyAfterFailedRedraw() { RestoredVideos++; Video = true; DuringRestore?.Invoke(); }
        public void RestoreViewportDirtyAfterFailedRedraw() { RestoredViewports++; Viewport = true; DuringViewportRestore?.Invoke(); }
        internal Action? DuringHeroRestore;
        internal Action? DuringCancel;
        internal int Hides;
        internal Action? DuringSync;
        public bool SyncNativeHosts(FrameArena arena, bool hostVisible = true)
        {
            DuringSync?.Invoke();
            return false;
        }

        public void HideNativeHosts() => Hides++;
        public bool OnPointerCancel(ref SceneInvalidation invalidation)
        {
            DuringCancel?.Invoke();
            return false;
        }
        public void RestorePostLayoutHero(FrameArena arena)
        {
            HeroRestores++;
            DuringHeroRestore?.Invoke();
        }
        public void OnAfterRender(FrameArena arena) => Committed++;
        public void GetConfiguredDimensions(out uint width, out uint height) => width = height = 4;
        public RaviaStatus TryCaptureRgba8(Span<byte> output, out uint width, out uint height, out RaviaRenderStats stats)
        {
            Readbacks++;
            width = height = 4;
            stats = default;
            return RaviaStatus.CacheInvalidated;
        }
        internal int Delay = 1000;
        internal RaviaStatus Status = RaviaStatus.SurfaceTimeout;
        internal bool Eligible = true;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
        public ThemePalette InitialPalette => ThemePalettes.Dark;
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;

        internal FrameLoopController Create(FrameArena arena)
        {
            var loop = new FrameLoopController(this, arena, this, ViewportMetrics.FromLogical(80, 60, 1));
            loop.Recovery.Bind((ticket, _) => { Ticket = ticket; Posts++; }, () => Ticket = 0, () => Eligible, this);
            return loop;
        }

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
            Builds++;
            DuringBuild?.Invoke();
            b.Text(Style.Default, "Frame"u8);
        }

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => throw new InvalidOperationException();
        public RaviaRenderStats RedrawCached() => throw new InvalidOperationException();

        public HostSubmission Present(FrameArena arena, in ThemePalette palette, in HostDeadline deadline,
            out long generation, out RaviaRenderStats stats)
        {
            Layout?.ComputeLayout(arena);
            DuringPresent?.Invoke();
            generation = Builds;
            if (deadline.Clock is { } clock && clock.GetElapsedTime(deadline.Start) >= TimeSpan.FromMilliseconds(1250))
            {
                stats = default;
                return new(RaviaStatus.Ok, true);
            }

            return Submit(out stats);
        }

        public HostSubmission PresentCached(long generation, in ThemePalette palette, out RaviaRenderStats stats)
        {
            if (CacheMiss)
            {
                Now += 300;
                stats = default;
                return new(RaviaStatus.CacheInvalidated, false);
            }

            return Submit(out stats);
        }

        private HostSubmission Submit(out RaviaRenderStats stats)
        {
            Attempts++;
            Now += Delay;
            stats = new(7, 8, 9, 10);
            return new(Status, false);
        }
    }

    [Fact]
    public void TimeoutAllowsOnlyOneLaterFullPresentation()
    {
        using var arena = new FrameArena();
        Display display = new();
        var loop = display.Create(arena);
        Assert.Equal(new FrameStepResult(FrameStepKind.SurfaceTimeout, default), loop.StepIfDirty());
        Assert.Equal(0, loop.TotalPresentedFrames);
        Assert.False(loop.IsDirty);
        Assert.False(loop.TryCaptureScreenshotRgba8(out var bytes, out _, out _));
        Assert.Empty(bytes);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(display.Ticket + 1).Kind);
        Assert.Equal(1, display.Posts);
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(1, loop.TotalPresentedFrames);
        Assert.Equal(2, display.Builds);
    }

    [Theory]
    [InlineData(1250, 0, 0)]
    [InlineData(1000, 250, 1)]
    public void EqualityParksWithoutSubmitting(int duration, int wait, int posts)
    {
        using var arena = new FrameArena();
        Display display = new() { Delay = duration };
        var loop = display.Create(arena);
        loop.StepIfDirty();
        display.Now += wait;
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(posts, display.Posts);
        Assert.Equal(1, display.Attempts);
        Assert.True(loop.IsSurfaceIsolated);
    }

    [Fact]
    public void CachedTimeoutRebuildsAndParksOnUnrelatedError()
    {
        using var arena = new FrameArena();
        Display display = new() { Status = RaviaStatus.Ok };
        var loop = display.Create(arena);
        loop.StepIfDirty();
        loop.SwapThemePalette(ThemePalettes.Light);
        display.Status = RaviaStatus.SurfaceTimeout;
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        display.Status = RaviaStatus.RenderFailed;
        var error = Assert.Throws<RaviaNativeException>(() => loop.StepScheduledFrame(display.Ticket));
        Assert.Equal("ravia_surface_render_frame", error.Operation);
        Assert.Equal(2, display.Builds);
        Assert.Equal(1, loop.TotalPresentedFrames);
        Assert.Equal(1, display.Posts);
        Assert.False(loop.IsDirty);
    }

    [Fact]
    public void FallbackSharesStartAndFailedFrameRestoresHeroAndProducers()
    {
        using var arena = new FrameArena();
        Display d = new() { Status = RaviaStatus.Ok };
        var loop = d.Create(arena);
        loop.StepIfDirty();
        d.Video = d.Viewport = d.CacheMiss = d.Hero = true;
        d.Status = RaviaStatus.SurfaceTimeout;
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        Assert.Equal(1300, loop.LastTimeoutTicks);
        Assert.Equal(0, d.Posts);
        Assert.Equal(1, d.RestoredVideos);
        Assert.Equal(1, d.RestoredViewports);
        Assert.Equal(1, d.Committed);
        Assert.Equal(1, d.HeroRestores);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void InvalidatedRetryCannotSubmitOrPublish(bool duringPresent, bool immediatelyResumed)
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        loop.StepIfDirty();
        long ticket = d.Ticket;
        d.Status = RaviaStatus.Ok;
        d.FullProducers = true;
        void Suspend()
        {
            loop.SetSurfaceHidden(true);
            if (immediatelyResumed) loop.SetSurfaceHidden(false);
        }

        if (duringPresent) d.DuringPresent = Suspend;
        else d.DuringBuild = Suspend;
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(ticket).Kind);
        Assert.Equal(duringPresent ? 2 : 1, d.Attempts);
        Assert.True(loop.IsSurfaceIsolated);
        Assert.Equal(0, d.Committed);
        Assert.Equal(0, loop.TotalPresentedFrames);
        Assert.Equal(0, loop.Recovery.Ticket);
        Assert.Equal(d.RestoredVideos, d.RestoredViewports);
        if (duringPresent) Assert.Equal(1, d.RestoredViewports);
        d.DuringBuild = d.DuringPresent = null;
        loop.SetSurfaceHidden(false);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(loop.IsSurfaceIsolated);
        Assert.Equal(1, d.Committed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidatedPlacementRehidesHostsAndRetainsDirtyProducers(bool replace)
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        loop.StepIfDirty();
        d.Status = RaviaStatus.Ok;
        d.FullProducers = true;
        d.DuringPresent = () => d.DuringSync = () =>
        {
            if (replace) loop.ResumeSurface(new Display { Status = RaviaStatus.Ok });
            else loop.SetSurfaceHidden(true);
        };
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.Equal(2, d.Hides);
        Assert.True(loop.IsSurfaceIsolated);
        Assert.Equal(0, d.Committed);
        Assert.Equal(0, loop.TotalPresentedFrames);
        Assert.Equal(1, d.RestoredVideos);
        Assert.Equal(1, d.RestoredViewports);
        d.DuringSync = d.DuringPresent = null;
        loop.SetSurfaceHidden(false);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(loop.IsSurfaceIsolated);
        Assert.Equal(1, d.Committed);
    }

    [Fact]
    public void SuspensionDuringExitNotificationRestoresIsolation()
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        loop.StepIfDirty();
        d.Status = RaviaStatus.Ok;
        d.FullProducers = true;
        void HideOnExit(bool _)
        {
            if (!loop.IsSurfaceIsolated) loop.SetSurfaceHidden(true);
        }

        d.DuringPresent = () => loop.CanHandleBackChanged += HideOnExit;
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.True(loop.InputBlocked);
        Assert.Equal(SurfaceParkReason.Suspended, loop.ParkReason);
        Assert.Equal(2, d.Hides);
        Assert.Equal(0, d.Committed);
        Assert.Equal(1, d.RestoredVideos);
        Assert.Equal(1, d.RestoredViewports);
        loop.CanHandleBackChanged -= HideOnExit;
        d.DuringPresent = null;
        loop.SetSurfaceHidden(false);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.False(loop.InputBlocked);
    }

    [Fact]
    public void ExpiryDuringPreparationDoesNotConsumeAnotherSubmission()
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        loop.StepIfDirty();
        d.DuringBuild = () =>
        {
            Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
            d.Now += 250;
        };
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.Equal(1, d.Attempts);
        Assert.Equal(1, loop.SurfaceTimeoutCount);
        Assert.Equal(SurfaceParkReason.Expired, loop.ParkReason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScreenshotRequiresPresentedFrame(bool clean)
    {
        using var arena = new FrameArena();
        Display d = new() { Status = RaviaStatus.Ok };
        var loop = d.Create(arena);
        if (clean) loop.StepIfDirty();
        d.Status = RaviaStatus.SurfaceTimeout;
        Assert.False(loop.TryCaptureScreenshotRgba8(out var bytes, out int width, out int height));
        Assert.Empty(bytes);
        Assert.Equal(0, width);
        Assert.Equal(0, height);
        Assert.Equal(clean ? 1 : 0, d.Readbacks);
        Assert.Equal(1, d.Posts);
        loop.ReleaseDiagnosticsResources();
    }

    [Fact]
    public void ReplacementRejectsOldCallbackAndResetsBudget()
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        loop.StepIfDirty();
        long stale = d.Ticket;
        loop.SuspendSurface();
        loop.ResumeSurface(d);
        loop.StepIfDirty();
        Assert.NotEqual(stale, d.Ticket);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(stale).Kind);
        Assert.Equal(2, d.Attempts);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.Equal(2, d.Posts);
        Assert.False(loop.HasActiveAnimations);
    }

    [Fact]
    public void WarmedFailureRecoveryAndParkedInputAllocateNothing()
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        for (int i = 0; i < 16; i++) Cycle(loop, d);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Cycle(loop, d);
        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.Equal(232, loop.TotalPresentedFrames);
        Assert.Equal(348, loop.SurfaceTimeoutCount);
    }

    private static void Cycle(FrameLoopController loop, Display d)
    {
        loop.MarkDirty();
        d.Status = RaviaStatus.SurfaceTimeout;
        loop.StepIfDirty();
        d.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(d.Ticket);
        loop.SwapThemePalette(ThemePalettes.Light);
        d.Status = RaviaStatus.SurfaceTimeout;
        loop.StepIfDirty();
        loop.StepScheduledFrame(d.Ticket);
        loop.StepIfDirty();
        loop.FilterHardwareKey(42, true, false);
        d.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(d.Ticket);
        loop.FilterHardwareKey(42, false, false);
    }

    [Fact]
    public void FullTimeoutRestoresProducerFlagsAndDirectReplacementCancelsOldTicket()
    {
        using var arena = new FrameArena();
        Display first = new() { FullProducers = true };
        var loop = first.Create(arena);
        loop.StepIfDirty();
        Assert.Equal(1, first.RestoredVideos);
        Assert.Equal(1, first.RestoredViewports);
        long old = first.Ticket;
        Display replacement = new() { Status = RaviaStatus.Ok };
        loop.ResumeSurface(replacement);
        Assert.Equal(0, first.Ticket);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(old).Kind);
        Assert.Equal(0, replacement.Attempts);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
    }

    [Fact]
    public void MinimizeCancelsRecoveryAndPreventsCaptureUntilRestored()
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        loop.StepIfDirty();
        long stale = d.Ticket;
        loop.SetSurfaceHidden(true);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(stale).Kind);
        Assert.False(loop.TryCaptureScreenshotRgba8(out _, out _, out _));
        Assert.Equal(0, d.Readbacks);
        loop.SetSurfaceHidden(false);
        d.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        loop.HandleResize(default);
        Assert.False(loop.TryCaptureScreenshotRgba8(out _, out _, out _));
        Assert.Equal(0, d.Readbacks);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void ProducerCleanupPreservesFirstErrorAndRestoresBoth(bool cancelThrows, bool full)
    {
        using var arena = new FrameArena();
        Display d = new() { Status = RaviaStatus.Ok };
        var loop = d.Create(arena);
        loop.StepIfDirty();
        d.Status = RaviaStatus.SurfaceTimeout;
        d.Video = d.Viewport = true;
        d.FullProducers = full;
        if (full) loop.MarkDirty();
        if (cancelThrows) d.DuringCancel = () => throw new InvalidOperationException("cancel");
        d.DuringViewportRestore = () => throw new InvalidOperationException("viewport");
        d.DuringRestore = () => throw new InvalidOperationException("video");
        Assert.Equal(cancelThrows ? "cancel" : "viewport", Assert.Throws<InvalidOperationException>(() => loop.StepIfDirty()).Message);
        Assert.Equal(1, d.RestoredVideos);
        Assert.Equal(1, d.RestoredViewports);
        Assert.Equal(1, loop.SurfaceTimeoutCount);
        Assert.Equal(!full, loop.LastTimeoutCached);
        Assert.True(loop.RequestSurfaceProbe());
        d.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
    }

    [Fact]
    public void ThrowingCancellationStillHidesAndInvalidatesBeforeHeroRestore()
    {
        using var arena = new FrameArena();
        Display d = new() { Hero = true, FullProducers = true };
        d.DuringRestore = () => throw new InvalidOperationException("restore");
        var loop = d.Create(arena);
        uint version = loop.AccessibilityVersion;
        d.DuringCancel = () => throw new InvalidOperationException("cancel");
        bool blockedAtRestore = false;
        d.DuringHeroRestore = () =>
        {
            blockedAtRestore = loop.InputBlocked;
            throw new InvalidOperationException("hero");
        };
        Assert.Equal("cancel", Assert.Throws<InvalidOperationException>(() => loop.StepIfDirty()).Message);
        Assert.True(blockedAtRestore);
        Assert.Equal(1, d.HeroRestores);
        Assert.Equal(1, d.Hides);
        Assert.Equal(1, d.RestoredVideos);
        Assert.Equal(1, loop.SurfaceTimeoutCount);
        Assert.NotEqual(version, loop.AccessibilityVersion);
        Assert.Equal(0, d.Posts);
        Assert.False(loop.OrdinaryFrameAllowed);
        d.DuringHeroRestore = d.DuringRestore = null;
        d.Status = RaviaStatus.Ok;
        Assert.True(loop.RequestSurfaceProbe());
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CleanupSuspensionSurvivesFailureAccounting(bool throws)
    {
        using var arena = new FrameArena();
        Display d = new();
        var loop = d.Create(arena);
        d.DuringCancel = () =>
        {
            loop.SetSurfaceHidden(true);
            if (throws) throw new InvalidOperationException();
        };
        if (throws) Assert.Throws<InvalidOperationException>(() => loop.StepIfDirty());
        else Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        Assert.Equal(SurfaceParkReason.Suspended, loop.ParkReason);
        Assert.Equal(0, d.Posts);
        loop.SetSurfaceHidden(false);
        d.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
    }

    [Fact]
    public void ExplicitSceneManagerStagesEveryRecoveryAttempt()
    {
        using var arena = new FrameArena();
        using var manager = new NativeHostManager();
        Display d = new();
        var loop = d.Create(arena);
        loop.HostNativeHosts = manager;
        loop.StepIfDirty();
        d.DuringPresent = () => Assert.True(manager.Staging);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.False(manager.Staging);
        Assert.True(loop.RequestSurfaceProbe());
        d.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.False(manager.Staging);
    }

    private sealed class EmbeddedRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder builder, ComponentId selfId) =>
            builder.Box(Style.Default, selfId.Value, 1);
    }

    private sealed class EmbeddedContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Recovery";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 80; height = 60; }
    }

    [Fact]
    public void DetachedPositiveSizeWaitsForVisibilityBeforeFirstPresent()
    {
        var config = RaviaAppBuilder.Create().UseRoot(_ => new EmbeddedRoot()).BuildConfiguration();
        using var runtime = new RaviaEmbeddedRuntime(config, new EmbeddedContext());
        runtime.SetVisible(false);
        Display d = new();
        runtime.Controller.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => runtime.CanRenderFrame, d);
        runtime.AttachSurface(d, ViewportMetrics.FromLogical(80, 60, 1));
        Assert.Equal(0, d.Attempts);
        Assert.Equal(0, d.Ticket);
        runtime.SetVisible(true);
        Assert.Equal(1, d.Attempts);
        Assert.NotEqual(0, d.Ticket);
    }

    [Fact]
    public void EmbeddedResumeWaitsForCurrentPositiveMetricsAndRejectsStaleTicket()
    {
        var config = RaviaAppBuilder.Create().UseRoot(_ => new EmbeddedRoot()).BuildConfiguration();
        using var runtime = new RaviaEmbeddedRuntime(config, new EmbeddedContext());
        var loop = runtime.Controller;
        Display d = new();
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => runtime.CanRenderFrame, d);
        runtime.AttachSurface(d, ViewportMetrics.FromLogical(80, 60, 1));
        long stale = d.Ticket;
        Assert.NotEqual(0, stale);
        runtime.SetPaused(true);
        runtime.HandleResize(ViewportMetrics.FromLogical(160, 120, 2));
        runtime.HandleResize(default);
        runtime.SetPaused(false);
        Assert.False(runtime.CanRenderFrame);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(stale).Kind);
        Assert.Equal(1, d.Attempts);
        d.Status = RaviaStatus.Ok;
        runtime.HandleResize(ViewportMetrics.FromLogical(100, 100, 2));
        Assert.Equal(2, d.Attempts);
        Assert.Equal(200u, loop.CurrentMetrics.PhysicalWidth);
        Assert.False(loop.IsSurfaceIsolated);
    }
}

public sealed partial class VideoAndNativeHostTests
{
    private sealed class PausedFinalFrame : IVideoPlayer
    {
        public bool WantsTick => false;
        public bool HasNewFrame { get; set; }
        public VideoPlaybackState State => VideoPlaybackState.Paused;
        public double PositionSeconds => 10;
        public double DurationSeconds => 10;
        public uint VideoWidth => 32;
        public uint VideoHeight => 32;
        public int LastErrorCode => 0;
        public INativeHostSurface? DrmUnderlaySurface => null;
        internal int Uploads;
        public void AttachInvalidationHost(IVideoInvalidationHost? host) { }
        public void ApplyProps(in VideoProps props) { }
        public void Seek(double positionSeconds) => throw new InvalidOperationException();
        public bool Tick(float deltaTimeSeconds) => false;
        public void NotifySurfacePurged() { }
        public void Dispose() { }

        public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
        {
            if (!HasNewFrame) return false;
            HasNewFrame = false;
            Span<byte> y = stackalloc byte[1024];
            Span<byte> uv = stackalloc byte[512];
            y.Fill(173);
            for (int i = 0; i < uv.Length; i += 2)
            {
                uv[i] = 42;
                uv[i + 1] = 26;
            }

            var meta = new VideoFrameMeta(32, 32, VideoPixelFormat.Nv12, VideoColorSpace.Bt709,
                VideoColorRange.Limited, VideoTransferFunction.Sdr);
            Uploads++;
            return backend.TrySubmitVideoYuvPlanes(handle, in meta, y, uv, 32, 32);
        }
    }

    [Fact]
    public void SurfaceTimeoutRecoveryRetainsConsumedPausedVideoTexture()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var gpu = new RaviaHeadlessRenderer(128, 96);
        gpu.SetVideoBudget(32UL * 1024 * 1024);
        var player = new PausedFinalFrame();
        using var videos = new VideoManager(gpu, new SinglePlayerFactory(player));
        var root = new SingleVideoComponent { Source = "paused://final", Playing = false };
        var scene = new ComponentScene<SingleVideoComponent>(root);
        scene.AttachVideoManager(videos);
        var output = new byte[128 * 96 * 4];
        var readback = new RaviaApp.HeadlessFrameRenderer(ctx, gpu, output);
        var d = new SurfaceTimeoutRecoveryTests.Display { Layout = ctx, Status = RaviaStatus.Ok };
        var loop = new FrameLoopController(scene, arena, d, ViewportMetrics.FromLogical(128, 96, 1));
        loop.Recovery.Bind((ticket, _) => d.Ticket = ticket, () => d.Ticket = 0, () => true, d);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        d.Status = RaviaStatus.SurfaceTimeout;
        player.HasNewFrame = true;
        videos.RequestVideoRedraw();
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        Assert.True(loop.LastTimeoutCached);
        Assert.False(player.HasNewFrame);
        d.DuringPresent = () => readback.RenderFrame(arena, ThemePalettes.Dark, out _);
        d.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(d.Ticket).Kind);
        Assert.Equal(1, player.Uploads);
        Assert.True(output[(48 * 128 + 64) * 4 + 1] > 220);
        scene.AttachVideoManager(null);
    }
}
