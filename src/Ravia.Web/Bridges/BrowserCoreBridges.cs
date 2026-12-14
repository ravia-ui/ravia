using System.Globalization;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>Browser <see cref="IPrintService"/> delegating to <c>window.print()</c>.</summary>
public sealed class BrowserPrintService : IPrintService
{
    private readonly IBrowserCoreInterop _interop;

    /// <summary>Creates a <see cref="BrowserPrintService"/> backed by <paramref name="interop"/>.</summary>
    public BrowserPrintService(IBrowserCoreInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public ValueTask<PrintResult> PrintAsync(PrintRequest request, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Cancelled));
        }

        if (!request.IsValid)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.InvalidRequest, "Invalid print request."));
        }

        if (!_interop.IsSupported)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Unavailable));
        }

        bool ok = _interop.PrintDocument(request.JobName, request.TextContent ?? request.FilePath, request.Landscape);
        return ValueTask.FromResult(new PrintResult(ok ? PrintStatus.Completed : PrintStatus.Error));
    }
}

/// <summary>Browser <see cref="IClipboard"/> backed by <c>navigator.clipboard</c> with a zero-GC UTF-8 cache.</summary>
public sealed class BrowserClipboard : IClipboard
{
    private readonly IBrowserCoreInterop _interop;
    private byte[] _cache = new byte[512];
    private int _cacheLen;

    /// <summary>Creates a <see cref="BrowserClipboard"/> backed by <paramref name="interop"/>.</summary>
    public BrowserClipboard(IBrowserCoreInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
    {
        if (destination.IsEmpty)
        {
            bytesWritten = 0;
            return false;
        }

        if (_cacheLen == 0)
        {
            string? remote = _interop.ClipboardReadText();
            if (!string.IsNullOrEmpty(remote))
            {
                CacheString(remote);
            }
        }

        if (_cacheLen == 0)
        {
            bytesWritten = 0;
            return false;
        }

        int copyLen = Math.Min(_cacheLen, destination.Length);
        while (copyLen > 0 && copyLen < _cacheLen && (_cache[copyLen] & 0xC0) == 0x80)
        {
            copyLen--;
        }

        _cache.AsSpan(0, copyLen).CopyTo(destination);
        bytesWritten = copyLen;
        return copyLen > 0;
    }

    /// <inheritdoc />
    public void WriteUtf8(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > _cache.Length)
        {
            _cache = new byte[Math.Max(utf8.Length, _cache.Length * 2)];
        }

        utf8.CopyTo(_cache);
        _cacheLen = utf8.Length;
        string text = utf8.IsEmpty ? string.Empty : Encoding.UTF8.GetString(utf8);
        _interop.ClipboardWriteText(text);
    }

    /// <inheritdoc />
    public string? GetText()
    {
        string? remote = _interop.ClipboardReadText();
        if (remote is not null)
        {
            CacheString(remote);
            return remote.Length == 0 ? null : remote;
        }

        return _cacheLen == 0 ? null : Encoding.UTF8.GetString(_cache, 0, _cacheLen);
    }

    /// <inheritdoc />
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        CacheString(text);
        _interop.ClipboardWriteText(text);
    }

    private void CacheString(string text)
    {
        int maxBytes = Encoding.UTF8.GetMaxByteCount(text.Length);
        if (maxBytes > _cache.Length)
        {
            _cache = new byte[Math.Max(maxBytes, _cache.Length * 2)];
        }

        _cacheLen = Encoding.UTF8.GetBytes(text.AsSpan(), _cache);
    }
}

/// <summary>
/// Browser <see cref="IPreferences"/> backed by <c>window.localStorage</c> with isolated default vs. named
/// suites, key validation, and graceful quota/private-mode handling.
/// </summary>
public sealed class BrowserPreferences : IPreferences
{
    private const string DefaultSuitePrefix = "ravia.pref.default.";
    private const string NamedSuitePrefix = "ravia.pref.suite.";
    private readonly IBrowserStorageInterop _interop;

