// Ported from three.js r186 (src/geometries/CylinderGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js and stored as
// float32. Groups: torso (material 0), top cap (1), bottom cap (2). Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="CylinderGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="RadiusTop">The radius of the cylinder at the top.</param>
/// <param name="RadiusBottom">The radius of the cylinder at the bottom.</param>
/// <param name="Height">The height of the cylinder.</param>
/// <param name="RadialSegments">The number of segmented faces around the circumference.</param>
/// <param name="HeightSegments">The number of rows of faces along the height.</param>
/// <param name="OpenEnded">Whether the ends of the cylinder are open (no caps).</param>
/// <param name="ThetaStart">The start angle for the first segment.</param>
/// <param name="ThetaLength">The central angle of the circular sector.</param>
public readonly partial record struct CylinderGeometryParameters(float RadiusTop, float RadiusBottom, float Height, int RadialSegments, int HeightSegments, bool OpenEnded, float ThetaStart, float ThetaLength);

/// <summary>A geometry for generating a cylinder (three.js <c>CylinderGeometry</c>).</summary>
public class CylinderGeometry : BufferGeometry
{
    /// <summary>Constructs a new cylinder geometry (setup-time, allocates).</summary>
    /// <param name="radiusTop">The radius of the cylinder at the top.</param>
    /// <param name="radiusBottom">The radius of the cylinder at the bottom.</param>
    /// <param name="height">The height of the cylinder.</param>
    /// <param name="radialSegments">The number of segmented faces around the circumference.</param>
    /// <param name="heightSegments">The number of rows of faces along the height.</param>
    /// <param name="openEnded">Whether the ends of the cylinder are open (no caps).</param>
    /// <param name="thetaStart">The start angle for the first segment.</param>
    /// <param name="thetaLength">The central angle of the circular sector.</param>
    public CylinderGeometry(float radiusTop = 1, float radiusBottom = 1, float height = 1, int radialSegments = 32, int heightSegments = 1, bool openEnded = false, float thetaStart = 0, float thetaLength = MathF.PI * 2)
    {
        Parameters = new CylinderGeometryParameters(radiusTop, radiusBottom, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength);

        var builder = new Builder(this, radiusTop, radiusBottom, height, radialSegments, heightSegments, thetaStart, thetaLength);

        builder.GenerateTorso();

        if (!openEnded)
        {
            if (radiusTop > 0)
            {
                builder.GenerateCap(true);
            }

            if (radiusBottom > 0)
            {
                builder.GenerateCap(false);
            }
        }

        // build geometry
        SetIndex(builder.Indices.ToArray());
        SetAttribute("position", new Float32BufferAttribute(builder.Vertices.ToArray(), 3));
        SetAttribute("normal", new Float32BufferAttribute(builder.Normals.ToArray(), 3));
        SetAttribute("uv", new Float32BufferAttribute(builder.Uvs.ToArray(), 2));
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public CylinderGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "CylinderGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a cylinder.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is CylinderGeometry cylinder)
        {
            Parameters = cylinder.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override CylinderGeometry Clone() => (CylinderGeometry)new CylinderGeometry().Copy(this);

    private sealed class Builder(CylinderGeometry scope, double radiusTop, double radiusBottom, double height, int radialSegments, int heightSegments, double thetaStart, double thetaLength)
    {
        private readonly double _halfHeight = height / 2;
        private readonly List<int[]> _indexArray = [];
        private int _index;
        private int _groupStart;

        public List<int> Indices { get; } = [];

        public List<float> Vertices { get; } = [];

        public List<float> Normals { get; } = [];

        public List<float> Uvs { get; } = [];

        public void GenerateTorso()
        {
            int groupCount = 0;

            // this will be used to calculate the normal
            double slope = (radiusBottom - radiusTop) / height;

            // generate vertices, normals and uvs
            for (int y = 0; y <= heightSegments; y++)
            {
                int[] indexRow = new int[radialSegments + 1];

                double v = (double)y / heightSegments;

                // calculate the radius of the current row
                double radius = (v * (radiusBottom - radiusTop)) + radiusTop;

                for (int x = 0; x <= radialSegments; x++)
                {
                    double u = (double)x / radialSegments;

                    double theta = (u * thetaLength) + thetaStart;

                    double sinTheta = System.Math.Sin(theta);
                    double cosTheta = System.Math.Cos(theta);

                    // vertex
                    Vertices.Add((float)(radius * sinTheta));
                    Vertices.Add((float)((-v * height) + _halfHeight));
                    Vertices.Add((float)(radius * cosTheta));

                    // normal
                    double length = System.Math.Sqrt((sinTheta * sinTheta) + (slope * slope) + (cosTheta * cosTheta));
                    double inv = 1 / (length == 0 ? 1 : length);
                    Normals.Add((float)(sinTheta * inv));
                    Normals.Add((float)(slope * inv));
                    Normals.Add((float)(cosTheta * inv));

                    // uv
                    Uvs.Add((float)u);
                    Uvs.Add((float)(1 - v));

                    // save index of vertex in respective row
                    indexRow[x] = _index++;
                }

                // now save vertices of the row in our index array
                _indexArray.Add(indexRow);
            }

            // generate indices
            for (int x = 0; x < radialSegments; x++)
            {
                for (int y = 0; y < heightSegments; y++)
                {
                    // we use the index array to access the correct indices
                    int a = _indexArray[y][x];
                    int b = _indexArray[y + 1][x];
                    int c = _indexArray[y + 1][x + 1];
                    int d = _indexArray[y][x + 1];

                    // faces
                    if (radiusTop > 0 || y != 0)
                    {
                        Indices.Add(a);
                        Indices.Add(b);
                        Indices.Add(d);
                        groupCount += 3;
                    }

                    if (radiusBottom > 0 || y != heightSegments - 1)
                    {
                        Indices.Add(b);
                        Indices.Add(c);
                        Indices.Add(d);
                        groupCount += 3;
                    }
                }
            }

            // add a group to the geometry. this will ensure multi material support
            scope.AddGroup(_groupStart, groupCount, 0);

            // calculate new start value for groups
            _groupStart += groupCount;
        }

        public void GenerateCap(bool top)
        {
            // save the index of the first center vertex
            int centerIndexStart = _index;

            int groupCount = 0;

            double radius = top ? radiusTop : radiusBottom;
            double sign = top ? 1 : -1;

            // first we generate the center vertex data of the cap.
            // because the geometry needs one set of uvs per face,
            // we must generate a center vertex per face/segment
            for (int x = 1; x <= radialSegments; x++)
            {
                // vertex
                Vertices.Add(0);
                Vertices.Add((float)(_halfHeight * sign));
                Vertices.Add(0);

                // normal
                Normals.Add(0);
                Normals.Add((float)sign);
                Normals.Add(0);

                // uv
                Uvs.Add(0.5f);
                Uvs.Add(0.5f);

                // increase index
                _index++;
            }

            // save the index of the last center vertex
            int centerIndexEnd = _index;

            // now we generate the surrounding vertices, normals and uvs
            for (int x = 0; x <= radialSegments; x++)
            {
                double u = (double)x / radialSegments;
                double theta = (u * thetaLength) + thetaStart;

                double cosTheta = System.Math.Cos(theta);
                double sinTheta = System.Math.Sin(theta);

                // vertex
                Vertices.Add((float)(radius * sinTheta));
                Vertices.Add((float)(_halfHeight * sign));
                Vertices.Add((float)(radius * cosTheta));

                // normal
                Normals.Add(0);
                Normals.Add((float)sign);
                Normals.Add(0);

                // uv
                Uvs.Add((float)((cosTheta * 0.5) + 0.5));
                Uvs.Add((float)((sinTheta * 0.5 * sign) + 0.5));

                // increase index
                _index++;
            }

            // generate indices
            for (int x = 0; x < radialSegments; x++)
            {
                int c = centerIndexStart + x;
                int i = centerIndexEnd + x;

                if (top)
                {
                    // face top
                    Indices.Add(i);
                    Indices.Add(i + 1);
                    Indices.Add(c);
                }
                else
                {
                    // face bottom
                    Indices.Add(i + 1);
                    Indices.Add(i);
                    Indices.Add(c);
                }

                groupCount += 3;
            }

            // add a group to the geometry. this will ensure multi material support
            scope.AddGroup(_groupStart, groupCount, top ? 1 : 2);

            // calculate new start value for groups
            _groupStart += groupCount;
        }
    }
}
