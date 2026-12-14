using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>Allocation-free fallback <see cref="IAppDirectories"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedAppDirectories : IAppDirectories
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedAppDirectories Instance { get; } = new();

    private UnsupportedAppDirectories()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public string AppDataDirectory => string.Empty;

    /// <inheritdoc />
    public string CacheDirectory => string.Empty;

    /// <inheritdoc />
    public string TempDirectory => Path.GetTempPath();

    /// <inheritdoc />
    public string? DocumentsDirectory => null;

    /// <inheritdoc />
    public bool TrySetExcludeFromBackup(string path, bool exclude)
    {
        _ = path;
        _ = exclude;
        return false;
    }

    /// <inheritdoc />
    public string? GetSharedContainerPath(string groupId)
    {
        _ = groupId;
        return null;
    }
}

/// <summary>Allocation-free fallback <see cref="IWebAuthenticator"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedWebAuthenticator : IWebAuthenticator
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedWebAuthenticator Instance { get; } = new();

    private UnsupportedWebAuthenticator()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<WebAuthenticatorResult> AuthenticateAsync(
        WebAuthenticatorOptions options,
        CancellationToken cancellationToken = default)
    {
        _ = options;
        _ = cancellationToken;
        return ValueTask.FromResult(new WebAuthenticatorResult(
            WebAuthenticatorStatus.Unavailable,
            ErrorMessage: "Web authentication is not available on this host."));
    }
}

/// <summary>Allocation-free fallback <see cref="IDeepLinkService"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedDeepLinkService : IDeepLinkService
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedDeepLinkService Instance { get; } = new();

    private UnsupportedDeepLinkService()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public Uri? InitialUri => null;

    /// <inheritdoc />
    public Uri? LatestUri => null;

    /// <inheritdoc />
    public bool TryConsumeInitialUri([MaybeNullWhen(false)] out Uri uri)
    {
        uri = null;
        return false;
    }

    /// <inheritdoc />
    public IDisposable Subscribe(Action<DeepLinkEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return NoOpSubscription.Instance;
    }

    private sealed class NoOpSubscription : IDisposable
    {
        internal static readonly NoOpSubscription Instance = new();
        public void Dispose() { }
    }
}

/// <summary>Allocation-free fallback <see cref="IMediaPicker"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedMediaPicker : IMediaPicker
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedMediaPicker Instance { get; } = new();

    private UnsupportedMediaPicker()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public bool IsCaptureSupported => false;

    /// <inheritdoc />
    public ValueTask<MediaPickerResult> PickAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        _ = options;
        _ = cancellationToken;
        return ValueTask.FromResult(new MediaPickerResult(
            MediaPickerStatus.Unavailable,
            Array.Empty<MediaPickerItem>(),
            "Media picking is not available on this host."));
    }

    /// <inheritdoc />
    public ValueTask<MediaPickerResult> CaptureAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        _ = options;
        _ = cancellationToken;
        return ValueTask.FromResult(new MediaPickerResult(
            MediaPickerStatus.Unavailable,
            Array.Empty<MediaPickerItem>(),
            "Camera capture is not available on this host."));
    }
}

/// <summary>Allocation-free fallback <see cref="IPrintService"/> for unsupported or headless hosts.</summary>
public sealed class UnsupportedPrintService : IPrintService
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedPrintService Instance { get; } = new();

    private UnsupportedPrintService()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<PrintResult> PrintAsync(
        PrintRequest request,
        CancellationToken cancellationToken = default)
    {
        _ = request;
        _ = cancellationToken;
        return ValueTask.FromResult(new PrintResult(
            PrintStatus.Unavailable,
            "Printing is not available on this host."));
    }
}
