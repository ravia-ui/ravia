// Ported from three.js r186 (src/geometries/PolyhedronGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Construction is setup time (allocates). Subdivision, radius projection and the UV seam corrections run in double
// precision on plain double buffers exactly like three.js (its exact-equality seam tests depend on it); positions,
// normals and uvs are stored as float32. Flat normals (detail 0) come from ComputeVertexNormals, smooth normals from
// NormalizeNormals, as in three.js. Parameters keeps references to the caller's arrays like three.js. Not ported:
// fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="PolyhedronGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Vertices">A flat array of vertices describing the base shape (referenced, not copied).</param>
/// <param name="Indices">A flat array of indices describing the base shape (referenced, not copied).</param>
/// <param name="Radius">The radius of the shape.</param>
/// <param name="Detail">How many levels to subdivide the geometry; the more detail, the smoother the shape.</param>
public readonly partial record struct PolyhedronGeometryParameters(float[] Vertices, int[] Indices, float Radius, int Detail)
{
    /// <summary>
    /// Compares the vertex and index arrays by content, so a declarative <c>Args="@(new float[] { … }, new int[] { … })"</c>
    /// written inline does not rebuild the geometry on every render.
    /// </summary>
    /// <param name="other">The parameters to compare with.</param>
    /// <returns><see langword="true"/> when every value matches.</returns>
    public bool Equals(PolyhedronGeometryParameters other) =>
        Radius.Equals(other.Radius) &&
        Detail == other.Detail &&
        ((ReadOnlySpan<float>)Vertices).SequenceEqual(other.Vertices) &&
        ((ReadOnlySpan<int>)Indices).SequenceEqual(other.Indices);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Radius, Detail, Vertices?.Length ?? 0, Indices?.Length ?? 0);
}

