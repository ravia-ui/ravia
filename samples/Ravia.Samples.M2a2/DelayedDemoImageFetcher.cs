namespace Ravia.Samples.M2a2;

/// <summary>
/// Sample-only <see cref="IImageFetcher"/> intercepting <c>https://demo.ravia.local/...</c> URLs
/// with a configurable asynchronous delay (<see cref="SimulatedDelayMs"/>) and returning cached
/// procedural PNG bytes inside an unmanaged <see cref="UnmanagedByteBuffer"/> (zero LOH <c>byte[]</c>
/// per fetch), delegating all other URIs to the inner <see cref="IImageFetcher"/>.
/// </summary>
internal sealed class DelayedDemoImageFetcher : IImageFetcher, IDisposable
{
    private const string DemoHostPrefix = "https://demo.ravia.local/";

    private static int s_simulatedDelayMs = 450;

    private static readonly Lazy<byte[]> LandscapePng = new(ProceduralPngs.CreateHeroBannerPng);
    private static readonly Lazy<byte[]> PortraitPng = new(static () => ProceduralPngs.CreateAvatarPng(3));
    private static readonly Lazy<byte[]> AlphaPng = new(ProceduralPngs.CreateLogoPng);
    private static readonly Lazy<byte[]> BlurHashPng = new(static () => ProceduralPngs.CreateAvatarPng(7));
    private static readonly Lazy<byte[]> SolidPng = new(static () => ProceduralPngs.CreateAvatarPng(11));

    private readonly IImageFetcher _inner;

    /// <summary>Initializes a new <see cref="DelayedDemoImageFetcher"/> wrapping <paramref name="inner"/>.</summary>
    public DelayedDemoImageFetcher(IImageFetcher inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <summary>
    /// Configurable async delay in milliseconds applied to <c>https://demo.ravia.local/...</c> requests
    /// so the <c>M11d</c> showcase can demonstrate cold async blur-up vs. instant warm-cache remounts.
    /// </summary>
    public static int SimulatedDelayMs
    {
        get => Volatile.Read(ref s_simulatedDelayMs);
        set => Volatile.Write(ref s_simulatedDelayMs, Math.Clamp(value, 0, 5_000));
    }

    /// <inheritdoc />
    public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
    {
        if (source.Kind == ImageSourceKind.Uri &&
            !string.IsNullOrEmpty(source.Location) &&
            source.Location.StartsWith(DemoHostPrefix, StringComparison.OrdinalIgnoreCase))
        {
            int delayMs = SimulatedDelayMs;
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }

            byte[] payload = SelectProceduralPng(source.Location);
            if (payload.Length == 0 || payload.Length > maxBytes)
            {
                return null;
            }

            var buffer = new UnmanagedByteBuffer(payload.Length);
            if (!buffer.TryAppend(payload.AsSpan(), maxBytes))
            {
                buffer.Dispose();
                return null;
            }

            return buffer;
        }

        return await _inner.FetchAsync(source, maxBytes, ct).ConfigureAwait(false);
    }

    private static byte[] SelectProceduralPng(string uri)
    {
        if (uri.Contains("/portrait", StringComparison.OrdinalIgnoreCase))
        {
            return PortraitPng.Value;
        }

        if (uri.Contains("/alpha", StringComparison.OrdinalIgnoreCase))
        {
            return AlphaPng.Value;
        }

        if (uri.Contains("/blurhash", StringComparison.OrdinalIgnoreCase))
        {
            return BlurHashPng.Value;
        }

        if (uri.Contains("/solid", StringComparison.OrdinalIgnoreCase))
        {
            return SolidPng.Value;
        }

        return LandscapePng.Value;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_inner is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
