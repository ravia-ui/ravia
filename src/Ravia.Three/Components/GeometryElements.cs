using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary><c>&lt;BoxGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;boxGeometry args={[…]} /&gt;</c>): a <see cref="THREE.BoxGeometry"/> for the enclosing mesh.</summary>
public sealed class BoxGeometry : GeometryElement<THREE.BoxGeometry, BoxGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.BoxGeometry Create(BoxGeometryParameters? args) =>
        args is { } p ? new THREE.BoxGeometry(p.Width, p.Height, p.Depth, p.WidthSegments, p.HeightSegments, p.DepthSegments) : new THREE.BoxGeometry();
}

/// <summary><c>&lt;CapsuleGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;capsuleGeometry args={[…]} /&gt;</c>): a <see cref="THREE.CapsuleGeometry"/> for the enclosing mesh.</summary>
public sealed class CapsuleGeometry : GeometryElement<THREE.CapsuleGeometry, CapsuleGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.CapsuleGeometry Create(CapsuleGeometryParameters? args) =>
        args is { } p ? new THREE.CapsuleGeometry(p.Radius, p.Height, p.CapSegments, p.RadialSegments, p.HeightSegments) : new THREE.CapsuleGeometry();
}

/// <summary><c>&lt;CircleGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;circleGeometry args={[…]} /&gt;</c>): a <see cref="THREE.CircleGeometry"/> for the enclosing mesh.</summary>
public sealed class CircleGeometry : GeometryElement<THREE.CircleGeometry, CircleGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.CircleGeometry Create(CircleGeometryParameters? args) =>
        args is { } p ? new THREE.CircleGeometry(p.Radius, p.Segments, p.ThetaStart, p.ThetaLength) : new THREE.CircleGeometry();
}

/// <summary><c>&lt;ConeGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;coneGeometry args={[…]} /&gt;</c>): a <see cref="THREE.ConeGeometry"/> for the enclosing mesh.</summary>
public sealed class ConeGeometry : GeometryElement<THREE.ConeGeometry, ConeGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.ConeGeometry Create(ConeGeometryParameters? args) =>
        args is { } p ? new THREE.ConeGeometry(p.Radius, p.Height, p.RadialSegments, p.HeightSegments, p.OpenEnded, p.ThetaStart, p.ThetaLength) : new THREE.ConeGeometry();
}

/// <summary><c>&lt;CylinderGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;cylinderGeometry args={[…]} /&gt;</c>): a <see cref="THREE.CylinderGeometry"/> for the enclosing mesh.</summary>
public sealed class CylinderGeometry : GeometryElement<THREE.CylinderGeometry, CylinderGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.CylinderGeometry Create(CylinderGeometryParameters? args) =>
        args is { } p ? new THREE.CylinderGeometry(p.RadiusTop, p.RadiusBottom, p.Height, p.RadialSegments, p.HeightSegments, p.OpenEnded, p.ThetaStart, p.ThetaLength) : new THREE.CylinderGeometry();
}

/// <summary><c>&lt;DodecahedronGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;dodecahedronGeometry args={[…]} /&gt;</c>): a <see cref="THREE.DodecahedronGeometry"/> for the enclosing mesh.</summary>
public sealed class DodecahedronGeometry : GeometryElement<THREE.DodecahedronGeometry, DodecahedronGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.DodecahedronGeometry Create(DodecahedronGeometryParameters? args) =>
        args is { } p ? new THREE.DodecahedronGeometry(p.Radius, p.Detail) : new THREE.DodecahedronGeometry();
}

/// <summary><c>&lt;IcosahedronGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;icosahedronGeometry args={[…]} /&gt;</c>): a <see cref="THREE.IcosahedronGeometry"/> for the enclosing mesh.</summary>
public sealed class IcosahedronGeometry : GeometryElement<THREE.IcosahedronGeometry, IcosahedronGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.IcosahedronGeometry Create(IcosahedronGeometryParameters? args) =>
        args is { } p ? new THREE.IcosahedronGeometry(p.Radius, p.Detail) : new THREE.IcosahedronGeometry();
}

/// <summary><c>&lt;OctahedronGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;octahedronGeometry args={[…]} /&gt;</c>): a <see cref="THREE.OctahedronGeometry"/> for the enclosing mesh.</summary>
public sealed class OctahedronGeometry : GeometryElement<THREE.OctahedronGeometry, OctahedronGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.OctahedronGeometry Create(OctahedronGeometryParameters? args) =>
        args is { } p ? new THREE.OctahedronGeometry(p.Radius, p.Detail) : new THREE.OctahedronGeometry();
}