    /// <summary>Creates a <see cref="BrowserPreferences"/> backed by <paramref name="interop"/>.</summary>
    public BrowserPreferences(IBrowserStorageInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported && _interop.IsLocalStorageAvailable();

    /// <summary>True when the most recent preference write succeeded without quota or private-mode rejection.</summary>
    public bool LastWriteSucceeded { get; private set; } = true;

    private static string BuildSuitePrefix(string? sharedName) =>
        string.IsNullOrEmpty(sharedName)
            ? DefaultSuitePrefix
            : string.Concat(NamedSuitePrefix, Uri.EscapeDataString(sharedName), ":");

    private static string BuildKey(string key, string? sharedName)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return BuildSuitePrefix(sharedName) + key;
    }

    /// <inheritdoc />
    public bool ContainsKey(string key, string? sharedName = null) =>
        _interop.StorageGetItem(BuildKey(key, sharedName)) is not null;

    /// <inheritdoc />
    public void Remove(string key, string? sharedName = null) =>
        _interop.StorageRemoveItem(BuildKey(key, sharedName));

    /// <inheritdoc />
    public void Clear(string? sharedName = null) =>
        _interop.StorageClearPrefix(BuildSuitePrefix(sharedName));

    /// <inheritdoc />
    public string? GetString(string key, string? defaultValue = null, string? sharedName = null) =>
        _interop.StorageGetItem(BuildKey(key, sharedName)) ?? defaultValue;

    /// <inheritdoc />
    public void SetString(string key, string value, string? sharedName = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        LastWriteSucceeded = _interop.TryStorageSetItem(BuildKey(key, sharedName), value);
    }

    /// <inheritdoc />
    public bool GetBool(string key, bool defaultValue = false, string? sharedName = null)
    {
        string? raw = _interop.StorageGetItem(BuildKey(key, sharedName));
        return raw is not null && bool.TryParse(raw, out bool parsed) ? parsed : defaultValue;
    }

    /// <inheritdoc />
    public void SetBool(string key, bool value, string? sharedName = null) =>
        LastWriteSucceeded = _interop.TryStorageSetItem(BuildKey(key, sharedName), value ? "true" : "false");

    /// <inheritdoc />
    public int GetInt(string key, int defaultValue = 0, string? sharedName = null)
    {
        string? raw = _interop.StorageGetItem(BuildKey(key, sharedName));
        return raw is not null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : defaultValue;
    }

    /// <inheritdoc />
    public void SetInt(string key, int value, string? sharedName = null) =>
        LastWriteSucceeded = _interop.TryStorageSetItem(BuildKey(key, sharedName), value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc />
    public double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null)
    {
        string? raw = _interop.StorageGetItem(BuildKey(key, sharedName));
        return raw is not null && double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double parsed) ? parsed : defaultValue;
    }

    /// <inheritdoc />
    public void SetDouble(string key, double value, string? sharedName = null) =>
        LastWriteSucceeded = _interop.TryStorageSetItem(BuildKey(key, sharedName), value.ToString("R", CultureInfo.InvariantCulture));
}

