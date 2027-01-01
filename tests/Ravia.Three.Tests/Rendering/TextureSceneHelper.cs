namespace Ravia.Three.Tests.Rendering;

internal static class TextureSceneHelper
{
    internal static (Scene Scene, Camera Camera, PlaneGeometry Geometry) Plane(Material material)
    {
        var scene = new Scene();
        var geometry = new PlaneGeometry(2, 2);
        scene.Add(new Mesh(geometry, material));
        var camera = new OrthographicCamera(-1, 1, 1, -1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        camera.UpdateProjectionMatrix();
        return (scene, camera, geometry);
    }
}
