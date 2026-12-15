// Ported from three.js r186 (examples/jsm/loaders/HDRLoader.js), MIT License.
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
namespace Ravia.Three.Addons.Loaders;

/// <summary>Loads a Radiance RGBE image as a linear RGBA data texture with native pixel storage.</summary>
/// <remarks>Default type is Half. Set the mapping explicitly for an equirectangular sky. Without a dispatching
/// synchronization context, the renderer applies completions at the next render.</remarks>
public class HDRLoader(IImageFetcher? fetcher = null) : Loader
{
    private int _type = ThreeConstants.HalfFloatType;

    /// <summary>Selects HalfFloatType or FloatType for subsequent loads.</summary>
    public HDRLoader SetDataType(int type)
    {
        if (type is not (ThreeConstants.HalfFloatType or ThreeConstants.FloatType))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        _type = type;
        return this;
    }

    /// <summary>Returns a pending texture and applies the complete image on the UI thread.</summary>
    public DataTexture Load(ImageSource source, Action<DataTexture>? onLoad = null, Action<Exception>? onError = null)
    {
        DataTexture texture = Create();
        DecodeScheduler.EnqueueLoad(EnvironmentDecode.Create(texture, [source], fetcher, onLoad, onError, default, null));
        return texture;
    }

    /// <summary>Resolves a location against the loader path and returns a pending texture.</summary>
    public DataTexture Load(string url, Action<DataTexture>? onLoad = null, Action<Exception>? onError = null) =>
        Load(Resolve(url), onLoad, onError);

    /// <summary>Completes after decoding and UI application. Keep rendering if the loading thread has no dispatcher.</summary>
    public Task<DataTexture> LoadAsync(ImageSource source, CancellationToken cancellationToken = default) =>
        EnvironmentDecode.StartAsync(Create(), [source], fetcher, cancellationToken);

    /// <summary>Resolves a location once and loads the image asynchronously.</summary>
    public Task<DataTexture> LoadAsync(string url, CancellationToken cancellationToken = default) =>
        LoadAsync(Resolve(url), cancellationToken);

    private DataTexture Create() => new()
    {
        Type = _type,
        MinFilter = ThreeConstants.LinearFilter,
        MagFilter = ThreeConstants.LinearFilter,
        ColorSpace = ColorSpace.LinearSRGB,
        FlipY = true,
    };
}
