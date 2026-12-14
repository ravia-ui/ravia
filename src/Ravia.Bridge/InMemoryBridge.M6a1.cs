using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>Deterministic in-memory <see cref="IAppDirectories"/> test double.</summary>
public sealed class InMemoryAppDirectories : IAppDirectories
{
    private readonly Dictionary<string, bool> _backupExclusions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _sharedContainers = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private readonly string _root;

    /// <summary>Creates an <see cref="InMemoryAppDirectories"/> with deterministic temp-scoped paths.</summary>
    public InMemoryAppDirectories(
        string? appDataDirectory = null,
        string? cacheDirectory = null,
        string? tempDirectory = null,
        string? documentsDirectory = null)
    {
        _root = Path.Combine(Path.GetTempPath(), "ravia-inmemory");
        AppDataDirectory = appDataDirectory ?? Path.Combine(_root, "data");
        CacheDirectory = cacheDirectory ?? Path.Combine(_root, "cache");
        TempDirectory = tempDirectory ?? Path.Combine(_root, "tmp");
        DocumentsDirectory = documentsDirectory ?? Path.Combine(_root, "docs");
    }

    /// <summary>
    /// When <c>true</c> (default), valid group IDs without an explicit mapping in
    /// <see cref="SetSharedContainerPath"/> resolve deterministically under a temp-scoped <c>shared</c> folder.
    /// </summary>
    public bool AutoResolveSharedContainers { get; set; } = true;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public string AppDataDirectory { get; set; }

    /// <inheritdoc />
    public string CacheDirectory { get; set; }

    /// <inheritdoc />
    public string TempDirectory { get; set; }

    /// <inheritdoc />
    public string? DocumentsDirectory { get; set; }

    /// <inheritdoc />
    public bool TrySetExcludeFromBackup(string path, bool exclude)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        lock (_lock)
        {
            _backupExclusions[path] = exclude;
        }

        return true;
    }

    /// <summary>Returns whether <paramref name="path"/> was marked excluded from backup via <see cref="TrySetExcludeFromBackup"/>.</summary>
    public bool IsExcludedFromBackup(string path)
    {
        lock (_lock)
        {
            return _backupExclusions.TryGetValue(path, out bool excluded) && excluded;
        }
    }

    /// <summary>
    /// Configures an explicit shared container path (or <c>null</c> to simulate an unentitled App Group)
    /// for <paramref name="groupId"/>.
    /// </summary>
    public void SetSharedContainerPath(string groupId, string? path)
    {
        if (!AppDirectoryGroupId.TryValidate(groupId, out string normalized))
        {
            throw new ArgumentException("Invalid shared container group identifier.", nameof(groupId));
        }

        lock (_lock)
        {
            _sharedContainers[normalized] = string.IsNullOrWhiteSpace(path) ? null : path;
        }
    }

    /// <inheritdoc />
    public string? GetSharedContainerPath(string groupId)
    {
        if (!AppDirectoryGroupId.TryValidate(groupId, out string normalized))
        {
            return null;
        }

        lock (_lock)
        {
            if (_sharedContainers.TryGetValue(normalized, out string? explicitPath))
            {
                return explicitPath;
            }
        }

        return AutoResolveSharedContainers
            ? Path.Combine(_root, "shared", normalized)
            : null;
    }
}

/// <summary>Deterministic in-memory <see cref="IWebAuthenticator"/> test double.</summary>
public sealed class InMemoryWebAuthenticator : IWebAuthenticator
{
    private readonly Queue<WebAuthenticatorResult> _results = new();
    private readonly List<WebAuthenticatorOptions> _history = new();

    /// <summary>All authentication requests submitted so far.</summary>
    public IReadOnlyList<WebAuthenticatorOptions> History => _history;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <summary>Enqueues the next outcome returned by <see cref="AuthenticateAsync"/>.</summary>
    public void EnqueueResult(WebAuthenticatorResult result) => _results.Enqueue(result);

    /// <inheritdoc />
    public ValueTask<WebAuthenticatorResult> AuthenticateAsync(
        WebAuthenticatorOptions options,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
        }

        if (!options.IsValid)
        {
            return ValueTask.FromResult(new WebAuthenticatorResult(
                WebAuthenticatorStatus.InvalidRequest,
                ErrorMessage: "WebAuthenticatorOptions requires an absolute HTTP(S) AuthorizeUri and an absolute CallbackUri."));
        }

