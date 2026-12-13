// Ported from three.js r186 (src/geometries/BoxGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Vertex data is computed in double precision like three.js and stored as
// float32. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="BoxGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Width">The width (X axis).</param>
/// <param name="Height">The height (Y axis).</param>
/// <param name="Depth">The depth (Z axis).</param>
/// <param name="WidthSegments">The number of segmented rectangular faces along the width.</param>
/// <param name="HeightSegments">The number of segmented rectangular faces along the height.</param>
/// <param name="DepthSegments">The number of segmented rectangular faces along the depth.</param>
public readonly partial record struct BoxGeometryParameters(float Width, float Height, float Depth, int WidthSegments, int HeightSegments, int DepthSegments);

/// <summary>
/// A rectangular cuboid geometry with six groups (material indices 0..5 for +X, −X, +Y, −Y, +Z, −Z) (three.js <c>BoxGeometry</c>).
/// </summary>
public class BoxGeometry : BufferGeometry
{
    /// <summary>Constructs a new box geometry (setup-time, allocates).</summary>
    /// <param name="width">The width (X axis).</param>
    /// <param name="height">The height (Y axis).</param>
    /// <param name="depth">The depth (Z axis).</param>
    /// <param name="widthSegments">The number of segmented rectangular faces along the width.</param>
    /// <param name="heightSegments">The number of segmented rectangular faces along the height.</param>
    /// <param name="depthSegments">The number of segmented rectangular faces along the depth.</param>
    public BoxGeometry(float width = 1, float height = 1, float depth = 1, int widthSegments = 1, int heightSegments = 1, int depthSegments = 1)
    {
        Parameters = new BoxGeometryParameters(width, height, depth, widthSegments, heightSegments, depthSegments);

        var builder = new Builder(this);

        // build each side of the box geometry
        builder.BuildPlane(2, 1, 0, -1, -1, depth, height, width, depthSegments, heightSegments, 0); // px
        builder.BuildPlane(2, 1, 0, 1, -1, depth, height, -width, depthSegments, heightSegments, 1); // nx
        builder.BuildPlane(0, 2, 1, 1, 1, width, depth, height, widthSegments, depthSegments, 2); // py
        builder.BuildPlane(0, 2, 1, 1, -1, width, depth, -height, widthSegments, depthSegments, 3); // ny
        builder.BuildPlane(0, 1, 2, 1, -1, width, height, depth, widthSegments, heightSegments, 4); // pz
        builder.BuildPlane(0, 1, 2, -1, -1, width, height, -depth, widthSegments, heightSegments, 5); // nz

        // build geometry
        SetIndex(builder.Indices.ToArray());
        SetAttribute("position", new Float32BufferAttribute(builder.Vertices.ToArray(), 3));
        SetAttribute("normal", new Float32BufferAttribute(builder.Normals.ToArray(), 3));
        SetAttribute("uv", new Float32BufferAttribute(builder.Uvs.ToArray(), 2));
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public BoxGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "BoxGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a box.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is BoxGeometry box)
        {
            Parameters = box.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override BoxGeometry Clone() => (BoxGeometry)new BoxGeometry().Copy(this);

    private sealed class Builder(BoxGeometry scope)
    {
        private int _numberOfVertices;
        private int _groupStart;

        public List<int> Indices { get; } = [];

        public List<float> Vertices { get; } = [];

        public List<float> Normals { get; } = [];

        public List<float> Uvs { get; } = [];

        // u, v, w are component indices (0 = x, 1 = y, 2 = z) replacing three.js 'x'/'y'/'z' keys.
        public void BuildPlane(int u, int v, int w, double udir, double vdir, double width, double height, double depth, int gridX, int gridY, int materialIndex)
        {
            double segmentWidth = width / gridX;
            double segmentHeight = height / gridY;

            double widthHalf = width / 2;
            double heightHalf = height / 2;
            double depthHalf = depth / 2;

            int gridX1 = gridX + 1;
            int gridY1 = gridY + 1;

            int vertexCounter = 0;
            int groupCount = 0;

            Span<double> vector = stackalloc double[3];

            // generate vertices, normals and uvs
            for (int iy = 0; iy < gridY1; iy++)
            {
                double y = (iy * segmentHeight) - heightHalf;

                for (int ix = 0; ix < gridX1; ix++)
                {
                    double x = (ix * segmentWidth) - widthHalf;

                    // set values to correct vector component
                    vector[u] = x * udir;
                    vector[v] = y * vdir;
                    vector[w] = depthHalf;

                    // now apply vector to vertex buffer
                    Vertices.Add((float)vector[0]);
                    Vertices.Add((float)vector[1]);
                    Vertices.Add((float)vector[2]);

                    // set values to correct vector component
                    vector[u] = 0;
                    vector[v] = 0;
                    vector[w] = depth > 0 ? 1 : -1;

                    // now apply vector to normal buffer
                    Normals.Add((float)vector[0]);
                    Normals.Add((float)vector[1]);
                    Normals.Add((float)vector[2]);

                    // uvs
                    Uvs.Add((float)((double)ix / gridX));
                    Uvs.Add((float)(1 - ((double)iy / gridY)));

                    // counters
                    vertexCounter += 1;
                }
            }

            // indices: two faces (six indices) per segment
            for (int iy = 0; iy < gridY; iy++)
            {
                for (int ix = 0; ix < gridX; ix++)
                {
                    int a = _numberOfVertices + ix + (gridX1 * iy);
                    int b = _numberOfVertices + ix + (gridX1 * (iy + 1));
                    int c = _numberOfVertices + (ix + 1) + (gridX1 * (iy + 1));
                    int d = _numberOfVertices + (ix + 1) + (gridX1 * iy);

                    // faces
                    Indices.Add(a);
                    Indices.Add(b);
                    Indices.Add(d);
                    Indices.Add(b);
                    Indices.Add(c);
                    Indices.Add(d);

                    // increase counter
                    groupCount += 6;
                }
            }

            // add a group to the geometry. this will ensure multi material support
            scope.AddGroup(_groupStart, groupCount, materialIndex);

            // calculate new start value for groups
            _groupStart += groupCount;

            // update total number of vertices
            _numberOfVertices += vertexCounter;
        }
    }
}
