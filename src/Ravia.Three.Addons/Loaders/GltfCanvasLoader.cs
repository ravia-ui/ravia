using System.Runtime.CompilerServices;
using Ravia.Three.Components;

namespace Ravia.Three.Addons.Loaders;

/// <summary>The loader that the <c>&lt;Gltf&gt;</c> elements of a canvas share. It ends with the canvas.</summary>
internal static class GltfCanvasLoader
{
    private static readonly ConditionalWeakTable<ThreeState, Dictionary<ModelAssetOpen, GLTFLoader>> s_loaders = new();

    /// <summary>
    /// The canvas's loader for <paramref name="assets"/>, or <see langword="null"/> without a dispatcher to deliver results
    /// on. Resolvers compare by method and target, because C# caches the delegate of a method once per class that uses it.
    /// </summary>
    internal static GLTFLoader? For(ThreeState state, ModelAssetOpen assets)
    {
        if (s_loaders.TryGetValue(state, out var loaders) && loaders.TryGetValue(assets, out GLTFLoader? loader)) return loader;
        if (SynchronizationContext.Current is null) return null;
        var manager = new LoadingManager(state, CancellationToken.None);
        loader = new GLTFLoader(assets, manager).SetKTX2Loader(new KTX2Loader(assets, manager)).DetectSupport(state.Renderer);
        (loaders ?? s_loaders.GetOrCreateValue(state)).Add(assets, loader);
        return loader;
    }
}
