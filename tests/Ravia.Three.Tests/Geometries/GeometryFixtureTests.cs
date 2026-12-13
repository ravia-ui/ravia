// Data-driven checks of Fixtures/three-r186/geometries.json (plan m10a A13/A17, must-fail #6): each of the 15
// primitives with default and custom arguments (plus PolyhedronGeometry with explicit data) is constructed with the
// same arguments as tools/three-reference/dump-fixtures.mjs and must match three.js r186: identical index (or none)
// and groups, position/normal/uv of identical length within 1e-5 absolute, equal parameters (float parameters within
// float32 rounding of the three.js doubles), bounding sphere and box within 1e-5.
// The `ops` section is checked by GeometryOpsFixtureTests.

using System.Text.Json;
using Xunit;
using static Ravia.Three.Tests.Fixtures.FixtureLoader;

namespace Ravia.Three.Tests.Geometries;

public sealed class GeometryFixtureTests
{
    private const float Tolerance = 1e-5f;

    [Fact]
    public void EveryPrimitiveMatchesThreeJs()
    {
        int count = 0;
        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement record in Load("geometries").GetProperty("geometries").EnumerateArray())
        {
            string type = record.GetProperty("type").GetString()!;
            string context = type + "/" + record.GetProperty("label").GetString();
            JsonElement args = record.GetProperty("args");

            (BufferGeometry geometry, (string Name, double Value)[] parameters) = Make(type, args);
            Assert.Equal(type, geometry.Type);
            AssertParameters(record.GetProperty("parameters"), parameters, context);

            AssertIndex(record.GetProperty("index"), geometry.Index, context);
            AssertGroups(record.GetProperty("groups"), geometry.Groups, context);
            AssertAttribute(record.GetProperty("position"), geometry.GetAttribute("position"), 3, context + " position");
            AssertAttribute(record.GetProperty("normal"), geometry.GetAttribute("normal"), 3, context + " normal");
            AssertAttribute(record.GetProperty("uv"), geometry.GetAttribute("uv"), 2, context + " uv");

            geometry.ComputeBoundingSphere();
            geometry.ComputeBoundingBox();
            JsonElement sphere = record.GetProperty("boundingSphere");
            AssertNear(V3(sphere.GetProperty("center")), geometry.BoundingSphere!.Value.Center, context + " sphere center");
            AssertNear(sphere.GetProperty("radius").GetDouble(), geometry.BoundingSphere!.Value.Radius, context + " sphere radius");
            JsonElement box = record.GetProperty("boundingBox");
            AssertNear(V3(box.GetProperty("min")), geometry.BoundingBox!.Value.Min, context + " box min");
            AssertNear(V3(box.GetProperty("max")), geometry.BoundingBox!.Value.Max, context + " box max");

            types.Add(type);
            count++;
        }

