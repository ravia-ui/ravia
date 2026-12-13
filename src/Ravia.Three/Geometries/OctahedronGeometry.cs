// Ported from three.js r186 (src/geometries/OctahedronGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Derives from PolyhedronGeometry as in three.js; Parameters hides the polyhedron parameters like three.js replaces
// this.parameters (PolyhedronGeometry.Parameters keeps the base vertices/indices). Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="OctahedronGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the shape.</param>
/// <param name="Detail">How many levels to subdivide the geometry.</param>
public readonly partial record struct OctahedronGeometryParameters(float Radius, int Detail);

/// <summary>An octahedron: a polyhedron with eight triangular faces (three.js <c>OctahedronGeometry</c>).</summary>
public class OctahedronGeometry : PolyhedronGeometry
{
    /// <summary>Constructs a new octahedron geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the shape.</param>
    /// <param name="detail">How many levels to subdivide the geometry.</param>
    public OctahedronGeometry(float radius = 1, int detail = 0)
        : base(CreateVertices(), CreateIndices(), radius, detail)
    {
        Parameters = new OctahedronGeometryParameters(radius, detail);
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public new OctahedronGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "OctahedronGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a octahedron.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is OctahedronGeometry octahedron)
        {
            Parameters = octahedron.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override OctahedronGeometry Clone() => (OctahedronGeometry)new OctahedronGeometry().Copy(this);

    private static float[] CreateVertices()
    {
        return
        [
            1, 0, 0, -1, 0, 0, 0, 1, 0,
            0, -1, 0, 0, 0, 1, 0, 0, -1,
        ];
    }

    private static int[] CreateIndices() =>
        [
            0, 2, 4, 0, 4, 3, 0, 3, 5,
            0, 5, 2, 1, 2, 5, 1, 5, 3,
            1, 3, 4, 1, 4, 2,
        ];
}
