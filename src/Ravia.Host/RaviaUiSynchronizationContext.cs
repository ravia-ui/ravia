using System.Runtime.ExceptionServices;

namespace Ravia.Host;

/// <summary>
/// Lightweight <see cref="SynchronizationContext"/> installed on the Ravia UI thread so <c>await</c>
/// continuations inside <see cref="RaviaComponent.RunAsync"/> resume safely on the owning UI/AppKit
/// thread without ThreadPool races (<c>0 B</c> GC on synchronous frames).
/// </summary>
public sealed class RaviaUiSynchronizationContext : SynchronizationContext
{
    private readonly Func<Action, bool> _tryPostToUiThread;
    private readonly Func<bool> _isUiThread;
    private readonly CancellationToken _shutdownToken;
    private readonly Action<Exception, string>? _onUnhandledException;

    /// <summary>Creates a <see cref="RaviaUiSynchronizationContext"/> bound to a host main-thread dispatcher.</summary>
    public RaviaUiSynchronizationContext(Action<Action> postToUiThread, Func<bool> isUiThread)
        : this(
            action => { postToUiThread(action); return true; },
            isUiThread,
            CancellationToken.None,
            onUnhandledException: null)
    {
        ArgumentNullException.ThrowIfNull(postToUiThread);
    }

    /// <summary>
    /// Creates a shutdown-safe <see cref="RaviaUiSynchronizationContext"/> whose <see cref="Send"/>
    /// throws <see cref="ObjectDisposedException"/> instead of deadlocking when the host shuts down.
    /// </summary>
    public RaviaUiSynchronizationContext(
        Func<Action, bool> tryPostToUiThread,
        Func<bool> isUiThread,
        CancellationToken shutdownToken,
        Action<Exception, string>? onUnhandledException = null)
    {
        ArgumentNullException.ThrowIfNull(tryPostToUiThread);
        ArgumentNullException.ThrowIfNull(isUiThread);
        _tryPostToUiThread = tryPostToUiThread;
        _isUiThread = isUiThread;
        _shutdownToken = shutdownToken;
        _onUnhandledException = onUnhandledException;
    }

    /// <inheritdoc />
    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        _ = _tryPostToUiThread(() =>
        {
            try
            {
                d(state);
            }
            catch (Exception ex) when (_onUnhandledException is not null)
            {
                _onUnhandledException(ex, "SynchronizationContext.Post");
                throw;
            }
        });
    }

    /// <inheritdoc />
    public override void Send(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (_isUiThread())
        {
            d(state);
            return;
        }

        if (_shutdownToken.IsCancellationRequested)
        {
            throw new ObjectDisposedException(nameof(RaviaUiSynchronizationContext));
        }

        ExceptionDispatchInfo? captured = null;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool enqueued = _tryPostToUiThread(() =>
        {
            try
            {
                d(state);
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                done.TrySetResult();
            }
        });

        if (!enqueued)
        {
            throw new ObjectDisposedException(nameof(RaviaUiSynchronizationContext));
        }

        try
        {
            done.Task.Wait(_shutdownToken);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            throw new ObjectDisposedException(nameof(RaviaUiSynchronizationContext));
        }

        captured?.Throw();
    }

    /// <inheritdoc />
    public override SynchronizationContext CreateCopy() => this;
}