        Assert.Equal(15, types.Count);
        Assert.Equal(29, count);
    }

    private static (BufferGeometry Geometry, (string Name, double Value)[] Parameters) Make(string type, JsonElement args)
    {
        int n = args.GetArrayLength();
        float A(int i, float fallback) => i < n ? F(args[i]) : fallback;
        int I(int i, int fallback) => i < n ? args[i].GetInt32() : fallback;
        bool B(int i, bool fallback) => i < n ? args[i].GetBoolean() : fallback;
        const float Tau = MathF.PI * 2;

        switch (type)
        {
            case "BoxGeometry":
                {
                    var g = new BoxGeometry(A(0, 1), A(1, 1), A(2, 1), I(3, 1), I(4, 1), I(5, 1));
                    BoxGeometryParameters p = g.Parameters;
                    return (g, [("width", p.Width), ("height", p.Height), ("depth", p.Depth), ("widthSegments", p.WidthSegments), ("heightSegments", p.HeightSegments), ("depthSegments", p.DepthSegments)]);
                }

            case "PlaneGeometry":
                {
                    var g = new PlaneGeometry(A(0, 1), A(1, 1), I(2, 1), I(3, 1));
                    PlaneGeometryParameters p = g.Parameters;
                    return (g, [("width", p.Width), ("height", p.Height), ("widthSegments", p.WidthSegments), ("heightSegments", p.HeightSegments)]);
                }

            case "SphereGeometry":
                {
                    var g = new SphereGeometry(A(0, 1), I(1, 32), I(2, 16), A(3, 0), A(4, Tau), A(5, 0), A(6, MathF.PI));
                    SphereGeometryParameters p = g.Parameters;
                    return (g, [("radius", p.Radius), ("widthSegments", p.WidthSegments), ("heightSegments", p.HeightSegments), ("phiStart", p.PhiStart), ("phiLength", p.PhiLength), ("thetaStart", p.ThetaStart), ("thetaLength", p.ThetaLength)]);
                }

            case "CylinderGeometry":
                {
                    var g = new CylinderGeometry(A(0, 1), A(1, 1), A(2, 1), I(3, 32), I(4, 1), B(5, false), A(6, 0), A(7, Tau));
                    CylinderGeometryParameters p = g.Parameters;
                    return (g, [("radiusTop", p.RadiusTop), ("radiusBottom", p.RadiusBottom), ("height", p.Height), ("radialSegments", p.RadialSegments), ("heightSegments", p.HeightSegments), ("openEnded", p.OpenEnded ? 1 : 0), ("thetaStart", p.ThetaStart), ("thetaLength", p.ThetaLength)]);
                }

            case "ConeGeometry":
                {
                    var g = new ConeGeometry(A(0, 1), A(1, 1), I(2, 32), I(3, 1), B(4, false), A(5, 0), A(6, Tau));
                    ConeGeometryParameters p = g.Parameters;
                    return (g, [("radius", p.Radius), ("height", p.Height), ("radialSegments", p.RadialSegments), ("heightSegments", p.HeightSegments), ("openEnded", p.OpenEnded ? 1 : 0), ("thetaStart", p.ThetaStart), ("thetaLength", p.ThetaLength)]);
                }

            case "CircleGeometry":
                {
                    var g = new CircleGeometry(A(0, 1), I(1, 32), A(2, 0), A(3, Tau));
                    CircleGeometryParameters p = g.Parameters;
                    return (g, [("radius", p.Radius), ("segments", p.Segments), ("thetaStart", p.ThetaStart), ("thetaLength", p.ThetaLength)]);
                }

            case "RingGeometry":
                {
                    var g = new RingGeometry(A(0, 0.5f), A(1, 1), I(2, 32), I(3, 1), A(4, 0), A(5, Tau));
                    RingGeometryParameters p = g.Parameters;
                    return (g, [("innerRadius", p.InnerRadius), ("outerRadius", p.OuterRadius), ("thetaSegments", p.ThetaSegments), ("phiSegments", p.PhiSegments), ("thetaStart", p.ThetaStart), ("thetaLength", p.ThetaLength)]);
                }

            case "TorusGeometry":
                {
                    var g = new TorusGeometry(A(0, 1), A(1, 0.4f), I(2, 12), I(3, 48), A(4, Tau), A(5, 0), A(6, Tau));
                    TorusGeometryParameters p = g.Parameters;
                    return (g, [("radius", p.Radius), ("tube", p.Tube), ("radialSegments", p.RadialSegments), ("tubularSegments", p.TubularSegments), ("arc", p.Arc), ("thetaStart", p.ThetaStart), ("thetaLength", p.ThetaLength)]);
                }

            case "TorusKnotGeometry":
                {
                    var g = new TorusKnotGeometry(A(0, 1), A(1, 0.4f), I(2, 64), I(3, 8), A(4, 2), A(5, 3));
                    TorusKnotGeometryParameters p = g.Parameters;
                    return (g, [("radius", p.Radius), ("tube", p.Tube), ("tubularSegments", p.TubularSegments), ("radialSegments", p.RadialSegments), ("p", p.P), ("q", p.Q)]);
                }

            case "CapsuleGeometry":
                {
                    var g = new CapsuleGeometry(A(0, 1), A(1, 1), I(2, 4), I(3, 8), I(4, 1));
                    CapsuleGeometryParameters p = g.Parameters;
                    return (g, [("radius", p.Radius), ("height", p.Height), ("capSegments", p.CapSegments), ("radialSegments", p.RadialSegments), ("heightSegments", p.HeightSegments)]);
                }

            case "IcosahedronGeometry":
                {
                    var g = new IcosahedronGeometry(A(0, 1), I(1, 0));
                    return (g, [("radius", g.Parameters.Radius), ("detail", g.Parameters.Detail)]);
                }

            case "OctahedronGeometry":
                {
                    var g = new OctahedronGeometry(A(0, 1), I(1, 0));
                    return (g, [("radius", g.Parameters.Radius), ("detail", g.Parameters.Detail)]);
                }

            case "TetrahedronGeometry":
                {
                    var g = new TetrahedronGeometry(A(0, 1), I(1, 0));
                    return (g, [("radius", g.Parameters.Radius), ("detail", g.Parameters.Detail)]);
                }

            case "DodecahedronGeometry":
                {
                    var g = new DodecahedronGeometry(A(0, 1), I(1, 0));
                    return (g, [("radius", g.Parameters.Radius), ("detail", g.Parameters.Detail)]);
                }

            case "PolyhedronGeometry":
                {
                    float[] vertices = Floats(args[0]);
                    int[] indices = Ints(args[1]);
                    var g = new PolyhedronGeometry(vertices, indices, A(2, 1), I(3, 0));
                    Assert.Same(vertices, g.Parameters.Vertices);
                    Assert.Same(indices, g.Parameters.Indices);
                    var list = new List<(string, double)>();
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        list.Add(("vertices", vertices[i]));
                    }

                    for (int i = 0; i < indices.Length; i++)
                    {
                        list.Add(("indices", indices[i]));
                    }

                    list.Add(("radius", g.Parameters.Radius));
                    list.Add(("detail", g.Parameters.Detail));
                    return (g, list.ToArray());
                }

            default:
                throw new InvalidOperationException("Unknown geometry type " + type);
        }
    }

    private static void AssertParameters(JsonElement expected, (string Name, double Value)[] actual, string context)
    {
        var flat = new List<(string, double)>();
        foreach (JsonProperty property in expected.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in property.Value.EnumerateArray())
                {
                    flat.Add((property.Name, item.GetDouble()));
                }
            }
            else
            {
                flat.Add((property.Name, property.Value.ValueKind switch
                {
                    JsonValueKind.True => 1,
                    JsonValueKind.False => 0,
                    _ => property.Value.GetDouble(),
                }));
            }
        }

        Assert.True(flat.Count == actual.Length, $"{context} parameter count: expected {flat.Count}, got {actual.Length}");
        for (int i = 0; i < flat.Count; i++)
        {
            (string name, double value) = flat[i];
            Assert.True(name == actual[i].Name, $"{context} parameter {i}: expected {name}, got {actual[i].Name}");

            // float parameters hold the float32 rounding of three.js's doubles (e.g. Math.PI * 2)
            Assert.True(
                System.Math.Abs(value - actual[i].Value) <= 1e-6 * System.Math.Max(1, System.Math.Abs(value)),
                $"{context} parameter {name}: expected {Format(value)}, got {Format(actual[i].Value)}");
        }
    }

    private static void AssertIndex(JsonElement expected, BufferAttribute? actual, string context)
    {
        if (expected.ValueKind == JsonValueKind.Null)
        {
            Assert.True(actual is null, context + " should be non-indexed");
            return;
        }

        Assert.NotNull(actual);
        Assert.True(expected.GetArrayLength() == actual.Count, $"{context} index length: expected {expected.GetArrayLength()}, got {actual.Count}");
        int i = 0;
        foreach (JsonElement item in expected.EnumerateArray())
        {
            int value = item.GetInt32();
            Assert.True(value == actual.ReadIndex(i), $"{context} index[{i}]: expected {value}, got {actual.ReadIndex(i)}");
            i++;
        }
    }

    private static void AssertGroups(JsonElement expected, List<GeometryGroup> actual, string context)
    {
        Assert.True(expected.GetArrayLength() == actual.Count, $"{context} group count: expected {expected.GetArrayLength()}, got {actual.Count}");
        int i = 0;
        foreach (JsonElement group in expected.EnumerateArray())
        {
            var g = new GeometryGroup(group.GetProperty("start").GetInt32(), group.GetProperty("count").GetInt32(), group.GetProperty("materialIndex").GetInt32());
            Assert.True(g == actual[i], $"{context} group {i}: expected {g}, got {actual[i]}");
            i++;
        }
    }

    private static void AssertAttribute(JsonElement expected, BufferAttribute? actual, int itemSize, string context)
    {
        Assert.NotNull(actual);
        Assert.Equal(itemSize, actual.ItemSize);
        Assert.True(expected.GetArrayLength() == actual.Count * itemSize, $"{context} length: expected {expected.GetArrayLength()}, got {actual.Count * itemSize}");
        int i = 0;
        foreach (JsonElement item in expected.EnumerateArray())
        {
            double value = item.GetDouble();
            float got = actual.GetComponent(i / itemSize, i % itemSize);
            Assert.True(System.Math.Abs(value - got) <= Tolerance, $"{context}[{i}]: expected {Format(value)}, got {Format(got)}");
            i++;
        }
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, string context) =>
        Assert.True(expected.DistanceTo(actual) <= Tolerance, $"{context}: expected {expected}, got {actual}");

    private static void AssertNear(double expected, float actual, string context) =>
        Assert.True(System.Math.Abs(expected - actual) <= Tolerance, $"{context}: expected {Format(expected)}, got {Format(actual)}");

    private static float[] Floats(JsonElement e)
    {
        float[] result = new float[e.GetArrayLength()];
        int i = 0;
        foreach (JsonElement item in e.EnumerateArray())
        {
            result[i++] = F(item);
        }

        return result;
    }

    private static int[] Ints(JsonElement e)
    {
        int[] result = new int[e.GetArrayLength()];
        int i = 0;
        foreach (JsonElement item in e.EnumerateArray())
        {
            result[i++] = item.GetInt32();
        }

        return result;
    }
}
