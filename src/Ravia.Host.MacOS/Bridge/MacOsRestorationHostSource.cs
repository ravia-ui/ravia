using System.Diagnostics.CodeAnalysis;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Optional bounded file-backed macOS <see cref="IRestorationHostSource"/> persisting <c>"RVRS"</c>
/// snapshots atomically under <c>&lt;Library/Application Support&gt;/ravia-restoration/&lt;appId&gt;.rvrs</c>.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class MacOsRestorationHostSource : IRestorationHostSource, IDisposable
{
    private readonly Lock _lock = new();
    private readonly string _filePath;
    private readonly RestorationOptions _options;
    private readonly int _maxTotalBytes;
    private readonly bool _persistAcrossLaunches;
    private Func<byte[]?>? _captureSnapshot;
    private bool _initialTaken;
    private bool _disposed;

    /// <summary>Creates a macOS restoration source for <paramref name="appIdentifier"/> and <paramref name="options"/>.</summary>
    public MacOsRestorationHostSource(string appIdentifier, RestorationOptions options = default)
    {
        RestorationOptions normalized = options.Normalize();
        _options = normalized;
        _maxTotalBytes = normalized.MaxTotalBytes;
        _persistAcrossLaunches = normalized.PersistAcrossDesktopLaunches;

        string baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ravia-restoration");
        string safeName = SanitizeFileSegment(appIdentifier);
        _filePath = Path.Combine(baseDir, $"{safeName}.rvrs");
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public RestorationOptions Options => _options;

    /// <summary>Resolved snapshot file path under Application Support.</summary>
    public string SnapshotFilePath => _filePath;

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

        if (!_persistAcrossLaunches || !File.Exists(_filePath))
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
        }

        return new Registration(this, captureSnapshot);
    }

    /// <summary>Captures and atomically persists a snapshot if persistence across desktop launches is enabled.</summary>
    public void FlushSnapshot()
    {
        if (!_persistAcrossLaunches)
        {
            return;
        }

        Func<byte[]?>? capture;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            capture = _captureSnapshot;
        }

        if (capture is null)
        {
            return;
        }

        byte[]? bytes = capture();
        if (bytes is null || bytes.Length == 0 || bytes.Length > _maxTotalBytes)
        {
            return;
        }

        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                _ = Directory.CreateDirectory(dir);
            }

            string tmp = $"{_filePath}.tmp.{Environment.ProcessId}";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch
        {
            // Best-effort desktop persistence.
        }
    }

    /// <inheritdoc />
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

    /// <inheritdoc />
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

    internal static string SanitizeFileSegment(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "default";
        }

        var sb = new StringBuilder(Math.Min(raw.Length, 64));
        for (int i = 0; i < raw.Length && sb.Length < 64; i++)
        {
            char c = raw[i];
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');
        }

        return sb.Length > 0 ? sb.ToString() : "default";
    }

    private sealed class Registration(MacOsRestorationHostSource owner, Func<byte[]?> handler) : IDisposable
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
