using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Learn.Snippets;

public static class LaneFW3a2Snippets
{
    #region ShowClone
    public static async Task<GltfScene> ShowCloneAsync(
        ThreeState state, GLTFLoader loader, CancellationToken lifetime)
    {
        using var asset = await loader.LoadAsync("asset://Gallery/models/panel.glb", lifetime);
        lifetime.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(state.IsDisposed, state);
        var copy = asset.Scene.Clone();
        try
        {
            copy.Position.X = 1;
            state.Scene.Add(copy);
            state.Invalidate();
            return copy;
        }
        catch
        {
            GltfScene.DisposeRoots(copy);
            throw;
        }
    }

    public static void HideClone(ThreeState state, GltfScene copy)
    {
        GltfScene.DisposeRoots(copy);
        if (!state.IsDisposed) state.Invalidate();
    }
    #endregion
}
