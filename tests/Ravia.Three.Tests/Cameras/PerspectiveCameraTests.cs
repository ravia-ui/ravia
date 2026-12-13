// Ported from three.js r186 (test/unit/src/cameras/PerspectiveCamera.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing, isPerspectiveCamera. Ravia additions (values computed with three.js
// r186 formulas): defaults, focal length round trip, film size, effective FOV, view bounds/size, view offset.

using Xunit;

namespace Ravia.Three.Tests.Cameras;

public sealed class PerspectiveCameraTests
{
    [Fact]
    public void Type() => Assert.Equal("PerspectiveCamera", new PerspectiveCamera().Type);

    [Fact]
    public void UpdateProjectionMatrix()
    {
        var cam = new PerspectiveCamera(75, 16f / 9, 0.1f, 300.0f);

        // updateProjectionMatrix is called in constructor; reference computed via glMatrix.perspective
        Matrix4 reference = new Matrix4().Set(
            0.7330642938613892f, 0, 0, 0,
            0, 1.3032253980636597f, 0, 0,
            0, 0, -1.000666856765747f, -0.2000666856765747f,
            0, 0, -1, 0);

        Assert.True(MatrixEquals4(reference, cam.ProjectionMatrix, 0.000001f));
    }

    [Fact]
    public void Clone()
    {
        const float near = 1, far = 3, aspect = 16f / 9, fov = 90;
        var cam = new PerspectiveCamera(fov, aspect, near, far);
        PerspectiveCamera clonedCam = cam.Clone();

        Assert.Equal(cam.Fov, clonedCam.Fov);
        Assert.Equal(cam.Aspect, clonedCam.Aspect);
        Assert.Equal(cam.Near, clonedCam.Near);
        Assert.Equal(cam.Far, clonedCam.Far);
        Assert.Equal(cam.Zoom, clonedCam.Zoom);
        Assert.Equal(cam.ProjectionMatrix, clonedCam.ProjectionMatrix);
    }

    [Fact]
    public void Defaults()
    {
        var cam = new PerspectiveCamera();
        Assert.Equal(50, cam.Fov);
        Assert.Equal(1, cam.Aspect);
        Assert.Equal(0.1f, cam.Near);
        Assert.Equal(2000, cam.Far);
        Assert.Equal(1, cam.Zoom);
        Assert.Equal(10, cam.Focus);
        Assert.Equal(35, cam.FilmGauge);
        Assert.Equal(0, cam.FilmOffset);
        Assert.Null(cam.View);
    }

    [Fact]
    public void FocalLengthAndFilm()
    {
        var cam = new PerspectiveCamera(50, 2);
        Assert.Equal(35, cam.GetFilmWidth());
        Assert.Equal(17.5f, cam.GetFilmHeight());

        cam.SetFocalLength(50);
        Assert.Equal(50, cam.GetFocalLength(), 3);
        Assert.Equal(2 * MathF.Atan(17.5f / 100) * 180 / MathF.PI, cam.Fov, 4);

        var tall = new PerspectiveCamera(50, 0.5f);
        Assert.Equal(17.5f, tall.GetFilmWidth());
        Assert.Equal(35, tall.GetFilmHeight());

        cam.Fov = 60;
        cam.Zoom = 2;
        float expected = 2 * MathF.Atan(MathF.Tan(MathF.PI / 6) / 2) * 180 / MathF.PI;
        Assert.Equal(expected, cam.GetEffectiveFOV(), 4);
    }

    [Fact]
    public void ViewBoundsAndSize()
    {
        var cam = new PerspectiveCamera(90, 2, 0.1f, 100);
        Vector2 min = default, max = default, size = default;
        cam.GetViewBounds(10, ref min, ref max);

        // tan(45°) = 1: at distance 10 the half height is 10 and the half width 20.
        Assert.Equal(-20, min.X, 3);
        Assert.Equal(-10, min.Y, 3);
        Assert.Equal(20, max.X, 3);
        Assert.Equal(10, max.Y, 3);

        cam.GetViewSize(10, ref size);
        Assert.Equal(40, size.X, 3);
        Assert.Equal(20, size.Y, 3);
    }

    [Fact]
    public void ViewOffsetAndFilmOffset()
    {
        var cam = new PerspectiveCamera(50, 1, 0.1f, 100);
        Matrix4 full = cam.ProjectionMatrix;

        cam.SetViewOffset(1920, 1080, 0, 0, 1920, 1080);
        Assert.Equal(1920f / 1080, cam.Aspect);
        Assert.Equal(new CameraView(true, 1920, 1080, 0, 0, 1920, 1080), cam.View);
        var reference = new PerspectiveCamera(50, 1920f / 1080, 0.1f, 100);
        Assert.True(MatrixEquals4(reference.ProjectionMatrix, cam.ProjectionMatrix, 1e-6f));

        cam.SetViewOffset(1920, 1080, 960, 0, 960, 1080);
        Assert.False(MatrixEquals4(reference.ProjectionMatrix, cam.ProjectionMatrix, 1e-6f));

        cam.ClearViewOffset();
        Assert.False(cam.View!.Value.Enabled);
        Assert.True(MatrixEquals4(reference.ProjectionMatrix, cam.ProjectionMatrix, 1e-6f));

        var fresh = new PerspectiveCamera(50, 1, 0.1f, 100);
        fresh.ClearViewOffset();
        Assert.Null(fresh.View);
        Assert.Equal(full, fresh.ProjectionMatrix);

        fresh.FilmOffset = 5;
        fresh.UpdateProjectionMatrix();
        Assert.NotEqual(full, fresh.ProjectionMatrix);

        PerspectiveCamera copy = cam.Clone();
        Assert.Equal(cam.View, copy.View);
    }

    private static bool MatrixEquals4(in Matrix4 a, in Matrix4 b, float tolerance)
    {
        for (int i = 0; i < 16; i++)
        {
            if (MathF.Abs(a.Elements[i] - b.Elements[i]) > tolerance)
            {
                return false;
            }
        }

        return true;
    }
}
