// Ported from three.js r186 (src/geometries/SphereGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js and stored as
// float32 (the float parameters are widened, so the default thetaLength MathF.PI still reaches the pole case because
// thetaEnd is clamped to Math.PI as in three.js). The three.js row grid is the row-major index iy * (widthSegments + 1)
// + ix. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="SphereGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The sphere radius.</param>
/// <param name="WidthSegments">The number of horizontal segments.</param>
/// <param name="HeightSegments">The number of vertical segments.</param>
/// <param name="PhiStart">The horizontal starting angle in radians.</param>
/// <param name="PhiLength">The horizontal sweep angle size.</param>
/// <param name="ThetaStart">The vertical starting angle in radians.</param>
/// <param name="ThetaLength">The vertical sweep angle size.</param>
public readonly partial record struct SphereGeometryParameters(float Radius, int WidthSegments, int HeightSegments, float PhiStart, float PhiLength, float ThetaStart, float ThetaLength);

/// <summary>A geometry for generating a sphere (or a sphere slice) (three.js <c>SphereGeometry</c>).</summary>
public class SphereGeometry : BufferGeometry
{
    /// <summary>Constructs a new sphere geometry (setup-time, allocates).</summary>
    /// <param name="radius">The sphere radius.</param>
    /// <param name="widthSegments">The number of horizontal segments (minimum 3).</param>
    /// <param name="heightSegments">The number of vertical segments (minimum 2).</param>
    /// <param name="phiStart">The horizontal starting angle in radians.</param>
    /// <param name="phiLength">The horizontal sweep angle size.</param>
    /// <param name="thetaStart">The vertical starting angle in radians.</param>
    /// <param name="thetaLength">The vertical sweep angle size.</param>
    public SphereGeometry(float radius = 1, int widthSegments = 32, int heightSegments = 16, float phiStart = 0, float phiLength = MathF.PI * 2, float thetaStart = 0, float thetaLength = MathF.PI)
    {
        Parameters = new SphereGeometryParameters(radius, widthSegments, heightSegments, phiStart, phiLength, thetaStart, thetaLength);

        widthSegments = System.Math.Max(3, widthSegments);
        heightSegments = System.Math.Max(2, heightSegments);

        double r = radius;
        double tStart = thetaStart;
        double tLength = thetaLength;
        double thetaEnd = System.Math.Min(tStart + tLength, System.Math.PI);

        int rowLength = widthSegments + 1;

        var indices = new List<int>();
        var vertices = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();

        // generate vertices, normals and uvs
        for (int iy = 0; iy <= heightSegments; iy++)
        {
            double v = (double)iy / heightSegments;
            double theta = tStart + (v * tLength);
            double y = r * System.Math.Cos(theta);
            double ringRadius = System.Math.Sqrt((r * r) - (y * y));

            // special case for the poles
            double uOffset = 0;

            if (iy == 0 && tStart == 0)
            {
                uOffset = 0.5 / widthSegments;
            }
            else if (iy == heightSegments && thetaEnd == System.Math.PI)
            {
                uOffset = -0.5 / widthSegments;
            }

            for (int ix = 0; ix <= widthSegments; ix++)
            {
                double u = (double)ix / widthSegments;
                double phi = phiStart + (u * phiLength);

                // vertex
                double vx = -ringRadius * System.Math.Cos(phi);
                double vy = y;
                double vz = ringRadius * System.Math.Sin(phi);

                vertices.Add((float)vx);
                vertices.Add((float)vy);
                vertices.Add((float)vz);

                // normal
                double length = System.Math.Sqrt((vx * vx) + (vy * vy) + (vz * vz));
                double inv = 1 / (length == 0 ? 1 : length);
                normals.Add((float)(vx * inv));
                normals.Add((float)(vy * inv));
                normals.Add((float)(vz * inv));

                // uv
                uvs.Add((float)(u + uOffset));
                uvs.Add((float)(1 - v));
            }
        }

        // indices
        for (int iy = 0; iy < heightSegments; iy++)
        {
            for (int ix = 0; ix < widthSegments; ix++)
            {
                int a = (iy * rowLength) + ix + 1;
                int b = (iy * rowLength) + ix;
                int c = ((iy + 1) * rowLength) + ix;
                int d = ((iy + 1) * rowLength) + ix + 1;

                if (iy != 0 || tStart > 0)
                {
                    indices.Add(a);
                    indices.Add(b);
                    indices.Add(d);
                }

                if (iy != heightSegments - 1 || thetaEnd < System.Math.PI)
                {
                    indices.Add(b);
                    indices.Add(c);
                    indices.Add(d);
                }
            }
        }

        // build geometry
        SetIndex(indices.ToArray());
        SetAttribute("position", new Float32BufferAttribute(vertices.ToArray(), 3));
        SetAttribute("normal", new Float32BufferAttribute(normals.ToArray(), 3));
        SetAttribute("uv", new Float32BufferAttribute(uvs.ToArray(), 2));
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public SphereGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "SphereGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a sphere.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is SphereGeometry sphere)
        {
            Parameters = sphere.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override SphereGeometry Clone() => (SphereGeometry)new SphereGeometry().Copy(this);
}