/// <summary>
/// Browser <see cref="IConnectivity"/> backed by <c>navigator.onLine</c>, <c>navigator.connection</c>,
/// and on-demand <c>online</c>/<c>offline</c>/<c>change</c> listeners (0% idle CPU when unsubscribed,
/// 0 B GC on <see cref="CurrentState"/>).
/// </summary>
public sealed class BrowserConnectivity : IConnectivity, IDisposable
{
    private readonly Lock _lock = new();
    private readonly IBrowserDeviceInterop _interop;
    private readonly Action<bool, int, bool> _onChangedCallback;
    private Action<ConnectivityState>? _handlers;
    private IDisposable? _observerRegistration;
    private ConnectivityState _state;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserConnectivity"/> backed by <paramref name="interop"/>.</summary>
    public BrowserConnectivity(IBrowserDeviceInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _onChangedCallback = OnInteropConnectivityChanged;
        _state = ReadCurrentState(interop);
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public ConnectivityState CurrentState => _state;

    /// <inheritdoc />
    public event Action<ConnectivityState>? ConnectivityChanged
    {
        add
        {
            if (value is null)
            {
                return;
            }

            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                bool wasEmpty = _handlers is null;
                _handlers += value;
                if (wasEmpty && _handlers is not null && _observerRegistration is null)
                {
                    _observerRegistration = _interop.RegisterConnectivityObserver(_onChangedCallback);
                }
            }
        }
        remove
        {
            if (value is null)
            {
                return;
            }

            IDisposable? toDispose = null;
            lock (_lock)
            {
                _handlers -= value;
                if (_handlers is null && _observerRegistration is not null)
                {
                    toDispose = _observerRegistration;
                    _observerRegistration = null;
                }
            }

            toDispose?.Dispose();
        }
    }

    /// <summary>
    /// Notifies observers when the browser fires <c>online</c> or <c>offline</c>, preserving
    /// <c>navigator.connection</c> transport profiles when online.
    /// </summary>
    public void NotifyOnlineChanged(bool isOnline)
    {
        if (!isOnline)
        {
            NotifyConnectivityChanged(false, ConnectionProfiles.None, isConstrained: false);
            return;
        }

        _interop.GetConnectivityInfo(out int profileMask, out bool isConstrained);
        ConnectionProfiles profiles = NormalizeProfiles(profileMask);
        NotifyConnectivityChanged(true, profiles, isConstrained);
    }

    /// <summary>Notifies observers of an explicit browser connectivity and transport profile transition.</summary>
    public void NotifyConnectivityChanged(bool isOnline, ConnectionProfiles profiles, bool isConstrained = false)
    {
        ConnectivityState next = BuildState(isOnline, profiles, isConstrained);
        Action<ConnectivityState>? snapshot;
        lock (_lock)
        {
            if (_disposed || next == _state)
            {
                return;
            }

            _state = next;
            snapshot = _handlers;
        }

        snapshot?.Invoke(next);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IDisposable? toDispose;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _handlers = null;
            toDispose = _observerRegistration;
            _observerRegistration = null;
        }

        toDispose?.Dispose();
    }

    private void OnInteropConnectivityChanged(bool isOnline, int profileMask, bool isConstrained) =>
        NotifyConnectivityChanged(isOnline, NormalizeProfiles(profileMask), isConstrained);

    private static ConnectivityState ReadCurrentState(IBrowserDeviceInterop interop)
    {
        if (!interop.IsOnline())
        {
            return ConnectivityState.Offline;
        }

        interop.GetConnectivityInfo(out int profileMask, out bool isConstrained);
        return BuildState(true, NormalizeProfiles(profileMask), isConstrained);
    }

    private static ConnectionProfiles NormalizeProfiles(int profileMask) =>
        profileMask == 0 ? ConnectionProfiles.Unknown : (ConnectionProfiles)profileMask;

    private static ConnectivityState BuildState(bool isOnline, ConnectionProfiles profiles, bool isConstrained)
    {
        if (!isOnline)
        {
            return ConnectivityState.Offline;
        }

        NetworkAccess access = isConstrained ? NetworkAccess.ConstrainedInternet : NetworkAccess.Internet;
        ConnectionProfiles effective = profiles == ConnectionProfiles.None ? ConnectionProfiles.Unknown : profiles;
        return new ConnectivityState(access, effective);
    }
}

/// <summary>Browser <see cref="ILauncher"/> delegating external URIs to <c>window.open</c> or anchor activation for <c>mailto:</c>/<c>tel:</c>.</summary>
public sealed class BrowserLauncher : ILauncher
{
    private readonly IBrowserCoreInterop _interop;

