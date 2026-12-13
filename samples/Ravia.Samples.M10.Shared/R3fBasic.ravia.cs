// Ported from the React Three Fiber "basic" example (MIT License, Copyright (c) Poimandres). Lights and
// meshStandardMaterial arrive in M10b and pointer events in M10d, so the boxes use meshBasicMaterial and buttons stand
// in for click/hover. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
using Ravia.Three.Components;
using THREE = Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// The R3F "basic" example written declaratively: a <see cref="ThreeCanvas"/> with two <see cref="SpinningBox"/>
/// components. It animates every frame (R3F's default <c>frameloop="always"</c>); <em>Pause</em> switches to
/// <see cref="THREE.FrameLoop.Demand"/>, where the canvas idles at 0 % CPU and renders once per change.
/// </summary>
public partial class R3fBasic
{
    private bool _leftActive;
    private bool _leftHovered;
    private bool _rightActive;
    private bool _rightHovered;
    private bool _paused;

    /// <summary>The canvas (tests).</summary>
    public ThreeCanvas? Canvas;

    /// <summary>The left box (tests).</summary>
    public SpinningBox? Left;

    /// <summary>The right box (tests).</summary>
    public SpinningBox? Right;

    /// <summary>The canvas frame loop: Always, or Demand while paused.</summary>
    public THREE.FrameLoop Loop => _paused ? THREE.FrameLoop.Demand : THREE.FrameLoop.Always;

    /// <summary>True while paused (Demand).</summary>
    public bool Paused => _paused;

    private string Status => Canvas?.State?.Renderer.IsAvailable == false
        ? "Ravia.Three renderer unavailable (default engine): the scene updates but nothing is drawn."
        : _paused
            ? "Paused: FrameLoop.Demand, 0 % CPU; each button press renders one frame."
            : "FrameLoop.Always: OnFrame spins both boxes every frame.";

    /// <summary>Toggles the left box's active (scaled) state.</summary>
    public void ToggleLeftActive() => Toggle(ref _leftActive);

    /// <summary>Toggles the left box's hovered (pink) state.</summary>
    public void ToggleLeftHovered() => Toggle(ref _leftHovered);

    /// <summary>Toggles the right box's active (scaled) state.</summary>
    public void ToggleRightActive() => Toggle(ref _rightActive);

    /// <summary>Toggles the right box's hovered (pink) state.</summary>
    public void ToggleRightHovered() => Toggle(ref _rightHovered);

    /// <summary>Switches between Always and Demand.</summary>
    public void TogglePaused() => Toggle(ref _paused);

    // The status line reads the canvas state, which exists only after the first render.
    private void Created(ThreeState state) => StateHasChanged();

    private void Toggle(ref bool flag)
    {
        flag = !flag;
        StateHasChanged();
    }
}

/// <summary>Compile-time <c>[RaviaPreview]</c> factory for the R3F basic route.</summary>
public static class M10R3fBasicPreviews
{
    /// <summary>Builds the R3F basic page (declarative <see cref="ThreeCanvas"/>).</summary>
    [RaviaPreview(Name = "M10R3fBasic", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateR3fBasic() => new R3fBasic();
}
