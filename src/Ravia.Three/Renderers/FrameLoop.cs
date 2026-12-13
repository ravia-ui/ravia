namespace Ravia.Three;

/// <summary>
/// When a <see cref="ThreeView"/> renders (plan F1b B10). Ravia's frame loop is demand-driven (0 % idle CPU), unlike
/// three.js's <c>requestAnimationFrame</c> loop that runs forever once started.
/// </summary>
public enum FrameLoop
{
    /// <summary>
    /// Renders when the animation loop is set (every vsync while it is), when <see cref="WebGPURenderer.Render"/> is
    /// called from outside the loop, or when <see cref="ThreeView.Invalidate"/> is called (the default).
    /// </summary>
    Demand = 0,

    /// <summary>Ticks every vsync while the view is mounted, running the animation loop if one is set.</summary>
    Always = 1,

    /// <summary>Never ticks and never runs the animation loop; only explicit renders reach the view.</summary>
    Never = 2,
}
