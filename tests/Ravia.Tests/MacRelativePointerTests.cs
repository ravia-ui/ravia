using System.Runtime.CompilerServices;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;
using P = Ravia.Host.MacOS.MacOsRelativePointer;

namespace Ravia.Tests;

/// <summary>M10d F3b-3 matrix 6: the macOS mouse capture over a fake cursor. The real one is checked by hand.</summary>
public sealed class MacRelativePointerTests
{
    private sealed class Cursor : IMacOsCursor
    {
        internal readonly List<string> Calls = [];
        internal bool ConnectWorks = true, HideWorks = true;

        public long Now { get; set; } = 5000;

        public bool Connect(bool connected)
        {
            Calls.Add(connected ? "connect" : "disconnect");
            return ConnectWorks;
        }

        public bool Hide()
        {
            Calls.Add("hide");
            return HideWorks;
        }

        public void Show() => Calls.Add("show");
    }

    private sealed class Window : IMacOsLockWindow
    {
        internal int Leaves;

        public bool CanLock { get; set; } = true;

        public bool LeftHeld { get; set; }

        public bool RightHeld { get; set; }

        public void ClearHover() => Leaves++;
    }

    private sealed class Target : IRelativePointerTarget
    {
        internal readonly List<string> Heard = [];
        internal Action? OnButton, OnLost;

        public void Move(float dx, float dy) => Heard.Add($"move {dx} {dy}");

        public void Button(bool secondary, bool down, KeyModifiers modifiers)
        {
            Heard.Add((secondary ? "right " : "left ") + (down ? "down" : "up"));
            OnButton?.Invoke();
        }

        public void Lost()
        {
            Heard.Add("lost");
            OnLost?.Invoke();
        }
    }

    private sealed class Rig
    {
        internal readonly Cursor Cursor = new();
        internal readonly Window Window = new();
        internal readonly Target Target = new();
        internal readonly P Pointer;

        internal Rig(bool locked = true)
        {
            Pointer = new P(Cursor);
            _ = Send(P.LeftDown);
            _ = Send(P.LeftUp);
            if (!locked) return;
            Assert.True(Pointer.TryLock(Window, Target));
            Assert.Equal(["disconnect", "hide"], Cursor.Calls);
        }

        internal bool Send(ulong type, float dx = 0, float dy = 0, KeyModifiers modifiers = KeyModifiers.None, Window? window = null) =>
            Pointer.Filter(window ?? Window, type, dx, dy, modifiers, 0, false);

        internal bool Key(ushort key, bool down = true, bool repeat = false) =>
            Pointer.Filter(Window, down ? P.KeyDown : P.KeyUp, 0, 0, KeyModifiers.None, key, repeat);

        internal void AssertGivenBackOnce()
        {
            Assert.False(Pointer.IsLocked);
            Assert.Equal(["disconnect", "hide", "connect", "show"], Cursor.Calls);
        }
    }

    [Theory]
    [InlineData("window not in use")]
    [InlineData("no input")]
    [InlineData("old input")]
    [InlineData("input in another window")]
    [InlineData("input before the window was left")]
    [InlineData("escape only")]
    public void RefusesWithoutTouchingTheCursor(string why)
    {
        var rig = new Rig(locked: false);
        switch (why)
        {
            case "window not in use": rig.Window.CanLock = false; break;
            case "old input": rig.Cursor.Now += P.InputWindowMs + 1; break;
            case "input in another window": _ = rig.Send(P.RightDown, window: new Window()); break;
            case "input before the window was left": rig.Pointer.End(rig.Window); break;
            default:
                rig.Cursor.Now += P.InputWindowMs + 1;
                if (why == "no input") _ = rig.Send(P.Moved);
                else _ = rig.Key(P.EscapeKey);
                break;
        }

        Assert.False(rig.Pointer.TryLock(rig.Window, rig.Target));
        Assert.Empty(rig.Cursor.Calls);
        Assert.Empty(rig.Target.Heard);
    }

