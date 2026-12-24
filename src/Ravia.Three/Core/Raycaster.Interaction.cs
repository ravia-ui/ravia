namespace Ravia.Three;

public sealed partial class Raycaster
{
    private Intersection _closest;
    private void Consider(in Intersection hit)
    {
        if (_closest.Object != null && hit.Distance >= _closest.Distance) return;
        var c = Camera!;
        var p = new Vector4(hit.Point.X, hit.Point.Y, hit.Point.Z, 1);
        p.ApplyMatrix4(c.MatrixWorldInverse).ApplyMatrix4(c.ProjectionMatrix);
        if (IsInDepthRange(c, p)) _closest = hit;
    }

    /// <summary>Whether a clip-space point lies in front of the camera and between its near and far planes.</summary>
    internal static bool IsInDepthRange(Camera camera, in Vector4 clip)
    {
        float min = camera.CoordinateSystem == CoordinateSystem.WebGL && !camera.ReversedDepth ? -clip.W : 0;
        return float.IsFinite(clip.W) && clip.W > 0 && clip.Z >= min && clip.Z <= clip.W;
    }

    internal void CollectUi(Scene scene, Camera camera, Vector2 ndc, InteractionRegistry registry)
    {
        var old = (Ray, Camera, Near, Far);
        try
        {
            Near = 0;
            Far = float.PositiveInfinity;
            SetFromCamera(ndc, camera);
            VisitUi(scene, registry);
        }
        finally
        {
            _closest = default;
            (Ray, Camera, Near, Far) = old;
        }
    }

    private void VisitUi(Object3D node, InteractionRegistry registry)
    {
        if (!node.Visible || registry.Overflow) return;
        if (node is Mesh mesh && mesh.Material.Visible && _layers.Test(mesh.Layers) && Camera!.Layers.Test(mesh.Layers))
        {
            _closest = default;
            Pick(mesh, null);
            if (_closest.Object != null) registry.Offer(_closest);
        }
        foreach (var child in node.Children.Items) VisitUi(child, registry);
    }
}
