using System.Collections.Concurrent;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Tests;

internal sealed class DiagnosticsLoopbackRig<TRoot> : IAsyncDisposable
    where TRoot : RaviaComponent
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _uiThread;
    private readonly TaskCompletionSource<RaviaTestHost<TRoot>> _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherImpl _dispatcher;

    private RaviaTestHost<TRoot>? _host;
    private RaviaDiagnosticsAgent? _agent;
    private int _disposed;

    private DiagnosticsLoopbackRig(
        Func<TRoot> rootFactory,
        RaviaTestHostOptions hostOptions,
        RaviaDiagnosticsHostOptions agentOptions,
        bool isLiveClockHost,
        bool canResizeWindow)
    {
        _dispatcher = new DispatcherImpl(this, isLiveClockHost, canResizeWindow);
        _uiThread = new Thread(() => UiThreadMain(rootFactory, hostOptions, agentOptions, isLiveClockHost))
        {
            IsBackground = true,
            Name = "RaviaDiagnosticsTestUiThread",
        };
        _uiThread.Start();
    }

    public Uri Endpoint => _agent?.BoundEndpoint ?? throw new InvalidOperationException("Agent not initialized.");

    public RaviaDiagnosticsAgent Agent => _agent ?? throw new InvalidOperationException("Agent not initialized.");

    public int ResizeWindowCallCount => _dispatcher.ResizeCallCount;

    public (float Width, float Height) LastResizedWindow => _dispatcher.LastWindowSize;

    public static async Task<DiagnosticsLoopbackRig<TRoot>> StartAsync(
        Func<TRoot> rootFactory,
        RaviaTestHostOptions? hostOptions = null,
        RaviaDiagnosticsHostOptions? agentOptions = null,
        bool isLiveClockHost = false,
        bool canResizeWindow = true)
    {
        var rig = new DiagnosticsLoopbackRig<TRoot>(
            rootFactory,
            hostOptions ?? new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 640f, DpiScale = 1f, CaptureExceptions = true },
            agentOptions ?? new RaviaDiagnosticsHostOptions("M4d1TestApp", Port: 0),
            isLiveClockHost,
            canResizeWindow);
        _ = await rig._readyTcs.Task.ConfigureAwait(false);
        return rig;
    }

    public Task<T> InvokeOnUiAsync<T>(Func<RaviaTestHost<TRoot>, T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryPost(() =>
        {
            try
            {
                tcs.TrySetResult(func(_host!));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
        {
            tcs.TrySetException(new ObjectDisposedException(nameof(DiagnosticsLoopbackRig<TRoot>)));
        }

        return tcs.Task;
    }

    public Task InvokeOnUiAsync(Action<RaviaTestHost<TRoot>> action) =>
        InvokeOnUiAsync(h =>
        {
            action(h);
            return true;
        });

    private void UiThreadMain(
        Func<TRoot> rootFactory,
        RaviaTestHostOptions hostOptions,
        RaviaDiagnosticsHostOptions agentOptions,
        bool isLiveClockHost)
    {
        var syncCtx = new RaviaUiSynchronizationContext(
            tryPostToUiThread: action =>
            {
                if (_cts.IsCancellationRequested)
                {
                    return false;
                }

                try
                {
                    _queue.Add(action);
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            },
            isUiThread: () => Environment.CurrentManagedThreadId == _uiThread.ManagedThreadId,
            shutdownToken: _cts.Token,
            onUnhandledException: (ex, src) => _agent?.RecordRuntimeError(ex, src));

        SynchronizationContext.SetSynchronizationContext(syncCtx);

        try
        {
            _host = RaviaTestHost.Create(rootFactory(), hostOptions);
            _agent = RaviaDiagnosticsAgent.Attach(_host.Controller, _dispatcher, agentOptions);
            _readyTcs.TrySetResult(_host);
        }
        catch (Exception ex)
        {
            _readyTcs.TrySetException(ex);
            return;
        }

        int pollMs = isLiveClockHost ? 8 : 50;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (_queue.TryTake(out Action? work, pollMs, _cts.Token))
                {
                    work();
                    while (_queue.TryTake(out Action? extra))
                    {
                        extra();
                    }
                }

                if (isLiveClockHost && _host is not null)
                {
                    if (_host.Controller.HasActiveAnimations)
                    {
                        _ = _host.Controller.TickAnimations(1f / 60f);
                    }

                    if (_host.Controller.IsDirty)
                    {
                        _ = _host.Controller.StepIfDirty();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        finally
        {
            _host?.Controller.ReleaseDiagnosticsResources();
            _host?.Dispose();
            SynchronizationContext.SetSynchronizationContext(null);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        _cts.Cancel();
        _queue.CompleteAdding();
        _uiThread.Join(TimeSpan.FromSeconds(5));
        _queue.Dispose();
        _cts.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class DispatcherImpl(
        DiagnosticsLoopbackRig<TRoot> owner,
        bool isLiveClockHost,
        bool canResizeWindow) : IDiagnosticsHostDispatcher
    {
        public int ResizeCallCount { get; private set; }

        public (float Width, float Height) LastWindowSize { get; private set; }

        public bool IsLiveClockHost => isLiveClockHost;

        public bool IsUiThread => Environment.CurrentManagedThreadId == owner._uiThread.ManagedThreadId;

        public bool CanResizeWindow => canResizeWindow;

        public bool TryPost(Action callback)
        {
            if (owner._cts.IsCancellationRequested)
            {
                return false;
            }

            try
            {
                owner._queue.Add(callback);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public void ResizeWindow(float logicalWidth, float logicalHeight)
        {
            ResizeCallCount++;
            LastWindowSize = (logicalWidth, logicalHeight);
        }
    }
}
