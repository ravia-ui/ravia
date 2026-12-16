namespace Ravia.Three.Loaders;

/// <summary>Original glTF indices, independent of runtime object and geometry IDs.</summary>
public readonly record struct GltfSourceIds(int Node, int Mesh, int Primitive);

internal interface ISourcePrimitive
{
    GltfSourceIds SourceIds { get; }
}
