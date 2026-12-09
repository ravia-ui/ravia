using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Net.WebSockets;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    internal sealed class ClientSession(TcpClient tcp, WebSocket socket, CancellationToken agentToken) : IDisposable
    {
        private const int MaxReliablePushQueue = 64;

        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly SemaphoreSlim _pushSignal = new(0, 1);
        private readonly CancellationTokenSource _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(agentToken);
        private readonly ConcurrentDictionary<long, CancellationTokenSource> _inFlightRpcs = new();
        private readonly ConcurrentQueue<byte[]> _reliablePushQueue = new();
        private readonly Lock _chainLock = new();
        private Task _rpcChain = Task.CompletedTask;
        private Task? _pushDrainTask;
        private byte[]? _latestFramePush;
        private byte[]? _latestHoverPush;
        private long _lastFramePushTs;
        private int _pushSignaled;
        private int _subscribedEvents;
        private int _frameThrottleMs = DefaultFrameThrottleMs;
        private int _includeHoverPick;
        private int _canceled;
        private int _disposed;

        public WebSocket Socket => socket;

        public CancellationToken SessionToken => _sessionCts.Token;

        public DiagnosticsEventMask SubscribedEvents => (DiagnosticsEventMask)Volatile.Read(ref _subscribedEvents);

        public int FrameThrottleMs => Volatile.Read(ref _frameThrottleMs);

        public bool IncludeHoverPick => Volatile.Read(ref _includeHoverPick) != 0;

        public void UpdateSubscription(DiagnosticsEventMask mask, int frameThrottleMs, bool includeHoverPick)
        {
            Volatile.Write(ref _subscribedEvents, (int)mask);
            Volatile.Write(ref _frameThrottleMs, frameThrottleMs);
            Volatile.Write(ref _includeHoverPick, includeHoverPick ? 1 : 0);
        }

        public void EnqueuePush(byte[] utf8Json, PushDeliveryKind kind)
        {
            if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _canceled) != 0)
            {
                return;
            }

            switch (kind)
            {
                case PushDeliveryKind.LatestFrame:
                    // Never drop the final settled frame: always retain the latest frame and pace in DrainPushQueueAsync.
                    Volatile.Write(ref _latestFramePush, utf8Json);
                    break;
                case PushDeliveryKind.LatestHoverPick:
                    Volatile.Write(ref _latestHoverPush, utf8Json);
                    break;
                default:
                    while (_reliablePushQueue.Count >= MaxReliablePushQueue && _reliablePushQueue.TryDequeue(out byte[]? dropped))
                    {
                        _ = dropped;
                    }

                    _reliablePushQueue.Enqueue(utf8Json);
                    break;
            }

            EnsurePushDrainStarted();
            if (Interlocked.Exchange(ref _pushSignaled, 1) == 0)
            {
                try
                {
                    _pushSignal.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Disposing concurrently.
                }
            }
        }

        private void EnsurePushDrainStarted()
        {
            if (Volatile.Read(ref _pushDrainTask) is not null)
            {
                return;
            }

            lock (_chainLock)
            {
                if (_pushDrainTask is null && Volatile.Read(ref _disposed) == 0)
                {
                    _pushDrainTask = Task.Run(DrainPushQueueAsync);
                }
            }
        }

        private async Task DrainPushQueueAsync()
        {
            try
            {
                CancellationToken ct = _sessionCts.Token;
                int deferredWaitMs = -1;

                while (!ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
                {
                    bool signaled;
                    if (deferredWaitMs > 0)
                    {
                        signaled = await _pushSignal.WaitAsync(deferredWaitMs, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await _pushSignal.WaitAsync(ct).ConfigureAwait(false);
                        signaled = true;
                    }

                    if (signaled)
                    {
                        // Full barrier prevents Store-Load reordering before reading pending push slots.
                        Interlocked.Exchange(ref _pushSignaled, 0);
                    }

                    deferredWaitMs = -1;

                    while (!ct.IsCancellationRequested && _reliablePushQueue.TryDequeue(out byte[]? reliable))
                    {
                        await SendAsync(reliable, ct).ConfigureAwait(false);
                    }

                    byte[]? pendingFrame = Volatile.Read(ref _latestFramePush);
                    if (pendingFrame is not null && !ct.IsCancellationRequested)
                    {
                        int throttle = Volatile.Read(ref _frameThrottleMs);
                        long nowTs = Stopwatch.GetTimestamp();
                        long prevTs = Volatile.Read(ref _lastFramePushTs);
                        double elapsedMs = prevTs == 0 ? throttle : Stopwatch.GetElapsedTime(prevTs, nowTs).TotalMilliseconds;
                        if (elapsedMs >= throttle)
                        {
                            byte[]? frameBytes = Interlocked.Exchange(ref _latestFramePush, null);
                            if (frameBytes is not null)
                            {
                                Volatile.Write(ref _lastFramePushTs, nowTs);
                                await SendAsync(frameBytes, ct).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            deferredWaitMs = Math.Max(1, (int)Math.Ceiling(throttle - elapsedMs));
                        }
                    }

                    byte[]? hoverBytes = Interlocked.Exchange(ref _latestHoverPush, null);
                    if (hoverBytes is not null && !ct.IsCancellationRequested)
                    {
                        await SendAsync(hoverBytes, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
            {
                // Normal disconnect or shutdown.
            }
        }

        public void CancelSession()
        {
            Volatile.Write(ref _canceled, 1);
            try { _sessionCts.Cancel(); } catch (ObjectDisposedException) { }
        }

        public void CancelRpc(long id)
        {
            if (_inFlightRpcs.TryGetValue(id, out CancellationTokenSource? rpcCts))
            {
                try { rpcCts.Cancel(); } catch (ObjectDisposedException) { }
            }
        }

        public void EnqueueRpc(long? requestId, Func<CancellationToken, Task> work)
        {
            CancellationTokenSource rpcCts;
            try
            {
                rpcCts = CancellationTokenSource.CreateLinkedTokenSource(_sessionCts.Token);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (requestId.HasValue)
            {
                _inFlightRpcs[requestId.Value] = rpcCts;
            }

            lock (_chainLock)
            {
                Task prior = _rpcChain;
                _rpcChain = RunChainedAsync(prior, requestId, rpcCts, work);
            }
        }

        public async Task AwaitInFlightAsync()
        {
            Task current;
            Task? pushDrain;
            lock (_chainLock)
            {
                current = _rpcChain;
                pushDrain = _pushDrainTask;
            }

            try
            {
                await current.ConfigureAwait(false);
            }
            catch
            {
                // Ignore canceled/faulted tasks during teardown.
            }

            if (pushDrain is not null)
            {
                try
                {
                    await pushDrain.ConfigureAwait(false);
                }
                catch
                {
                    // Ignore canceled/faulted push drain during teardown.
                }
            }
        }

        private async Task RunChainedAsync(
            Task prior,
            long? requestId,
            CancellationTokenSource rpcCts,
            Func<CancellationToken, Task> work)
        {
            try
            {
                try
                {
                    await prior.ConfigureAwait(false);
                }
                catch
                {
                    // Isolate prior RPC faults so one unexpected exception never poisons subsequent queued RPCs.
                }

                if (!rpcCts.IsCancellationRequested)
                {
                    await work(rpcCts.Token).ConfigureAwait(false);
                }
            }
            finally
            {
                if (requestId.HasValue)
                {
                    _ = ((IDictionary<long, CancellationTokenSource>)_inFlightRpcs).Remove(requestId.Value);
                }

                rpcCts.Dispose();
            }
        }

        public async Task SendAsync(ReadOnlyMemory<byte> utf8Json, CancellationToken ct)
        {
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    await socket.SendAsync(utf8Json, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            CancelSession();
            try { socket.Abort(); } catch { }
            Task? pushDrain;
            lock (_chainLock)
            {
                pushDrain = _pushDrainTask;
            }

            if (pushDrain is not null)
            {
                try { pushDrain.Wait(TimeSpan.FromMilliseconds(200)); } catch { }
            }

            try { socket.Dispose(); } catch { }
            try { tcp.Dispose(); } catch { }
            _pushSignal.Dispose();
            _sendLock.Dispose();
            _sessionCts.Dispose();
        }
    }
}