    [Fact]
    public void AnyPressReleaseOrKeyAllowsIt()
    {
        foreach (ulong type in new[] { P.LeftDown, P.LeftUp, P.RightDown, P.RightUp, P.OtherDown, P.OtherUp, P.KeyDown })
        {
            var rig = new Rig(locked: false);
            rig.Cursor.Now += 2 * P.InputWindowMs;
            Assert.False(rig.Send(type));
            rig.Cursor.Now += P.InputWindowMs;
            Assert.True(rig.Pointer.TryLock(rig.Window, rig.Target));
        }
    }

    [Fact]
    public void OnlyOneOwner()
    {
        var rig = new Rig();
        Assert.False(rig.Pointer.TryLock(rig.Window, new Target()));
        rig.Pointer.Release(new Target());
        rig.Pointer.End(new Window());
        Assert.True(rig.Pointer.IsLocked);
        Assert.Equal(2, rig.Cursor.Calls.Count);
    }

    [Theory]
    [InlineData(false, "disconnect")]
    [InlineData(true, "disconnect,hide,connect")]
    public void AFailedStepIsUndone(bool connects, string calls)
    {
        var rig = new Rig(locked: false);
        rig.Cursor.ConnectWorks = connects;
        rig.Cursor.HideWorks = false;
        Assert.False(rig.Pointer.TryLock(rig.Window, rig.Target));
        Assert.Equal(calls, string.Join(',', rig.Cursor.Calls));
        Assert.False(rig.Send(P.Moved, 1, 1));
        Assert.Equal(0, rig.Window.Leaves);
    }

    [Theory]
    [InlineData("release", false)]
    [InlineData("window", true)]
    [InlineData("escape", true)]
    [InlineData("broken cursor", true)]
    public void EveryWayOutGivesTheCursorBackOnce(string how, bool lost)
    {
        var rig = new Rig();
        void Leave()
        {
            if (how == "release") rig.Pointer.Release(rig.Target);
            else if (how == "escape") Assert.True(rig.Key(P.EscapeKey, repeat: !rig.Pointer.IsLocked));
            else rig.Pointer.End(rig.Window);
        }

        // Whoever hears of it finds the cursor back already, and may try to let go again.
        rig.Target.OnLost = () =>
        {
            rig.AssertGivenBackOnce();
            rig.Pointer.Release(rig.Target);
        };
        rig.Cursor.ConnectWorks = how != "broken cursor";
        Leave();
        Leave();
        rig.AssertGivenBackOnce();
        Assert.Equal(lost ? ["lost"] : [], rig.Target.Heard);
        Assert.False(rig.Send(P.Moved, 3, 4));
        Assert.Equal(0, rig.Window.Leaves);
    }

    [Fact]
    public void AListenerThatThrowsLeavesTheCursorBack()
    {
        var rig = new Rig();
        rig.Target.OnLost = static () => throw new InvalidOperationException("listener");
        Assert.Throws<InvalidOperationException>(() => rig.Pointer.End(rig.Window));
        rig.AssertGivenBackOnce();
        rig.Pointer.End(rig.Window);
        rig.AssertGivenBackOnce();
    }

