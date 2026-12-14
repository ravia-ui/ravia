using Ravia.Host;
using Ravia.Three.Components;
using THREE = global::Ravia.Three;

namespace Ravia.Learn.Snippets;

public static class LaneF2bSnippets
{
    private static readonly ImageSource GridSource =
        ImageSource.FromEmbedded(typeof(LaneF2bSnippets).Assembly, "assets/textures/uv_grid.png");

    private static readonly ImageSource SpecSource =
        ImageSource.FromEmbedded(typeof(LaneF2bSnippets).Assembly, "assets/textures/specular.png");

    public static THREE.MeshPhongMaterial ImperativeLoad(THREE.WebGPURenderer renderer)
    {
        #region ImperativeLoad
        var loader = new THREE.TextureLoader();                          // embedded, file, in-memory and SVG sources
        THREE.Texture map = loader.Load(
            ImageSource.FromEmbedded(typeof(LaneF2bSnippets).Assembly, "assets/textures/uv_grid.png"));
        map.ColorSpace = THREE.ColorSpace.SRGB;                         // colour image: opt into sRGB, as in three.js
        map.WrapS = map.WrapT = THREE.ThreeConstants.RepeatWrapping;
        map.Repeat.Set(2, 2);
        map.Anisotropy = renderer.GetMaxAnisotropy();                   // 16
        var material = new THREE.MeshPhongMaterial { Map = map, SpecularMap = loader.Load(SpecSource) };
        #endregion
        return material;
    }

    public static async Task<THREE.Texture> LoadFromNetworkAsync(CancellationToken cancellationToken)
    {
        #region LoadAsync
        // Uri sources need a fetcher; Ravia.Host's HttpImageFetcher adds a disk cache.
        using var fetcher = HttpImageFetcher.CreateDefault();
        var loader = new THREE.TextureLoader(fetcher);
        THREE.Texture texture = await loader.LoadAsync("https://example.com/textures/crate.png", cancellationToken);
        texture.ColorSpace = THREE.ColorSpace.SRGB;                     // before its first draw: nothing else to do
        #endregion
        return texture;
    }

    public static THREE.Texture LoadWithCallbacks()
    {
        #region Callbacks
        var loader = new THREE.TextureLoader();
        THREE.Texture texture = loader.Load(
            GridSource,
            onLoad: static t => Console.WriteLine($"{t.Image!.Width}×{t.Image.Height}"),   // UI thread
            onError: static e => Console.WriteLine(e.Message));
        #endregion
        return texture;
    }

    public static THREE.MeshToonMaterial Gradient()
    {
        #region DataTexture
        // A three-band toon ramp: 3 × 1 texels, one byte each. NearestFilter (the DataTexture default) keeps the bands hard.
        byte[] bands = [80, 160, 255];
        var gradient = new THREE.DataTexture(bands, 3, 1, THREE.ThreeConstants.RedFormat);
        var toon = new THREE.MeshToonMaterial { Color = 0x049ef4, GradientMap = gradient };

        // The array is yours: edit it in place, then ask for a re-upload.
        bands[0] = 40;
        gradient.NeedsUpdate = true;
        #endregion
        return toon;
    }

    public static THREE.DataTexture FloatData()
    {
        #region FloatData
        // 32-bit float data is uploaded as 16-bit float (always filterable).
        float[] heights = new float[64 * 64];
        var height = new THREE.DataTexture(heights, 64, 64, THREE.ThreeConstants.RedFormat)
        {
            MagFilter = THREE.ThreeConstants.LinearFilter,
            MinFilter = THREE.ThreeConstants.LinearFilter,
        };
        #endregion
        return height;
    }

    public static void UvTransform(THREE.Texture map)
    {
        #region UvTransform
        map.WrapS = map.WrapT = THREE.ThreeConstants.MirroredRepeatWrapping;
        map.MinFilter = THREE.ThreeConstants.NearestFilter;
        map.NeedsUpdate = true;              // sampler changes need it (no re-upload, just a new sampler)

        map.Repeat.Set(4, 2);                // Offset, Repeat, Rotation and Center need nothing:
        map.Offset.X += 0.25f;               // they reach the GPU every frame through map.Matrix
        map.Center.Set(0.5f, 0.5f);
        map.Rotation = MathF.PI / 8;
        #endregion
    }

    public static THREE.Mesh SecondUvSet(THREE.Texture aoMap)
    {
        #region SecondUv
        var geometry = new THREE.PlaneGeometry(2, 2);
        geometry.SetAttribute("uv1", geometry.GetAttribute("uv")!.Clone());   // a second UV set, e.g. from a baker
        aoMap.Channel = 1;                                                   // sample it with uv1
        var mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial { AoMap = aoMap });
        #endregion
        return mesh;
    }

    public static THREE.MeshLambertMaterial AlphaCutout(THREE.Texture checker)
    {
        #region AlphaTest
        var leaves = new THREE.MeshLambertMaterial
        {
            Color = 0x55aa33,
            AlphaMap = checker,              // first channel of a grey image: black = transparent
            AlphaTest = 0.5f,                // discard below 0.5; no blending or sorting needed
            Side = THREE.Side.Double,
        };
        #endregion
        return leaves;
    }

    public static void Budget(THREE.WebGPURenderer renderer)
    {
        #region Budget
        // Process-wide cap on every renderer's textures (default 256 MiB, 96 MiB on iOS/Android).
        THREE.WebGPURenderer.MaxTextureBytes = 128L * 1024 * 1024;

        THREE.RendererMemoryInfo memory = renderer.Info.Memory;
        long textures = memory.Textures;            // textures resident on the GPU
        long bytes = memory.TextureBytes;           // their bytes, mip levels included
        bool overBudget = memory.TexturesOverBudget; // an upload was skipped; it samples a 1 × 1 default

        // What <ThreeCanvas> does when the app is backgrounded or memory is critical.
        renderer.PurgeTextures();
        #endregion
        _ = (textures, bytes, overBudget);
    }

    public static void ClearCached()
    {
        #region ClearTexture
        // R3F useLoader.clear: forget the cached texture and dispose it.
        bool removed = ThreeHooks.ClearTexture(GridSource);
        #endregion
        _ = removed;
    }
}
