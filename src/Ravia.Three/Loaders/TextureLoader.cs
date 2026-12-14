// Ported from three.js r186 (src/loaders/TextureLoader.js, src/loaders/ImageLoader.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10b F2b D7/D9): the image is fetched and decoded on a worker by the engine decoder and kept as a
// native decoded image (never a managed pixel array) until every renderer drawing it uploaded it.
namespace Ravia.Three;

/// <summary>
/// Loads a <see cref="Texture"/> from an image (three.js <c>TextureLoader</c>). <see cref="Load(ImageSource, Action{Texture}?, Action{Exception}?)"/>
/// returns the texture at once (it samples a 1 × 1 default until ready) and fills it when the worker finished;
/// <see cref="LoadAsync(ImageSource, CancellationToken)"/> awaits it. Like three.js the texture keeps
/// <see cref="ColorSpace.NoColorSpace"/>: set <see cref="Texture.ColorSpace"/> to <see cref="ColorSpace.SRGB"/> for
/// colour maps.
/// </summary>
/// <remarks>
/// Embedded, file, in-memory and SVG sources are read directly; URI sources need the <see cref="IImageFetcher"/> passed
/// to the constructor (e.g. <c>Ravia.Host</c>'s <c>HttpImageFetcher</c>) and otherwise fail through <c>onError</c>.
/// <c>Load</c> and <c>LoadAsync</c> may be called from any thread. Results are applied on the thread that called
/// <c>Load</c> through its <see cref="SynchronizationContext"/>; without one (or on a context that does not run on that
/// thread) they are applied at the start of the next <see cref="WebGPURenderer.Render"/>, and the views of the
/// renderers waiting on the texture are woken so a <c>Demand</c> canvas renders it.
/// </remarks>
/// <param name="fetcher">The fetcher for URI sources (<see langword="null"/>: URI sources fail).</param>
public sealed class TextureLoader(IImageFetcher? fetcher = null) : Loader
{
    /// <summary>The fetcher for URI sources, also used to re-fetch after a purge or device loss.</summary>
    internal IImageFetcher? Fetcher { get; } = fetcher;

    /// <summary>
    /// Starts loading <paramref name="source"/> and returns its texture at once (three.js <c>load</c>).
    /// </summary>
    /// <param name="source">An embedded, file, memory, SVG or URI image source.</param>
    /// <param name="onLoad">Called on the UI thread when the image is ready.</param>
    /// <param name="onError">Called on the UI thread when it cannot be read or decoded.</param>
    /// <returns>The texture, filled when the image is ready.</returns>
    /// <exception cref="ArgumentException"><paramref name="source"/> is empty, a native handle or a custom source.</exception>
    public Texture Load(ImageSource source, Action<Texture>? onLoad = null, Action<Exception>? onError = null)
    {
        Texture texture = Create(source);
        DecodeScheduler.EnqueueLoad(new DecodeJob(texture.Source, source, Fetcher, CancellationToken.None)
        {
            Texture = texture,
            OnLoad = onLoad,
            OnError = onError,
        });
        return texture;
    }

    /// <summary>Starts loading the image at <paramref name="url"/> (<c>http(s)://</c>, <c>file://</c> or an absolute path).</summary>
    /// <param name="url">The location; a relative one is combined with <see cref="Loader.Path"/>.</param>
    /// <param name="onLoad">Called on the UI thread when the image is ready.</param>
    /// <param name="onError">Called on the UI thread when it cannot be read or decoded.</param>
    /// <returns>The texture, filled when the image is ready.</returns>
    /// <exception cref="ArgumentException"><paramref name="url"/> is an <c>asset://</c> string or not resolvable.</exception>
    public Texture Load(string url, Action<Texture>? onLoad = null, Action<Exception>? onError = null) =>
        Load(Resolve(url), onLoad, onError);

    /// <summary>Loads <paramref name="source"/> and completes when the image is ready (three.js <c>loadAsync</c>).</summary>
    /// <param name="source">An embedded, file, memory, SVG or URI image source.</param>
    /// <param name="cancellationToken">Cancels the read and decode (the decoded image is freed).</param>
    /// <returns>The texture, with its image decoded.</returns>
    /// <exception cref="ArgumentException"><paramref name="source"/> is empty, a native handle or a custom source.</exception>
    public Task<Texture> LoadAsync(ImageSource source, CancellationToken cancellationToken = default)
    {
        Texture texture = Create(source);
        if (cancellationToken.IsCancellationRequested)
        {
            // Pre-cancelled: nothing is queued (three.js has no cancellation; the task is cancelled at once).
            return Task.FromCanceled<Texture>(cancellationToken);
        }

        var completion = new TaskCompletionSource<Texture>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new DecodeJob(texture.Source, source, Fetcher, cancellationToken)
        {
            Texture = texture,
            Completion = completion,
        };
        if (cancellationToken.CanBeCanceled)
        {
            job.Registration = cancellationToken.Register(static j => DecodeScheduler.CancelQueued((DecodeJob)j!), job);
        }

        DecodeScheduler.EnqueueLoad(job);
        return completion.Task;
    }

    /// <summary>Loads the image at <paramref name="url"/> and completes when it is ready.</summary>
    /// <param name="url">The location (<c>http(s)://</c>, <c>file://</c> or an absolute path).</param>
    /// <param name="cancellationToken">Cancels the read and decode.</param>
    /// <returns>The texture, with its image decoded.</returns>
    public Task<Texture> LoadAsync(string url, CancellationToken cancellationToken = default) =>
        LoadAsync(Resolve(url), cancellationToken);

    private Texture Create(in ImageSource source)
    {
        ImageBytesReader.Validate(source, nameof(source));
        var texture = new Texture();
        texture.Source.Origin = source;
        texture.Source.Loader = this;
        return texture;
    }
}
