using Ravia.Three.Components;

namespace Ravia.Three.Tests.Animation;

/// <summary>A canvas on demand with a clock of its own. It draws exactly when a real one would.</summary>
internal sealed class CanvasClock : IDisposable
{
    internal const double Step = 1000 / 60d;

    internal ThreeState State { get; } = new(new WebGPURenderer(), new Scene(), new PerspectiveCamera(), defaultManual: true, FrameLoop.Demand);

    internal double Now { get; set; } = 1000;

    internal bool WantsFrame => State.Renderer.HasAnimationLoop;

    /// <summary>One display tick: a frame if the canvas asked for one.</summary>
    internal bool Tick()
    {
        Now += Step;
        if (!WantsFrame) return false;
        State.RunFrame(Now);
        return true;
    }

    /// <summary>Ticks until the canvas rests and returns the number of frames.</summary>
    internal int Settle(int limit = 1000)
    {
        int frames = 0;
        while (Tick())
            if (++frames == limit) throw new InvalidOperationException("The canvas does not rest.");
        return frames;
    }

    public void Dispose()
    {
        State.MarkDisposed();
        State.Renderer.Dispose();
    }
}