    /// <summary>Creates a <see cref="BrowserLauncher"/> backed by <paramref name="interop"/>.</summary>
    public BrowserLauncher(IBrowserCoreInterop interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public ValueTask<bool> CanOpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return ValueTask.FromResult(IsSafeBrowserUri(uri) && _interop.IsSupported);
    }

    /// <inheritdoc />
    public ValueTask<LauncherResult> OpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Cancelled));
        }

        if (!IsSafeBrowserUri(uri))
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.InvalidUri));
        }

        bool opened = _interop.OpenUrl(uri.AbsoluteUri);
        return ValueTask.FromResult(opened ? LauncherResult.Opened : new LauncherResult(LauncherStatus.CannotOpen));
    }

    private static bool IsSafeBrowserUri(Uri? uri) =>
        uri is { IsAbsoluteUri: true } &&
        (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(uri.Scheme, Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(uri.Scheme, "tel", StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public ValueTask<LauncherResult> OpenFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        _ = filePath;
        _ = cancellationToken;
        return ValueTask.FromResult(new LauncherResult(LauncherStatus.Unavailable, "Direct local file launch is sandboxed in browsers."));
    }
}

/// <summary>Configuration options for <see cref="BrowserShare"/>.</summary>
/// <param name="FallbackToClipboard">
/// When <c>true</c> (default), copies shareable text/URL payloads to the clipboard when <c>navigator.share</c> is unavailable.
/// </param>
public readonly record struct BrowserShareOptions(bool FallbackToClipboard = true)
{
    /// <summary>Creates default share options with clipboard fallback enabled.</summary>
    public BrowserShareOptions()
        : this(FallbackToClipboard: true)
    {
    }
}

/// <summary>Browser <see cref="IShare"/> backed by Web Share API (<c>navigator.share</c>) with optional clipboard fallback.</summary>
public sealed class BrowserShare : IShare
{
    private readonly IBrowserCoreInterop _interop;
    private readonly BrowserShareOptions _options;

    /// <summary>Creates a <see cref="BrowserShare"/> backed by <paramref name="interop"/>.</summary>
    public BrowserShare(IBrowserCoreInterop interop)
        : this(interop, new BrowserShareOptions(FallbackToClipboard: true))
    {
    }

    /// <summary>Creates a <see cref="BrowserShare"/> backed by <paramref name="interop"/> and <paramref name="options"/>.</summary>
    public BrowserShare(IBrowserCoreInterop interop, BrowserShareOptions options)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _options = options;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public async ValueTask<ShareResult> ShareAsync(ShareRequest request, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new ShareResult(ShareStatus.Cancelled);
        }

        if (!request.HasContent)
        {
            return new ShareResult(ShareStatus.InvalidRequest);
        }

        string? urlText = request.Url is { IsAbsoluteUri: true } ? request.Url.AbsoluteUri : null;
        string outcome = await _interop.ShareAsync(request.Text, urlText).ConfigureAwait(false);
        if (string.Equals(outcome, "unavailable", StringComparison.Ordinal) && _options.FallbackToClipboard)
        {
            string? fallbackPayload = BuildClipboardPayload(request.Text, urlText);
            if (!string.IsNullOrEmpty(fallbackPayload))
            {
                _interop.ClipboardWriteText(fallbackPayload);
                return new ShareResult(ShareStatus.Presented, "Copied to clipboard (Web Share API unavailable).");
            }
        }

        return outcome switch
        {
            "presented" => new ShareResult(ShareStatus.Presented),
            "cancelled" => new ShareResult(ShareStatus.Cancelled),
            "unavailable" => new ShareResult(ShareStatus.Unavailable),
            _ => new ShareResult(ShareStatus.Error, outcome),
        };
    }

    private static string? BuildClipboardPayload(string? text, string? url)
    {
        if (!string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(url))
        {
            return string.Concat(text, "\n", url);
        }

        return !string.IsNullOrEmpty(text) ? text : url;
    }
}
