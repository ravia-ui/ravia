using System.Globalization;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

/// <summary>Browser <see cref="IPrintService"/> delegating to <c>window.print()</c>.</summary>
public sealed class BrowserPrintService : IPrintService
{
    private readonly IBrowserInteropBridge _interop;

    /// <summary>Creates a <see cref="BrowserPrintService"/> backed by <paramref name="interop"/>.</summary>
    public BrowserPrintService(IBrowserInteropBridge interop)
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
    private readonly IBrowserInteropBridge _interop;
    private byte[] _cache = new byte[512];
    private int _cacheLen;

    /// <summary>Creates a <see cref="BrowserClipboard"/> backed by <paramref name="interop"/>.</summary>
    public BrowserClipboard(IBrowserInteropBridge interop)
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

/// <summary>Browser <see cref="IPreferences"/> backed by <c>window.localStorage</c>.</summary>
public sealed class BrowserPreferences : IPreferences
{
    private const string Prefix = "ravia.pref.";
    private readonly IBrowserInteropBridge _interop;

    /// <summary>Creates a <see cref="BrowserPreferences"/> backed by <paramref name="interop"/>.</summary>
    public BrowserPreferences(IBrowserInteropBridge interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    private static string BuildKey(string key, string? sharedName) =>
        string.IsNullOrEmpty(sharedName) ? Prefix + key : Prefix + sharedName + "." + key;

    /// <inheritdoc />
    public bool ContainsKey(string key, string? sharedName = null) =>
        _interop.StorageGetItem(BuildKey(key, sharedName)) is not null;

    /// <inheritdoc />
    public void Remove(string key, string? sharedName = null) =>
        _interop.StorageRemoveItem(BuildKey(key, sharedName));

    /// <inheritdoc />
    public void Clear(string? sharedName = null) =>
        _interop.StorageClearPrefix(string.IsNullOrEmpty(sharedName) ? Prefix : Prefix + sharedName + ".");

    /// <inheritdoc />
    public string? GetString(string key, string? defaultValue = null, string? sharedName = null) =>
        _interop.StorageGetItem(BuildKey(key, sharedName)) ?? defaultValue;

    /// <inheritdoc />
    public void SetString(string key, string value, string? sharedName = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        _interop.StorageSetItem(BuildKey(key, sharedName), value);
    }

    /// <inheritdoc />
    public bool GetBool(string key, bool defaultValue = false, string? sharedName = null)
    {
        string? raw = _interop.StorageGetItem(BuildKey(key, sharedName));
        return raw is not null && bool.TryParse(raw, out bool parsed) ? parsed : defaultValue;
    }

    /// <inheritdoc />
    public void SetBool(string key, bool value, string? sharedName = null) =>
        _interop.StorageSetItem(BuildKey(key, sharedName), value ? "true" : "false");

    /// <inheritdoc />
    public int GetInt(string key, int defaultValue = 0, string? sharedName = null)
    {
        string? raw = _interop.StorageGetItem(BuildKey(key, sharedName));
        return raw is not null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : defaultValue;
    }

    /// <inheritdoc />
    public void SetInt(string key, int value, string? sharedName = null) =>
        _interop.StorageSetItem(BuildKey(key, sharedName), value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc />
    public double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null)
    {
        string? raw = _interop.StorageGetItem(BuildKey(key, sharedName));
        return raw is not null && double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double parsed) ? parsed : defaultValue;
    }

    /// <inheritdoc />
    public void SetDouble(string key, double value, string? sharedName = null) =>
        _interop.StorageSetItem(BuildKey(key, sharedName), value.ToString("R", CultureInfo.InvariantCulture));
}

/// <summary>Browser <see cref="IConnectivity"/> backed by <c>navigator.onLine</c> and <c>online</c>/<c>offline</c> events.</summary>
public sealed class BrowserConnectivity : IConnectivity
{
    private readonly IBrowserInteropBridge _interop;
    private ConnectivityState _state;

    /// <summary>Creates a <see cref="BrowserConnectivity"/> backed by <paramref name="interop"/>.</summary>
    public BrowserConnectivity(IBrowserInteropBridge interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _state = interop.IsOnline()
            ? new ConnectivityState(NetworkAccess.Internet, ConnectionProfiles.Unknown)
            : ConnectivityState.Offline;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public ConnectivityState CurrentState => _state;

    /// <inheritdoc />
    public event Action<ConnectivityState>? ConnectivityChanged;

    /// <summary>Notifies observers when the browser fires <c>online</c> or <c>offline</c>.</summary>
    public void NotifyOnlineChanged(bool isOnline)
    {
        ConnectivityState next = isOnline
            ? new ConnectivityState(NetworkAccess.Internet, ConnectionProfiles.Unknown)
            : ConnectivityState.Offline;
        if (next == _state)
        {
            return;
        }

        _state = next;
        ConnectivityChanged?.Invoke(next);
    }
}

/// <summary>Browser <see cref="ILauncher"/> delegating external URIs to <c>window.open</c>.</summary>
public sealed class BrowserLauncher : ILauncher
{
    private readonly IBrowserInteropBridge _interop;

