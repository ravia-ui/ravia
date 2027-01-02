// Ported from the three.js r186 manual page "Creating a scene" (manual/en/creating-a-scene.html), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia form: <ThreeView Renderer="@_renderer"> replaces document.body.appendChild(renderer.domElement); the view
// sizes the renderer and keeps the camera aspect in sync, and runs the animation loop only while it is mounted.
using Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// The three.js manual's first scene: a rotating green cube drawn by <see cref="WebGPURenderer"/> through
/// <see cref="ThreeView"/>. The animation loop is a static lambda over this page (0 B per frame).
/// </summary>
public partial class CreatingAScene
{
    private readonly Scene _scene = new();
    private readonly PerspectiveCamera _camera = new(75, 1, 0.1f, 1000);
    private readonly WebGPURenderer _renderer = new(new WebGPURendererParameters { Antialias = true });
    private readonly Mesh _cube = new(new BoxGeometry(1, 1, 1), new MeshBasicMaterial { Color = new Color(0x00ff00) });

    /// <summary>Builds the scene and starts the animation loop.</summary>
    public CreatingAScene()
    {
        _scene.Add(_cube);
        _camera.Position.Z = 5;
        _renderer.SetAnimationLoop(this, static (self, _) =>
        {
            self._cube.Rotation.X += 0.01f;
            self._cube.Rotation.Y += 0.01f;
            self._renderer.Render(self._scene, self._camera);
        });
    }

    /// <summary>The rotating cube.</summary>
    public Mesh Cube => _cube;

    /// <summary>The renderer shown by the page's <see cref="ThreeView"/>.</summary>
    public WebGPURenderer Renderer => _renderer;

    private string Status => _renderer.IsAvailable
        ? "WebGPURenderer → native wgpu, 4× MSAA, demand-driven loop (ticks only while this page is shown)."
        : "Ravia.Three renderer unavailable (native engine missing): the scene updates but nothing is drawn.";

    /// <summary>Stops the loop and releases the renderer and the cube's GPU resources.</summary>
    public void Dispose()
    {
        _renderer.SetAnimationLoop(null);
        _cube.Geometry.Dispose();
        _cube.Material.Dispose();
        _renderer.Dispose();
    }
}

/// <summary>Compile-time <c>[RaviaPreview]</c> factory for the "Creating a scene" route.</summary>
public static class M10CreatingAScenePreviews
{
    /// <summary>Builds the "Creating a scene" page (three.js manual port through <see cref="ThreeView"/>).</summary>
    [RaviaPreview(Name = "M10CreatingAScene", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateCreatingAScene() => new CreatingAScene();
}
