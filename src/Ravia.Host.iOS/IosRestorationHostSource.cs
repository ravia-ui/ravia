using System.Diagnostics.CodeAnalysis;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Host.iOS;

/// <summary>
/// Durable iOS <see cref="IRestorationHostSource"/> persisting bounded <c>"RVRS"</c> snapshots under
/// <c>&lt;Library/Application Support&gt;/ravia-restoration/&lt;sessionId&gt;.rvrs</c> with
/// <c>NSURLIsExcludedFromBackupKey = true</c> (immune to iOS <c>&lt;Caches&gt;</c> purges, capped at
/// <c>&lt;= 4</c> files × <c>MaxTotalBytes</c>, coalescing at most one atomic snapshot per background transition).
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class IosRestorationHostSource : IRestorationHostSource, IDisposable
{
    internal const string RestorationSessionKey = "ravia_restoration_session";
    private const int MaxStoredFiles = 4;
    private static readonly TimeSpan StaleRetention = TimeSpan.FromDays(7);

    private readonly Lock _lock = new();
    private readonly string _directoryPath;
    private readonly string _sessionId;
    private readonly string _filePath;
    private readonly string _activityType;
    private readonly RestorationOptions _options;
    private readonly int _maxTotalBytes;
    private readonly bool _hasRestorationActivityToken;
    private Func<byte[]?>? _captureSnapshot;
    private bool _initialTaken;
    private long _backgroundEpoch = 1;
    private long _lastSavedEpoch;
    private bool _disposed;

    public IosRestorationHostSource(
        string? scenePersistentIdentifier,
        NSUserActivity? stateRestorationActivity,
        RestorationOptions options = default)
    {
        RestorationOptions normalized = options.Normalize();
        _options = normalized;
        _maxTotalBytes = normalized.MaxTotalBytes;

        string bundleId = NSBundle.MainBundle.BundleIdentifier ?? "dev.raviaui.app";
        _activityType = $"{bundleId}.ravia.restoration";

        string? tokenSessionId = ExtractSessionIdFromActivity(stateRestorationActivity);
        _hasRestorationActivityToken = !string.IsNullOrEmpty(tokenSessionId);
        _sessionId = SanitizeSessionId(tokenSessionId ?? scenePersistentIdentifier);

        string appSupportDir = ResolveApplicationSupportDirectory();
        _directoryPath = Path.Combine(appSupportDir, "ravia-restoration");
        _filePath = Path.Combine(_directoryPath, $"{_sessionId}.rvrs");
        PruneStaleFilesSafe();
    }

    public bool IsSupported => true;

    public RestorationOptions Options => _options;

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

        // Honor Apple's force-quit contract: restore only when UIKit supplied a restoration activity token.
        if (!_hasRestorationActivityToken || !File.Exists(_filePath))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(_filePath);
            if (info.Length <= 0 || info.Length > _maxTotalBytes)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(_filePath);
            return RaviaRestorationCodec.IsValidSnapshot(bytes, _maxTotalBytes) ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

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
        }

        return new Registration(this, captureSnapshot);
    }

    public void NotifyEnteredForeground()
    {
        lock (_lock)
        {
            _backgroundEpoch++;
        }
    }

    public void SaveSnapshotCoalesced()
    {
        Func<byte[]?>? capture;
        lock (_lock)
        {
            if (_disposed || _captureSnapshot is null || _lastSavedEpoch == _backgroundEpoch)
            {
                return;
            }

            _lastSavedEpoch = _backgroundEpoch;
            capture = _captureSnapshot;
        }

        byte[]? bytes = capture();
        if (bytes is null || bytes.Length == 0 || bytes.Length > _maxTotalBytes)
        {
            return;
        }

        WriteAtomicExcludedFromBackup(bytes);
    }

    public NSUserActivity BuildStateRestorationActivity()
    {
        SaveSnapshotCoalesced();
        var activity = new NSUserActivity(_activityType);
        using var key = new NSString(RestorationSessionKey);
        using var val = new NSString(_sessionId);
        using var userInfo = new NSDictionary(key, val);
        activity.AddUserInfoEntries(userInfo);
        return activity;
    }

    public void ClearPersistedSnapshot()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                File.Delete(_filePath);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _captureSnapshot = null;
        }
    }

    private void ClearHandlerIfMatches(Func<byte[]?> handler)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_captureSnapshot, handler))
            {
                _captureSnapshot = null;
            }
        }
    }

    private void WriteAtomicExcludedFromBackup(byte[] bytes)
    {
        try
        {
            _ = Directory.CreateDirectory(_directoryPath);
            TryExcludeFromBackup(_directoryPath);

            string tmpPath = $"{_filePath}.tmp.{Environment.ProcessId}";
            File.WriteAllBytes(tmpPath, bytes);
            File.Move(tmpPath, _filePath, overwrite: true);
            TryExcludeFromBackup(_filePath);
            PruneStaleFilesSafe();
        }
        catch
        {
            // Best-effort restoration write; never crash backgrounding.
        }
    }

    private void PruneStaleFilesSafe()
    {
        try
        {
            if (!Directory.Exists(_directoryPath))
            {
                return;
            }

            string[] files = Directory.GetFiles(_directoryPath, "*.rvrs");
            DateTime cutoffUtc = DateTime.UtcNow - StaleRetention;
            var remaining = new List<FileInfo>(files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                var fi = new FileInfo(files[i]);
                if (fi.LastWriteTimeUtc < cutoffUtc &&
                    !string.Equals(fi.FullName, _filePath, StringComparison.Ordinal))
                {
                    try
                    {
                        fi.Delete();
                    }
                    catch
                    {
                    }
                }
                else
                {
                    remaining.Add(fi);
                }
            }

            if (remaining.Count <= MaxStoredFiles)
            {
                return;
            }

            remaining.Sort(static (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            int toDelete = remaining.Count - MaxStoredFiles;
            for (int i = 0; i < remaining.Count && toDelete > 0; i++)
            {
                if (string.Equals(remaining[i].FullName, _filePath, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    remaining[i].Delete();
                    toDelete--;
                }
                catch
                {
                }
            }
        }
        catch
        {
            // Best-effort pruning.
        }
    }

    private static string ResolveApplicationSupportDirectory()
    {
        NSUrl[] urls = NSFileManager.DefaultManager.GetUrls(
            NSSearchPathDirectory.ApplicationSupportDirectory,
            NSSearchPathDomain.User);
        if (urls is { Length: > 0 } && urls[0].Path is { Length: > 0 } appSupportPath)
        {
            return appSupportPath;
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    }

    private static void TryExcludeFromBackup(string path)
    {
        try
        {
            using NSUrl? url = NSUrl.FromFilename(path);
            if (url is not null)
            {
                using var trueNum = NSNumber.FromBoolean(true);
                _ = url.SetResource(NSUrl.IsExcludedFromBackupKey, trueNum, out NSError? err);
                _ = err;
            }
        }
        catch
        {
            // Best-effort backup exclusion.
        }
    }

    private static string? ExtractSessionIdFromActivity(NSUserActivity? activity)
    {
        if (activity?.UserInfo is null)
        {
            return null;
        }

        using var key = new NSString(RestorationSessionKey);
        if (activity.UserInfo.TryGetValue(key, out NSObject? raw) && raw is NSString str)
        {
            string value = str.ToString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return null;
    }

    private static string SanitizeSessionId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "default";
        }

        var sb = new StringBuilder(Math.Min(raw.Length, 64));
        for (int i = 0; i < raw.Length && sb.Length < 64; i++)
        {
            char c = raw[i];
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        }

        return sb.Length > 0 ? sb.ToString() : "default";
    }

    private sealed class Registration(IosRestorationHostSource owner, Func<byte[]?> handler) : IDisposable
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
