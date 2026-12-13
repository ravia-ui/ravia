// Zero-GC guard (plan m10a test #8, AGENTS.md invariant 1) for the wave-2 math types: Color parsing/formatting,
// Box3/Sphere/Frustum/Ray hot paths must not allocate on the managed heap.

using Ravia.Testing;
using Xunit;

namespace Ravia.Three.Tests.Math;

[Collection(ColorManagementCollection.Name)]
public sealed class ZeroAllocationMathTests
{
    private static float _sink;

    [Fact]
    public void ColorAndBoundsHotPathsAllocateNothing()
    {
        Assert.True(ColorManagement.Enabled);

        Matrix4 transform = new();
        transform.Compose(new Vector3(1, 2, 3), new Quaternion().SetFromEuler(new Euler(0.3f, 0.2f, 0.1f)), new Vector3(2, 2, 2));
        Matrix4 projection = new();
        projection.MakePerspective(-1, 1, 1, -1, 1, 100);
        Vector3[] points = [new(1, 2, 3), new(-1, 0, 2), new(0, 4, -1)];

        ZeroGcAssert.AssertZeroAllocations(
            static () =>
            {
                Color c = new();
                c.SetStyle("hsl(120, 50%, 50%)");
                c.SetStyle("rgba(255, 128, 0, 1)");
                c.SetStyle("#ff8800");
                c.SetStyle("HotPink");
                Color named = "hotpink";
                Color hex = 0xFF69B4;
                c.SetHex(0x123456);
                Span<char> buffer = stackalloc char[6];
                named.GetHexString(buffer);
                HSL hsl = default;
                hex.GetHSL(ref hsl);
                c.LerpHSL(named, 0.5f);
                _sink = c.R + buffer[0] + hsl.H + hex.GetHex();
            },
            label: "Color.SetStyle/implicit/SetHex/GetHexString(Span)");

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                Box3 box = new();
                box.SetFromPoints(points).ApplyMatrix4(transform);

                Sphere sphere = new();
                sphere.SetFromPoints(points).ApplyMatrix4(transform);
                sphere.Union(new Sphere(new Vector3(5, 0, 0), 1));
                Box3 sphereBox = new();
                sphere.GetBoundingBox(ref sphereBox);
                box.GetBoundingSphere(ref sphere);

                Frustum frustum = new();
                frustum.SetFromProjectionMatrix(projection);
                bool visible = frustum.IntersectsSphere(sphere) && frustum.IntersectsBox(box);

                Ray ray = new(new Vector3(0, 0, 10), new Vector3(0, 0, -1));
                Vector3 hit = default;
                bool boxHit = ray.IntersectBox(box, ref hit);
                bool triHit = ray.IntersectTriangle(points[0], points[1], points[2], false, ref hit);
                bool triBox = box.IntersectsTriangle(new Triangle(points[0], points[1], points[2]));

                _sink = hit.X + (visible ? 1 : 0) + (boxHit ? 1 : 0) + (triHit ? 1 : 0) + (triBox ? 1 : 0);
            },
            label: "Box3/Sphere/Frustum/Ray hot paths");
    }
}
