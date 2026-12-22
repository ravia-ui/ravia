using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Learn.Snippets;

public static class LaneFW3a3Snippets
{
    #region LoadKtx2
    public static async Task<CompressedTexture> LoadAlbedoAsync(
        ThreeState state, LoadingManager manager, ModelAssetOpen assets, CancellationToken lifetime)
    {
        // DetectSupport is safe before the device is ready: the renderer then decides at the first frame.
        var ktx2 = new KTX2Loader(assets, manager).DetectSupport(state.Renderer);
        // After the first frame that draws it, albedo.FallbackReason says whether the device can sample it.
        return await ktx2.LoadAsync("asset://Gallery/textures/albedo.ktx2", lifetime);
    }
    #endregion

    #region LoadBasis
    public static async Task<string> LoadBasisAsync(
        ThreeState state, LoadingManager manager, ModelAssetOpen assets, CancellationToken lifetime)
    {
        var ktx2 = new KTX2Loader(assets, manager).DetectSupport(state.Renderer);
        // ETC1S or UASTC: transcoded to ASTC 4×4, BC7 or ETC2 for this device (RGBA8 until the device is ready).
        CompressedTexture photo = await ktx2.LoadAsync("asset://Gallery/textures/photo.ktx2", lifetime);
        return $"{photo.CompressedFormat}, {photo.LevelCount} levels";
    }
    #endregion

    #region GltfKtx2
    public static Task<GltfAsset> LoadModelAsync(
        ThreeState state, LoadingManager manager, ModelAssetOpen assets, CancellationToken lifetime)
    {
        var ktx2 = new KTX2Loader(assets, manager);
        var gltf = new GLTFLoader(assets, manager).SetKTX2Loader(ktx2).DetectSupport(state.Renderer);
        return gltf.LoadAsync("asset://Gallery/models/helmet.gltf", lifetime);
    }
    #endregion
}
