// Ported from three.js r186 (src/geometries/IcosahedronGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Derives from PolyhedronGeometry as in three.js; Parameters hides the polyhedron parameters like three.js replaces
// this.parameters (PolyhedronGeometry.Parameters keeps the base vertices/indices). Not ported: fromJSON/toJSON.
// The golden ratio is computed in float, so base vertices are the float32 rounding of three.js's doubles (the
// radius projection normalizes them; differences stay far below the 1e-5 fixture tolerance).

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="IcosahedronGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the shape.</param>
/// <param name="Detail">How many levels to subdivide the geometry.</param>
public readonly partial record struct IcosahedronGeometryParameters(float Radius, int Detail);

/// <summary>An icosahedron: a convex polyhedron with 20 triangular faces (detail > 1 makes it effectively a sphere) (three.js <c>IcosahedronGeometry</c>).</summary>
public class IcosahedronGeometry : PolyhedronGeometry
{
    /// <summary>Constructs a new icosahedron geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the shape.</param>
    /// <param name="detail">How many levels to subdivide the geometry.</param>
    public IcosahedronGeometry(float radius = 1, int detail = 0)
        : base(CreateVertices(), CreateIndices(), radius, detail)
    {
        Parameters = new IcosahedronGeometryParameters(radius, detail);
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public new IcosahedronGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "IcosahedronGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a icosahedron.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is IcosahedronGeometry icosahedron)
        {
            Parameters = icosahedron.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override IcosahedronGeometry Clone() => (IcosahedronGeometry)new IcosahedronGeometry().Copy(this);

    private static float[] CreateVertices()
    {
        float t = (1 + MathF.Sqrt(5)) / 2;
        return
        [
            -1, t, 0, 1, t, 0, -1, -t, 0, 1, -t, 0,
            0, -1, t, 0, 1, t, 0, -1, -t, 0, 1, -t,
            t, 0, -1, t, 0, 1, -t, 0, -1, -t, 0, 1,
        ];
    }

    private static int[] CreateIndices() =>
        [
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
            1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
            4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        ];
}
