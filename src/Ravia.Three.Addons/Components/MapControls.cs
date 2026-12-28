namespace Ravia.Three.Addons.Components;

/// <summary>Registers ground-plane navigation with the enclosing canvas.</summary>
public sealed class MapControls : OrbitControls
{
    internal override Controls.OrbitControls Create(Camera camera) => new Controls.MapControls(camera, aim: false);
}
