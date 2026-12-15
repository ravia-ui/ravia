using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Learn.Snippets;

public static class LaneFW3a1Snippets
{
    #region InspectModel
    public static async Task<(int Scenes, int Nodes)> InspectAsync(
        ThreeState state, ModelAssetOpen open, CancellationToken lifetime)
    {
        using var manager = new LoadingManager(state, lifetime);
        var loader = new GLTFLoader(open, manager);
        using var document = await loader.ParseAsync("asset://Gallery/models/fox.gltf", lifetime);
        return (document.SceneCount, document.NodeCount);
    }
    #endregion
}
