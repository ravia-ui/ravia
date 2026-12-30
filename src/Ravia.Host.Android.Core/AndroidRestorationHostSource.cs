using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Android <see cref="IRestorationHostSource"/> backed by <see cref="Activity.OnSaveInstanceState(Bundle)"/>
/// and the cold-launch <see cref="Bundle"/> (<c>"ravia.restoration.v1"</c>), strictly bounded to
/// <see cref="RestorationOptions.MaxTotalBytes"/> so Android Binder never throws <c>TransactionTooLargeException</c>.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AndroidRestorationHostSource : IRestorationHostSource, IDisposable
{
    internal const string BundleKey = "ravia.restoration.v1";

    private readonly Lock _lock = new();
    private readonly RestorationOptions _options;
    private readonly int _maxTotalBytes;
    private byte[]? _initialSnapshot;
    private Func<byte[]?>? _captureSnapshot;
    private bool _initialTaken;
    private bool _disposed;

    public AndroidRestorationHostSource(Bundle? savedInstanceState, RestorationOptions options = default)
    {
        RestorationOptions normalized = options.Normalize();
        _options = normalized;
        _maxTotalBytes = normalized.MaxTotalBytes;

        byte[]? raw = savedInstanceState?.GetByteArray(BundleKey);
        if (raw is { Length: > 0 } &&
            raw.Length <= _maxTotalBytes &&
            RaviaRestorationCodec.IsValidSnapshot(raw, _maxTotalBytes))
        {
            _initialSnapshot = raw;
        }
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
            byte[]? snapshot = _initialSnapshot;
            _initialSnapshot = null;
            return snapshot;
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

    public void SaveToBundle(Bundle outState)
    {
        ArgumentNullException.ThrowIfNull(outState);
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
        if (bytes is { Length: > 0 } && bytes.Length <= _maxTotalBytes)
        {
            outState.PutByteArray(BundleKey, bytes);
        }
    }

    public void ClearPersistedSnapshot()
    {
        lock (_lock)
        {
            _initialSnapshot = null;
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
            _initialSnapshot = null;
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

    private sealed class Registration(AndroidRestorationHostSource owner, Func<byte[]?> handler) : IDisposable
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
