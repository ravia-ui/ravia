using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>M10d F3b-3 matrix 6: the macOS mouse capture over a fake cursor. The real one is checked by hand.</summary>
public sealed class MacRelativePointerTests
{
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
