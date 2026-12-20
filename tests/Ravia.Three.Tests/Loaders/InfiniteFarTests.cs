using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class InfiniteFarTests
{
    [Theory]
    [InlineData(CoordinateSystem.WebGL, false, -1f, -2f)]
    [InlineData(CoordinateSystem.WebGPU, false, -1f, -1f)]
    [InlineData(CoordinateSystem.WebGL, true, 0f, 1f)]
    [InlineData(CoordinateSystem.WebGPU, true, 0f, 1f)]
    public void LimitAndFrustum(CoordinateSystem system, bool reversed, float c, float d)
    {
        Matrix4 projection = new();
        projection.MakePerspective(-1, 1, 1, -1, 1, float.PositiveInfinity, system, reversed);
        Assert.Equal(c, projection.Elements[10]);
        Assert.Equal(d, projection.Elements[14]);
        Frustum frustum = new();
        frustum.SetFromProjectionMatrix(projection, system, reversed);
        Assert.True(frustum.ContainsPoint(new Vector3(0, 0, -1000000)));
        Assert.False(frustum.ContainsPoint(new Vector3(0, 0, -0.5f)));
        Assert.True(float.IsFinite(frustum.Planes[4].Constant));
        var camera = new PerspectiveCamera(90, 1, 1, float.PositiveInfinity) { CoordinateSystem = system };
        var clone = camera.Clone();
        clone.ReversedDepth = reversed;
        clone.UpdateProjectionMatrix();
        Assert.Equal(c, clone.ProjectionMatrix.Elements[10]);
        Assert.Equal(d, clone.ProjectionMatrix.Elements[14]);
        for (int i = 0; i < 16; i++) Assert.True(float.IsFinite(clone.ProjectionMatrixInverse.Elements[i]));
        clone.Far = 100;
        clone.UpdateProjectionMatrix();
        frustum.SetFromProjectionMatrix(clone.ProjectionMatrix, system, reversed);
        Assert.True(frustum.ContainsPoint(new Vector3(0, 0, -50)));
        Assert.False(frustum.ContainsPoint(new Vector3(0, 0, -150)));
        projection.Invert();
        for (int i = 0; i < 16; i++) Assert.True(float.IsFinite(projection.Elements[i]));
    }
}