    [Fact]
    public void MovementAndButtonsGoToTheOwnerOnly()
    {
        var rig = new Rig();
        foreach (ulong type in new[] { P.Moved, P.LeftDragged, P.RightDragged, P.OtherDragged }) Assert.True(rig.Send(type, type, -1));
        Assert.True(rig.Send(P.LeftDown));
        Assert.True(rig.Send(P.LeftUp));
        Assert.True(rig.Send(P.RightDown));
        Assert.True(rig.Send(P.RightUp));

        // Ctrl+click is a right click, also when Ctrl goes up first; with Command it is not.
        Assert.True(rig.Send(P.LeftDown, modifiers: KeyModifiers.Control));
        Assert.True(rig.Send(P.LeftUp));
        Assert.True(rig.Send(P.LeftDown, modifiers: KeyModifiers.Control | KeyModifiers.Meta));

        // Another window of the program may lie over the frozen cursor.
        Assert.True(rig.Send(P.LeftUp, window: new Window()));
        foreach (ulong type in new[] { P.OtherDown, P.OtherUp, P.Scroll, P.Magnify, P.Rotate }) Assert.True(rig.Send(type));
        Assert.Equal(
            ["move 5 -1", "move 6 -1", "move 7 -1", "move 27 -1", "left down", "left up", "right down", "right up", "right down", "right up", "left down", "left up"],
            rig.Target.Heard);
        Assert.False(rig.Key(12));
        Assert.False(rig.Key(12, down: false));
        Assert.Equal(1, rig.Window.Leaves);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AButtonHeldBeforeFinishesWhereItBegan(bool left)
    {
        var rig = new Rig(locked: false);
        ulong down = left ? P.LeftDown : P.RightDown, up = left ? P.LeftUp : P.RightUp;
        Assert.False(rig.Send(down));
        rig.Window.LeftHeld = left;
        rig.Window.RightHeld = !left;
        Assert.True(rig.Pointer.TryLock(rig.Window, rig.Target));
        Assert.True(rig.Send(P.Moved, 1, 2));
        Assert.Equal(0, rig.Window.Leaves);
        Assert.False(rig.Send(up));
        Assert.Equal(0, rig.Window.Leaves);
        Assert.True(rig.Send(down));
        Assert.Equal(1, rig.Window.Leaves);
        Assert.True(rig.Send(up));
        Assert.Equal(1, rig.Window.Leaves);
        Assert.Equal(["move 1 2", left ? "left down" : "right down", left ? "left up" : "right up"], rig.Target.Heard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AButtonPressedDuringTheCaptureNeverReachesTheScene(bool left)
    {
        ulong down = left ? P.LeftDown : P.RightDown, up = left ? P.LeftUp : P.RightUp, drag = left ? P.LeftDragged : P.RightDragged;
        var rig = new Rig();
        rig.Target.OnButton = () => rig.Pointer.Release(rig.Target);
        Assert.True(rig.Send(down));
        Assert.False(rig.Pointer.IsLocked);
        Assert.True(rig.Send(drag, 1, 1));
        Assert.True(rig.Send(up));
        Assert.Single(rig.Target.Heard);
        Assert.False(rig.Send(down));
        Assert.False(rig.Send(drag));
        Assert.False(rig.Send(up));

        // Its release got lost in another program: the next press is an ordinary one.
        Assert.True(rig.Pointer.TryLock(rig.Window, rig.Target));
        rig.Target.OnButton = null;
        Assert.True(rig.Send(down));
        rig.Pointer.End(rig.Window);
        Assert.False(rig.Send(down));
        Assert.False(rig.Send(up));
    }

    /// <summary>The press that made a page let go and capture again is still the capture's, and so is its release.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CapturingAgainInsideAPressDoesNotLeakIt(bool left)
    {
        ulong down = left ? P.LeftDown : P.RightDown, up = left ? P.LeftUp : P.RightUp;
        var rig = new Rig();
        rig.Target.OnButton = () =>
        {
            rig.Target.OnButton = null;
            rig.Pointer.Release(rig.Target);
            Assert.True(rig.Pointer.TryLock(rig.Window, rig.Target));
        };
        Assert.True(rig.Send(down));
        Assert.True(rig.Pointer.IsLocked);
        rig.Pointer.Release(rig.Target);
        Assert.True(rig.Send(up));
        Assert.False(rig.Send(down));
        Assert.False(rig.Send(up));
    }

    [Fact]
    public void CapturingAgainKeepsTheOtherHeldButton()
    {
        var rig = new Rig();
        Assert.True(rig.Send(P.LeftDown));
        rig.Pointer.Release(rig.Target);
        Assert.True(rig.Pointer.TryLock(rig.Window, rig.Target));
        rig.Pointer.Release(rig.Target);
        Assert.True(rig.Send(P.LeftUp));
        Assert.False(rig.Send(P.LeftDown));
        Assert.False(rig.Send(P.LeftUp));
    }

    [Fact]
    public void EscapeDoesNothingElseHoweverLongItIsHeld()
    {
        var rig = new Rig();
        Assert.True(rig.Key(P.EscapeKey));
        Assert.True(rig.Key(P.EscapeKey, repeat: true));
        Assert.True(rig.Key(P.EscapeKey, repeat: true));
        Assert.True(rig.Key(P.EscapeKey, down: false));
        Assert.Equal(["lost"], rig.Target.Heard);

        // The next Escape is the page's, and a new capture needs new input.
        Assert.False(rig.Key(P.EscapeKey));
        Assert.False(rig.Key(P.EscapeKey, repeat: true));
        Assert.False(rig.Key(P.EscapeKey, down: false));
        Assert.False(rig.Pointer.TryLock(rig.Window, rig.Target));
        Assert.False(rig.Send(P.LeftDown));
        Assert.True(rig.Pointer.TryLock(rig.Window, rig.Target));
    }

    /// <summary>The window's own exits, on a window object without its AppKit half: the cursor is back before anyone is told.</summary>
    [Theory]
    [InlineData("resign key", false)]
    [InlineData("resign key", true)]
    [InlineData("closing", false)]
    [InlineData("closing", true)]
    [InlineData("reset buttons", false)]
    public void EveryExitOfTheWindowGivesTheCursorBackFirst(string how, bool listenerThrows)
    {
        if (!OperatingSystem.IsMacOS()) return;
        P real = P.Shared;
        var rig = new Rig();
        try
        {
            P.Shared = rig.Pointer;
            var backend = (MacOsWindowBackend)RuntimeHelpers.GetUninitializedObject(typeof(MacOsWindowBackend));
            GC.SuppressFinalize(backend);
            var lifecycle = new HostWindowLifecycleCoordinator(1);
            _ = lifecycle.Publish(HostWindowLifecycleEvent.Created);
            _ = lifecycle.Publish(HostWindowLifecycleEvent.Activated);
            int told = 0;
            using IDisposable subscription = lifecycle.Subscribe(_ =>
            {
                rig.AssertGivenBackOnce();
                told++;
                if (listenerThrows) throw new InvalidOperationException("listener");
            });
            LifecycleOf(backend) = lifecycle;
            QueueLockOf(backend) = new Lock();
            ShutdownOf(backend) = new CancellationTokenSource();
            WindowOf(rig.Pointer) = backend;
            Action leave = how switch
            {
                "resign key" => () => ResignKey(backend),
                "closing" => backend.BeginClosing,
                _ => backend.ResetPointerButtons
            };
            Exception? error = Record.Exception(leave);
            Assert.True(error is null || listenerThrows, error?.ToString());
            Assert.Equal(how == "reset buttons" ? 0 : 1, told);
            _ = Record.Exception(leave);
            rig.AssertGivenBackOnce();
            Assert.Equal(["lost"], rig.Target.Heard);
        }
        finally
        {
            P.Shared = real;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lifecycle")]
    private static extern ref HostWindowLifecycleCoordinator LifecycleOf(MacOsWindowBackend backend);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_mainThreadQueueLock")]
    private static extern ref Lock QueueLockOf(MacOsWindowBackend backend);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_shutdownCts")]
    private static extern ref CancellationTokenSource ShutdownOf(MacOsWindowBackend backend);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "NotifyWindowResignKeyFromAppKit")]
    private static extern void ResignKey(MacOsWindowBackend backend);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_window")]
    private static extern ref IMacOsLockWindow? WindowOf(P pointer);

    [Fact]
    public void WarmMovesAllocateNothing()
    {
        var pointer = new P(new Cursor());
        var window = new Window();
        var target = new Silent();
        _ = pointer.Filter(window, P.LeftDown, 0, 0, KeyModifiers.None, 0, false);
        Assert.True(pointer.TryLock(window, target));
        for (int i = 0; i < 1024; i++) _ = pointer.Filter(window, P.Moved, 1, 1, KeyModifiers.None, 0, false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) _ = pointer.Filter(window, P.Moved, 1, 1, KeyModifiers.None, 0, false);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(11_024, target.Moves);
    }

    private sealed class Silent : IRelativePointerTarget
    {
        internal int Moves;

        public void Move(float dx, float dy) => Moves++;

        public void Button(bool secondary, bool down, KeyModifiers modifiers) { }

        public void Lost() { }
    }

    [Fact]
    public void TheWindowSessionHandsItsCaptureToTheScene()
    {
        foreach (bool capable in new[] { true, false })
        {
            var options = new WindowOptions("Capture", 320, 200);
            var scene = new ComponentScene<Empty>(new Empty());
            INativeWindowBackend backend = capable ? new CapturingBackend() : new PlainBackend();
            var hooks = new DesktopCoordinatorHostHooks
            {
                EventPump = new Pump(),
                CreateBackend = static (_, _, _) => new PlainBackend(),
                CreateStartupProbe = static (_, _, _) => throw new NotSupportedException(),
                GetDefaultFailureReporter = static _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false
            };
            using var coordinator = new DesktopWindowCoordinator(options, appConfig: null, hooks);
            using var textures = new ExternalTextureHost(tryPostToUiThread: null, ExternalTextureHost.DefaultDesktopStagingBytes);
            var session = new DesktopWindowSession(coordinator, new WindowId(1), isMainWindow: true, options, scene, new InMemoryRaviaBridge(),
                null, null, null, textures, backend, gpuContext: null, new RendererSession());
            ComponentHost host = scene.Host;
            Assert.Same(backend as IRelativePointer, host.RelativePointer);
            if (backend is CapturingBackend capturing) capturing.Disposing = () => Assert.Null(host.RelativePointer);
            session.Dispose();
            Assert.Null(host.RelativePointer);
        }
    }

    private sealed class Empty : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b) { }
    }

    private sealed class CapturingBackend : PlainBackend, IRelativePointer
    {
        public bool IsSupported => true;

        public bool TryLock(IRelativePointerTarget target) => false;

        public void Release(IRelativePointerTarget target) { }
    }

    private class PlainBackend : INativeWindowBackend
    {
        internal Action? Disposing;

        public nint NativeSurfaceHandle => 0;

        public RaviaSurfaceKind SurfaceKind => default;

        public ViewportMetrics CurrentMetrics => ViewportMetrics.FromLogical(320, 200, 1);

        public bool ShouldClose => false;

        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }

        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }

        public void PostWakeup() { }

        public void WaitAndPumpEvents(double? timeoutSeconds) { }

        public void RequestClose() { }

        public AutoreleasePoolScope EnterAutoreleasePool() => new(0);

        public void Dispose() => Disposing?.Invoke();
    }

    private sealed class Pump : IDesktopEventPump
    {
        public bool IsMainThread => true;

        public void Wake() { }

        public void ClearWakeupLatch() { }

        public void WaitAndPumpEvents(double? timeoutSeconds) { }
    }

    private sealed class RendererSession : IDesktopWindowRendererSession
    {
        public bool IsBuiltInCpu => false;

        public IFrameRenderer FrameRenderer { get; } = new NullRenderer();

        public RaviaGpuSurface? GpuSurface => null;

        public CpuFrameRenderer? CpuRenderer => null;

        public RaviaRendererInfo RendererInfo => FrameRenderer.RendererInfo;

        public void Dispose() { }
    }

    private sealed class NullRenderer : IFrameRenderer
    {
        public RaviaRendererInfo RendererInfo => default;

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) { }

        public RaviaRenderStats RenderFrame(FrameArena arena) => default;

        public RaviaRenderStats RedrawCached() => default;

        public void Dispose() { }
    }
}
