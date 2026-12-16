using Ravia.Three;
using Ravia.Three.Addons.Controls;

namespace Ravia.Learn.Snippets;

public sealed class LaneFW3bControls
{
    #region Select
    public Object3D? Selected { get; private set; }

    public void Select(ThreePointerEvent e)
    {
        e.StopPropagation();
        Selected = e.Object;
    }
    #endregion

    #region Damping
    public static bool Advance(OrbitControls controls, double elapsedSeconds)
    {
        controls.EnableDamping = true;
        controls.DampingFactor = .05f;
        return controls.Update(elapsedSeconds);
    }
    #endregion
}
