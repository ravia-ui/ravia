using Ravia.Gpu;
using Ravia.Host;
using Ravia.Tests;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class SurfaceSubmissionTests
{
    private sealed class Clock : TimeProvider
    {
        public long Now;
        public long Frequency = 1000;
        public override long TimestampFrequency => Frequency;
        public long[] Reads = [];
        private int _index;
        public override long GetTimestamp() => _index < Reads.Length ? Now = Reads[_index++] : Now;
    }

    private struct Script(Lock gate, Clock clock) : ISurfaceOps
    {
        public int Calls;
        public RaviaStatus Outcome;
        public RaviaStatus ThemeOutcome;
        public long UploadTime;

        public nint GetHandle()
        {
            Assert.True(gate.IsHeldByCurrentThread);
            Calls = Calls * 10 + 1;
            return 42;
        }

        public RaviaStatus Theme(nint handle, in ThemePalette palette)
        {
            Assert.True(gate.IsHeldByCurrentThread);
            Assert.Equal((nint)42, handle);
            Calls = Calls * 10 + 2;
            clock.Now += UploadTime;
            return ThemeOutcome;
        }

        public RaviaStatus Full(nint handle, RaviaGpuContext? context, in FramePacket packet, out RaviaRenderStats stats) =>
            Submit(handle, 3, out stats);

        public RaviaStatus Cached(nint handle, out RaviaRenderStats stats) => Submit(handle, 4, out stats);

        private RaviaStatus Submit(nint handle, int code, out RaviaRenderStats stats)
        {
            Assert.True(gate.IsHeldByCurrentThread);
            Assert.Equal((nint)42, handle);
            Calls = Calls * 10 + code;
            stats = new(7, 8, 9, 10);
            return Outcome;
        }
    }

    [Fact]
    public void TimeoutInvalidatesOwnershipAndDoesNotPublishOutputs()
    {
        Assert.Equal(17u, (uint)RaviaStatus.SurfaceTimeout);
        Assert.Equal(16u, (uint)RaviaStatus.Unsupported);
        Assert.Equal(255u, (uint)RaviaStatus.InternalPanic);
        Lock gate = new();
        Script ops = new(gate, new()) { Outcome = RaviaStatus.SurfaceTimeout };
        long epoch = 5;
        var full = SurfaceSubmission.Full(gate, ref epoch, ref ops, null, default, true, default, default, out long generation, out var stats);
        Assert.Equal(6, epoch);
        Assert.Equal(0, generation);
        Assert.Equal(default, stats);
        Assert.Equal(123, ops.Calls);
        Assert.Equal(RaviaStatus.SurfaceTimeout, full.Status);
        Assert.False(full.Expired);
        Assert.Equal("ravia_surface_render_frame", Assert.Throws<RaviaNativeException>(() => full.CheckFull()).Operation);

        ops.Calls = 0;
        var miss = SurfaceSubmission.Cached(gate, ref epoch, ref ops, 5, true, default, out stats);
        Assert.False(miss.CheckCached());
        Assert.Equal(0, ops.Calls);
        var cached = SurfaceSubmission.Cached(gate, ref epoch, ref ops, 6, true, default, out stats);
        Assert.Equal(124, ops.Calls);
        Assert.Equal(default, stats);
        Assert.Equal(6, epoch);
        Assert.Equal("ravia_surface_redraw_cached", Assert.Throws<RaviaNativeException>(() => cached.CheckCached()).Operation);
    }

    [Fact]
    public void DeadlineCheckedAfterUploadAndBeforeNativeRender()
    {
        Lock gate = new();
        Clock clock = new();
        Script ops = new(gate, clock) { UploadTime = 1250 };
        long epoch = 0;
        var result = SurfaceSubmission.Full(gate, ref epoch, ref ops, null, default, true, default,
            new SurfaceDeadline(clock, 0), out long generation, out var stats);
        Assert.True(result.Expired);
        Assert.Equal(RaviaStatus.Ok, result.Status);
        Assert.Equal(12, ops.Calls);
        Assert.Equal(1, epoch);
        Assert.Equal(0, generation);
        Assert.Equal(default, stats);

        ops.ThemeOutcome = RaviaStatus.InvalidHandle;
        var error = Assert.Throws<RaviaNativeException>(() =>
            SurfaceSubmission.Full(gate, ref epoch, ref ops, null, default, true, default, default, out _, out _));
        Assert.Equal("ravia_surface_set_theme", error.Operation);
        Assert.Equal(2, epoch);
        result = SurfaceSubmission.Full(gate, ref epoch, ref ops, null, default, false, default, default, out generation, out stats);
        Assert.False(result.Expired);
        Assert.Equal(3, generation);
        Assert.Equal(7u, stats.DrawCalls);
    }

    private sealed class Target : IRaviaSurfaceRenderTarget
    {
        internal Clock? CachedClock;
        internal long CachedDelay;
        internal long LastGeneration;
        internal readonly Lock Gate = new();
        internal Script Ops;
        internal bool ApplyTheme;
        internal long Epoch;
        internal long Published;
        internal RaviaRenderStats Stats;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => throw new InvalidOperationException();
        public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena) => throw new InvalidOperationException();
        public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena, out long generation) => throw new InvalidOperationException();
        public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena, in ThemePalette palette, out long generation) => throw new InvalidOperationException();
        public RaviaRenderStats RedrawCached() => throw new InvalidOperationException();
        public bool TryRedrawCached(out RaviaRenderStats stats) => throw new InvalidOperationException();
        public bool TryRedrawCached(long generation, out RaviaRenderStats stats) => throw new InvalidOperationException();
        public bool TrySetThemeAndRedraw(in ThemePalette palette, long generation, out RaviaRenderStats stats) => throw new InvalidOperationException();

        public SurfaceSubmissionResult Present(RaviaGpuContext context, FrameArena arena, in ThemePalette palette,
            in SurfaceDeadline deadline, out long generation, out RaviaRenderStats stats)
        {
            var result = SurfaceSubmission.Full(Gate, ref Epoch, ref Ops, context, default,
                ApplyTheme, in palette, in deadline, out generation, out stats);
            Published = generation;
            Stats = stats;
            return result;
        }

        public SurfaceSubmissionResult PresentCached(long generation, in ThemePalette palette, out RaviaRenderStats stats)
        {
            if (CachedClock is not null) CachedClock.Now += CachedDelay;
            LastGeneration = generation;
            stats = default;
            return new(RaviaStatus.SurfaceTimeout);
        }
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(10_000_000)]
    public void RetryDeadlineFlowsThroughControllerAndLockedSubmission(long frequency)
    {
        using var context = new RaviaGpuContext();
        foreach (bool cached in new[] { false, true })
            foreach (int site in new[] { 0, 1, 2, 3 })
                foreach (int offset in new[] { -1, 0, 1 })
                {
                    using var arena = new FrameArena();
                    Clock clock = new() { Frequency = frequency, Now = 13 * frequency };
                    long elapsed = frequency * 5 / 4 + offset;
                    Target target = new();
                    target.Ops = new Script(target.Gate, clock);
                    var display = new SurfaceTimeoutRecoveryTestsSupport.Display();
                    var loop = new FrameLoopController(display, arena, new RaviaApp.SurfaceFrameRenderer(context, target),
                        ViewportMetrics.FromLogical(80, 60, 1));
                    loop.Recovery.Bind((ticket, _) => display.Ticket = ticket, () => display.Ticket = 0, () => true, clock);
                    if (cached)
                    {
                        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
                        display.Viewport = true;
                    }

                    // Move just one boundary: original eligibility, retry entry, preparation or locked upload.
                    target.Ops.Outcome = RaviaStatus.SurfaceTimeout;
                    target.CachedClock = clock;
                    target.ApplyTheme = true;
                    target.CachedDelay = target.Ops.UploadTime = site == 0 ? elapsed : 0;
                    Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
                    Assert.Equal(cached, loop.LastTimeoutCached);
                    if (site == 0 && offset >= 0)
                    {
                        Assert.Equal(0, display.Ticket);
                        Assert.Equal(SurfaceParkReason.Timeout, loop.ParkReason);
                        continue;
                    }

                    Assert.NotEqual(0, display.Ticket);
                    long priorEpoch = target.Epoch;
                    display.FullProducers = true;
                    // Consume at the due time, then cross the cutoff on the entry read.
                    if (site == 1) clock.Reads = [loop.Recovery.Due, clock.Now + elapsed];
                    if (site == 2) display.DuringBuild = () => clock.Now += elapsed;
                    target.ApplyTheme = site == 3;
                    target.Ops = new Script(target.Gate, clock) { UploadTime = site == 3 ? elapsed : 0 };
                    var step = loop.StepScheduledFrame(display.Ticket);
                    bool admitted = offset < 0;
                    Assert.Equal(admitted ? FrameStepKind.FullRender : FrameStepKind.Idle, step.Kind);
                    Assert.Equal(admitted ? SurfaceParkReason.None : SurfaceParkReason.Expired, loop.ParkReason);
                    Assert.Equal(!admitted, loop.IsSurfaceIsolated);
                    Assert.Equal(0, loop.Recovery.Ticket);
                    if (site == 1 && !admitted)
                    {
                        Assert.Equal(priorEpoch, target.Epoch);
                        Assert.Equal(0, target.Ops.Calls);
                        continue;
                    }

                    Assert.Equal(admitted ? 0 : 1, display.RestoredVideos);
                    Assert.Equal((cached ? 1 : 0) + (admitted ? 0 : 1), display.RestoredViewports);
                    Assert.Equal((cached ? 1 : 0) + (admitted ? 1 : 0), display.Committed);
                    Assert.Equal(priorEpoch + 1, target.Epoch);
                    Assert.Equal(admitted ? (site == 3 ? 123 : 13) : (site == 3 ? 12 : 1), target.Ops.Calls);
                    Assert.Equal(admitted ? target.Epoch : 0, target.Published);
                    Assert.Equal(admitted ? 7u : 0u, target.Stats.DrawCalls);
                }
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(10_000_000)]
    public void PostingCanCrossDeadlineAndFailedProbeBurstUsesOneDueTicket(long frequency)
    {
        using var arena = new FrameArena();
        var display = new SurfaceTimeoutRecoveryTestsSupport.Display();
        var loop = display.Create(arena);
        long start = 13 * frequency;
        long cutoff = start + frequency * 5 / 4;
        // Start, timeout accounting, eligibility, then a later read for the post.
        Clock clock = new() { Frequency = frequency, Reads = [start, cutoff - 1, cutoff - 1, cutoff + 1] };
        loop.Recovery.Bind((ticket, _) => { display.Posts++; display.Ticket = ticket; },
            () => display.Ticket = 0, () => true, clock);
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        Assert.Equal(cutoff + 1, loop.Recovery.Due);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(SurfaceParkReason.Expired, loop.ParkReason);
        Assert.Equal(1, display.Builds);
        Assert.True(loop.RequestSurfaceProbe());
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.Equal(0, loop.Recovery.Ticket);
        Assert.Equal(2, display.Posts);
        long due = clock.Now + frequency;
        clock.Now++;
        Assert.True(loop.RequestSurfaceProbe());
        long pending = loop.Recovery.Ticket;
        Assert.Equal(due, loop.Recovery.Due);
        clock.Now = due - 1;
        Assert.True(loop.RequestSurfaceProbe());
        Assert.Equal(3, display.Posts);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(pending).Kind);
        Assert.Equal(pending, loop.Recovery.Ticket);
        display.Status = RaviaStatus.Ok;
        clock.Now = due;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(pending).Kind);
        clock.Now++;
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(pending).Kind);
        Assert.Equal(1, display.Committed);
    }

    [Fact]
    public void HostForwardsDeadlineAndTypedCachedTimeout()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        Target target = new();
        ISurfaceFramePresenter presenter = new RaviaApp.SurfaceFrameRenderer(context, target);
        var clock = new Clock { Now = 1250 };
        target.Ops = new Script(target.Gate, clock);
        var full = presenter.Present(arena, ThemePalettes.Dark, new HostDeadline(clock, 0), out _, out _);
        Assert.True(full.Expired);
        var cached = presenter.PresentCached(77, ThemePalettes.Light, out _);
        Assert.Equal(77, target.LastGeneration);
        Assert.Equal(RaviaStatus.SurfaceTimeout, cached.Status);
    }
}
