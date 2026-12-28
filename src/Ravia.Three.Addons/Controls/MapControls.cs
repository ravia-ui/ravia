namespace Ravia.Three.Addons.Controls;

/// <summary>Primary ground pan, secondary rotation and pinch navigation.</summary>
public sealed class MapControls : OrbitControls
{
    /// <summary>Captures the initial camera pose for Reset, then turns the camera to the origin, the first target.</summary>
    public MapControls(Camera camera) : base(camera) { }

    internal MapControls(Camera camera, bool aim) : base(camera, aim) { }

    internal override bool Ground => true;
}
