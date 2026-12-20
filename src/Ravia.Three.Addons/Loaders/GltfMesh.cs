using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Source element offsets and vertex indices of a canonical triangle.</summary>
public readonly record struct GltfFace(int Triangle, int OffsetA, int OffsetB, int OffsetC, int A, int B, int C);

/// <summary>A triangle primitive. Detached mesh clones borrow the resources of a live scene root.</summary>
public sealed class GltfMesh : Mesh, ISourcePrimitive
{
    private readonly GltfPrimitive _primitive;

    internal GltfMesh(GltfPrimitive primitive, GltfSourceIds ids, GltfBindings bindings)
        : base(primitive.Geometry, primitive.Material)
    {
        _primitive = primitive;
        SourceIds = ids;
        Bindings = bindings;
    }

    /// <summary>Original node, mesh and primitive indices.</summary>
    public GltfSourceIds SourceIds { get; }
    /// <summary>Per-instance joint links and weights.</summary>
    public GltfBindings Bindings { get; internal set; }
    /// <summary>Source topology mode (4 list, 5 strip, 6 fan).</summary>
    public int SourceMode => _primitive.Mode;
    /// <summary>Source attribute layouts before normalization and topology expansion.</summary>
    public IReadOnlyList<GltfAttribute> Attributes => _primitive.Attributes;
    /// <summary>Source morph targets with canonical per-corner values.</summary>
    public IReadOnlyList<GltfMorphTarget> MorphTargets => _primitive.Targets;

    /// <summary>Maps a canonical face to the original topology. Supply the actual first element of the hit triangle.</summary>
    public bool TryGetSourceFace(int firstElement, out GltfFace face)
    {
        face = default;
        if (firstElement < 0 || firstElement % 3 != 0 || firstElement > _primitive.Corners.Length - 3 ||
            !ReferenceEquals(Geometry, _primitive.Geometry) ||
            !ReferenceEquals(Geometry.GetAttribute("position"), _primitive.Position) ||
            _primitive.Position?.Count != _primitive.VertexCount || !ReferenceEquals(Geometry.Index, _primitive.Index) ||
            Geometry.Index?.Version != _primitive.Version) return false;
        int f = firstElement / 3;
        (int a, int b, int c) = SourceMode switch
        {
            5 when (f & 1) != 0 => (f + 1, f, f + 2),
            5 => (f, f + 1, f + 2),
            6 => (0, f + 1, f + 2),
            _ => (firstElement, firstElement + 1, firstElement + 2)
        };
        var vertices = _primitive.Corners;
        face = new GltfFace(f, a, b, c, vertices[firstElement], vertices[firstElement + 1], vertices[firstElement + 2]);
        return true;
    }

    /// <inheritdoc />
    public override GltfMesh Clone(bool recursive = true) =>
        (GltfMesh)new GltfMesh(_primitive, SourceIds, Bindings.Copy()).Copy(this, recursive);
}

internal sealed record GltfPrimitive(BufferGeometry Geometry, Material Material, int Mode,
    int[] Corners, IReadOnlyList<GltfAttribute> Attributes, IReadOnlyList<GltfMorphTarget> Targets)
{
    internal readonly BufferAttribute? Position = Geometry.GetAttribute("position");
    internal readonly int? VertexCount = Geometry.GetAttribute("position")?.Count;
    internal readonly BufferAttribute? Index = Geometry.Index;
    internal readonly int? Version = Geometry.Index?.Version;
}
