using Ravia.Audio;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Camera.Web;
using Ravia.MapLibre;
using Ravia.MapLibre.Web;
using Ravia.Video.Web;
using Ravia.Web;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets demonstrating opt-in registration and usage of
/// <c>Ravia.Video.Web</c>, <c>Ravia.MapLibre.Web</c>, <c>Ravia.Audio.Web</c>, and <c>Ravia.Camera.Web</c>.
/// </summary>
public static class LaneDW5bSnippets
{
    #region WebMediaAndMapsRegistration
    public static void ConfigureWebMediaAndMaps(RaviaWebHost host, RaviaBridgeServices services)
    {
        host.UseWebVideo(new WebVideoOptions
        {
            EnableHls = true,
            EnablePictureInPicture = true,
            EnableMediaSession = true,
        });

        host.UseWebMapLibre(new WebMapLibreOptions
        {
            MapLibreModuleUrl = "/vendor/maplibre-gl.mjs",
            MapLibreCssUrl = "/vendor/maplibre-gl.css",
        });

        host.UseWebMaps();

        services.UseWebAudio(new WebAudioOptions
        {
            MaxPolyphony = 8,
            EnableMediaSession = true,
        });

        host.UseWebCamera(services, new WebCameraOptions
        {
            MaxRetainedBlobs = 16,
            BarcodeScanIntervalMs = 200,
        });
    }
    #endregion

    #region WebAudioSources
    public static async ValueTask PlayWebAudioAsync(IAudioService audio)
    {
        SoundEffectLoadResult sfx = await audio.SoundEffects.LoadAsync(
            WebAudioClipSource.FromUrl("asset://audio/chime.wav"));
        if (sfx.Succeeded)
        {
            _ = audio.SoundEffects.Play(sfx.Id, volume: 0.8f);
        }

        using IAudioPlayer player = audio.CreatePlayer();
        if (await player.OpenAsync(WebAudioMediaSource.FromUrl("/audio/podcast.mp3")))
        {
            player.Play();
        }
    }
    #endregion

    #region WebCameraCapture
    public static async ValueTask<string?> CaptureWebPhotoAsync(ICameraService camera, IWebCameraBlobStore blobs)
    {
        using ICameraSession session = camera.CreateSession(new CameraOptions(
            Facing: CameraFacing.Front)
        {
            CaptureModes = CameraCaptureModes.Photo | CameraCaptureModes.Video,
        });
        await session.StartAsync();
        CameraPhotoResult photo = await session.CapturePhotoAsync();
        if (photo.Status == CameraCaptureStatus.Succeeded && photo.FilePath is not null)
        {
            _ = blobs.TryGetObjectUrl(photo.FilePath, out string? objectUrl);
            return objectUrl;
        }

        return null;
    }
    #endregion

    #region WebMapLibreEngineFactory
    public static MapLibreController CreateHeadlessWebMapController(InMemoryWebMapLibreInterop interop)
    {
        Func<MapLibreOptions, IMapLibreEngine> factory =
            WebMapLibre.CreateEngineFactory(interop: interop);
        return new MapLibreController(options: MapLibreOptions.Default, engineFactory: factory);
    }
    #endregion
}