    /// <summary>Creates a <see cref="BrowserLauncher"/> backed by <paramref name="interop"/>.</summary>
    public BrowserLauncher(IBrowserInteropBridge interop)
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

/// <summary>Browser <see cref="IShare"/> backed by Web Share API (<c>navigator.share</c>).</summary>
public sealed class BrowserShare : IShare
{
    private readonly IBrowserInteropBridge _interop;

    /// <summary>Creates a <see cref="BrowserShare"/> backed by <paramref name="interop"/>.</summary>
    public BrowserShare(IBrowserInteropBridge interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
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

        string outcome = await _interop.ShareAsync(request.Text, request.Url?.AbsoluteUri).ConfigureAwait(false);
        return outcome switch
        {
            "presented" => new ShareResult(ShareStatus.Presented),
            "cancelled" => new ShareResult(ShareStatus.Cancelled),
            "unavailable" => new ShareResult(ShareStatus.Unavailable),
            _ => new ShareResult(ShareStatus.Error, outcome),
        };
    }
}

/// <summary>Browser <see cref="IFileDialog"/> backed by <c>&lt;input type="file"&gt;</c>.</summary>
public sealed class BrowserFileDialog : IFileDialog
{
    private readonly IBrowserInteropBridge _interop;

    /// <summary>Creates a <see cref="BrowserFileDialog"/> backed by <paramref name="interop"/>.</summary>
    public BrowserFileDialog(IBrowserInteropBridge interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public bool CanSave => false;

    /// <inheritdoc />
    public async ValueTask<FileDialogResult> OpenAsync(OpenFileDialogOptions options = default, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return FileDialogResult.Cancelled;
        }

        string? accept = BuildAcceptString(options.Filters);
        string[] files = await _interop.OpenFilePickerAsync(options.AllowMultiple, accept).ConfigureAwait(false);
        return files.Length == 0 ? FileDialogResult.Cancelled : FileDialogResult.Selected(files);
    }

    /// <inheritdoc />
    public ValueTask<FileDialogResult> SaveAsync(SaveFileDialogOptions options = default, CancellationToken cancellationToken = default)
    {
        _ = options;
        _ = cancellationToken;
        return ValueTask.FromResult(FileDialogResult.Cancelled);
    }

    private static string? BuildAcceptString(FileFilter[]? filters)
    {
        if (filters is null || filters.Length == 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < filters.Length; i++)
        {
            string[] exts = filters[i].Extensions;
            if (exts is null) continue;
            for (int j = 0; j < exts.Length; j++)
            {
                if (sb.Length > 0) sb.Append(',');
                if (!exts[j].StartsWith('.')) sb.Append('.');
                sb.Append(exts[j]);
            }
        }

        return sb.Length == 0 ? null : sb.ToString();
    }
}

/// <summary>Browser <see cref="IBiometrics"/> backed by WebAuthn platform authenticators.</summary>
public sealed class BrowserWebAuthnBiometrics : IBiometrics
{
    private readonly IBrowserInteropBridge _interop;

    /// <summary>Creates a <see cref="BrowserWebAuthnBiometrics"/> backed by <paramref name="interop"/>.</summary>
    public BrowserWebAuthnBiometrics(IBrowserInteropBridge interop)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public async ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported)
        {
            return new BiometricCapability(BiometricAvailability.Unavailable, BiometricKind.None, false);
        }

        bool available = await _interop.IsWebAuthnAvailableAsync().ConfigureAwait(false);
        return available
            ? new BiometricCapability(BiometricAvailability.Available, BiometricKind.StrongBiometric, true)
            : new BiometricCapability(BiometricAvailability.NotEnrolled, BiometricKind.None, false);
    }

    /// <inheritdoc />
    public async ValueTask<BiometricAuthResult> AuthenticateAsync(BiometricAuthRequest request, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new BiometricAuthResult(BiometricAuthStatus.UserCancelled);
        }

        if (!request.IsValid)
        {
            return new BiometricAuthResult(BiometricAuthStatus.InvalidRequest, "Reason is required.");
        }

        string outcome = await _interop.AuthenticateWebAuthnAsync(request.Reason).ConfigureAwait(false);
        return outcome switch
        {
            "succeeded" => BiometricAuthResult.Succeeded,
            "cancelled" => new BiometricAuthResult(BiometricAuthStatus.UserCancelled),
            "unavailable" => new BiometricAuthResult(BiometricAuthStatus.Unavailable),
            "failed" => new BiometricAuthResult(BiometricAuthStatus.Failed),
            _ => new BiometricAuthResult(BiometricAuthStatus.Error, outcome),
        };
    }
}
