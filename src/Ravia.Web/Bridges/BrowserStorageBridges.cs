using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>Persistence mode for <see cref="BrowserSecureStore"/>.</summary>
public enum BrowserSecureStoreMode : byte
{
    /// <summary>
    /// Tab-scoped WebCrypto AES-256-GCM encryption: stores a random 128-bit <c>tabSessionId</c> in
    /// <c>sessionStorage</c> (<c>ravia.sec.__tab</c>) and a non-extractable <c>CryptoKey</c> in IndexedDB
    /// (8-entry pruning ring) so secrets survive <c>F5</c> reloads and same-tab OIDC redirects while
    /// evaporating automatically when the tab closes.
    /// </summary>
    SessionEncrypted = 0,

    /// <summary>
    /// Origin-scoped persistent WebCrypto AES-256-GCM encryption: stores a non-extractable master
    /// <c>CryptoKey</c> and ciphertexts in IndexedDB across browser restarts.
    /// </summary>
    PersistentIndexedDb = 1,
}

/// <summary>Configuration options for <see cref="BrowserSecureStore"/>.</summary>
/// <param name="Mode">Encryption and persistence mode (defaults to <see cref="BrowserSecureStoreMode.SessionEncrypted"/>).</param>
public readonly record struct BrowserSecureStoreOptions(
    BrowserSecureStoreMode Mode = BrowserSecureStoreMode.SessionEncrypted);

/// <summary>
/// Browser <see cref="ISecureStore"/> backed by WebCrypto AES-256-GCM with non-extractable <c>CryptoKey</c> handles.
/// </summary>
/// <remarks>
/// <b>Browser Security Model:</b> Web origins have no hardware-isolated OS keychain API. Browser secure storage
/// encrypts values at rest with non-extractable <c>SubtleCrypto</c> keys and fails closed (<see cref="SecureStoreStatus.Unavailable"/>,
/// never plaintext) in insecure HTTP contexts or blocked private browsing, but it does <b>not</b> defend against
/// same-origin XSS. Prefer <c>HttpOnly</c> cookies or a Backend-for-Frontend (BFF) for long-lived refresh tokens.
/// </remarks>
public sealed class BrowserSecureStore : ISecureStore
{
    private readonly IBrowserStorageInterop _interop;
    private readonly string _modeToken;

    /// <summary>Creates a <see cref="BrowserSecureStore"/> backed by <paramref name="interop"/> and <paramref name="options"/>.</summary>
    public BrowserSecureStore(IBrowserStorageInterop interop, BrowserSecureStoreOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        Mode = options.Mode;
        _modeToken = options.Mode == BrowserSecureStoreMode.PersistentIndexedDb ? "persistent" : "session";
    }

    /// <summary>Active browser secure storage encryption/persistence mode.</summary>
    public BrowserSecureStoreMode Mode { get; }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported && _interop.IsSecureCryptoAvailable();

    /// <inheritdoc />
    public async ValueTask<SecureStoreResult> GetAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);

        if (cancellationToken.IsCancellationRequested)
        {
            return new SecureStoreResult(SecureStoreStatus.AccessDenied, ErrorMessage: "Cancelled.");
        }

        if (!IsSupported)
        {
            return new SecureStoreResult(SecureStoreStatus.Unavailable, ErrorMessage: "WebCrypto secure storage is unavailable in this context.");
        }

        string raw = await _interop.SecureStoreGetAsync(_modeToken, service, account).ConfigureAwait(false);
        if (raw.StartsWith("ok:", StringComparison.Ordinal))
        {
            return SecureStoreResult.Found(raw[3..]);
        }

        return raw switch
        {
            "not_found" => SecureStoreResult.Missing,
            "unavailable" => new SecureStoreResult(SecureStoreStatus.Unavailable),
            "access_denied" => new SecureStoreResult(SecureStoreStatus.AccessDenied),
            _ => new SecureStoreResult(
                SecureStoreStatus.Error,
                ErrorMessage: raw.StartsWith("error:", StringComparison.Ordinal) ? raw[6..] : raw),
        };
    }

    /// <inheritdoc />
    public async ValueTask<SecureStoreStatus> SetAsync(
        string service,
        string account,
        string secret,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentNullException.ThrowIfNull(secret);

        if (cancellationToken.IsCancellationRequested)
        {
            return SecureStoreStatus.AccessDenied;
        }

        if (!IsSupported)
        {
            return SecureStoreStatus.Unavailable;
        }

        string raw = await _interop.SecureStoreSetAsync(_modeToken, service, account, secret).ConfigureAwait(false);
        return ParseStatus(raw);
    }

    /// <inheritdoc />
    public async ValueTask<SecureStoreStatus> RemoveAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);

        if (cancellationToken.IsCancellationRequested)
        {
            return SecureStoreStatus.AccessDenied;
        }

        if (!IsSupported)
        {
            return SecureStoreStatus.Unavailable;
        }

        string raw = await _interop.SecureStoreRemoveAsync(_modeToken, service, account).ConfigureAwait(false);
        return ParseStatus(raw);
    }

    private static SecureStoreStatus ParseStatus(string raw) =>
        raw switch
        {
            "ok" => SecureStoreStatus.Ok,
            "not_found" => SecureStoreStatus.NotFound,
            "unavailable" => SecureStoreStatus.Unavailable,
            "access_denied" => SecureStoreStatus.AccessDenied,
            _ => SecureStoreStatus.Error,
        };
}

