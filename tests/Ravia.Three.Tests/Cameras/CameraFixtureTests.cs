// Data-driven checks of Fixtures/three-r186/cameras.json (plan m10a A17, must-fail #7): every camera variant
// (perspective default/75°/zoom/view offset, orthographic default/box+zoom/view offset) in both coordinate systems,
// positioned at (1, 2, 5) looking at (0, 0.5, 0) as tools/three-reference/dump-fixtures.mjs builds them.
// Projection, projection inverse, matrixWorld and matrixWorldInverse within 1e-5 (absolute up to magnitude 10,
// relative above: float32 vs three.js float64); frustum planes within 1e-5 (constants relative), except the far
// plane of perspective cameras at 5e-3 (float32 cancellation, see below); sphere intersection and containsPoint
// classifications exact; Vector3.Project NDC within 1e-4 relative; getEffectiveFOV/getFocalLength within 1e-4 relative.

using System.Text.Json;
using Xunit;
using static Ravia.Three.Tests.Core.RotationSyncTests;
using static Ravia.Three.Tests.Fixtures.FixtureLoader;

namespace Ravia.Three.Tests.Cameras;

public sealed class CameraFixtureTests
{
    private const float Tolerance = 1e-5f;

    [Fact]
    public void EveryCameraVariantMatchesThreeJs()
    {
        int count = 0, spheres = 0, points = 0;
        foreach (JsonElement record in Load("cameras").GetProperty("cameras").EnumerateArray())
        {
            string name = record.GetProperty("name").GetString()!;
            CoordinateSystem system = Enum.Parse<CoordinateSystem>(record.GetProperty("system").GetString()!);
            string context = $"{name}/{system}";

            Camera cam = Make(name);
            cam.CoordinateSystem = system;
            cam.Position.Set(1, 2, 5);
            cam.LookAt(0, 0.5f, 0);
            UpdateProjection(cam);
            cam.UpdateMatrixWorld();

            AssertNear(M16(record.GetProperty("projection")), cam.ProjectionMatrix, Tolerance, context + " projection");
            AssertNear(M16(record.GetProperty("projectionInverse")), cam.ProjectionMatrixInverse, Tolerance, context + " projectionInverse");
            AssertNear(M16(record.GetProperty("matrixWorld")), cam.MatrixWorld, Tolerance, context + " matrixWorld");
            AssertNear(M16(record.GetProperty("matrixWorldInverse")), cam.MatrixWorldInverse, Tolerance, context + " matrixWorldInverse");

            Matrix4 pv = new Matrix4().MultiplyMatrices(cam.ProjectionMatrix, cam.MatrixWorldInverse);
            Frustum frustum = new Frustum().SetFromProjectionMatrix(pv, system);
            int p = 0;
            foreach (JsonElement plane in record.GetProperty("planes").EnumerateArray())
            {
                // The far plane of a perspective camera is row 4 - row 3 of the view-projection matrix, which nearly cancel
                // (|m22| ≈ |m32|·(1 − 2n/f)); in float32 that loses ~4 digits for f/n = 20,000, so it is checked at 5e-3
                // (observed up to 1.5e-3 relative for the default camera; classifications above stay exact).
                float planeTolerance = p == 4 && cam is PerspectiveCamera ? 5e-3f : Tolerance;
                AssertNearScaled(V3(plane.GetProperty("normal")), frustum.Planes[p].Normal, planeTolerance, $"{context} plane {p} normal");
                double constant = plane.GetProperty("constant").GetDouble();
                Assert.True(
                    System.Math.Abs(constant - frustum.Planes[p].Constant) <= planeTolerance * System.Math.Max(1, System.Math.Abs(constant)),
                    $"{context} plane {p} constant: expected {constant}, got {frustum.Planes[p].Constant}");
                p++;
            }

            Assert.Equal(6, p);

            foreach (JsonElement s in record.GetProperty("spheres").EnumerateArray())
            {
                var sphere = new Sphere(V3(s.GetProperty("center")), F(s.GetProperty("radius")));
                Assert.True(s.GetProperty("intersects").GetBoolean() == frustum.IntersectsSphere(sphere), $"{context} sphere {Describe(s)}");
                spheres++;
            }

            foreach (JsonElement pt in record.GetProperty("points").EnumerateArray())
            {
                Vector3 point = V3(pt.GetProperty("p"));
                Assert.True(pt.GetProperty("contains").GetBoolean() == frustum.ContainsPoint(point), $"{context} point {Describe(pt)}");
                Vector3 ndc = point;
                ndc.Project(cam);
                Vector3 expected = V3(pt.GetProperty("ndc"));
                Assert.True(
                    Relative(expected.X, ndc.X) && Relative(expected.Y, ndc.Y) && Relative(expected.Z, ndc.Z),
                    $"{context} ndc of {point}: expected {expected}, got {ndc}");
                points++;
            }

            if (cam is PerspectiveCamera perspective)
            {
                Assert.True(Relative(record.GetProperty("effectiveFov").GetDouble(), perspective.GetEffectiveFOV()), $"{context} effectiveFov");
                Assert.True(Relative(record.GetProperty("focalLength").GetDouble(), perspective.GetFocalLength()), $"{context} focalLength");
            }
            else
            {
                Assert.Equal(JsonValueKind.Null, record.GetProperty("effectiveFov").ValueKind);
            }

            count++;
        }

        Assert.Equal(14, count);
        Assert.True(spheres > 0 && points > 0);
    }

    private static Camera Make(string name)
    {
        switch (name)
        {
            case "perspective-default":
                return new PerspectiveCamera();
            case "perspective-75":
                return new PerspectiveCamera(75, 16f / 9, 0.1f, 1000);
            case "perspective-zoom":
                return new PerspectiveCamera(60, 1.5f, 0.5f, 200) { Zoom = 2 };
            case "perspective-viewoffset":
                var pv = new PerspectiveCamera(50, 2, 0.1f, 100);
                pv.SetViewOffset(1920, 1080, 480, 270, 960, 540);
                return pv;
            case "orthographic-default":
                return new OrthographicCamera();
            case "orthographic-box":
                return new OrthographicCamera(-4, 4, 3, -3, 0.1f, 50) { Zoom = 1.5f };
            case "orthographic-viewoffset":
                var ov = new OrthographicCamera(-2, 2, 1, -1, 1, 10);
                ov.SetViewOffset(800, 400, 100, 50, 400, 200);
                return ov;
            default:
                throw new InvalidOperationException($"camera variant {name} has no C# replay");
        }
    }

    private static void UpdateProjection(Camera cam)
    {
        if (cam is PerspectiveCamera perspective)
        {
            perspective.UpdateProjectionMatrix();
        }
        else
        {
            ((OrthographicCamera)cam).UpdateProjectionMatrix();
        }
    }

    private static void AssertNearScaled(in Vector3 expected, in Vector3 actual, float tolerance, string context) =>
        Assert.True(
            MathF.Abs(expected.X - actual.X) <= tolerance && MathF.Abs(expected.Y - actual.Y) <= tolerance && MathF.Abs(expected.Z - actual.Z) <= tolerance,
            $"{context}: expected {expected}, got {actual}");

    private static bool Relative(double expected, double actual) =>
        System.Math.Abs(expected - actual) <= 1e-4 * System.Math.Max(1, System.Math.Abs(expected));
}
