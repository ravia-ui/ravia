// Implicit conversions from R3F-style constructor-argument tuples (args={[w, h, d]} → Args="@(w, h, d)") to the
// geometry parameter records: every prefix of the r186 constructor's parameters, the rest at their r186 defaults (F1c C8).
// Generated from the constructors' default values; keep in step with them.

namespace Ravia.Three;

public readonly partial record struct BoxGeometryParameters
{
    /// <summary>The r186 <c>BoxGeometry</c> defaults.</summary>
    public static BoxGeometryParameters Default => new(1, 1, 1, 1, 1, 1);

    /// <summary>R3F <c>args={[width]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator BoxGeometryParameters(float width) => new(width, 1, 1, 1, 1, 1);

    /// <summary>R3F <c>args={[width, height]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator BoxGeometryParameters((float Width, float Height) a) => new(a.Width, a.Height, 1, 1, 1, 1);

    /// <summary>R3F <c>args={[width, height, depth]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator BoxGeometryParameters((float Width, float Height, float Depth) a) => new(a.Width, a.Height, a.Depth, 1, 1, 1);

    /// <summary>R3F <c>args={[width, height, depth, widthSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator BoxGeometryParameters((float Width, float Height, float Depth, int WidthSegments) a) => new(a.Width, a.Height, a.Depth, a.WidthSegments, 1, 1);

    /// <summary>R3F <c>args={[width, height, depth, widthSegments, heightSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator BoxGeometryParameters((float Width, float Height, float Depth, int WidthSegments, int HeightSegments) a) => new(a.Width, a.Height, a.Depth, a.WidthSegments, a.HeightSegments, 1);

    /// <summary>R3F <c>args={[width, height, depth, widthSegments, heightSegments, depthSegments]}</c>.</summary>
    public static implicit operator BoxGeometryParameters((float Width, float Height, float Depth, int WidthSegments, int HeightSegments, int DepthSegments) a) => new(a.Width, a.Height, a.Depth, a.WidthSegments, a.HeightSegments, a.DepthSegments);
}

public readonly partial record struct CapsuleGeometryParameters
{
    /// <summary>The r186 <c>CapsuleGeometry</c> defaults.</summary>
    public static CapsuleGeometryParameters Default => new(1, 1, 4, 8, 1);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CapsuleGeometryParameters(float radius) => new(radius, 1, 4, 8, 1);

    /// <summary>R3F <c>args={[radius, height]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CapsuleGeometryParameters((float Radius, float Height) a) => new(a.Radius, a.Height, 4, 8, 1);

    /// <summary>R3F <c>args={[radius, height, capSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CapsuleGeometryParameters((float Radius, float Height, int CapSegments) a) => new(a.Radius, a.Height, a.CapSegments, 8, 1);

    /// <summary>R3F <c>args={[radius, height, capSegments, radialSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CapsuleGeometryParameters((float Radius, float Height, int CapSegments, int RadialSegments) a) => new(a.Radius, a.Height, a.CapSegments, a.RadialSegments, 1);

    /// <summary>R3F <c>args={[radius, height, capSegments, radialSegments, heightSegments]}</c>.</summary>
    public static implicit operator CapsuleGeometryParameters((float Radius, float Height, int CapSegments, int RadialSegments, int HeightSegments) a) => new(a.Radius, a.Height, a.CapSegments, a.RadialSegments, a.HeightSegments);
}

