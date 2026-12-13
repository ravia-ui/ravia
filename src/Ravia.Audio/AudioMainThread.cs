using Ravia.Bridge;

namespace Ravia.Audio;

/// <summary>
/// UI-thread marshaller shared by the audio adapters. It posts through the host's Ravia UI
/// <see cref="SynchronizationContext"/> (captured on the UI thread), which runs the action inside the host loop and then
/// steps a frame when anything became dirty, so events raised from native callbacks re-render without polling. Falls back
/// to <see cref="IBridgeHostContext.TryPostMainThreadAction"/>, and finally runs inline (headless tests).
/// </summary>
public sealed class AudioMainThread
{
    private static readonly SendOrPostCallback s_invoke = static state => ((Action)state!).Invoke();
    private static readonly SendOrPostCallback s_wakeCompleted = static state => Volatile.Write(ref ((AudioMainThread)state!)._wakePending, 0);

    private readonly IBridgeHostContext? _host;
    private SynchronizationContext? _context;
    private int _wakePending;

    /// <summary>Creates a marshaller with an optional host fallback.</summary>
    public AudioMainThread(IBridgeHostContext? host = null)
    {
        _host = host;
        _context = SynchronizationContext.Current;
    }

    /// <summary><c>true</c> once a UI <see cref="SynchronizationContext"/> has been captured.</summary>
    public bool HasContext => Volatile.Read(ref _context) is not null;

    /// <summary>
    /// Captures <see cref="SynchronizationContext.Current"/> when none was captured yet. Adapters call this from their
    /// UI-thread entry points (creating players, loading clips, starting capture), because bridge services may be built
    /// before the host installs its context.
    /// </summary>
    public void CaptureCurrentContext()
    {
        SynchronizationContext? current = SynchronizationContext.Current;
        if (current is not null && Volatile.Read(ref _context) is null)
        {
            Volatile.Write(ref _context, current);
        }
    }

    /// <summary>Posts <paramref name="action"/> to the UI thread (inline when no host is available). Returns <c>false</c> when the host is closing.</summary>
    public bool Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        SynchronizationContext? context = Volatile.Read(ref _context);
        if (context is not null)
        {
            context.Post(s_invoke, action);
            return true;
        }

        if (_host is not null)
        {
            return _host.TryPostMainThreadAction(action);
        }

        action();
        return true;
    }

    /// <summary>
    /// Coalesced no-op wake for code already on the UI thread but outside Ravia's dispatch (native main-queue callbacks):
    /// at most one wake is queued at a time, so the demand-driven loop steps once for a burst of callbacks.
    /// </summary>
    public void RequestFrame()
    {
        SynchronizationContext? context = Volatile.Read(ref _context);
        if (context is not null && Interlocked.Exchange(ref _wakePending, 1) == 0)
        {
            context.Post(s_wakeCompleted, this);
        }
    }
}
