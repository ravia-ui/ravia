// Ported from three.js r186 (src/geometries/CapsuleGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// r186 builds the capsule directly (bottom cap, cylinder, top cap rows with arc-length v coordinates); it is no
// longer a LatheGeometry. Construction is setup time (allocates). Vertex data is computed in double precision like
// three.js and stored as float32. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="CapsuleGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the capsule.</param>
/// <param name="Height">The height of the middle section.</param>
/// <param name="CapSegments">The number of curve segments used to build each cap.</param>
/// <param name="RadialSegments">The number of segmented faces around the circumference.</param>
/// <param name="HeightSegments">The number of rows of faces along the height of the middle section.</param>
public readonly partial record struct CapsuleGeometryParameters(float Radius, float Height, int CapSegments, int RadialSegments, int HeightSegments);

/// <summary>A geometry class for representing a capsule (three.js <c>CapsuleGeometry</c>).</summary>
public class CapsuleGeometry : BufferGeometry
{
    /// <summary>Constructs a new capsule geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the capsule.</param>
    /// <param name="height">The height of the middle section (clamped to 0 or more).</param>
    /// <param name="capSegments">The number of curve segments used to build each cap (minimum 1).</param>
    /// <param name="radialSegments">The number of segmented faces around the circumference (minimum 3).</param>
    /// <param name="heightSegments">The number of rows of faces along the height of the middle section (minimum 1).</param>
    public CapsuleGeometry(float radius = 1, float height = 1, int capSegments = 4, int radialSegments = 8, int heightSegments = 1)
    {
        Parameters = new CapsuleGeometryParameters(radius, height, capSegments, radialSegments, heightSegments);

        double h = System.Math.Max(0, height);
        double r = radius;
        capSegments = System.Math.Max(1, capSegments);
        radialSegments = System.Math.Max(3, radialSegments);
        heightSegments = System.Math.Max(1, heightSegments);

        // buffers
        var indices = new List<int>();
        var vertices = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();

        // helper variables
        double halfHeight = h / 2;
        double capArcLength = System.Math.PI / 2 * r;
        double cylinderPartLength = h;
        double totalArcLength = (2 * capArcLength) + cylinderPartLength;

        int numVerticalSegments = (capSegments * 2) + heightSegments;
        int verticesPerRow = radialSegments + 1;

        // generate vertices, normals, and uvs
        for (int iy = 0; iy <= numVerticalSegments; iy++)
        {
            double currentArcLength;
            double profileY;
            double profileRadius;
            double normalYComponent;

            if (iy <= capSegments)
            {
                // bottom cap
                double segmentProgress = (double)iy / capSegments;
                double angle = segmentProgress * System.Math.PI / 2;
                profileY = -halfHeight - (r * System.Math.Cos(angle));
                profileRadius = r * System.Math.Sin(angle);
                normalYComponent = -r * System.Math.Cos(angle);
                currentArcLength = segmentProgress * capArcLength;
            }
            else if (iy <= capSegments + heightSegments)
            {
                // middle section
                double segmentProgress = (double)(iy - capSegments) / heightSegments;
                profileY = -halfHeight + (segmentProgress * h);
                profileRadius = r;
                normalYComponent = 0;
                currentArcLength = capArcLength + (segmentProgress * cylinderPartLength);
            }
            else
            {
                // top cap
                double segmentProgress = (double)(iy - capSegments - heightSegments) / capSegments;
                double angle = segmentProgress * System.Math.PI / 2;
                profileY = halfHeight + (r * System.Math.Sin(angle));
                profileRadius = r * System.Math.Cos(angle);
                normalYComponent = r * System.Math.Sin(angle);
                currentArcLength = capArcLength + cylinderPartLength + (segmentProgress * capArcLength);
            }

            double v = System.Math.Max(0, System.Math.Min(1, currentArcLength / totalArcLength));

            // special case for the poles
            double uOffset = 0;

            if (iy == 0)
            {
                uOffset = 0.5 / radialSegments;
            }
            else if (iy == numVerticalSegments)
            {
                uOffset = -0.5 / radialSegments;
            }

            for (int ix = 0; ix <= radialSegments; ix++)
            {
                double u = (double)ix / radialSegments;
                double theta = u * System.Math.PI * 2;

                double sinTheta = System.Math.Sin(theta);
                double cosTheta = System.Math.Cos(theta);

                // vertex
                double vx = -profileRadius * cosTheta;
                double vy = profileY;
                double vz = profileRadius * sinTheta;
                vertices.Add((float)vx);
                vertices.Add((float)vy);
                vertices.Add((float)vz);

                // normal
                double nx = -profileRadius * cosTheta;
                double ny = normalYComponent;
                double nz = profileRadius * sinTheta;
                double length = System.Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
                double inv = 1 / (length == 0 ? 1 : length);
                normals.Add((float)(nx * inv));
                normals.Add((float)(ny * inv));
                normals.Add((float)(nz * inv));

                // uv
                uvs.Add((float)(u + uOffset));
                uvs.Add((float)v);
            }

            if (iy > 0)
            {
                int prevIndexRow = (iy - 1) * verticesPerRow;
                for (int ix = 0; ix < radialSegments; ix++)
                {
                    int i1 = prevIndexRow + ix;
                    int i2 = prevIndexRow + ix + 1;
                    int i3 = (iy * verticesPerRow) + ix;
                    int i4 = (iy * verticesPerRow) + ix + 1;

                    indices.Add(i1);
                    indices.Add(i2);
                    indices.Add(i3);
                    indices.Add(i2);
                    indices.Add(i4);
                    indices.Add(i3);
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
    public CapsuleGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "CapsuleGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a capsule.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is CapsuleGeometry capsule)
        {
            Parameters = capsule.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override CapsuleGeometry Clone() => (CapsuleGeometry)new CapsuleGeometry().Copy(this);
}
