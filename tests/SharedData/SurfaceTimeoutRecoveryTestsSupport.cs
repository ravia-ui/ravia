using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>SurfaceTimeoutRecoveryTests</c> cases, used by more than one suite.</summary>
internal static class SurfaceTimeoutRecoveryTestsSupport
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
        internal bool FullProducers { get; set; }
        public bool HasVideos => FullProducers;
        public bool HasGpuViewports => FullProducers;
        internal bool Video;
        internal bool Viewport;
        internal bool Hero { get; set; }
        internal bool CacheMiss { get; set; }
        internal Action? DuringBuild { get; set; }
        internal Action? DuringPresent { get; set; }
        internal RaviaGpuContext? Layout { get; set; }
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
        internal Action? DuringViewportRestore { get; set; }
        internal Action? DuringRestore { get; set; }
        public void RestoreVideoDirtyAfterFailedRedraw() { RestoredVideos++; Video = true; DuringRestore?.Invoke(); }
        public void RestoreViewportDirtyAfterFailedRedraw() { RestoredViewports++; Viewport = true; DuringViewportRestore?.Invoke(); }
        internal Action? DuringHeroRestore { get; set; }
        internal Action? DuringCancel { get; set; }
        internal int Hides;
        internal Action? DuringSync { get; set; }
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
}
