using Ravia.Host;
using Ravia.Three.Tests.Rendering;

namespace Ravia.Three.Tests.Components;

/// <summary>
/// Mounts a declarative page (a <c>.ravia</c> fixture holding a <c>&lt;ThreeCanvas&gt;</c>) on the headless harness and steps
/// the host like a display link: <see cref="Frame"/> ticks the viewports that want a tick, then renders if dirty.
/// </summary>
internal sealed class CanvasTestRig<TPage> : IDisposable
    where TPage : RaviaComponent
{
    private const float Vsync = 1f / 60f;

    public CanvasTestRig(TPage page, int width = 64, int height = 48, bool textService = false)
    {
        Page = page;
        Harness = new HeadlessHarness(page, width, height);
        if (textService)
        {
            Harness.Scene.AttachPlatformServices(Harness.Gpu, clipboard: null);
        }

        _ = Harness.Controller.StepIfDirty();
    }

    public TPage Page { get; }

    public HeadlessHarness Harness { get; }

    public FrameLoopController Controller => Harness.Controller;

    /// <summary>True when the host would sleep: nothing dirty and no viewport asking for ticks (0 % idle CPU).</summary>
    public bool IsIdle => !Controller.IsDirty && !Controller.HasActiveAnimations;

    /// <summary>One display-link step; returns what the host did.</summary>
    public FrameStepKind Frame()
    {
        _ = Controller.TickAnimations(Vsync);
        return Controller.StepIfDirty().Kind;
    }

    /// <summary>Steps until the host is idle (at most <paramref name="max"/> steps); returns the number of non-idle steps.</summary>
    public int RunUntilIdle(int max = 30)
    {
        int steps = 0;
        for (int i = 0; i < max && !IsIdle; i++)
        {
            if (Frame() != FrameStepKind.Idle)
            {
                steps++;
            }
        }

        return steps;
    }

    /// <summary>Unmounts the page first, which returns the canvas's share of the process-wide interaction budget.</summary>
    public bool UnmountOnDispose { get; init; }

    public void Dispose()
    {
        if (UnmountOnDispose)
        {
            Harness.Scene.UnmountScene();
        }

        Harness.Dispose();
    }
}
