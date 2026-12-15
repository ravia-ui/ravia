// Ported from three.js r186 (src/loaders/CubeTextureLoader.js, examples/jsm/loaders/HDRCubeTextureLoader.js),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
namespace Ravia.Three;

/// <summary>Loads six matching square images in +X, −X, +Y, −Y, +Z, −Z order as one cube.</summary>
/// <remarks>All six images must be ordinary images or all must be Radiance RGBE. Completion runs on the loading
/// context, or at the next renderer submit when that context cannot dispatch to the loading thread.</remarks>
public sealed class CubeTextureLoader(IImageFetcher? fetcher = null) : Loader
{
    /// <summary>Returns a pending cube. Publishes all six faces together after decoding succeeds.</summary>
    public CubeTexture Load(ImageSource[] sources, Action<CubeTexture>? onLoad = null, Action<Exception>? onError = null)
    {
        Validate(sources);
        var cube = new CubeTexture();
        DecodeScheduler.EnqueueLoad(EnvironmentDecode.Create(cube, [.. sources], fetcher, onLoad, onError, default, null));
        return cube;
    }

    /// <summary>Resolves each location against the loader path and returns a pending cube.</summary>
    public CubeTexture Load(string[] urls, Action<CubeTexture>? onLoad = null, Action<Exception>? onError = null) =>
        Load(ResolveFaces(urls), onLoad, onError);

    /// <summary>Completes when all faces have been applied. Without a dispatching context, keep rendering while awaiting.</summary>
    public Task<CubeTexture> LoadAsync(ImageSource[] sources, CancellationToken cancellationToken = default)
    {
        Validate(sources);
        return EnvironmentDecode.StartAsync(new CubeTexture(), [.. sources], fetcher, cancellationToken);
    }

    /// <summary>Loads six locations, resolving relative paths once.</summary>
    public Task<CubeTexture> LoadAsync(string[] urls, CancellationToken cancellationToken = default) =>
        LoadAsync(ResolveFaces(urls), cancellationToken);

    private ImageSource[] ResolveFaces(string[] urls)
    {
        Validate(urls);
        return Array.ConvertAll(urls, Resolve);
    }

    private static void Validate(Array sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Length != 6)
        {
            throw new ArgumentException("Expected six cube faces.", nameof(sources));
        }
    }
}
