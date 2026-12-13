// Ported from three.js r186 (test/unit/src/cameras/OrthographicCamera.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing, isOrthographicCamera. Ravia additions: defaults, zoom, view offset.

using Xunit;

namespace Ravia.Three.Tests.Cameras;

public sealed class OrthographicCameraTests
{
    [Fact]
    public void Type() => Assert.Equal("OrthographicCamera", new OrthographicCamera().Type);

    [Fact]
    public void UpdateProjectionMatrix()
    {
        const float left = -1, right = 1, top = 1, bottom = -1, near = 1, far = 3;
        var cam = new OrthographicCamera(left, right, top, bottom, near, far);

        // updateProjectionMatrix is called in constructor
        Span<float> pMatrix = cam.ProjectionMatrix.Elements;

        Assert.Equal(2 / (right - left), pMatrix[0]);
        Assert.Equal(2 / (top - bottom), pMatrix[5]);
        Assert.Equal(-2 / (far - near), pMatrix[10]);
        Assert.Equal(-((right + left) / (right - left)), pMatrix[12]);
        Assert.Equal(-((top + bottom) / (top - bottom)), pMatrix[13]);
        Assert.Equal(-((far + near) / (far - near)), pMatrix[14]);
    }

    [Fact]
    public void Clone()
    {
        const float left = -1.5f, right = 1.5f, top = 1, bottom = -1, near = 0.1f, far = 42;
        var cam = new OrthographicCamera(left, right, top, bottom, near, far);
        OrthographicCamera clonedCam = cam.Clone();

        Assert.Equal(cam.Left, clonedCam.Left);
        Assert.Equal(cam.Right, clonedCam.Right);
        Assert.Equal(cam.Top, clonedCam.Top);
        Assert.Equal(cam.Bottom, clonedCam.Bottom);
        Assert.Equal(cam.Near, clonedCam.Near);
        Assert.Equal(cam.Far, clonedCam.Far);
        Assert.Equal(cam.Zoom, clonedCam.Zoom);
    }

    [Fact]
    public void DefaultsZoomAndViewOffset()
    {
        var cam = new OrthographicCamera();
        Assert.Equal((-1f, 1f, 1f, -1f, 0.1f, 2000f), (cam.Left, cam.Right, cam.Top, cam.Bottom, cam.Near, cam.Far));
        Assert.Equal(1, cam.Zoom);
        Assert.Null(cam.View);

        cam.Zoom = 2;
        cam.UpdateProjectionMatrix();
        Assert.Equal(2, cam.ProjectionMatrix.Elements[0], 6);
        Assert.Equal(2, cam.ProjectionMatrix.Elements[5], 6);

        // The right half of a 2:1 view.
        var half = new OrthographicCamera(-2, 2, 1, -1, 1, 10);
        half.SetViewOffset(800, 400, 400, 0, 400, 400);
        var expected = new OrthographicCamera(0, 2, 1, -1, 1, 10);
        Assert.Equal(expected.ProjectionMatrix, half.ProjectionMatrix);

        half.ClearViewOffset();
        Assert.False(half.View!.Value.Enabled);
        Assert.Equal(new OrthographicCamera(-2, 2, 1, -1, 1, 10).ProjectionMatrix, half.ProjectionMatrix);
        Assert.Equal(half.View, half.Clone().View);

        var fresh = new OrthographicCamera();
        fresh.ClearViewOffset();
        Assert.Null(fresh.View);
    }
}
