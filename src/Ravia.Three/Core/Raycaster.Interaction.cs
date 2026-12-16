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
        float min = c.CoordinateSystem == CoordinateSystem.WebGL && !c.ReversedDepth ? -p.W : 0;
        if (float.IsFinite(p.W) && p.W > 0 && p.Z >= min && p.Z <= p.W) _closest = hit;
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
