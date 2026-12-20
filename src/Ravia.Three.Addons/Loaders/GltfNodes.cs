namespace Ravia.Three.Addons.Loaders;

internal static class GltfNodes
{
    internal static Camera Camera(GltfMetadata item)
    {
        var p = item["perspective"];
        var o = item["orthographic"];
        Camera camera = item["type"].Text() == "perspective"
            ? new PerspectiveCamera(p["yfov"].Float() * 180 / MathF.PI, p["aspectRatio"].Float(1),
                p["znear"].Float(), p["zfar"].Float(float.PositiveInfinity))
            : new OrthographicCamera(-o["xmag"].Float(), o["xmag"].Float(), o["ymag"].Float(),
                -o["ymag"].Float(), o["znear"].Float(), o["zfar"].Float());
        // Finite clipping planes can still overflow or underflow during projection.
        // Matrix4.Invert returns a finite zero matrix for a singular projection.
        float determinant = camera.ProjectionMatrix.Determinant();
        if (determinant == 0 || !float.IsFinite(determinant)) throw GltfMetadata.Invalid();
        for (int i = 0; i < 16; i++)
        {
            if (!float.IsFinite(camera.ProjectionMatrix.Elements[i]) ||
                !float.IsFinite(camera.ProjectionMatrixInverse.Elements[i])) throw GltfMetadata.Invalid();
        }
        camera.Name = item["name"].Text();
        return camera;
    }

    internal static void Transform(Object3D node, GltfMetadata item)
    {
        node.Name = item["name"].Text();
        var matrix = item["matrix"];
        if (matrix.Exists)
        {
            for (int i = 0; i < 16; i++) node.Matrix.Elements[i] = matrix[i].Float();
            node.Matrix.Decompose(ref node.Position, ref node.Quaternion, ref node.Scale);
            node.MatrixAutoUpdate = false;
            node.MatrixWorldNeedsUpdate = true;
            return;
        }

        var t = item["translation"];
        var q = item["rotation"];
        var s = item["scale"];
        if (t.Exists) node.Position.Set(t[0].Float(), t[1].Float(), t[2].Float());
        if (s.Exists) node.Scale.Set(s[0].Float(), s[1].Float(), s[2].Float());
        if (q.Exists) node.Quaternion.Set(q[0].Float(), q[1].Float(), q[2].Float(), q[3].Float());
    }

    internal static Light Light(GltfMetadata item)
    {
        Color color = GltfMaterials.ColorValue(item["color"], new Color(1f, 1f, 1f));
        float intensity = item["intensity"].Float(1);
        float range = item["range"].Float();
        var spot = item["spot"];
        float angle = spot["outerConeAngle"].Float(MathF.PI / 4);
        float inner = spot["innerConeAngle"].Float();
        if (intensity < 0 || range < 0 || angle <= 0 || angle > MathF.PI / 2 || inner < 0 || inner >= angle)
            throw GltfMetadata.Invalid();
        Light light = item["type"].Text() switch
        {
            "point" => new PointLight(color, intensity, range),
            "directional" => new DirectionalLight(color, intensity),
            "spot" => new SpotLight(color, intensity, range, angle, 1 - inner / angle),
            _ => throw GltfMetadata.Invalid()
        };
        light.Position.Set(0, 0, 0);
        light.Name = item["name"].Text();
        Object3D? target = light switch { DirectionalLight d => d.Target, SpotLight s => s.Target, _ => null };
        if (target is not null)
        {
            target.Position.Set(0, 0, -1);
            light.Add(target);
        }

        return light;
    }
}
