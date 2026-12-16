namespace Ravia.Three.Addons.Controls;

/// <summary>Primary ground pan, secondary rotation and pinch navigation.</summary>
public sealed class MapControls(Camera camera) : OrbitControls(camera)
{
    internal override bool Ground => true;
}
