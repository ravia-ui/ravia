using Android.OS;
using Android.Views;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.Android;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// The Android frame driver itself, linked from <c>Ravia.Host.Android.Core</c> and run on the stand-ins in <c>AndroidTypes</c>:
/// a frame callback that Choreographer drops is posted again, and nothing stays queued when the app is idle, paused or gone.
/// The driver reads the real clock, so a test that needs a lost callback waits for the 100 ms of the watch.
/// </summary>
public sealed class AndroidChoreographerDriverTests : IDisposable
{
    private readonly Looper _looper = Looper.MainLooper = new Looper();
    private readonly Choreographer _frames = Choreographer.Instance = new Choreographer();
    private readonly FrameArena _arena = new();
    private readonly Renderer _renderer = new();
    private readonly FrameLoopController _controller;
    private readonly AndroidChoreographerDriver _driver;
    private bool _eligible = true;

    public AndroidChoreographerDriverTests()
    {
        _controller = new FrameLoopController(new Scene(), _arena, _renderer, ViewportMetrics.FromLogical(400f, 800f, 2f));
        _driver = new AndroidChoreographerDriver(_controller, () => _eligible);
    }

    public void Dispose()
    {
        _driver.Dispose();
        _arena.Dispose();
        Looper.MainLooper = null;
        Choreographer.Instance = null;
    }

    [Fact]
    public void LostFrame_IsPostedAgain_AndDrawnOnce()
    {
        _driver.RequestFrame();
        _driver.RequestFrame();
        Assert.Single(_frames.Queue);
        Assert.Equal(FrameDeliveryWatch.TimeoutMilliseconds, Assert.Single(_looper.Queue).Delay);

        // The frame does not come. The old callback may still be queued, so it must not run beside the new one.
        for (int losses = 1; losses <= 2; losses++)
        {
            Lose();
            Assert.Single(_frames.Queue);
            Assert.Equal(FrameDeliveryWatch.TimeoutMilliseconds << losses, Assert.Single(_looper.Queue).Delay);
        }

        Assert.Equal(0, _renderer.Frames);
        _frames.Deliver(1);
        Assert.Equal(1, _renderer.Frames);
        AssertIdleAfterOneCheck();
    }

    [Fact]
    public void FrameThatArrives_LeavesNothingRunning()
    {
        _driver.RequestFrame();
        _frames.Deliver(1);
        Assert.Equal(1, _renderer.Frames);
        AssertIdleAfterOneCheck();
    }

    [Fact]
    public void LateFrame_OfACallbackThatWasReplaced_DrawsNothing()
    {
        _driver.RequestFrame();
        Choreographer.IFrameCallback old = _frames.Queue[0].Callback;
        _controller.AttachmentChanged!();
        Assert.Empty(_frames.Queue);
        Assert.Empty(_looper.Queue);
        _driver.RequestFrame();
        old.DoFrame(1);
        Assert.Equal(0, _renderer.Frames);
        _frames.Deliver(2);
        Assert.Equal(1, _renderer.Frames);
    }

    [Fact]
    public void Pause_RemovesTheFrameAndItsCheck()
    {
        _driver.RequestFrame();
        _driver.Pause();
        Assert.Empty(_frames.Queue);
        Assert.Empty(_looper.Queue);
        _driver.RequestFrame();
        Assert.Single(_frames.Queue);
        Assert.Single(_looper.Queue);
    }

    [Fact]
    public void LostFrame_OfASurfaceThatMayNotDraw_IsNotPostedAgain()
    {
        _driver.RequestFrame();
        _eligible = false;
        Lose();
        Assert.Empty(_frames.Queue);
        Assert.Empty(_looper.Queue);
    }

    [Fact]
    public void LostRecoveryFrame_KeepsItsTicket()
    {
        SurfaceRecoveryPump recovery = _controller.Recovery;
        Assert.True(recovery.Request(recovery.Clock.GetTimestamp()));
        long ticket = recovery.Ticket;
        Assert.Empty(_frames.Queue); // posted only when the main thread has finished its current work
        _looper.RunNext();
        Assert.Single(_frames.Queue);

        Lose();
        Assert.Single(_frames.Queue);
        Assert.Equal(ticket, recovery.Ticket);
        _frames.Deliver(1);
        Assert.Equal(0, recovery.Ticket);
    }

    [Fact]
    public void Dispose_RemovesEverything_AndLateCallsDoNothing()
    {
        _driver.RequestFrame();
        Choreographer.IFrameCallback callback = _frames.Queue[0].Callback;
        _driver.Dispose();
        Assert.Empty(_frames.Queue);
        Assert.Empty(_looper.Queue);
        callback.DoFrame(1);
        _driver.RequestFrame();
        Assert.Empty(_frames.Queue);
        Assert.Equal(0, _renderer.Frames);
    }

    [Fact]
    public void WarmFrames_AllocateNothing()
    {
        long time = 0;
        void Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _controller.MarkDirty();
                _driver.RequestFrame();
                _frames.Deliver(time += 8_333_333);
                if (_looper.Queue.Count != 0 && i % 12 == 0) _looper.RunNext();
            }
        }

        Frames(200);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frames(1_000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1_200, _renderer.Frames);
    }

    /// <summary>Lets the time of the queued check pass without a frame, and runs it.</summary>
    private void Lose()
    {
        Thread.Sleep((int)_looper.Queue[0].Delay + 20);
        _looper.RunNext();
    }

    /// <summary>The check that is still queued ends by itself: an idle app does no work.</summary>
    private void AssertIdleAfterOneCheck()
    {
        Assert.Empty(_frames.Queue);
        Assert.Single(_looper.Queue);
        _looper.RunNext();
        Assert.Empty(_frames.Queue);
        Assert.Empty(_looper.Queue);
    }

    private sealed class Scene : IRaviaScene
    {
        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
        }
    }

    private sealed class Renderer : IFrameRenderer
    {
        public int Frames { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
        }

        public void SetTheme(in ThemePalette palette)
        {
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            Frames++;
            return default;
        }

        public RaviaRenderStats RedrawCached() => default;
    }
}
