namespace Ravia.Three.Addons.Loaders;

/// <summary>Owns the original scene roots. Independently cloned scene roots have their own lifetime.</summary>
public sealed class GltfAsset : IDisposable
{
    private readonly GltfScene[] _roots;
    private readonly long _storage;
    private int _disposed;

    internal GltfAsset(GltfResourceSet resources, GltfScene[] roots, int selected, Camera[] cameras, long storage)
    {
        _storage = storage;
        _roots = roots;
        Scenes = Array.AsReadOnly(roots);
        Scene = roots[selected];
        Cameras = Array.AsReadOnly(cameras);
        Materials = Array.AsReadOnly(resources.Materials);
        Animations = Array.AsReadOnly(resources.Clips);
        SourceAnimations = Array.AsReadOnly(resources.Animations);
        Skins = Array.AsReadOnly(resources.Skins);
        Warnings = resources.Warnings.AsReadOnly();
    }

    /// <summary>Scene roots in source order, or one synthetic root for a document without scenes.</summary>
    public IReadOnlyList<GltfScene> Scenes { get; }
    /// <summary>Default scene or the first available scene.</summary>
    public GltfScene Scene { get; }
    /// <summary>Cameras in source order. The application retains control of the active camera.</summary>
    public IReadOnlyList<Camera> Cameras { get; }
    /// <summary>Materials in source order.</summary>
    public IReadOnlyList<Material> Materials { get; }
    /// <summary>
    /// Clips for an <see cref="AnimationMixer"/>. They belong to all scenes and clones of this asset and work after its disposal.
    /// </summary>
    public IReadOnlyList<AnimationClip> Animations { get; }
    /// <summary>Animation channels and sampler data as written in the file.</summary>
    public IReadOnlyList<GltfAnimation> SourceAnimations { get; }
    /// <summary>Source joint indices and inverse bind transforms.</summary>
    public IReadOnlyList<GltfSkin> Skins { get; }
    /// <summary>Diagnostics for preserved features with limited rendering support.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Detaches and releases the original roots once. Separately owned clones survive.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        foreach (GltfScene root in _roots) root.Dispose();
        GltfResourceSet.Return(_storage);
    }
}
