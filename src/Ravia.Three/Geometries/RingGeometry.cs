// Ported from three.js r186 (src/geometries/RingGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js and stored as
// float32. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="RingGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="InnerRadius">The inner radius of the ring.</param>
/// <param name="OuterRadius">The outer radius of the ring.</param>
/// <param name="ThetaSegments">The number of segments around the ring.</param>
/// <param name="PhiSegments">The number of segments across the ring width.</param>
/// <param name="ThetaStart">The starting angle in radians.</param>
/// <param name="ThetaLength">The central angle in radians.</param>
public readonly partial record struct RingGeometryParameters(float InnerRadius, float OuterRadius, int ThetaSegments, int PhiSegments, float ThetaStart, float ThetaLength);

/// <summary>A class for generating a two-dimensional ring geometry in the XY plane (three.js <c>RingGeometry</c>).</summary>
public class RingGeometry : BufferGeometry
{
    /// <summary>Constructs a new ring geometry (setup-time, allocates).</summary>
    /// <param name="innerRadius">The inner radius of the ring.</param>
    /// <param name="outerRadius">The outer radius of the ring.</param>
    /// <param name="thetaSegments">The number of segments around the ring (minimum 3).</param>
    /// <param name="phiSegments">The number of segments across the ring width (minimum 1).</param>
    /// <param name="thetaStart">The starting angle in radians.</param>
    /// <param name="thetaLength">The central angle in radians.</param>
    public RingGeometry(float innerRadius = 0.5f, float outerRadius = 1, int thetaSegments = 32, int phiSegments = 1, float thetaStart = 0, float thetaLength = MathF.PI * 2)
    {
        Parameters = new RingGeometryParameters(innerRadius, outerRadius, thetaSegments, phiSegments, thetaStart, thetaLength);

        thetaSegments = System.Math.Max(3, thetaSegments);
        phiSegments = System.Math.Max(1, phiSegments);

        var indices = new List<int>();
        var vertices = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();

        // some helper variables
        double radius = innerRadius;
        double radiusStep = ((double)outerRadius - innerRadius) / phiSegments;

        // generate vertices, normals and uvs
        for (int j = 0; j <= phiSegments; j++)
        {
            for (int i = 0; i <= thetaSegments; i++)
            {
                // values are generated from the inside of the ring to the outside
                double segment = thetaStart + ((double)i / thetaSegments * thetaLength);

                // vertex
                double x = radius * System.Math.Cos(segment);
                double y = radius * System.Math.Sin(segment);

                vertices.Add((float)x);
                vertices.Add((float)y);
                vertices.Add(0);

                // normal
                normals.Add(0);
                normals.Add(0);
                normals.Add(1);

                // uv
                uvs.Add((float)(((x / outerRadius) + 1) / 2));
                uvs.Add((float)(((y / outerRadius) + 1) / 2));
            }

            // increase the radius for next row of vertices
            radius += radiusStep;
        }

        // indices
        for (int j = 0; j < phiSegments; j++)
        {
            int thetaSegmentLevel = j * (thetaSegments + 1);

            for (int i = 0; i < thetaSegments; i++)
            {
                int segment = i + thetaSegmentLevel;

                int a = segment;
                int b = segment + thetaSegments + 1;
                int c = segment + thetaSegments + 2;
                int d = segment + 1;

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
    public RingGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "RingGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a ring.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is RingGeometry ring)
        {
            Parameters = ring.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override RingGeometry Clone() => (RingGeometry)new RingGeometry().Copy(this);
}
