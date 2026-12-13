// Ported from the three.js r186 manual page "Creating a scene" (manual/en/creating-a-scene.html), MIT License,
// Copyright © 2010-2026 three.js authors.
using THREE = global::Ravia.Three;

namespace Ravia.Learn.Snippets;

#region FirstScene
public partial class LaneF1bFirstScene
{
    private readonly THREE.Scene _scene = new();
    private readonly THREE.PerspectiveCamera _camera = new(75, 1, 0.1f, 1000);
    private readonly THREE.WebGPURenderer _renderer = new(new THREE.WebGPURendererParameters { Antialias = true });
    private readonly THREE.Mesh _cube = new(
        new THREE.BoxGeometry(1, 1, 1),
        new THREE.MeshBasicMaterial { Color = new THREE.Color(0x00ff00) });

    public LaneF1bFirstScene()
    {
        _scene.Add(_cube);
        _camera.Position.Z = 5;

        // A static lambda over the page: 0 B per frame. <ThreeView> runs it only while it is mounted.
        _renderer.SetAnimationLoop(this, static (self, _) =>
        {
            self._cube.Rotation.X += 0.01f;
            self._cube.Rotation.Y += 0.01f;
            self._renderer.Render(self._scene, self._camera);
        });
    }

    public void Dispose()
    {
        _renderer.SetAnimationLoop(null);
        _cube.Geometry.Dispose();
        _cube.Material.Dispose();
        _renderer.Dispose();
    }
}
#endregion
