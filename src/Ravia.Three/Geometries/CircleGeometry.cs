// Ported from three.js r186 (src/geometries/CircleGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js and stored as
// float32 (uvs use the double vertex values three.js reads back from its plain array). Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="CircleGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the circle.</param>
/// <param name="Segments">The number of segments (triangles).</param>
/// <param name="ThetaStart">The start angle for the first segment.</param>
/// <param name="ThetaLength">The central angle of the circular sector.</param>
public readonly partial record struct CircleGeometryParameters(float Radius, int Segments, float ThetaStart, float ThetaLength);

/// <summary>A simple circle (or circular sector) geometry in the XY plane (three.js <c>CircleGeometry</c>).</summary>
public class CircleGeometry : BufferGeometry
{
    /// <summary>Constructs a new circle geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the circle.</param>
    /// <param name="segments">The number of segments (triangles, minimum 3).</param>
    /// <param name="thetaStart">The start angle for the first segment.</param>
    /// <param name="thetaLength">The central angle of the circular sector.</param>
    public CircleGeometry(float radius = 1, int segments = 32, float thetaStart = 0, float thetaLength = MathF.PI * 2)
    {
        Parameters = new CircleGeometryParameters(radius, segments, thetaStart, thetaLength);

        segments = System.Math.Max(3, segments);

        var indices = new List<int>();
        var vertices = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();

        // center point
        vertices.Add(0);
        vertices.Add(0);
        vertices.Add(0);
        normals.Add(0);
        normals.Add(0);
        normals.Add(1);
        uvs.Add(0.5f);
        uvs.Add(0.5f);

        double r = radius;
        for (int s = 0; s <= segments; s++)
        {
            double segment = thetaStart + ((double)s / segments * thetaLength);

            // vertex
            double x = r * System.Math.Cos(segment);
            double y = r * System.Math.Sin(segment);

            vertices.Add((float)x);
            vertices.Add((float)y);
            vertices.Add(0);

            // normal
            normals.Add(0);
            normals.Add(0);
            normals.Add(1);

            // uvs
            uvs.Add((float)(((x / r) + 1) / 2));
            uvs.Add((float)(((y / r) + 1) / 2));
        }

        // indices
        for (int i = 1; i <= segments; i++)
        {
            indices.Add(i);
            indices.Add(i + 1);
            indices.Add(0);
        }

        // build geometry
        SetIndex(indices.ToArray());
        SetAttribute("position", new Float32BufferAttribute(vertices.ToArray(), 3));
        SetAttribute("normal", new Float32BufferAttribute(normals.ToArray(), 3));
        SetAttribute("uv", new Float32BufferAttribute(uvs.ToArray(), 2));
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public CircleGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "CircleGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a circle.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is CircleGeometry circle)
        {
            Parameters = circle.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override CircleGeometry Clone() => (CircleGeometry)new CircleGeometry().Copy(this);
}
