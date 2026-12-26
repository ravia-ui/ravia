using Ravia.Three.Addons.Loaders;

namespace Ravia.Three.Addons.Components;

/// <summary>Loads models from a component's <c>Render</c> (drei <c>useGLTF</c>).</summary>
public static class GltfHooks
{
    /// <summary>
    /// Keeps <paramref name="slot"/> on <paramref name="src"/>. Call it in every <c>Render</c>: a changed source or loader cancels
    /// the old load, releases the old model and starts again after the render; the same source does nothing and allocates nothing.
    /// </summary>
    /// <param name="slot">The component's slot.</param>
    /// <param name="loader">Keep the same loader between renders; a new one loads the model again.</param>
    /// <param name="src">An <c>asset://package/path</c>, or http(s) if the loader has a client. Null or empty loads nothing.</param>
    /// <returns><paramref name="slot"/>, whose <see cref="GltfSlot.Scene"/> is null until the model is there.</returns>
    public static GltfSlot UseGltf(GltfSlot slot, GLTFLoader loader, string? src)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(loader);
        slot.Update(loader, src);
        return slot;
    }
}