        _history.Add(options);
        if (_results.Count > 0)
        {
            return ValueTask.FromResult(_results.Dequeue());
        }

        return ValueTask.FromResult(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
    }
}

/// <summary>Deterministic in-memory <see cref="IDeepLinkService"/> test double.</summary>
public sealed class InMemoryDeepLinkService : IDeepLinkService
{
    private readonly Lock _lock = new();
    private readonly List<Action<DeepLinkEvent>> _subscribers = new();
    private Uri? _initialUri;
    private Uri? _latestUri;
    private bool _initialConsumed;

    /// <summary>Creates an <see cref="InMemoryDeepLinkService"/> optionally seeded with a cold-launch <paramref name="initialUri"/>.</summary>
    public InMemoryDeepLinkService(Uri? initialUri = null)
    {
        _initialUri = initialUri;
        _latestUri = initialUri;
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public Uri? InitialUri
    {
        get
        {
            lock (_lock)
            {
                return _initialConsumed ? null : _initialUri;
            }
        }
    }

    /// <inheritdoc />
    public Uri? LatestUri
    {
        get
        {
            lock (_lock)
            {
                return _latestUri;
            }
        }
    }

    /// <summary>Sets or resets the cold-launch <see cref="InitialUri"/> before consumption.</summary>
    public void SetInitialUri(Uri? uri)
    {
        lock (_lock)
        {
            _initialUri = uri;
            _initialConsumed = false;
            if (uri is not null)
            {
                _latestUri = uri;
            }
        }
    }

    /// <summary>Simulates a runtime deep link delivery to all active subscribers.</summary>
    public void SimulateUri(Uri uri, string? sourceApplication = null, bool isInitialLaunch = false)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Action<DeepLinkEvent>[] snapshot;
        lock (_lock)
        {
            if (isInitialLaunch && _initialUri is null && !_initialConsumed)
            {
                _initialUri = uri;
            }

            _latestUri = uri;
            snapshot = _subscribers.Count > 0 ? _subscribers.ToArray() : Array.Empty<Action<DeepLinkEvent>>();
        }

        var evt = new DeepLinkEvent(uri, sourceApplication, isInitialLaunch);
        for (int i = 0; i < snapshot.Length; i++)
        {
            snapshot[i](evt);
        }
    }

    /// <inheritdoc />
    public bool TryConsumeInitialUri([MaybeNullWhen(false)] out Uri uri)
    {
        lock (_lock)
        {
            if (!_initialConsumed && _initialUri is not null)
            {
                uri = _initialUri;
                _initialConsumed = true;
                return true;
            }
        }

        uri = null;
        return false;
    }

    /// <inheritdoc />
    public IDisposable Subscribe(Action<DeepLinkEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_lock)
        {
            _subscribers.Add(handler);
        }

        return new Subscription(this, handler);
    }

    private void Unsubscribe(Action<DeepLinkEvent> handler)
    {
        lock (_lock)
        {
            _ = _subscribers.Remove(handler);
        }
    }

    private sealed class Subscription(InMemoryDeepLinkService owner, Action<DeepLinkEvent> handler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Unsubscribe(handler);
            }
        }
    }
}

/// <summary>Deterministic in-memory <see cref="IMediaPicker"/> test double.</summary>
public sealed class InMemoryMediaPicker : IMediaPicker
{
    private readonly Queue<MediaPickerResult> _pickResults = new();
    private readonly Queue<MediaPickerResult> _captureResults = new();

    /// <summary>Last options passed to <see cref="PickAsync"/>.</summary>
    public MediaPickerOptions? LastPickOptions { get; private set; }

    /// <summary>Last options passed to <see cref="CaptureAsync"/>.</summary>
    public MediaPickerOptions? LastCaptureOptions { get; private set; }

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public bool IsCaptureSupported { get; set; } = true;

    /// <summary>Enqueues the next result returned by <see cref="PickAsync"/>.</summary>
    public void EnqueuePickResult(MediaPickerResult result) => _pickResults.Enqueue(result);

    /// <summary>Enqueues the next result returned by <see cref="CaptureAsync"/>.</summary>
    public void EnqueueCaptureResult(MediaPickerResult result) => _captureResults.Enqueue(result);