/// <summary>
/// A polyhedron: a solid in three dimensions with flat faces, built from base vertices/indices projected onto a sphere
/// and optionally subdivided (three.js <c>PolyhedronGeometry</c>).
/// </summary>
public class PolyhedronGeometry : BufferGeometry
{
    /// <summary>Constructs a new polyhedron geometry (setup-time, allocates).</summary>
    /// <param name="vertices">A flat array of vertices describing the base shape (default empty).</param>
    /// <param name="indices">A flat array of indices describing the base shape (default empty).</param>
    /// <param name="radius">The radius of the shape.</param>
    /// <param name="detail">How many levels to subdivide the geometry; the more detail, the smoother the shape.</param>
    public PolyhedronGeometry(float[]? vertices = null, int[]? indices = null, float radius = 1, int detail = 0)
    {
        vertices ??= [];
        indices ??= [];
        Parameters = new PolyhedronGeometryParameters(vertices, indices, radius, detail);

        var builder = new Builder(vertices);

        // the subdivision creates the vertex buffer data
        builder.Subdivide(indices, detail);

        // all vertices should lie on a conceptual sphere with a given radius
        builder.ApplyRadius(radius);

        // finally, create the uv data
        builder.GenerateUVs();

        // build non-indexed geometry
        float[] positions = builder.Positions();
        SetAttribute("position", new Float32BufferAttribute(positions, 3));
        SetAttribute("normal", new Float32BufferAttribute((float[])positions.Clone(), 3));
        SetAttribute("uv", new Float32BufferAttribute(builder.Uvs(), 2));

        if (detail == 0)
        {
            ComputeVertexNormals(); // flat normals
        }
        else
        {
            NormalizeNormals(); // smooth normals
        }
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public PolyhedronGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "PolyhedronGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a polyhedron.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is PolyhedronGeometry polyhedron)
        {
            Parameters = polyhedron.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override PolyhedronGeometry Clone() => (PolyhedronGeometry)new PolyhedronGeometry().Copy(this);

    private sealed class Builder(float[] vertices)
    {
        private readonly List<double> _vertexBuffer = [];
        private readonly List<double> _uvBuffer = [];

        public float[] Positions() => ToFloats(_vertexBuffer);

        public float[] Uvs() => ToFloats(_uvBuffer);

        public void Subdivide(int[] indices, int detail)
        {
            // iterate over all faces and apply a subdivision with the given detail value
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                // get the vertices of the face
                D3 a = GetVertexByIndex(indices[i + 0]);
                D3 b = GetVertexByIndex(indices[i + 1]);
                D3 c = GetVertexByIndex(indices[i + 2]);

                // perform subdivision
                SubdivideFace(a, b, c, detail);
            }
        }

        public void ApplyRadius(double radius)
        {
            // iterate over the entire buffer and apply the radius to each vertex
            for (int i = 0; i < _vertexBuffer.Count; i += 3)
            {
                var vertex = new D3(_vertexBuffer[i + 0], _vertexBuffer[i + 1], _vertexBuffer[i + 2]);
                vertex = vertex.Normalized().Scaled(radius);

                _vertexBuffer[i + 0] = vertex.X;
                _vertexBuffer[i + 1] = vertex.Y;
                _vertexBuffer[i + 2] = vertex.Z;
            }
        }

        public void GenerateUVs()
        {
            for (int i = 0; i < _vertexBuffer.Count; i += 3)
            {
                var vertex = new D3(_vertexBuffer[i + 0], _vertexBuffer[i + 1], _vertexBuffer[i + 2]);

                double u = (Azimuth(vertex) / 2 / System.Math.PI) + 0.5;
                double v = (Inclination(vertex) / System.Math.PI) + 0.5;
                _uvBuffer.Add(u);
                _uvBuffer.Add(1 - v);
            }

            CorrectUVs();

            CorrectSeam();
        }

        private static float[] ToFloats(List<double> values)
        {
            float[] result = new float[values.Count];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = (float)values[i];
            }

            return result;
        }

        // Angle around the Y axis, counter-clockwise when looking from above.
        private static double Azimuth(D3 vector) => System.Math.Atan2(vector.Z, -vector.X);

        // Angle above the XZ plane.
        private static double Inclination(D3 vector) =>
            System.Math.Atan2(-vector.Y, System.Math.Sqrt((vector.X * vector.X) + (vector.Z * vector.Z)));

        private void SubdivideFace(D3 a, D3 b, D3 c, int detail)
        {
            int cols = detail + 1;

            // we use this multidimensional array as a data structure for creating the subdivision
            var v = new D3[cols + 1][];

            // construct all of the vertices for this subdivision
            for (int i = 0; i <= cols; i++)
            {
                D3 aj = a.Lerp(c, (double)i / cols);
                D3 bj = b.Lerp(c, (double)i / cols);

                int rows = cols - i;
                v[i] = new D3[rows + 1];

                for (int j = 0; j <= rows; j++)
                {
                    v[i][j] = j == 0 && i == cols ? aj : aj.Lerp(bj, (double)j / rows);
                }
            }

            // construct all of the faces
            for (int i = 0; i < cols; i++)
            {
                for (int j = 0; j < (2 * (cols - i)) - 1; j++)
                {
                    int k = j / 2;

                    if (j % 2 == 0)
                    {
                        PushVertex(v[i][k + 1]);
                        PushVertex(v[i + 1][k]);
                        PushVertex(v[i][k]);
                    }
                    else
                    {
                        PushVertex(v[i][k + 1]);
                        PushVertex(v[i + 1][k + 1]);
                        PushVertex(v[i + 1][k]);
                    }
                }
            }
        }

        private void CorrectSeam()
        {
            // handle case when face straddles the seam, see #3269
            for (int i = 0; i + 5 < _uvBuffer.Count; i += 6)
            {
                // uv data of a single face
                double x0 = _uvBuffer[i + 0];
                double x1 = _uvBuffer[i + 2];
                double x2 = _uvBuffer[i + 4];

                double max = System.Math.Max(x0, System.Math.Max(x1, x2));
                double min = System.Math.Min(x0, System.Math.Min(x1, x2));

                // 0.9 is somewhat arbitrary
                if (max > 0.9 && min < 0.1)
                {
                    if (x0 < 0.2)
                    {
                        _uvBuffer[i + 0] += 1;
                    }

                    if (x1 < 0.2)
                    {
                        _uvBuffer[i + 2] += 1;
                    }

                    if (x2 < 0.2)
                    {
                        _uvBuffer[i + 4] += 1;
                    }
                }
            }
        }

        private void PushVertex(D3 vertex)
        {
            _vertexBuffer.Add(vertex.X);
            _vertexBuffer.Add(vertex.Y);
            _vertexBuffer.Add(vertex.Z);
        }

        private D3 GetVertexByIndex(int index)
        {
            int stride = index * 3;
            return new D3(vertices[stride + 0], vertices[stride + 1], vertices[stride + 2]);
        }

        private void CorrectUVs()
        {
            for (int i = 0, j = 0; i + 8 < _vertexBuffer.Count; i += 9, j += 6)
            {
                var a = new D3(_vertexBuffer[i + 0], _vertexBuffer[i + 1], _vertexBuffer[i + 2]);
                var b = new D3(_vertexBuffer[i + 3], _vertexBuffer[i + 4], _vertexBuffer[i + 5]);
                var c = new D3(_vertexBuffer[i + 6], _vertexBuffer[i + 7], _vertexBuffer[i + 8]);

                double uvA = _uvBuffer[j + 0];
                double uvB = _uvBuffer[j + 2];
                double uvC = _uvBuffer[j + 4];

                var centroid = new D3((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, (a.Z + b.Z + c.Z) / 3);

                double azi = Azimuth(centroid);

                CorrectUV(uvA, j + 0, a, azi);
                CorrectUV(uvB, j + 2, b, azi);
                CorrectUV(uvC, j + 4, c, azi);
            }
        }

        private void CorrectUV(double uvX, int stride, D3 vector, double azimuth)
        {
            if (azimuth < 0 && uvX == 1)
            {
                _uvBuffer[stride] = uvX - 1;
            }

            if (vector.X == 0 && vector.Z == 0)
            {
                _uvBuffer[stride] = (azimuth / 2 / System.Math.PI) + 0.5;
            }
        }
    }

    private readonly record struct D3(double X, double Y, double Z)
    {
        // three.js Vector3.lerp: v + (target - v) * alpha, component-wise.
        public D3 Lerp(D3 target, double alpha) =>
            new(X + ((target.X - X) * alpha), Y + ((target.Y - Y) * alpha), Z + ((target.Z - Z) * alpha));

        public D3 Scaled(double s) => new(X * s, Y * s, Z * s);

        // three.js Vector3.normalize: divideScalar(length || 1).
        public D3 Normalized()
        {
            double length = System.Math.Sqrt((X * X) + (Y * Y) + (Z * Z));
            double inv = 1 / (length == 0 ? 1 : length);
            return new D3(X * inv, Y * inv, Z * inv);
        }
    }
}
