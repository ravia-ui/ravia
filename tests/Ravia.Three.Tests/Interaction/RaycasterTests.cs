using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class RaycasterTests
{
    [Fact]
    public void CameraRayAndStableTargets()
    {
        using var picker = new Raycaster();
        var camera = new PerspectiveCamera { Position = (0, 0, 5) };
        camera.UpdateMatrixWorld();
        picker.SetFromCamera(default, camera);
        var cube = new Mesh(new BoxGeometry());
        List<Intersection> hits = new(8);
        Assert.Same(hits, picker.IntersectObject(cube, true, hits));
        Assert.Equal(4.5f, hits[0].Distance);
        Assert.Equal(new Vector3(0, 0, .5f), hits[0].Point);
        Assert.Equal(new Vector2(.5f, .5f), hits[0].Uv);
        var clone = cube.Clone();
        picker.IntersectObject(clone, true, hits);
        Assert.Same(cube, hits[0].Object);
        Assert.Same(clone, hits[^1].Object);
    }
}