/// <summary><c>&lt;PlaneGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;planeGeometry args={[…]} /&gt;</c>): a <see cref="THREE.PlaneGeometry"/> for the enclosing mesh.</summary>
public sealed class PlaneGeometry : GeometryElement<THREE.PlaneGeometry, PlaneGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.PlaneGeometry Create(PlaneGeometryParameters? args) =>
        args is { } p ? new THREE.PlaneGeometry(p.Width, p.Height, p.WidthSegments, p.HeightSegments) : new THREE.PlaneGeometry();
}

/// <summary><c>&lt;PolyhedronGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;polyhedronGeometry args={[…]} /&gt;</c>): a <see cref="THREE.PolyhedronGeometry"/> for the enclosing mesh.</summary>
public sealed class PolyhedronGeometry : GeometryElement<THREE.PolyhedronGeometry, PolyhedronGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.PolyhedronGeometry Create(PolyhedronGeometryParameters? args) =>
        args is { } p ? new THREE.PolyhedronGeometry(p.Vertices, p.Indices, p.Radius, p.Detail) : new THREE.PolyhedronGeometry();
}

/// <summary><c>&lt;RingGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;ringGeometry args={[…]} /&gt;</c>): a <see cref="THREE.RingGeometry"/> for the enclosing mesh.</summary>
public sealed class RingGeometry : GeometryElement<THREE.RingGeometry, RingGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.RingGeometry Create(RingGeometryParameters? args) =>
        args is { } p ? new THREE.RingGeometry(p.InnerRadius, p.OuterRadius, p.ThetaSegments, p.PhiSegments, p.ThetaStart, p.ThetaLength) : new THREE.RingGeometry();
}

/// <summary><c>&lt;SphereGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;sphereGeometry args={[…]} /&gt;</c>): a <see cref="THREE.SphereGeometry"/> for the enclosing mesh.</summary>
public sealed class SphereGeometry : GeometryElement<THREE.SphereGeometry, SphereGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.SphereGeometry Create(SphereGeometryParameters? args) =>
        args is { } p ? new THREE.SphereGeometry(p.Radius, p.WidthSegments, p.HeightSegments, p.PhiStart, p.PhiLength, p.ThetaStart, p.ThetaLength) : new THREE.SphereGeometry();
}

/// <summary><c>&lt;TetrahedronGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;tetrahedronGeometry args={[…]} /&gt;</c>): a <see cref="THREE.TetrahedronGeometry"/> for the enclosing mesh.</summary>
public sealed class TetrahedronGeometry : GeometryElement<THREE.TetrahedronGeometry, TetrahedronGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.TetrahedronGeometry Create(TetrahedronGeometryParameters? args) =>
        args is { } p ? new THREE.TetrahedronGeometry(p.Radius, p.Detail) : new THREE.TetrahedronGeometry();
}

/// <summary><c>&lt;TorusGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;torusGeometry args={[…]} /&gt;</c>): a <see cref="THREE.TorusGeometry"/> for the enclosing mesh.</summary>
public sealed class TorusGeometry : GeometryElement<THREE.TorusGeometry, TorusGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.TorusGeometry Create(TorusGeometryParameters? args) =>
        args is { } p ? new THREE.TorusGeometry(p.Radius, p.Tube, p.RadialSegments, p.TubularSegments, p.Arc, p.ThetaStart, p.ThetaLength) : new THREE.TorusGeometry();
}

/// <summary><c>&lt;TorusKnotGeometry Args="@(…)" /&gt;</c> (R3F <c>&lt;torusKnotGeometry args={[…]} /&gt;</c>): a <see cref="THREE.TorusKnotGeometry"/> for the enclosing mesh.</summary>
public sealed class TorusKnotGeometry : GeometryElement<THREE.TorusKnotGeometry, TorusKnotGeometryParameters>
{
    /// <inheritdoc />
    private protected override THREE.TorusKnotGeometry Create(TorusKnotGeometryParameters? args) =>
        args is { } p ? new THREE.TorusKnotGeometry(p.Radius, p.Tube, p.TubularSegments, p.RadialSegments, p.P, p.Q) : new THREE.TorusKnotGeometry();
}
