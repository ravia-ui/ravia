// Ported from three.js r186 (src/geometries/PlaneGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js and stored as
// float32. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="PlaneGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Width">The width along the X axis.</param>
/// <param name="Height">The height along the Y axis.</param>
/// <param name="WidthSegments">The number of segments along the X axis.</param>
/// <param name="HeightSegments">The number of segments along the Y axis.</param>
public readonly partial record struct PlaneGeometryParameters(float Width, float Height, int WidthSegments, int HeightSegments);

/// <summary>A geometry for generating plane geometries in the XY plane, facing +Z (three.js <c>PlaneGeometry</c>).</summary>
public class PlaneGeometry : BufferGeometry
{
    /// <summary>Constructs a new plane geometry (setup-time, allocates).</summary>
    /// <param name="width">The width along the X axis.</param>
    /// <param name="height">The height along the Y axis.</param>
    /// <param name="widthSegments">The number of segments along the X axis.</param>
    /// <param name="heightSegments">The number of segments along the Y axis.</param>
    public PlaneGeometry(float width = 1, float height = 1, int widthSegments = 1, int heightSegments = 1)
    {
        Parameters = new PlaneGeometryParameters(width, height, widthSegments, heightSegments);

        double widthHalf = width / 2.0;
        double heightHalf = height / 2.0;

        int gridX = widthSegments;
        int gridY = heightSegments;

        int gridX1 = gridX + 1;
        int gridY1 = gridY + 1;

        double segmentWidth = (double)width / gridX;
        double segmentHeight = (double)height / gridY;

        var indices = new List<int>();
        var vertices = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();

        for (int iy = 0; iy < gridY1; iy++)
        {
            double y = (iy * segmentHeight) - heightHalf;

            for (int ix = 0; ix < gridX1; ix++)
            {
                double x = (ix * segmentWidth) - widthHalf;

                vertices.Add((float)x);
                vertices.Add((float)-y);
                vertices.Add(0);

                normals.Add(0);
                normals.Add(0);
                normals.Add(1);

                uvs.Add((float)((double)ix / gridX));
                uvs.Add((float)(1 - ((double)iy / gridY)));
            }
        }

        for (int iy = 0; iy < gridY; iy++)
        {
            for (int ix = 0; ix < gridX; ix++)
            {
                int a = ix + (gridX1 * iy);
                int b = ix + (gridX1 * (iy + 1));
                int c = ix + 1 + (gridX1 * (iy + 1));
                int d = ix + 1 + (gridX1 * iy);

                indices.Add(a);
                indices.Add(b);
                indices.Add(d);
                indices.Add(b);
                indices.Add(c);
                indices.Add(d);
            }
        }

        SetIndex(indices.ToArray());
        SetAttribute("position", new Float32BufferAttribute(vertices.ToArray(), 3));
        SetAttribute("normal", new Float32BufferAttribute(normals.ToArray(), 3));
        SetAttribute("uv", new Float32BufferAttribute(uvs.ToArray(), 2));
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public PlaneGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "PlaneGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a plane.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is PlaneGeometry plane)
        {
            Parameters = plane.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override PlaneGeometry Clone() => (PlaneGeometry)new PlaneGeometry().Copy(this);
}
