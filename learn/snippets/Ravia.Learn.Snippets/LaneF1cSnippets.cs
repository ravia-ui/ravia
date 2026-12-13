using Ravia.Three.Components;
using THREE = global::Ravia.Three;

namespace Ravia.Learn.Snippets;

public static class LaneF1cSnippets
{
    public static void Conversions()
    {
        #region Conversions
        THREE.Vector3? position = (1, 2, 3);                          // Position="@((1, 2, 3))"
        THREE.BoxGeometryParameters? box = (1, 1, 1);                 // Args="@(1, 1, 1)"
        THREE.SphereGeometryParameters? sphere = (0.5f, 32, 16);      // Args="@(0.5f, 32, 16)"
        THREE.Color? color = "orange";                                // Color="orange"
        CanvasCamera camera = new() { Position = (0, 0, 5), Fov = 75 }; // Camera="@(new() { … })"
        #endregion
        _ = (position, box, sphere, color, camera);
    }

    public static void Advance(ThreeState state)
    {
        #region Advance
        // FrameLoop.Never: you decide when frames happen (R3F advance).
        state.Advance(timestampMs: 16.7);
        #endregion
    }
}
