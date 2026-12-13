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
    private Action<Exception, string>? _crashErrorSink;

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

    /// <summary>
    /// Attaches or detaches a separate opt-in crash reporting sink invoked alongside any diagnostics
    /// unhandled exception handler without clobbering <c>RaviaDiagnosticsSession.RecordRuntimeError</c>.
    /// </summary>
    public void SetCrashErrorSink(Action<Exception, string>? sink) => _crashErrorSink = sink;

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
            catch (Exception ex) when (_onUnhandledException is not null || _crashErrorSink is not null)
            {
                Action<Exception, string>? diag = _onUnhandledException;
                if (diag is not null)
                {
                    try
                    {
                        diag(ex, "SynchronizationContext.Post");
                    }
                    catch
                    {
                        // Isolate diagnostics handler faults so crash reporting still runs.
                    }
                }

                Action<Exception, string>? crash = _crashErrorSink;
                if (crash is not null)
                {
                    try
                    {
                        crash(ex, "SynchronizationContext.Post");
                    }
                    catch
                    {
                        // Isolate faulty crash reporters from UI thread exception propagation.
                    }
                }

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
