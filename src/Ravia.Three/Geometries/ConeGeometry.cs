// Ported from three.js r186 (src/geometries/ConeGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// A cylinder with radiusTop = 0 (derives from CylinderGeometry as in three.js). Parameters hides the cylinder's
// parameters like three.js replaces this.parameters; CylinderGeometry.Parameters keeps the equivalent cylinder
// arguments. Not ported: fromJSON/toJSON.

namespace Ravia.Three;

/// <summary>The constructor parameters of a <see cref="ConeGeometry"/> (three.js <c>parameters</c>).</summary>
/// <param name="Radius">The radius of the cone base.</param>
/// <param name="Height">The height of the cone.</param>
/// <param name="RadialSegments">The number of segmented faces around the circumference.</param>
/// <param name="HeightSegments">The number of rows of faces along the height.</param>
/// <param name="OpenEnded">Whether the base of the cone is open.</param>
/// <param name="ThetaStart">The start angle for the first segment.</param>
/// <param name="ThetaLength">The central angle of the circular sector.</param>
public readonly partial record struct ConeGeometryParameters(float Radius, float Height, int RadialSegments, int HeightSegments, bool OpenEnded, float ThetaStart, float ThetaLength);

/// <summary>A geometry for generating a cone (three.js <c>ConeGeometry</c>).</summary>
public class ConeGeometry : CylinderGeometry
{
    /// <summary>Constructs a new cone geometry (setup-time, allocates).</summary>
    /// <param name="radius">The radius of the cone base.</param>
    /// <param name="height">The height of the cone.</param>
    /// <param name="radialSegments">The number of segmented faces around the circumference.</param>
    /// <param name="heightSegments">The number of rows of faces along the height.</param>
    /// <param name="openEnded">Whether the base of the cone is open.</param>
    /// <param name="thetaStart">The start angle for the first segment.</param>
    /// <param name="thetaLength">The central angle of the circular sector.</param>
    public ConeGeometry(float radius = 1, float height = 1, int radialSegments = 32, int heightSegments = 1, bool openEnded = false, float thetaStart = 0, float thetaLength = MathF.PI * 2)
        : base(0, radius, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength)
    {
        Parameters = new ConeGeometryParameters(radius, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength);
    }

    /// <summary>The constructor parameters (three.js <c>parameters</c>).</summary>
    public new ConeGeometryParameters Parameters { get; private set; }

    /// <inheritdoc />
    public override string Type => "ConeGeometry";

    /// <summary>Copies the given geometry into this one, including <see cref="Parameters"/> when it is a cone.</summary>
    public override BufferGeometry Copy(BufferGeometry source)
    {
        base.Copy(source);
        if (source is ConeGeometry cone)
        {
            Parameters = cone.Parameters;
        }

        return this;
    }

    /// <inheritdoc />
    public override ConeGeometry Clone() => (ConeGeometry)new ConeGeometry().Copy(this);
}
