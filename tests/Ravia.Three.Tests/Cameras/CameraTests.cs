// Ported from three.js r186 (test/unit/src/cameras/Camera.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing, isCamera. Ravia additions: defaults, GetWorldDirection, the view matrix
// refresh in UpdateMatrixWorld/UpdateWorldMatrix (with and without scale), Copy.

using Xunit;

namespace Ravia.Three.Tests.Cameras;

public sealed class CameraTests
{
    [Fact]
    public void Type() => Assert.Equal("Camera", new Camera().Type);

    [Fact]
    public void Clone()
    {
        var cam = new Camera();

        // fill the matrices with any nonsense values just to see if they get copied
        cam.MatrixWorldInverse.Set(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);
        cam.ProjectionMatrix.Set(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);

        Camera clonedCam = cam.Clone();

        Assert.Equal(cam.MatrixWorldInverse, clonedCam.MatrixWorldInverse);
        Assert.Equal(cam.ProjectionMatrix, clonedCam.ProjectionMatrix);
    }

    [Fact]
    public void LookAt()
    {
        var cam = new Camera();
        cam.LookAt(new Vector3(0, 1, -1));
        Assert.True(MathF.Abs((cam.Rotation.X * (180 / MathF.PI)) - 45) < 0.1f);
    }

    [Fact]
    public void Defaults()
    {
        var cam = new Camera();
        Assert.Equal(CoordinateSystem.WebGL, cam.CoordinateSystem);
        Assert.False(cam.ReversedDepth);
        Assert.Equal(new Matrix4(), cam.ProjectionMatrix);
        Assert.Equal(new Matrix4(), cam.ProjectionMatrixInverse);
        Assert.Equal(new Matrix4(), cam.MatrixWorldInverse);
    }

    [Fact]
    public void GetWorldDirectionLooksDownNegativeZ()
    {
        var cam = new Camera();
        Vector3 direction = default;
        cam.GetWorldDirection(ref direction);
        Assert.Equal(new Vector3(0, 0, -1), direction);

        cam.Position.Set(0, 0, 5);
        cam.LookAt(3, 0, 5);
        cam.GetWorldDirection(ref direction);
        Assert.Equal(1, direction.X, 5);
        Assert.Equal(0, direction.Y, 5);
        Assert.Equal(0, direction.Z, 5);
    }

    [Fact]
    public void MatrixWorldInverseIgnoresScale()
    {
        var parent = new Object3D();
        var cam = new Camera();
        parent.Add(cam);
        cam.Position.Set(1, 2, 3);
        cam.RotateY(0.5f);

        parent.UpdateMatrixWorld();
        Matrix4 expected = cam.MatrixWorld;
        expected.Invert();
        AssertNear(expected, cam.MatrixWorldInverse);

        // A scaled parent: the view matrix is the inverse of the unscaled world transform.
        parent.Scale.Set(2, 2, 2);
        cam.UpdateWorldMatrix(true, false);
        Vector3 position = default;
        Quaternion quaternion = new();
        Vector3 scale = default;
        cam.MatrixWorld.Decompose(ref position, ref quaternion, ref scale);
        Assert.Equal(2, scale.X, 5);
        expected.Compose(position, quaternion, new Vector3(1, 1, 1)).Invert();
        AssertNear(expected, cam.MatrixWorldInverse);
    }

    [Fact]
    public void CopyFromPlainObjectKeepsCameraState()
    {
        var cam = new Camera { CoordinateSystem = CoordinateSystem.WebGPU };
        cam.ProjectionMatrix.MakeScale(2, 2, 2);
        var source = new Object3D { Name = "plain" };
        cam.Copy(source);
        Assert.Equal("plain", cam.Name);
        Assert.Equal(CoordinateSystem.WebGPU, cam.CoordinateSystem);
        Assert.Equal(new Matrix4().MakeScale(2, 2, 2), cam.ProjectionMatrix);

        var target = new Camera();
        target.Copy(cam);
        Assert.Equal(CoordinateSystem.WebGPU, target.CoordinateSystem);
    }

    private static void AssertNear(in Matrix4 expected, in Matrix4 actual)
    {
        for (int i = 0; i < 16; i++)
        {
            Assert.True(MathF.Abs(expected.Elements[i] - actual.Elements[i]) < 1e-5f, $"element {i}: {expected.Elements[i]} vs {actual.Elements[i]}");
        }
    }
}