public readonly partial record struct CircleGeometryParameters
{
    /// <summary>The r186 <c>CircleGeometry</c> defaults.</summary>
    public static CircleGeometryParameters Default => new(1, 32, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CircleGeometryParameters(float radius) => new(radius, 32, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, segments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CircleGeometryParameters((float Radius, int Segments) a) => new(a.Radius, a.Segments, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, segments, thetaStart]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CircleGeometryParameters((float Radius, int Segments, float ThetaStart) a) => new(a.Radius, a.Segments, a.ThetaStart, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, segments, thetaStart, thetaLength]}</c>.</summary>
    public static implicit operator CircleGeometryParameters((float Radius, int Segments, float ThetaStart, float ThetaLength) a) => new(a.Radius, a.Segments, a.ThetaStart, a.ThetaLength);
}

public readonly partial record struct ConeGeometryParameters
{
    /// <summary>The r186 <c>ConeGeometry</c> defaults.</summary>
    public static ConeGeometryParameters Default => new(1, 1, 32, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator ConeGeometryParameters(float radius) => new(radius, 1, 32, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, height]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator ConeGeometryParameters((float Radius, float Height) a) => new(a.Radius, a.Height, 32, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, height, radialSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator ConeGeometryParameters((float Radius, float Height, int RadialSegments) a) => new(a.Radius, a.Height, a.RadialSegments, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, height, radialSegments, heightSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator ConeGeometryParameters((float Radius, float Height, int RadialSegments, int HeightSegments) a) => new(a.Radius, a.Height, a.RadialSegments, a.HeightSegments, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, height, radialSegments, heightSegments, openEnded]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator ConeGeometryParameters((float Radius, float Height, int RadialSegments, int HeightSegments, bool OpenEnded) a) => new(a.Radius, a.Height, a.RadialSegments, a.HeightSegments, a.OpenEnded, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, height, radialSegments, heightSegments, openEnded, thetaStart]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator ConeGeometryParameters((float Radius, float Height, int RadialSegments, int HeightSegments, bool OpenEnded, float ThetaStart) a) => new(a.Radius, a.Height, a.RadialSegments, a.HeightSegments, a.OpenEnded, a.ThetaStart, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength]}</c>.</summary>
    public static implicit operator ConeGeometryParameters((float Radius, float Height, int RadialSegments, int HeightSegments, bool OpenEnded, float ThetaStart, float ThetaLength) a) => new(a.Radius, a.Height, a.RadialSegments, a.HeightSegments, a.OpenEnded, a.ThetaStart, a.ThetaLength);
}

public readonly partial record struct CylinderGeometryParameters
{
    /// <summary>The r186 <c>CylinderGeometry</c> defaults.</summary>
    public static CylinderGeometryParameters Default => new(1, 1, 1, 32, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CylinderGeometryParameters(float radiusTop) => new(radiusTop, 1, 1, 32, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop, radiusBottom]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CylinderGeometryParameters((float RadiusTop, float RadiusBottom) a) => new(a.RadiusTop, a.RadiusBottom, 1, 32, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop, radiusBottom, height]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CylinderGeometryParameters((float RadiusTop, float RadiusBottom, float Height) a) => new(a.RadiusTop, a.RadiusBottom, a.Height, 32, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop, radiusBottom, height, radialSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CylinderGeometryParameters((float RadiusTop, float RadiusBottom, float Height, int RadialSegments) a) => new(a.RadiusTop, a.RadiusBottom, a.Height, a.RadialSegments, 1, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop, radiusBottom, height, radialSegments, heightSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CylinderGeometryParameters((float RadiusTop, float RadiusBottom, float Height, int RadialSegments, int HeightSegments) a) => new(a.RadiusTop, a.RadiusBottom, a.Height, a.RadialSegments, a.HeightSegments, false, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop, radiusBottom, height, radialSegments, heightSegments, openEnded]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CylinderGeometryParameters((float RadiusTop, float RadiusBottom, float Height, int RadialSegments, int HeightSegments, bool OpenEnded) a) => new(a.RadiusTop, a.RadiusBottom, a.Height, a.RadialSegments, a.HeightSegments, a.OpenEnded, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop, radiusBottom, height, radialSegments, heightSegments, openEnded, thetaStart]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator CylinderGeometryParameters((float RadiusTop, float RadiusBottom, float Height, int RadialSegments, int HeightSegments, bool OpenEnded, float ThetaStart) a) => new(a.RadiusTop, a.RadiusBottom, a.Height, a.RadialSegments, a.HeightSegments, a.OpenEnded, a.ThetaStart, MathF.PI * 2);

    /// <summary>R3F <c>args={[radiusTop, radiusBottom, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength]}</c>.</summary>
    public static implicit operator CylinderGeometryParameters((float RadiusTop, float RadiusBottom, float Height, int RadialSegments, int HeightSegments, bool OpenEnded, float ThetaStart, float ThetaLength) a) => new(a.RadiusTop, a.RadiusBottom, a.Height, a.RadialSegments, a.HeightSegments, a.OpenEnded, a.ThetaStart, a.ThetaLength);
}

public readonly partial record struct DodecahedronGeometryParameters
{
    /// <summary>The r186 <c>DodecahedronGeometry</c> defaults.</summary>
    public static DodecahedronGeometryParameters Default => new(1, 0);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator DodecahedronGeometryParameters(float radius) => new(radius, 0);

    /// <summary>R3F <c>args={[radius, detail]}</c>.</summary>
    public static implicit operator DodecahedronGeometryParameters((float Radius, int Detail) a) => new(a.Radius, a.Detail);
}

public readonly partial record struct IcosahedronGeometryParameters
{
    /// <summary>The r186 <c>IcosahedronGeometry</c> defaults.</summary>
    public static IcosahedronGeometryParameters Default => new(1, 0);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator IcosahedronGeometryParameters(float radius) => new(radius, 0);

    /// <summary>R3F <c>args={[radius, detail]}</c>.</summary>
    public static implicit operator IcosahedronGeometryParameters((float Radius, int Detail) a) => new(a.Radius, a.Detail);
}

public readonly partial record struct OctahedronGeometryParameters
{
    /// <summary>The r186 <c>OctahedronGeometry</c> defaults.</summary>
    public static OctahedronGeometryParameters Default => new(1, 0);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator OctahedronGeometryParameters(float radius) => new(radius, 0);

    /// <summary>R3F <c>args={[radius, detail]}</c>.</summary>
    public static implicit operator OctahedronGeometryParameters((float Radius, int Detail) a) => new(a.Radius, a.Detail);
}

public readonly partial record struct PlaneGeometryParameters
{
    /// <summary>The r186 <c>PlaneGeometry</c> defaults.</summary>
    public static PlaneGeometryParameters Default => new(1, 1, 1, 1);

    /// <summary>R3F <c>args={[width]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator PlaneGeometryParameters(float width) => new(width, 1, 1, 1);

    /// <summary>R3F <c>args={[width, height]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator PlaneGeometryParameters((float Width, float Height) a) => new(a.Width, a.Height, 1, 1);

    /// <summary>R3F <c>args={[width, height, widthSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator PlaneGeometryParameters((float Width, float Height, int WidthSegments) a) => new(a.Width, a.Height, a.WidthSegments, 1);

    /// <summary>R3F <c>args={[width, height, widthSegments, heightSegments]}</c>.</summary>
    public static implicit operator PlaneGeometryParameters((float Width, float Height, int WidthSegments, int HeightSegments) a) => new(a.Width, a.Height, a.WidthSegments, a.HeightSegments);
}

public readonly partial record struct PolyhedronGeometryParameters
{
    /// <summary>The r186 <c>PolyhedronGeometry</c> defaults.</summary>
    public static PolyhedronGeometryParameters Default => new([], [], 1, 0);

    /// <summary>R3F <c>args={[vertices, indices]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator PolyhedronGeometryParameters((float[] Vertices, int[] Indices) a) => new(a.Vertices, a.Indices, 1, 0);

    /// <summary>R3F <c>args={[vertices, indices, radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator PolyhedronGeometryParameters((float[] Vertices, int[] Indices, float Radius) a) => new(a.Vertices, a.Indices, a.Radius, 0);

    /// <summary>R3F <c>args={[vertices, indices, radius, detail]}</c>.</summary>
    public static implicit operator PolyhedronGeometryParameters((float[] Vertices, int[] Indices, float Radius, int Detail) a) => new(a.Vertices, a.Indices, a.Radius, a.Detail);
}

public readonly partial record struct RingGeometryParameters
{
    /// <summary>The r186 <c>RingGeometry</c> defaults.</summary>
    public static RingGeometryParameters Default => new(0.5f, 1, 32, 1, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[innerRadius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator RingGeometryParameters(float innerRadius) => new(innerRadius, 1, 32, 1, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[innerRadius, outerRadius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator RingGeometryParameters((float InnerRadius, float OuterRadius) a) => new(a.InnerRadius, a.OuterRadius, 32, 1, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[innerRadius, outerRadius, thetaSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator RingGeometryParameters((float InnerRadius, float OuterRadius, int ThetaSegments) a) => new(a.InnerRadius, a.OuterRadius, a.ThetaSegments, 1, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[innerRadius, outerRadius, thetaSegments, phiSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator RingGeometryParameters((float InnerRadius, float OuterRadius, int ThetaSegments, int PhiSegments) a) => new(a.InnerRadius, a.OuterRadius, a.ThetaSegments, a.PhiSegments, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[innerRadius, outerRadius, thetaSegments, phiSegments, thetaStart]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator RingGeometryParameters((float InnerRadius, float OuterRadius, int ThetaSegments, int PhiSegments, float ThetaStart) a) => new(a.InnerRadius, a.OuterRadius, a.ThetaSegments, a.PhiSegments, a.ThetaStart, MathF.PI * 2);

    /// <summary>R3F <c>args={[innerRadius, outerRadius, thetaSegments, phiSegments, thetaStart, thetaLength]}</c>.</summary>
    public static implicit operator RingGeometryParameters((float InnerRadius, float OuterRadius, int ThetaSegments, int PhiSegments, float ThetaStart, float ThetaLength) a) => new(a.InnerRadius, a.OuterRadius, a.ThetaSegments, a.PhiSegments, a.ThetaStart, a.ThetaLength);
}

public readonly partial record struct SphereGeometryParameters
{
    /// <summary>The r186 <c>SphereGeometry</c> defaults.</summary>
    public static SphereGeometryParameters Default => new(1, 32, 16, 0, MathF.PI * 2, 0, MathF.PI);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator SphereGeometryParameters(float radius) => new(radius, 32, 16, 0, MathF.PI * 2, 0, MathF.PI);

    /// <summary>R3F <c>args={[radius, widthSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator SphereGeometryParameters((float Radius, int WidthSegments) a) => new(a.Radius, a.WidthSegments, 16, 0, MathF.PI * 2, 0, MathF.PI);

    /// <summary>R3F <c>args={[radius, widthSegments, heightSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator SphereGeometryParameters((float Radius, int WidthSegments, int HeightSegments) a) => new(a.Radius, a.WidthSegments, a.HeightSegments, 0, MathF.PI * 2, 0, MathF.PI);

    /// <summary>R3F <c>args={[radius, widthSegments, heightSegments, phiStart]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator SphereGeometryParameters((float Radius, int WidthSegments, int HeightSegments, float PhiStart) a) => new(a.Radius, a.WidthSegments, a.HeightSegments, a.PhiStart, MathF.PI * 2, 0, MathF.PI);

    /// <summary>R3F <c>args={[radius, widthSegments, heightSegments, phiStart, phiLength]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator SphereGeometryParameters((float Radius, int WidthSegments, int HeightSegments, float PhiStart, float PhiLength) a) => new(a.Radius, a.WidthSegments, a.HeightSegments, a.PhiStart, a.PhiLength, 0, MathF.PI);

    /// <summary>R3F <c>args={[radius, widthSegments, heightSegments, phiStart, phiLength, thetaStart]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator SphereGeometryParameters((float Radius, int WidthSegments, int HeightSegments, float PhiStart, float PhiLength, float ThetaStart) a) => new(a.Radius, a.WidthSegments, a.HeightSegments, a.PhiStart, a.PhiLength, a.ThetaStart, MathF.PI);

    /// <summary>R3F <c>args={[radius, widthSegments, heightSegments, phiStart, phiLength, thetaStart, thetaLength]}</c>.</summary>
    public static implicit operator SphereGeometryParameters((float Radius, int WidthSegments, int HeightSegments, float PhiStart, float PhiLength, float ThetaStart, float ThetaLength) a) => new(a.Radius, a.WidthSegments, a.HeightSegments, a.PhiStart, a.PhiLength, a.ThetaStart, a.ThetaLength);
}

public readonly partial record struct TetrahedronGeometryParameters
{
    /// <summary>The r186 <c>TetrahedronGeometry</c> defaults.</summary>
    public static TetrahedronGeometryParameters Default => new(1, 0);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TetrahedronGeometryParameters(float radius) => new(radius, 0);

    /// <summary>R3F <c>args={[radius, detail]}</c>.</summary>
    public static implicit operator TetrahedronGeometryParameters((float Radius, int Detail) a) => new(a.Radius, a.Detail);
}

public readonly partial record struct TorusGeometryParameters
{
    /// <summary>The r186 <c>TorusGeometry</c> defaults.</summary>
    public static TorusGeometryParameters Default => new(1, 0.4f, 12, 48, MathF.PI * 2, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusGeometryParameters(float radius) => new(radius, 0.4f, 12, 48, MathF.PI * 2, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, tube]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusGeometryParameters((float Radius, float Tube) a) => new(a.Radius, a.Tube, 12, 48, MathF.PI * 2, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, tube, radialSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusGeometryParameters((float Radius, float Tube, int RadialSegments) a) => new(a.Radius, a.Tube, a.RadialSegments, 48, MathF.PI * 2, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, tube, radialSegments, tubularSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusGeometryParameters((float Radius, float Tube, int RadialSegments, int TubularSegments) a) => new(a.Radius, a.Tube, a.RadialSegments, a.TubularSegments, MathF.PI * 2, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, tube, radialSegments, tubularSegments, arc]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusGeometryParameters((float Radius, float Tube, int RadialSegments, int TubularSegments, float Arc) a) => new(a.Radius, a.Tube, a.RadialSegments, a.TubularSegments, a.Arc, 0, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, tube, radialSegments, tubularSegments, arc, thetaStart]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusGeometryParameters((float Radius, float Tube, int RadialSegments, int TubularSegments, float Arc, float ThetaStart) a) => new(a.Radius, a.Tube, a.RadialSegments, a.TubularSegments, a.Arc, a.ThetaStart, MathF.PI * 2);

    /// <summary>R3F <c>args={[radius, tube, radialSegments, tubularSegments, arc, thetaStart, thetaLength]}</c>.</summary>
    public static implicit operator TorusGeometryParameters((float Radius, float Tube, int RadialSegments, int TubularSegments, float Arc, float ThetaStart, float ThetaLength) a) => new(a.Radius, a.Tube, a.RadialSegments, a.TubularSegments, a.Arc, a.ThetaStart, a.ThetaLength);
}

public readonly partial record struct TorusKnotGeometryParameters
{
    /// <summary>The r186 <c>TorusKnotGeometry</c> defaults.</summary>
    public static TorusKnotGeometryParameters Default => new(1, 0.4f, 64, 8, 2, 3);

    /// <summary>R3F <c>args={[radius]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusKnotGeometryParameters(float radius) => new(radius, 0.4f, 64, 8, 2, 3);

    /// <summary>R3F <c>args={[radius, tube]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusKnotGeometryParameters((float Radius, float Tube) a) => new(a.Radius, a.Tube, 64, 8, 2, 3);

    /// <summary>R3F <c>args={[radius, tube, tubularSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusKnotGeometryParameters((float Radius, float Tube, int TubularSegments) a) => new(a.Radius, a.Tube, a.TubularSegments, 8, 2, 3);

    /// <summary>R3F <c>args={[radius, tube, tubularSegments, radialSegments]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusKnotGeometryParameters((float Radius, float Tube, int TubularSegments, int RadialSegments) a) => new(a.Radius, a.Tube, a.TubularSegments, a.RadialSegments, 2, 3);

    /// <summary>R3F <c>args={[radius, tube, tubularSegments, radialSegments, p]}</c>; the other parameters at their r186 defaults.</summary>
    public static implicit operator TorusKnotGeometryParameters((float Radius, float Tube, int TubularSegments, int RadialSegments, float P) a) => new(a.Radius, a.Tube, a.TubularSegments, a.RadialSegments, a.P, 3);

    /// <summary>R3F <c>args={[radius, tube, tubularSegments, radialSegments, p, q]}</c>.</summary>
    public static implicit operator TorusKnotGeometryParameters((float Radius, float Tube, int TubularSegments, int RadialSegments, float P, float Q) a) => new(a.Radius, a.Tube, a.TubularSegments, a.RadialSegments, a.P, a.Q);
}
