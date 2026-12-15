using Ravia.Navigation;

namespace Ravia.Web.Bridges;

/// <summary>
/// Browser History API and <c>beforeunload</c> transport adapting <see cref="IBrowserNavigationInterop"/>
/// to <see cref="INavigationHistoryTransport"/> so <see cref="NavigationHistorySynchronizer"/> works
/// cleanly with <see cref="NavigationController"/> and <see cref="ShellNavigationController"/>
/// (0 B steady-state GC on <see cref="SetBeforeUnloadAttached"/>).
/// </summary>
public sealed class BrowserNavigationHistoryTransport : INavigationHistoryTransport, IDisposable
{
    private readonly IBrowserNavigationInterop _interop;
    private readonly object _lock = new();
    private Action<string, int>? _popStateHandlers;
    private IDisposable? _popStateRegistration;
    private int _currentIndex;
    private bool _beforeUnloadAttached;
    private bool _disposed;

    /// <summary>Creates a new <see cref="BrowserNavigationHistoryTransport"/>.</summary>
    /// <param name="interop">Browser navigation interop adapter.</param>
    /// <param name="initialIndex">Initial tracked browser history state index.</param>
    public BrowserNavigationHistoryTransport(
        IBrowserNavigationInterop interop,
        int initialIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _currentIndex = Math.Max(0, initialIndex);
    }

    /// <inheritdoc />
    public string CurrentUrl => _interop.HistoryGetCurrentUrl();

    /// <inheritdoc />
    public int CurrentIndex => _currentIndex;

    /// <summary>True while the browser <c>beforeunload</c> listener is attached via this transport.</summary>
    public bool IsBeforeUnloadAttached => _beforeUnloadAttached;

    /// <inheritdoc />
    public event Action<string, int>? PopState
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

                _popStateHandlers += value;
                _popStateRegistration ??= _interop.RegisterPopStateObserver(OnInteropPopState);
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
                _popStateHandlers -= value;
                if (_popStateHandlers is null)
                {
                    toDispose = _popStateRegistration;
                    _popStateRegistration = null;
                }
            }

            toDispose?.Dispose();
        }
    }

    /// <inheritdoc />
    public void PushState(string url, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        _currentIndex++;
        _interop.HistoryPushState(url, title ?? string.Empty, _currentIndex);
    }

    /// <inheritdoc />
    public void ReplaceState(string url, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        _interop.HistoryReplaceState(url, title ?? string.Empty, _currentIndex);
    }

    /// <inheritdoc />
    public void Go(int delta)
    {
        if (delta == 0)
        {
            return;
        }

        _currentIndex = Math.Max(0, _currentIndex + delta);
        _interop.HistoryGo(delta);
    }

    /// <inheritdoc />
    public void SetBeforeUnloadAttached(bool attached)
    {
        if (_beforeUnloadAttached == attached)
        {
            return;
        }

        _beforeUnloadAttached = attached;
        _interop.SetBeforeUnloadAttached(attached);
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
            _popStateHandlers = null;
            toDispose = _popStateRegistration;
            _popStateRegistration = null;
        }

        toDispose?.Dispose();
        if (_beforeUnloadAttached)
        {
            _beforeUnloadAttached = false;
            _interop.SetBeforeUnloadAttached(false);
        }
    }

    private void OnInteropPopState(string url, int index)
    {
        _currentIndex = index;
        Action<string, int>? handlers;
        lock (_lock)
        {
            handlers = _popStateHandlers;
        }

        handlers?.Invoke(url, index);
    }
}
