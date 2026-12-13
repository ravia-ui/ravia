// Ported from three.js r186 (src/geometries/TorusKnotGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js (a private
// double vector replaces the three.js Vector3 temporaries) and stored as float32. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="TorusKnotGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the torus knot.</param>
/// <param name="Tube">The radius of the tube.</param>
/// <param name="TubularSegments">The number of tubular segments.</param>
/// <param name="RadialSegments">The number of radial segments.</param>
/// <param name="P">How many times the geometry winds around its axis of rotational symmetry.</param>
/// <param name="Q">How many times the geometry winds around a circle in the interior of the torus.</param>
public readonly partial record struct TorusKnotGeometryParameters(float Radius, float Tube, int TubularSegments, int RadialSegments, float P, float Q);

/// <summary>Creates a torus knot, the particular shape of which is defined by a pair of coprime integers p and q (three.js <c>TorusKnotGeometry</c>).</summary>
public class TorusKnotGeometry : BufferGeometry
{
    /// <summary>Constructs a new torus knot geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the torus knot.</param>
    /// <param name="tube">The radius of the tube.</param>
    /// <param name="tubularSegments">The number of tubular segments.</param>
    /// <param name="radialSegments">The number of radial segments.</param>
    /// <param name="p">How many times the geometry winds around its axis of rotational symmetry.</param>
    /// <param name="q">How many times the geometry winds around a circle in the interior of the torus.</param>
    public TorusKnotGeometry(float radius = 1, float tube = 0.4f, int tubularSegments = 64, int radialSegments = 8, float p = 2, float q = 3)
    {
        Parameters = new TorusKnotGeometryParameters(radius, tube, tubularSegments, radialSegments, p, q);

        var indices = new List<int>();
        var vertices = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();

        double tubeD = tube;

        // generate vertices, normals and uvs
        for (int i = 0; i <= tubularSegments; ++i)
        {
            // the radian "u" is used to calculate the position on the torus curve of the current tubular segment
            double u = (double)i / tubularSegments * p * System.Math.PI * 2;

            // now we calculate two points. P1 is our current position on the curve, P2 is a little farther ahead.
            // these points are used to create a special "coordinate space", which is necessary to calculate the correct vertex positions
            D3 p1 = CalculatePositionOnCurve(u, p, q, radius);
            D3 p2 = CalculatePositionOnCurve(u + 0.01, p, q, radius);

            // calculate orthonormal basis
            D3 t = p2 - p1;
            D3 n = p2 + p1;
            D3 b = D3.Cross(t, n);
            n = D3.Cross(b, t);

            // normalize B, N. T can be ignored, we don't use it
            b = b.Normalized();
            n = n.Normalized();

            for (int j = 0; j <= radialSegments; ++j)
            {
                // now calculate the vertices. they are nothing more than an extrusion of the torus curve.
                // because we extrude a shape in the xy-plane, there is no need to calculate a z-value.
                double v = (double)j / radialSegments * System.Math.PI * 2;
                double cx = -tubeD * System.Math.Cos(v);
                double cy = tubeD * System.Math.Sin(v);

                // now calculate the final vertex position.
                // first we orient the extrusion with our basis vectors, then we add it to the current position on the curve
                var vertex = new D3(
                    p1.X + ((cx * n.X) + (cy * b.X)),
                    p1.Y + ((cx * n.Y) + (cy * b.Y)),
                    p1.Z + ((cx * n.Z) + (cy * b.Z)));

                vertices.Add((float)vertex.X);
                vertices.Add((float)vertex.Y);
                vertices.Add((float)vertex.Z);

                // normal (P1 is always the center/origin of the extrusion, thus we can use it to calculate the normal)
                D3 normal = (vertex - p1).Normalized();

                normals.Add((float)normal.X);
                normals.Add((float)normal.Y);
                normals.Add((float)normal.Z);

                // uv
                uvs.Add((float)((double)i / tubularSegments));
                uvs.Add((float)((double)j / radialSegments));
            }
        }

        // generate indices
        for (int j = 1; j <= tubularSegments; j++)
        {
            for (int i = 1; i <= radialSegments; i++)
            {
                // indices
                int a = ((radialSegments + 1) * (j - 1)) + (i - 1);
                int b = ((radialSegments + 1) * j) + (i - 1);
                int c = ((radialSegments + 1) * j) + i;
                int d = ((radialSegments + 1) * (j - 1)) + i;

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
    public TorusKnotGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "TorusKnotGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a torus knot.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is TorusKnotGeometry knot)
        {
            Parameters = knot.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override TorusKnotGeometry Clone() => (TorusKnotGeometry)new TorusKnotGeometry().Copy(this);

    // this function calculates the current position on the torus curve
    private static D3 CalculatePositionOnCurve(double u, double p, double q, double radius)
    {
        double cu = System.Math.Cos(u);
        double su = System.Math.Sin(u);
        double quOverP = q / p * u;
        double cs = System.Math.Cos(quOverP);

        return new D3(
            radius * (2 + cs) * 0.5 * cu,
            radius * (2 + cs) * su * 0.5,
            radius * System.Math.Sin(quOverP) * 0.5);
    }

    private readonly record struct D3(double X, double Y, double Z)
    {
        public static D3 operator +(D3 a, D3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static D3 operator -(D3 a, D3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static D3 Cross(D3 a, D3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

        public D3 Normalized()
        {
            double length = System.Math.Sqrt((X * X) + (Y * Y) + (Z * Z));
            double inv = 1 / (length == 0 ? 1 : length);
            return new D3(X * inv, Y * inv, Z * inv);
        }
    }
}
