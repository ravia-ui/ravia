// Ported from three.js r186 (src/geometries/TetrahedronGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Derives from PolyhedronGeometry as in three.js; Parameters hides the polyhedron parameters like three.js replaces
// this.parameters (PolyhedronGeometry.Parameters keeps the base vertices/indices). Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="TetrahedronGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the shape.</param>
/// <param name="Detail">How many levels to subdivide the geometry.</param>
public readonly partial record struct TetrahedronGeometryParameters(float Radius, int Detail);

/// <summary>A tetrahedron: a polyhedron with four triangular faces (three.js <c>TetrahedronGeometry</c>).</summary>
public class TetrahedronGeometry : PolyhedronGeometry
{
    /// <summary>Constructs a new tetrahedron geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the shape.</param>
    /// <param name="detail">How many levels to subdivide the geometry.</param>
    public TetrahedronGeometry(float radius = 1, int detail = 0)
        : base(CreateVertices(), CreateIndices(), radius, detail)
    {
        Parameters = new TetrahedronGeometryParameters(radius, detail);
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public new TetrahedronGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "TetrahedronGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a tetrahedron.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is TetrahedronGeometry tetrahedron)
        {
            Parameters = tetrahedron.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override TetrahedronGeometry Clone() => (TetrahedronGeometry)new TetrahedronGeometry().Copy(this);

    private static float[] CreateVertices()
    {
        return
        [
            1, 1, 1, -1, -1, 1, -1, 1, -1, 1, -1, -1,
        ];
    }

    private static int[] CreateIndices() =>
        [
            2, 1, 0, 0, 3, 2, 1, 3, 0, 2, 3, 1,
        ];
}