    /// <inheritdoc />
    public ValueTask<MediaPickerResult> PickAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        LastPickOptions = options;
        if (!IsSupported)
        {
            return ValueTask.FromResult(new MediaPickerResult(MediaPickerStatus.Unavailable, Array.Empty<MediaPickerItem>()));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(MediaPickerResult.Cancelled);
        }

        return ValueTask.FromResult(_pickResults.Count > 0 ? _pickResults.Dequeue() : MediaPickerResult.Cancelled);
    }

    /// <inheritdoc />
    public ValueTask<MediaPickerResult> CaptureAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        LastCaptureOptions = options;
        if (!IsCaptureSupported)
        {
            return ValueTask.FromResult(new MediaPickerResult(MediaPickerStatus.Unavailable, Array.Empty<MediaPickerItem>()));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(MediaPickerResult.Cancelled);
        }

        return ValueTask.FromResult(_captureResults.Count > 0 ? _captureResults.Dequeue() : MediaPickerResult.Cancelled);
    }
}

/// <summary>Deterministic in-memory <see cref="IPrintService"/> test double.</summary>
public sealed class InMemoryPrintService : IPrintService
{
    private readonly List<PrintRequest> _history = new();

    /// <summary>All valid print requests submitted so far.</summary>
    public IReadOnlyList<PrintRequest> History => _history;

    /// <summary>Status returned for valid non-cancelled print requests (defaults to <see cref="PrintStatus.Completed"/>).</summary>
    public PrintStatus NextStatus { get; set; } = PrintStatus.Completed;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public ValueTask<PrintResult> PrintAsync(
        PrintRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Cancelled));
        }

        if (!request.IsValid)
        {
            return ValueTask.FromResult(new PrintResult(
                PrintStatus.InvalidRequest,
                "PrintRequest requires a non-empty JobName and a valid FilePath or TextContent."));
        }

        _history.Add(request);
        return ValueTask.FromResult(new PrintResult(NextStatus));
    }
}

public sealed partial class InMemoryRaviaBridge
{
    /// <summary>Strongly typed in-memory application directories double.</summary>
    public InMemoryAppDirectories AppDirectories { get; }

    /// <summary>Strongly typed in-memory web authenticator double.</summary>
    public InMemoryWebAuthenticator WebAuthenticator { get; }

    /// <summary>Strongly typed in-memory deep-link service double.</summary>
    public InMemoryDeepLinkService DeepLinks { get; }

    /// <summary>Strongly typed in-memory media picker double.</summary>
    public InMemoryMediaPicker MediaPicker { get; }

    /// <summary>Strongly typed in-memory print service double.</summary>
    public InMemoryPrintService Print { get; }

    /// <summary>Underlying O(1) generic-slot <see cref="RaviaBridgeServices"/> registry for custom plugins and overrides.</summary>
    public RaviaBridgeServices Services => _services;

    IAppDirectories IRaviaBridge.AppDirectories => _services.AppDirectories;
    IWebAuthenticator IRaviaBridge.WebAuthenticator => _services.WebAuthenticator;
    IDeepLinkService IRaviaBridge.DeepLinks => _services.DeepLinks;
    IMediaPicker IRaviaBridge.MediaPicker => _services.MediaPicker;
    IPrintService IRaviaBridge.Print => _services.Print;

    /// <inheritdoc />
    public bool TryGetService<TService>([MaybeNullWhen(false)] out TService service)
        where TService : class =>
        _services.TryGetService(out service);

    /// <inheritdoc />
    public TService? GetService<TService>()
        where TService : class =>
        _services.GetService<TService>();

    /// <inheritdoc />
    public TService GetRequiredService<TService>()
        where TService : class =>
        _services.GetRequiredService<TService>();

    /// <inheritdoc />
    public object? GetService(Type serviceType) => _services.GetService(serviceType);

    /// <inheritdoc />
    public bool TryGetOverride(Type serviceType, [MaybeNullWhen(false)] out object value) =>
        _services.TryGetOverride(serviceType, out value);

    /// <summary>Registers a custom plugin/service in the underlying O(1) slot table.</summary>
    public void RegisterService<TService>(TService instance, bool ownsLifetime = true)
        where TService : class =>
        _services.RegisterService(instance, ownsLifetime);

    /// <summary>Replaces a built-in or custom service with an explicit override.</summary>
    public void ReplaceService<TService>(TService instance, bool ownsLifetime = true)
        where TService : class =>
        _services.ReplaceService(instance, ownsLifetime);
}
