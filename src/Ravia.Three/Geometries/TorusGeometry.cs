// Ported from three.js r186 (src/geometries/TorusGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js and stored as
// float32. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="TorusGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the torus, from the center of the torus to the center of the tube.</param>
/// <param name="Tube">The radius of the tube.</param>
/// <param name="RadialSegments">The number of radial segments.</param>
/// <param name="TubularSegments">The number of tubular segments.</param>
/// <param name="Arc">The central angle in radians.</param>
/// <param name="ThetaStart">The start angle of the tube cross-section in radians.</param>
/// <param name="ThetaLength">The angle length of the tube cross-section in radians.</param>
public readonly partial record struct TorusGeometryParameters(float Radius, float Tube, int RadialSegments, int TubularSegments, float Arc, float ThetaStart, float ThetaLength);

/// <summary>A geometry class for representing a torus (three.js <c>TorusGeometry</c>).</summary>
public class TorusGeometry : BufferGeometry
{
    /// <summary>Constructs a new torus geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the torus, from the center of the torus to the center of the tube.</param>
    /// <param name="tube">The radius of the tube.</param>
    /// <param name="radialSegments">The number of radial segments.</param>
    /// <param name="tubularSegments">The number of tubular segments.</param>
    /// <param name="arc">The central angle in radians.</param>
    /// <param name="thetaStart">The start angle of the tube cross-section in radians.</param>
    /// <param name="thetaLength">The angle length of the tube cross-section in radians.</param>
    public TorusGeometry(float radius = 1, float tube = 0.4f, int radialSegments = 12, int tubularSegments = 48, float arc = MathF.PI * 2, float thetaStart = 0, float thetaLength = MathF.PI * 2)
    {
        Parameters = new TorusGeometryParameters(radius, tube, radialSegments, tubularSegments, arc, thetaStart, thetaLength);

        var indices = new List<int>();
        var vertices = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();

        double r = radius;
        double t = tube;

        // generate vertices, normals and uvs
        for (int j = 0; j <= radialSegments; j++)
        {
            double v = thetaStart + ((double)j / radialSegments * thetaLength);

            for (int i = 0; i <= tubularSegments; i++)
            {
                double u = (double)i / tubularSegments * arc;

                // vertex
                double vx = (r + (t * System.Math.Cos(v))) * System.Math.Cos(u);
                double vy = (r + (t * System.Math.Cos(v))) * System.Math.Sin(u);
                double vz = t * System.Math.Sin(v);

                vertices.Add((float)vx);
                vertices.Add((float)vy);
                vertices.Add((float)vz);

                // normal
                double cx = r * System.Math.Cos(u);
                double cy = r * System.Math.Sin(u);
                double nx = vx - cx, ny = vy - cy, nz = vz;
                double length = System.Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
                double inv = 1 / (length == 0 ? 1 : length);

                normals.Add((float)(nx * inv));
                normals.Add((float)(ny * inv));
                normals.Add((float)(nz * inv));

                // uv
                uvs.Add((float)((double)i / tubularSegments));
                uvs.Add((float)((double)j / radialSegments));
            }
        }

        // generate indices
        for (int j = 1; j <= radialSegments; j++)
        {
            for (int i = 1; i <= tubularSegments; i++)
            {
                // indices
                int a = ((tubularSegments + 1) * j) + i - 1;
                int b = ((tubularSegments + 1) * (j - 1)) + i - 1;
                int c = ((tubularSegments + 1) * (j - 1)) + i;
                int d = ((tubularSegments + 1) * j) + i;

                // faces
                indices.Add(a);
                indices.Add(b);
                indices.Add(d);
                indices.Add(b);
                indices.Add(c);
                indices.Add(d);
            }
        }

        // build geometry
        SetIndex(indices.ToArray());
        SetAttribute("position", new Float32BufferAttribute(vertices.ToArray(), 3));
        SetAttribute("normal", new Float32BufferAttribute(normals.ToArray(), 3));
        SetAttribute("uv", new Float32BufferAttribute(uvs.ToArray(), 2));
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public TorusGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "TorusGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a torus.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is TorusGeometry torus)
        {
            Parameters = torus.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override TorusGeometry Clone() => (TorusGeometry)new TorusGeometry().Copy(this);
}
