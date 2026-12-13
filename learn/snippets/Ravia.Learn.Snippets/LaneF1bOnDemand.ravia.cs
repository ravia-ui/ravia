using THREE = global::Ravia.Three;

namespace Ravia.Learn.Snippets;

#region OnDemand
public partial class LaneF1bOnDemand
{
    private readonly THREE.Scene _scene = new();
    private readonly THREE.PerspectiveCamera _camera = new(75, 1, 0.1f, 1000);
    private readonly THREE.WebGPURenderer _renderer = new();
    private readonly THREE.Mesh _cube = new(new THREE.BoxGeometry(1, 1, 1), new THREE.MeshNormalMaterial());

    public LaneF1bOnDemand()
    {
        _scene.Add(_cube);
        _camera.Position.Z = 3;

        // No animation loop: render once. The view shows this frame when it mounts and draws the
        // same (scene, camera) again after a resize or a GPU device change. Idle CPU stays at 0 %.
        _renderer.Render(_scene, _camera);
    }

    private void Turn()
    {
        _cube.Rotation.Y += 0.3f;

        // A Render call outside the loop asks the view for exactly one more frame.
        _renderer.Render(_scene, _camera);
    }

    public void Dispose()
    {
        _cube.Geometry.Dispose();
        _cube.Material.Dispose();
        _renderer.Dispose();
    }
}
#endregion
