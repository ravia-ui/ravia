using System.Diagnostics.CodeAnalysis;
using Ravia.Three.Loaders;

namespace Ravia.Three;

public sealed partial class Raycaster
{
    // Triangles one occlusion ray tests in a mesh whose tree cannot answer: more than 4,096 candidates, or a draw range that
    // starts inside a triangle.
    private const int ScanLimit = 16384;

    private static bool Finite(in Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool ValidView(BufferAttribute? attribute) =>
        attribute is not InterleavedBufferAttribute view ||
        (view.Offset >= 0 && view.Offset <= view.Data.Stride - view.ItemSize);

    // Project onto the largest face plane. Float Gram determinants lose thin triangles
    // when the squared edge lengths round to the same value.
    private static Vector3 Weights(Vector3 point, Vector3 a, Vector3 b, Vector3 c, out Vector3 normal)
    {
        double abX = (double)b.X - a.X, abY = (double)b.Y - a.Y, abZ = (double)b.Z - a.Z;
        double acX = (double)c.X - a.X, acY = (double)c.Y - a.Y, acZ = (double)c.Z - a.Z;
        double nx = (abY * acZ) - (abZ * acY);
        double ny = (abZ * acX) - (abX * acZ);
        double nz = (abX * acY) - (abY * acX);
        double length = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
        normal = new Vector3((float)(nx / length), (float)(ny / length), (float)(nz / length));
        int axis = Math.Abs(nx) > Math.Abs(ny) ? 0 : 1;
        if (Math.Abs(nz) > Math.Max(Math.Abs(nx), Math.Abs(ny))) axis = 2;
        int x = (axis + 1) % 3;
        int y = (axis + 2) % 3;
        double Area(Vector3 from, Vector3 to) =>
            ((from.GetComponent(x) - (double)point.GetComponent(x)) * (to.GetComponent(y) - (double)point.GetComponent(y))) -
            ((from.GetComponent(y) - (double)point.GetComponent(y)) * (to.GetComponent(x) - (double)point.GetComponent(x)));
        double u = Area(b, c), v = Area(c, a), w = Area(a, b);
        double total = u + v + w;
        return new Vector3((float)(u / total), (float)(v / total), (float)(w / total));
    }

    /// <summary>
    /// The vertex or index range of a geometry's draw, as the GPU sees it. False when its data is not supported or it draws no
    /// triangle; its bounds must not be computed then.
    /// </summary>
    internal static bool TryGetTriangles(BufferGeometry geometry, [NotNullWhen(true)] out BufferAttribute? positions, out int first, out int end)
    {
        first = end = 0;
        positions = geometry.GetAttribute("position");
        if (positions is not { ItemSize: 3 } || geometry.Index is { ItemSize: not 1 } || !ValidView(positions) || !ValidView(geometry.Index))
        {
            return false;
        }

        // Match single-material GPU draws, including ranges that begin between original triples.
        GeometryDrawRange range = geometry.DrawRange;
        first = Math.Max(0, range.Start);
        end = (int)Math.Min(geometry.Index?.Count ?? positions.Count, (long)first + Math.Max(0, range.Count));
        return first <= end - 3;
    }

    /// <param name="mesh">The mesh to test.</param>
    /// <param name="target">Receives every hit; without it only the nearest one is kept.</param>
    /// <param name="bounded">
    /// Any hit will do and the cost is limited: triangles the tree cannot supply are scanned up to <see cref="ScanLimit"/>.
    /// </param>
    private void Pick(Mesh mesh, List<Intersection>? target, bool bounded = false)
    {
        BufferGeometry geometry = mesh.Geometry;
        if (!TryGetTriangles(geometry, out BufferAttribute? positions, out int first, out int end)) return;

        Matrix4 inverse = mesh.MatrixWorld;
        if (inverse.DeterminantAffine() == 0)
        {
            return;
        }

        Ray local = Ray;
        local.ApplyMatrix4(inverse.Invert());
        if (!Finite(local.Origin) || !Finite(local.Direction) || local.Direction.LengthSq() == 0)
        {
            return;
        }

        var attributes = new Attributes(positions, geometry.Index, geometry.GetAttribute("normal"),
            geometry.GetAttribute("uv"), geometry.GetAttribute("uv1"));
        if (first % 3 == 0 && _cache is { } cache && cache.TryQuery(geometry, local, out ReadOnlySpan<uint> offsets))
        {
            foreach (uint offset in offsets)
            {
                if (offset >= first && offset <= end - 3)
                {
                    TestTriangle(mesh, attributes, local, (int)offset, target);
                }
            }

            return;
        }

        if (bounded) end = (int)Math.Min(end, first + (ScanLimit * 3L));
        for (int offset = first; offset <= end - 3; offset += 3)
        {
            TestTriangle(mesh, attributes, local, offset, target);
            if (bounded && _closest.Object != null) return;
        }
    }

    private readonly record struct Attributes(BufferAttribute Position, BufferAttribute? Index,
        BufferAttribute? Normal, BufferAttribute? Uv, BufferAttribute? Uv1);

    private void TestTriangle(Mesh mesh, in Attributes attributes, in Ray local, int offset, List<Intersection>? target)
    {
        BufferAttribute? index = attributes.Index;
        int i = index?.ReadIndex(offset) ?? offset;
        int j = index?.ReadIndex(offset + 1) ?? offset + 1;
        int k = index?.ReadIndex(offset + 2) ?? offset + 2;
        int max = Math.Max(i, Math.Max(j, k));
        if ((i | j | k) < 0 || max >= attributes.Position.Count)
        {
            return;
        }

        Vector3 a = default, b = default, c = default, point = default;
        a.FromBufferAttribute(attributes.Position, i);
        b.FromBufferAttribute(attributes.Position, j);
        c.FromBufferAttribute(attributes.Position, k);
        Side side = mesh.Material.Side;
        bool hit = side == Side.Back
            ? local.IntersectTriangle(c, b, a, true, ref point)
            : local.IntersectTriangle(a, b, c, side == Side.Front, ref point);
        if (!hit)
        {
            return;
        }

        Vector3 weights = Weights(point, a, b, c, out Vector3 faceNormal);
        if (!Finite(weights) || !Finite(faceNormal)) return;
        point.ApplyMatrix4(mesh.MatrixWorld);
        float distance = Ray.Origin.DistanceTo(point);
        if (!float.IsFinite(distance) || distance < Near || distance > Far)
        {
            return;
        }

        Vector3? normal = null;
        if (attributes.Normal is { ItemSize: 3 } n && ValidView(n) && n.Count > max)
        {
            Vector3 value = new(Blend(n, 0), Blend(n, 1), Blend(n, 2));
            if (value.Dot(local.Direction) > 0)
            {
                value.Negate();
            }

            normal = value;
        }

        var result = new Intersection(mesh, distance, point, offset / 3, new TriangleFace(i, j, k, faceNormal),
            weights, ReadUv(attributes.Uv), ReadUv(attributes.Uv1), normal,
            SourceIds: (mesh as ISourcePrimitive)?.SourceIds);
        if (target != null) target.Add(result);
        else Consider(result);

        float Blend(BufferAttribute attr, int channel) =>
            (weights.X * attr.GetComponent(i, channel)) + (weights.Y * attr.GetComponent(j, channel)) +
            (weights.Z * attr.GetComponent(k, channel));

        Vector2? ReadUv(BufferAttribute? uv) =>
            uv is { ItemSize: 2 } && ValidView(uv) && uv.Count > max ? new Vector2(Blend(uv, 0), Blend(uv, 1)) : null;
    }
}
