using Xunit;

namespace Ravia.Three.Tests.Geometries;

/// <summary>
/// F1c C2: every implicit conversion into a <c>…GeometryParameters</c> record (the declarative <c>Args</c> attribute) equals
/// what the geometry's own constructor produces from the same leading arguments, so the r186 defaults it fills in come
/// from one place.
/// </summary>
public sealed class GeometryParameterConversionTests
{
    private static readonly float[] s_vertices = [1, 1, 1, -1, -1, 1, -1, 1, -1, 1, -1, -1];
    private static readonly int[] s_indices = [2, 1, 0, 0, 3, 2, 1, 3, 0, 2, 3, 1];

    [Fact]
    public void BoxGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new BoxGeometry().Parameters, BoxGeometryParameters.Default);
        Assert.Equal(new BoxGeometry(0.75f).Parameters, (BoxGeometryParameters)0.75f);
        Assert.Equal(new BoxGeometry(0.75f, 1.0f).Parameters, (BoxGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new BoxGeometry(0.75f, 1.0f, 1.25f).Parameters, (BoxGeometryParameters)(0.75f, 1.0f, 1.25f));
        Assert.Equal(new BoxGeometry(0.75f, 1.0f, 1.25f, 6).Parameters, (BoxGeometryParameters)(0.75f, 1.0f, 1.25f, 6));
        Assert.Equal(new BoxGeometry(0.75f, 1.0f, 1.25f, 6, 7).Parameters, (BoxGeometryParameters)(0.75f, 1.0f, 1.25f, 6, 7));
        Assert.Equal(new BoxGeometry(0.75f, 1.0f, 1.25f, 6, 7, 8).Parameters, (BoxGeometryParameters)(0.75f, 1.0f, 1.25f, 6, 7, 8));
    }

    [Fact]
    public void CapsuleGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new CapsuleGeometry().Parameters, CapsuleGeometryParameters.Default);
        Assert.Equal(new CapsuleGeometry(0.75f).Parameters, (CapsuleGeometryParameters)0.75f);
        Assert.Equal(new CapsuleGeometry(0.75f, 1.0f).Parameters, (CapsuleGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new CapsuleGeometry(0.75f, 1.0f, 5).Parameters, (CapsuleGeometryParameters)(0.75f, 1.0f, 5));
        Assert.Equal(new CapsuleGeometry(0.75f, 1.0f, 5, 6).Parameters, (CapsuleGeometryParameters)(0.75f, 1.0f, 5, 6));
        Assert.Equal(new CapsuleGeometry(0.75f, 1.0f, 5, 6, 7).Parameters, (CapsuleGeometryParameters)(0.75f, 1.0f, 5, 6, 7));
    }

    [Fact]
    public void CircleGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new CircleGeometry().Parameters, CircleGeometryParameters.Default);
        Assert.Equal(new CircleGeometry(0.75f).Parameters, (CircleGeometryParameters)0.75f);
        Assert.Equal(new CircleGeometry(0.75f, 4).Parameters, (CircleGeometryParameters)(0.75f, 4));
        Assert.Equal(new CircleGeometry(0.75f, 4, 1.25f).Parameters, (CircleGeometryParameters)(0.75f, 4, 1.25f));
        Assert.Equal(new CircleGeometry(0.75f, 4, 1.25f, 1.5f).Parameters, (CircleGeometryParameters)(0.75f, 4, 1.25f, 1.5f));
    }

    [Fact]
    public void ConeGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new ConeGeometry().Parameters, ConeGeometryParameters.Default);
        Assert.Equal(new ConeGeometry(0.75f).Parameters, (ConeGeometryParameters)0.75f);
        Assert.Equal(new ConeGeometry(0.75f, 1.0f).Parameters, (ConeGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new ConeGeometry(0.75f, 1.0f, 5).Parameters, (ConeGeometryParameters)(0.75f, 1.0f, 5));
        Assert.Equal(new ConeGeometry(0.75f, 1.0f, 5, 6).Parameters, (ConeGeometryParameters)(0.75f, 1.0f, 5, 6));
        Assert.Equal(new ConeGeometry(0.75f, 1.0f, 5, 6, true).Parameters, (ConeGeometryParameters)(0.75f, 1.0f, 5, 6, true));
        Assert.Equal(new ConeGeometry(0.75f, 1.0f, 5, 6, true, 2.0f).Parameters, (ConeGeometryParameters)(0.75f, 1.0f, 5, 6, true, 2.0f));
        Assert.Equal(new ConeGeometry(0.75f, 1.0f, 5, 6, true, 2.0f, 2.25f).Parameters, (ConeGeometryParameters)(0.75f, 1.0f, 5, 6, true, 2.0f, 2.25f));
    }

    [Fact]
    public void CylinderGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new CylinderGeometry().Parameters, CylinderGeometryParameters.Default);
        Assert.Equal(new CylinderGeometry(0.75f).Parameters, (CylinderGeometryParameters)0.75f);
        Assert.Equal(new CylinderGeometry(0.75f, 1.0f).Parameters, (CylinderGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new CylinderGeometry(0.75f, 1.0f, 1.25f).Parameters, (CylinderGeometryParameters)(0.75f, 1.0f, 1.25f));
        Assert.Equal(new CylinderGeometry(0.75f, 1.0f, 1.25f, 6).Parameters, (CylinderGeometryParameters)(0.75f, 1.0f, 1.25f, 6));
        Assert.Equal(new CylinderGeometry(0.75f, 1.0f, 1.25f, 6, 7).Parameters, (CylinderGeometryParameters)(0.75f, 1.0f, 1.25f, 6, 7));
        Assert.Equal(new CylinderGeometry(0.75f, 1.0f, 1.25f, 6, 7, true).Parameters, (CylinderGeometryParameters)(0.75f, 1.0f, 1.25f, 6, 7, true));
        Assert.Equal(new CylinderGeometry(0.75f, 1.0f, 1.25f, 6, 7, true, 2.25f).Parameters, (CylinderGeometryParameters)(0.75f, 1.0f, 1.25f, 6, 7, true, 2.25f));
        Assert.Equal(new CylinderGeometry(0.75f, 1.0f, 1.25f, 6, 7, true, 2.25f, 2.5f).Parameters, (CylinderGeometryParameters)(0.75f, 1.0f, 1.25f, 6, 7, true, 2.25f, 2.5f));
    }

    [Fact]
    public void DodecahedronGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new DodecahedronGeometry().Parameters, DodecahedronGeometryParameters.Default);
        Assert.Equal(new DodecahedronGeometry(0.75f).Parameters, (DodecahedronGeometryParameters)0.75f);
        Assert.Equal(new DodecahedronGeometry(0.75f, 4).Parameters, (DodecahedronGeometryParameters)(0.75f, 4));
    }

    [Fact]
    public void IcosahedronGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new IcosahedronGeometry().Parameters, IcosahedronGeometryParameters.Default);
        Assert.Equal(new IcosahedronGeometry(0.75f).Parameters, (IcosahedronGeometryParameters)0.75f);
        Assert.Equal(new IcosahedronGeometry(0.75f, 4).Parameters, (IcosahedronGeometryParameters)(0.75f, 4));
    }

    [Fact]
    public void OctahedronGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new OctahedronGeometry().Parameters, OctahedronGeometryParameters.Default);
        Assert.Equal(new OctahedronGeometry(0.75f).Parameters, (OctahedronGeometryParameters)0.75f);
        Assert.Equal(new OctahedronGeometry(0.75f, 4).Parameters, (OctahedronGeometryParameters)(0.75f, 4));
    }

    [Fact]
    public void PlaneGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new PlaneGeometry().Parameters, PlaneGeometryParameters.Default);
        Assert.Equal(new PlaneGeometry(0.75f).Parameters, (PlaneGeometryParameters)0.75f);
        Assert.Equal(new PlaneGeometry(0.75f, 1.0f).Parameters, (PlaneGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new PlaneGeometry(0.75f, 1.0f, 5).Parameters, (PlaneGeometryParameters)(0.75f, 1.0f, 5));
        Assert.Equal(new PlaneGeometry(0.75f, 1.0f, 5, 6).Parameters, (PlaneGeometryParameters)(0.75f, 1.0f, 5, 6));
    }

    [Fact]
    public void PolyhedronGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new PolyhedronGeometry(s_vertices, s_indices).Parameters, (PolyhedronGeometryParameters)(s_vertices, s_indices));
        Assert.Equal(new PolyhedronGeometry(s_vertices, s_indices, 1.25f).Parameters, (PolyhedronGeometryParameters)(s_vertices, s_indices, 1.25f));
        Assert.Equal(new PolyhedronGeometry(s_vertices, s_indices, 1.25f, 6).Parameters, (PolyhedronGeometryParameters)(s_vertices, s_indices, 1.25f, 6));
    }

    [Fact]
    public void RingGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new RingGeometry().Parameters, RingGeometryParameters.Default);
        Assert.Equal(new RingGeometry(0.75f).Parameters, (RingGeometryParameters)0.75f);
        Assert.Equal(new RingGeometry(0.75f, 1.0f).Parameters, (RingGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new RingGeometry(0.75f, 1.0f, 5).Parameters, (RingGeometryParameters)(0.75f, 1.0f, 5));
        Assert.Equal(new RingGeometry(0.75f, 1.0f, 5, 6).Parameters, (RingGeometryParameters)(0.75f, 1.0f, 5, 6));
        Assert.Equal(new RingGeometry(0.75f, 1.0f, 5, 6, 1.75f).Parameters, (RingGeometryParameters)(0.75f, 1.0f, 5, 6, 1.75f));
        Assert.Equal(new RingGeometry(0.75f, 1.0f, 5, 6, 1.75f, 2.0f).Parameters, (RingGeometryParameters)(0.75f, 1.0f, 5, 6, 1.75f, 2.0f));
    }

    [Fact]
    public void SphereGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new SphereGeometry().Parameters, SphereGeometryParameters.Default);
        Assert.Equal(new SphereGeometry(0.75f).Parameters, (SphereGeometryParameters)0.75f);
        Assert.Equal(new SphereGeometry(0.75f, 4).Parameters, (SphereGeometryParameters)(0.75f, 4));
        Assert.Equal(new SphereGeometry(0.75f, 4, 5).Parameters, (SphereGeometryParameters)(0.75f, 4, 5));
        Assert.Equal(new SphereGeometry(0.75f, 4, 5, 1.5f).Parameters, (SphereGeometryParameters)(0.75f, 4, 5, 1.5f));
        Assert.Equal(new SphereGeometry(0.75f, 4, 5, 1.5f, 1.75f).Parameters, (SphereGeometryParameters)(0.75f, 4, 5, 1.5f, 1.75f));
        Assert.Equal(new SphereGeometry(0.75f, 4, 5, 1.5f, 1.75f, 2.0f).Parameters, (SphereGeometryParameters)(0.75f, 4, 5, 1.5f, 1.75f, 2.0f));
        Assert.Equal(new SphereGeometry(0.75f, 4, 5, 1.5f, 1.75f, 2.0f, 2.25f).Parameters, (SphereGeometryParameters)(0.75f, 4, 5, 1.5f, 1.75f, 2.0f, 2.25f));
    }

    [Fact]
    public void TetrahedronGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new TetrahedronGeometry().Parameters, TetrahedronGeometryParameters.Default);
        Assert.Equal(new TetrahedronGeometry(0.75f).Parameters, (TetrahedronGeometryParameters)0.75f);
        Assert.Equal(new TetrahedronGeometry(0.75f, 4).Parameters, (TetrahedronGeometryParameters)(0.75f, 4));
    }

    [Fact]
    public void TorusGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new TorusGeometry().Parameters, TorusGeometryParameters.Default);
        Assert.Equal(new TorusGeometry(0.75f).Parameters, (TorusGeometryParameters)0.75f);
        Assert.Equal(new TorusGeometry(0.75f, 1.0f).Parameters, (TorusGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new TorusGeometry(0.75f, 1.0f, 5).Parameters, (TorusGeometryParameters)(0.75f, 1.0f, 5));
        Assert.Equal(new TorusGeometry(0.75f, 1.0f, 5, 6).Parameters, (TorusGeometryParameters)(0.75f, 1.0f, 5, 6));
        Assert.Equal(new TorusGeometry(0.75f, 1.0f, 5, 6, 1.75f).Parameters, (TorusGeometryParameters)(0.75f, 1.0f, 5, 6, 1.75f));
        Assert.Equal(new TorusGeometry(0.75f, 1.0f, 5, 6, 1.75f, 2.0f).Parameters, (TorusGeometryParameters)(0.75f, 1.0f, 5, 6, 1.75f, 2.0f));
        Assert.Equal(new TorusGeometry(0.75f, 1.0f, 5, 6, 1.75f, 2.0f, 2.25f).Parameters, (TorusGeometryParameters)(0.75f, 1.0f, 5, 6, 1.75f, 2.0f, 2.25f));
    }

    [Fact]
    public void TorusKnotGeometry_ConversionsMatchTheConstructor()
    {
        Assert.Equal(new TorusKnotGeometry().Parameters, TorusKnotGeometryParameters.Default);
        Assert.Equal(new TorusKnotGeometry(0.75f).Parameters, (TorusKnotGeometryParameters)0.75f);
        Assert.Equal(new TorusKnotGeometry(0.75f, 1.0f).Parameters, (TorusKnotGeometryParameters)(0.75f, 1.0f));
        Assert.Equal(new TorusKnotGeometry(0.75f, 1.0f, 5).Parameters, (TorusKnotGeometryParameters)(0.75f, 1.0f, 5));
        Assert.Equal(new TorusKnotGeometry(0.75f, 1.0f, 5, 6).Parameters, (TorusKnotGeometryParameters)(0.75f, 1.0f, 5, 6));
        Assert.Equal(new TorusKnotGeometry(0.75f, 1.0f, 5, 6, 1.75f).Parameters, (TorusKnotGeometryParameters)(0.75f, 1.0f, 5, 6, 1.75f));
        Assert.Equal(new TorusKnotGeometry(0.75f, 1.0f, 5, 6, 1.75f, 2.0f).Parameters, (TorusKnotGeometryParameters)(0.75f, 1.0f, 5, 6, 1.75f, 2.0f));
    }
}
