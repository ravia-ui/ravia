namespace Ravia.Three.Addons.Loaders;

/// <summary>Gets the result of <see cref="GLTFLoader.TryReceive"/>. Exactly one of the two methods is called, once.</summary>
internal abstract class GltfReceiver
{
    /// <summary>
    /// The model or the error, on the owner thread and outside every lock. The receiver owns the model from here on, also if
    /// it no longer wants it.
    /// </summary>
    internal abstract void Receive(GltfAsset? asset, GltfLoadException? error);

    /// <summary>
    /// The load ended without a result: cancelled, abandoned by a hot reload, or its manager ended. Called on any thread and
    /// possibly under the loader's lock, so it must only hand the news on.
    /// </summary>
    internal abstract void Cancelled();
}
