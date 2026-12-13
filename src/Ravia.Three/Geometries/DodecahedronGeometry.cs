// Ported from three.js r186 (src/geometries/DodecahedronGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Derives from PolyhedronGeometry as in three.js; Parameters hides the polyhedron parameters like three.js replaces
// this.parameters (PolyhedronGeometry.Parameters keeps the base vertices/indices). Not ported: fromJSON/toJSON.
// The golden ratio is computed in float, so base vertices are the float32 rounding of three.js's doubles (the
// radius projection normalizes them; differences stay far below the 1e-5 fixture tolerance).

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="DodecahedronGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the shape.</param>
/// <param name="Detail">How many levels to subdivide the geometry.</param>
public readonly partial record struct DodecahedronGeometryParameters(float Radius, int Detail);

/// <summary>A dodecahedron: a polyhedron with twelve pentagonal faces (triangulated) (three.js <c>DodecahedronGeometry</c>).</summary>
public class DodecahedronGeometry : PolyhedronGeometry
{
    /// <summary>Constructs a new dodecahedron geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the shape.</param>
    /// <param name="detail">How many levels to subdivide the geometry.</param>
    public DodecahedronGeometry(float radius = 1, int detail = 0)
        : base(CreateVertices(), CreateIndices(), radius, detail)
    {
        Parameters = new DodecahedronGeometryParameters(radius, detail);
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public new DodecahedronGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "DodecahedronGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a dodecahedron.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is DodecahedronGeometry dodecahedron)
        {
            Parameters = dodecahedron.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override DodecahedronGeometry Clone() => (DodecahedronGeometry)new DodecahedronGeometry().Copy(this);

    private static float[] CreateVertices()
    {
        float t = (1 + MathF.Sqrt(5)) / 2;
        float r = 1 / t;
        return
        [
            // (±1, ±1, ±1)
            -1, -1, -1, -1, -1, 1,
            -1, 1, -1, -1, 1, 1,
            1, -1, -1, 1, -1, 1,
            1, 1, -1, 1, 1, 1,

            // (0, ±1/φ, ±φ)
            0, -r, -t, 0, -r, t,
            0, r, -t, 0, r, t,

            // (±1/φ, ±φ, 0)
            -r, -t, 0, -r, t, 0,
            r, -t, 0, r, t, 0,

            // (±φ, 0, ±1/φ)
            -t, 0, -r, t, 0, -r,
            -t, 0, r, t, 0, r,
        ];
    }

    private static int[] CreateIndices() =>
        [
            3, 11, 7, 3, 7, 15, 3, 15, 13,
            7, 19, 17, 7, 17, 6, 7, 6, 15,
            17, 4, 8, 17, 8, 10, 17, 10, 6,
            8, 0, 16, 8, 16, 2, 8, 2, 10,
            0, 12, 1, 0, 1, 18, 0, 18, 16,
            6, 10, 2, 6, 2, 13, 6, 13, 15,
            2, 16, 18, 2, 18, 3, 2, 3, 13,
            18, 1, 9, 18, 9, 11, 18, 11, 3,
            4, 14, 12, 4, 12, 0, 4, 0, 8,
            11, 9, 5, 11, 5, 19, 11, 19, 7,
            19, 5, 14, 19, 14, 4, 19, 4, 17,
            1, 12, 14, 1, 14, 5, 1, 5, 9,
        ];
}
