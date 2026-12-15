using Ravia.Three;
using Ravia.Three.Addons.Environments;
using Ravia.Three.Addons.Loaders;
using Ravia.Video;

namespace Ravia.Learn.Snippets;

public static class LaneFEnvironmentSnippets
{
    #region Panorama
    public static DataTexture LightScene(Scene scene, string path)
    {
        DataTexture sky = new HDRLoader().Load(path);
        sky.Mapping = ThreeConstants.EquirectangularReflectionMapping;
        scene.Background = sky;
        scene.BackgroundIntensity = 0.6f;
        scene.BackgroundBlurriness = 0.25f;
        scene.BackgroundRotation.Y = MathF.PI / 3;
        scene.Environment = sky;
        scene.EnvironmentIntensity = 1.2f;
        return sky;
    }
    #endregion

    #region Cube
    public static CubeTexture LoadSky(Scene scene, string directory)
    {
        string[] names = ["px", "nx", "py", "ny", "pz", "nz"];
        string[] paths = Array.ConvertAll(names, n => Path.Combine(directory, n + ".hdr"));
        CubeTexture cube = new CubeTextureLoader().Load(paths);
        scene.Background = cube;
        scene.Environment = cube;
        return cube;
    }
    #endregion

    #region Room
    public static PMREMTarget PrepareRoom(WebGPURenderer renderer, RoomEnvironment room)
    {
        using var generator = new PMREMGenerator(renderer);
        PMREMTarget target = generator.FromScene(room, sigma: 0.04f);
        target.Prepare();
        return target;
    }
    #endregion

    #region Override
    public static void SetReflection(MeshStandardMaterial metal, PMREMTarget target)
    {
        metal.EnvMap = target.Texture;
        metal.EnvMapIntensity = 1.5f;
        metal.EnvMapRotation.Y = MathF.PI / 4;
    }
    #endregion

    #region Label
    public static CanvasTexture CreateLabel(MeshBasicMaterial material)
    {
        var label = new CanvasTexture(384, 96, static (ref CanvasDrawContext context) =>
        {
            context.FillRect(0, 0, 384, 96, ColorToken.FromHexRgba(0x122338ff));
            context.DrawText(24, 24, 340, 36, ColorToken.FromHexRgba(0x62ead4ff), "Ravia Studio"u8);
        });
        label.ColorSpace = ColorSpace.SRGB;
        material.Map = label;
        return label;
    }
    #endregion

    #region Film
    public static VideoTexture StartFilm(MeshBasicMaterial material)
    {
        var film = new VideoTexture(RaviaVideo.CreateSyntheticFactory(), "synthetic://nv12")
        {
            Loop = true,
            Muted = true,
        };
        material.Map = film;
        film.Play();
        return film;
    }
    #endregion
}