/// <summary>Configuration options for <see cref="BrowserRestorationHostSource"/>.</summary>
/// <param name="StorageKey">Storage key under <c>sessionStorage</c> (or <c>localStorage</c> when <see cref="RestorationOptions.PersistAcrossDesktopLaunches"/> is <c>true</c>).</param>
/// <param name="Restoration">Byte budgets and cross-launch persistence flag for <see cref="HostRestorationState"/>.</param>
public readonly record struct BrowserRestorationOptions(
    string StorageKey = "ravia.restoration.default",
    RestorationOptions Restoration = default);

/// <summary>
/// Synchronous, <c>bfcache</c>-safe browser <see cref="IRestorationHostSource"/> plugging directly into
/// <see cref="HostRestorationState"/>. Persists Base64-encoded <c>"RVRS"</c> binary snapshots in
/// <c>sessionStorage</c> (default, tab-isolated) or <c>localStorage</c> (when
/// <see cref="RestorationOptions.PersistAcrossDesktopLaunches"/> is <c>true</c>), flushing synchronously
/// on <c>pagehide</c> and <c>visibilitychange</c> (<c>hidden</c>) without attaching <c>unload</c>.
/// </summary>
public sealed class BrowserRestorationHostSource : IRestorationHostSource, IDisposable
{
    private readonly Lock _lock = new();
    private readonly IBrowserStorageInterop _interop;
    private readonly string _storageKey;
    private readonly RestorationOptions _options;
    private readonly bool _useLocalStorage;
    private Func<byte[]?>? _captureSnapshot;
    private IDisposable? _lifecycleRegistration;
    private bool _initialTaken;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserRestorationHostSource"/> backed by <paramref name="interop"/>.</summary>
    public BrowserRestorationHostSource(
        IBrowserStorageInterop interop,
        BrowserRestorationOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _storageKey = string.IsNullOrWhiteSpace(options.StorageKey) ? "ravia.restoration.default" : options.StorageKey;
        _options = options.Restoration.Normalize();
        _useLocalStorage = _options.PersistAcrossDesktopLaunches;
    }

    /// <inheritdoc />
    public bool IsSupported =>
        _interop.IsSupported &&
        (_useLocalStorage ? _interop.IsLocalStorageAvailable() : _interop.IsSessionStorageAvailable());

    /// <inheritdoc />
    public RestorationOptions Options => _options;

    /// <summary>Storage key used in <c>sessionStorage</c> or <c>localStorage</c>.</summary>
    public string StorageKey => _storageKey;

    /// <inheritdoc />
    public byte[]? TakeInitialSnapshot()
    {
        lock (_lock)
        {
            if (_initialTaken || _disposed)
            {
                return null;
            }

            _initialTaken = true;
        }

        if (!IsSupported)
        {
            return null;
        }

        string? encoded = _useLocalStorage
            ? _interop.StorageGetItem(_storageKey)
            : _interop.SessionStorageGetItem(_storageKey);
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return null;
        }

