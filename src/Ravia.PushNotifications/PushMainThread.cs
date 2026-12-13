using Ravia.Bridge;

namespace Ravia.PushNotifications;

/// <summary>
/// UI-thread marshaller shared by the push notification adapters. Posts through the captured Ravia UI
/// <see cref="SynchronizationContext"/> so callbacks raised from APNs delegates or FCM background threads
/// wake the demand-driven frame loop without polling; falls back to <see cref="IBridgeHostContext.TryPostMainThreadAction"/>
/// and finally runs inline in headless tests.
/// </summary>
public sealed class PushMainThread
{
    private static readonly SendOrPostCallback s_invoke = static state => ((Action)state!).Invoke();

    private readonly IBridgeHostContext? _host;
    private SynchronizationContext? _context;

    /// <summary>Creates a marshaller with an optional host context fallback.</summary>
    public PushMainThread(IBridgeHostContext? host = null)
    {
        _host = host;
        _context = SynchronizationContext.Current;
    }

    /// <summary><c>true</c> once a UI <see cref="SynchronizationContext"/> has been captured.</summary>
    public bool HasContext => Volatile.Read(ref _context) is not null;

    /// <summary>Captures <see cref="SynchronizationContext.Current"/> if none has been captured yet.</summary>
    public void CaptureCurrentContext()
    {
        SynchronizationContext? current = SynchronizationContext.Current;
        if (current is not null && Volatile.Read(ref _context) is null)
        {
            Volatile.Write(ref _context, current);
        }
    }

    /// <summary>Posts <paramref name="action"/> onto the UI thread (or runs inline when headless).</summary>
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
}
