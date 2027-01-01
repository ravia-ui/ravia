using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Tests;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SurfaceMobileRecoveryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedPressBatchKeepsSystemPressAndTracksEveryKey(bool systemFirst)
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new();
        var loop = display.Create(arena);
        loop.StepIfDirty();
        loop.StepScheduledFrame(display.Ticket);
        HardwarePressBatch batch = default;
        if (systemFirst) batch.Observe(loop, null, true, false);
        Assert.False(batch.Consumed);
        batch.Observe(loop, 42, true, false);
        batch.Observe(loop, 43, true, false);
        if (!systemFirst) batch.Observe(loop, null, true, false);
        Assert.True(batch.Consumed);
        Assert.True(batch.HasSystemPress);
        Assert.Equal(2, display.Posts);
        display.Status = RaviaStatus.Ok;
        loop.StepScheduledFrame(display.Ticket);
        Assert.True(loop.FilterHardwareKey(42, false, false));
        Assert.True(loop.InputBlocked);
        Assert.True(loop.FilterHardwareKey(43, false, false));
        Assert.False(loop.InputBlocked);
    }

    private sealed class ButtonRoot : RaviaComponent
    {
        internal int Clicks;

        public override void Render(scoped ref FrameBuilder builder)
        {
            ComponentId selfId = builder.OwnerId;
            builder.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(60), Height = Dimension.Px(40) },
                selfId.Value, 1, InteractionFlags.Clickable | InteractionFlags.Focusable, eventSlotId: 1);
            builder.CloseButton();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) => Clicks++;
    }

    [Fact]
    public void AndroidQueuedClickExpiresEvenWithoutAnIsolatedTreeQuery()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new ButtonRoot();
        var scene = new ComponentScene<ButtonRoot>(root);
        var display = new SurfaceTimeoutRecoveryTestsSupport.Display { Layout = gpu, Status = RaviaStatus.Ok, Delay = 1250 };
        var loop = new FrameLoopController(scene, arena, display, ViewportMetrics.FromLogical(80, 60, 1));
        loop.Recovery.Bind((ticket, _) => display.Ticket = ticket, () => display.Ticket = 0, () => true, display);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        var projection = new MobileAccessibilityProjection();
        var tree = projection.GetOrRefreshTree(loop);
        ulong stable = tree.Nodes[1].StableId;
        int oldId = projection.GetOrAssignVirtualId(stable);
        Assert.True(projection.TryFindNodeByVirtualId(tree, oldId, out _));

        List<bool> transitions = [];
        loop.IsolationChanged += () => transitions.Add(loop.IsSurfaceIsolated);
        display.Status = RaviaStatus.SurfaceTimeout;
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.HandleResize(ViewportMetrics.FromLogical(81, 60, 1)).Kind);
        Assert.True(loop.RequestSurfaceProbe());
        Assert.NotEqual(0, display.Ticket);
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.False(loop.RequestSurfaceProbe());
        Assert.Equal(new[] { true, false }, transitions);

        var current = projection.GetOrRefreshTree(loop);
        Assert.False(projection.TryFindNodeByVirtualId(current, oldId, out _));
        int fresh = projection.GetOrAssignVirtualId(stable);
        Assert.True(fresh > oldId);
        Assert.True(projection.TryFindNodeByVirtualId(current, fresh, out int index));
        ref readonly var node = ref current.Nodes[index];
        Assert.Equal(0, root.Clicks);
        Assert.True(loop.PerformAccessibilityPress(node.ComponentId, node.StableKey, node.EventSlotId));
        Assert.Equal(1, root.Clicks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WindowChangeRetiresHeldKeysAndPendingTicketEvenAtEqualSize(bool removeFirst)
    {
        using var arena = new FrameArena();
        var display = new SurfaceTimeoutRecoveryTestsSupport.Display();
        var loop = display.Create(arena);
        var attachment = new MobileWindowAttachment(1);
        int replacements = 0;
        loop.AttachmentChanged = () => replacements++;
        Assert.False(loop.FilterHardwareKey(42, true, false));
        Assert.Equal(FrameStepKind.SurfaceTimeout, loop.StepIfDirty().Kind);
        long old = display.Ticket;
        Assert.NotEqual(0, old);
        uint generation = loop.IsolationGeneration;
        uint version = loop.AccessibilityVersion;
        var metrics = loop.CurrentMetrics;
        attachment.Move(1, loop, metrics);
        Assert.Equal(generation, loop.IsolationGeneration);
        Assert.Equal(version, loop.AccessibilityVersion);
        Assert.Equal(old, display.Ticket);
        if (removeFirst)
        {
            attachment.Move(0, loop, default);
            Assert.False(loop.SurfaceEligible);
            Assert.Equal(0, display.Ticket);
            Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(old).Kind);
        }

        attachment.Move(2, loop, metrics);
        Assert.Equal(1, replacements);
        Assert.NotEqual(generation, loop.IsolationGeneration);
        Assert.NotEqual(version, loop.AccessibilityVersion);
        Assert.Equal(2, display.Attempts);
        long current = display.Ticket;
        Assert.NotEqual(0, current);
        Assert.NotEqual(old, current);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(old).Kind);
        Assert.Equal(current, display.Ticket);
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(current).Kind);
        Assert.False(loop.InputBlocked);
        Assert.False(loop.FilterHardwareKey(42, true, false));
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
    public void EmbeddedWindowMoveDefersUpdatedScaleUntilLifecycleAllowsPresentation()
    {
        var config = RaviaAppBuilder.Create().UseRoot(_ => new ButtonRoot()).BuildConfiguration();
        using var runtime = new RaviaEmbeddedRuntime(config, new EmbeddedContext());
        var loop = runtime.Controller;
        var display = new SurfaceTimeoutRecoveryTestsSupport.Display();
        loop.Recovery.Bind((ticket, _) => display.Ticket = ticket, () => display.Ticket = 0, () => runtime.CanRenderFrame, display);
        runtime.AttachSurface(display, ViewportMetrics.FromLogical(80, 60, 1));
        var attachment = new MobileWindowAttachment(1);
        long old = display.Ticket;
        Assert.NotEqual(0, old);
        Assert.True(loop.FilterHardwareKey(42, true, false));
        attachment.Move(2, loop, ViewportMetrics.FromLogical(80, 60, 2), runtime);
        Assert.False(runtime.CanRenderFrame);
        Assert.Equal(FrameStepKind.Idle, loop.StepScheduledFrame(old).Kind);
        Assert.Equal(1, display.Attempts);
        display.Status = RaviaStatus.Ok;
        runtime.SetPaused(false);
        Assert.Equal(2, display.Attempts);
        Assert.Equal(160u, loop.CurrentMetrics.PhysicalWidth);
        Assert.False(loop.InputBlocked);
    }
}