        try
        {
            byte[] bytes = Convert.FromBase64String(encoded);
            return RaviaRestorationCodec.IsValidSnapshot(bytes, _options.MaxTotalBytes) ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public IDisposable RegisterSaveHandler(Func<byte[]?> captureSnapshot)
    {
        ArgumentNullException.ThrowIfNull(captureSnapshot);
        lock (_lock)
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            _captureSnapshot = captureSnapshot;
            _lifecycleRegistration ??= _interop.RegisterPageLifecycleSave(FlushSnapshot);
        }

        return new Registration(this, captureSnapshot);
    }

    /// <summary>Synchronously captures and persists the current restoration snapshot.</summary>
    public void FlushSnapshot()
    {
        Func<byte[]?>? capture;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            capture = _captureSnapshot;
        }

        if (capture is null || !IsSupported)
        {
            return;
        }

        byte[]? bytes = capture();
        if (bytes is null || bytes.Length == 0 || bytes.Length > _options.MaxTotalBytes)
        {
            return;
        }

        string encoded = Convert.ToBase64String(bytes);
        _ = _useLocalStorage
            ? _interop.TryStorageSetItem(_storageKey, encoded)
            : _interop.TrySessionStorageSetItem(_storageKey, encoded);
    }

    /// <inheritdoc />
    public void ClearPersistedSnapshot()
    {
        if (_useLocalStorage)
        {
            _interop.StorageRemoveItem(_storageKey);
        }
        else
        {
            _interop.SessionStorageRemoveItem(_storageKey);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IDisposable? reg;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _captureSnapshot = null;
            reg = _lifecycleRegistration;
            _lifecycleRegistration = null;
        }

        reg?.Dispose();
    }

    private void ClearHandlerIfMatches(Func<byte[]?> handler)
    {
        IDisposable? reg = null;
        lock (_lock)
        {
            if (ReferenceEquals(_captureSnapshot, handler))
            {
                _captureSnapshot = null;
                reg = _lifecycleRegistration;
                _lifecycleRegistration = null;
            }
        }

        reg?.Dispose();
    }

    private sealed class Registration(BrowserRestorationHostSource owner, Func<byte[]?> handler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.ClearHandlerIfMatches(handler);
            }
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        internal static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}

/// <summary>
/// Browser <see cref="IAppDirectories"/> exposing origin-scoped virtual OPFS directory paths and
/// OPFS availability detection.
/// </summary>
/// <remarks>
/// <b>Browser Persistence &amp; <c>Ravia.Sqlite</c> Roadmap:</b> Web origins are sandboxed and cannot share
/// native OS App Group containers (<see cref="GetSharedContainerPath"/> validates the group identifier and
/// returns <c>null</c>). Use <see cref="IPreferences"/> (<c>localStorage</c>) for small settings,
/// <see cref="IRestorationState"/> (<c>sessionStorage</c>) for tab-reload state, and <see cref="ISecureStore"/>
/// (WebCrypto AES-256-GCM) for session-scoped secrets. <c>Ravia.Sqlite</c> currently targets NativeAOT OS SQLite
/// (<c>libsqlite3</c>/<c>e_sqlite3</c>); browser WASM SQLite over OPFS <c>FileSystemSyncAccessHandle</c>
/// (dedicated Web Worker + <c>COOP</c>/<c>COEP</c> headers) is planned as a dedicated future slice.
/// </remarks>
public sealed class BrowserAppDirectories : IAppDirectories
{
    private readonly IBrowserStorageInterop _interop;

    /// <summary>Creates a <see cref="BrowserAppDirectories"/> backed by <paramref name="interop"/>.</summary>
    public BrowserAppDirectories(IBrowserStorageInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <summary>True when the browser exposes Origin Private File System (<c>navigator.storage.getDirectory</c>).</summary>
    public bool IsOpfsAvailable => _interop.IsSupported && _interop.IsOpfsAvailable();

    /// <inheritdoc />
    public string AppDataDirectory => "/opfs/app-data";

    /// <inheritdoc />
    public string CacheDirectory => "/opfs/cache";

    /// <inheritdoc />
    public string TempDirectory => "/opfs/tmp";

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
        _ = AppDirectoryGroupId.TryValidate(groupId, out _);
        return null;
    }
}
