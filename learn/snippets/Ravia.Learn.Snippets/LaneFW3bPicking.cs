using Ravia.Three;

namespace Ravia.Learn.Snippets;

public static class LaneFW3bPicking
{
    #region CenterRay
    public static float PickCenter()
    {
        var camera = new PerspectiveCamera { Position = (0, 0, 5) };
        var cube = new Mesh(new BoxGeometry());
        camera.UpdateMatrixWorld();
        cube.UpdateMatrixWorld();

        using var picker = new Raycaster();
        var hits = new List<Intersection>(16);
        picker.SetFromCamera(new Vector2(0, 0), camera);
        picker.IntersectObject(cube, true, hits);
        return hits[0].Distance; // 4.5 world units
    }
    #endregion

    #region Reuse
    public static Intersection? Pick(Raycaster picker, Ravia.Three.Camera camera, Object3D root,
        List<Intersection> hits, float x, float y, float width, float height)
    {
        if (width <= 0 || height <= 0) return null;
        var ndc = new Vector2((2 * x / width) - 1, 1 - (2 * y / height));
        picker.SetFromCamera(ndc, camera);
        hits.Clear();
        picker.IntersectObject(root, true, hits);
        return hits.Count == 0 ? null : hits[0];
    }
    #endregion
}
