using System.Text.Json;
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Validates glTF 2.0 and GLB documents on a bounded worker. Invoke on the manager's owner thread.</summary>
/// <remarks>Network access is disabled unless a trusted client is supplied. Disable automatic redirects,
/// default credentials, cookies and URL rewriting on that client. The caller retains ownership of it.</remarks>
public sealed class GLTFLoader : Loader
{
    private static long s_nextId;
    private readonly LoadingManager _manager;
    private readonly GltfTransport _transport;
    private readonly Dictionary<ModelAddress, Request> _inFlight = [];
    private readonly Lock _gate = new();

    /// <summary>Uses the generated ModelAssets.Open delegate and the supplied owner scheduler.</summary>
    public GLTFLoader(ModelAssetOpen assets, LoadingManager manager, HttpClient? http = null)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(manager);
        _manager = manager;
        _transport = new GltfTransport(assets, http);
    }

    /// <summary>Returns a disposable validated document, without creating scene or GPU objects.</summary>
    public Task<GltfDocument> ParseAsync(string src, CancellationToken cancellationToken = default)
    {
        _manager.CheckOwner();
        ArgumentException.ThrowIfNullOrEmpty(src);
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<GltfDocument>(cancellationToken);
        if (src.StartsWith('/') || src.StartsWith('\\')) throw new GltfLoadException("InvalidSource", "model");
        string source = src.Contains("://", StringComparison.Ordinal) || Path.Length == 0
            ? src : Path.TrimEnd('/') + "/" + src;
        var address = ModelAddress.Resolve(source);
        Request request;
        Task<GltfDocument> task;
        lock (_gate)
        {
            if (_inFlight.TryGetValue(address, out Request? existing))
            {
                if (existing.IsCurrent) return existing.Subscribe(cancellationToken);
                existing.Abandon();
            }

            if (!AssetWorker.Requests.Wait(0)) return Limit();
            request = new Request(this, address);
            _inFlight.Add(address, request);
            task = request.Subscribe(cancellationToken);
        }

        request.Start();
        return task;
    }

    private static Task<GltfDocument> Limit() =>
        Task.FromException<GltfDocument>(new GltfLoadException("Limit", "model"));

    private sealed class Request(GLTFLoader loader, ModelAddress address) : AssetDelivery
    {
        private readonly long _id = Interlocked.Increment(ref s_nextId);
        private readonly CancellationTokenSource _stop = new();
        private readonly List<Waiter> _waiters = new(8);
        private CancellationTokenRegistration _shutdown;
        private ManualResetEvent? _shutdownSignal;
        private RegisteredWaitHandle? _shutdownWait;
        private readonly LoadingManager _manager = loader._manager;
        private GltfDocument? _document;
        private GltfLoadException? _failure;
        private int _completed;
        private int _discovered = 1;
        private long _bytes;
        private readonly long _generation = RaviaHotReloadRegistry.UpdateCount;
        private readonly Lock _signalGate = new();
        private ManualResetEvent? _signal;
        private RegisteredWaitHandle? _registration;
        private bool _ready;
        private bool _posted;
        private bool _ended;
        internal bool IsCurrent => _generation == RaviaHotReloadRegistry.UpdateCount;

        internal override bool Abandoned => Volatile.Read(ref _ended);

        internal Task<GltfDocument> Subscribe(CancellationToken token)
        {
            if (_waiters.Count == 8) return Limit();
            var waiter = new Waiter(this, token);
            waiter.Document = _document?.Share();
            _waiters.Add(waiter);
            waiter.Arm();
            return waiter.Source.Task;
        }

        internal void Start()
        {
            if (Abandoned)
            {
                AssetWorker.Requests.Release();
                return;
            }

            lock (loader._gate)
            {
                if (!_ended)
                {
                    _shutdownSignal = new ManualResetEvent(false);
                    _shutdownWait = ThreadPool.UnsafeRegisterWaitForSingleObject(_shutdownSignal,
                        static (value, _) => ((Request)value!).Abandon(), this, Timeout.Infinite, true);
                    _shutdown = _manager.Lifetime.UnsafeRegister(static value => ((Request)value!).SignalShutdown(), this);
                    RaviaHotReloadRegistry.HotReloadApplied += Reload;
                }
            }

            _manager.Notify(Snapshot(LoadStage.Started));
            _ = Task.Run(RunAsync);
        }

        private void SignalShutdown()
        {
            lock (_signalGate) _shutdownSignal?.Set();
        }

        private void Reload(Type[]? types)
        {
            if (!IsCurrent) Abandon();
        }

        private async Task RunAsync()
        {
            GltfDocument? document = null;
            GltfLoadException? failure = null;
            try
            {
                await AssetWorker.Worker.WaitAsync(_stop.Token).ConfigureAwait(false);
                try
                {
                    using var worker = new AssetWorker(_stop.Token);
                    int length = await ReadAsync(worker, address).ConfigureAwait(false);
                    worker.Call(11, 0, worker.Buffer.GetSpan()[..length]);
                    int count = worker.Call(2);
                    Volatile.Write(ref _discovered, count + 1);
                    Interlocked.Increment(ref _completed);
                    Report(LoadStage.Discovered);
                    for (int i = 0; i < count; i++)
                    {
                        string descriptor = worker.Dependency(i);
                        int start = descriptor.IndexOf('\n') + 1;
                        if (descriptor.AsSpan(start).StartsWith("data:", StringComparison.Ordinal))
                        {
                            length = GltfTransport.Decode(descriptor, start, worker.Buffer);
                            Received(length);
                        }
                        else
                        {
                            length = await ReadAsync(worker, ModelAddress.Resolve(descriptor[start..], address)).ConfigureAwait(false);
                        }

                        worker.Call(4, i, worker.Buffer.GetSpan()[..length]);
                        Interlocked.Increment(ref _completed);
                        Report(LoadStage.ItemCompleted);
                    }

                    worker.Call(5);
                    document = new GltfDocument(worker);
                }
                finally
                {
                    AssetWorker.Worker.Release();
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                Abandon();
            }
            catch (GltfLoadException error)
            {
                failure = error;
            }
            catch (AssetFailure error)
            {
                var info = error.Message.Length == 0 ? null : JsonSerializer.Deserialize(error.Message, AssetJson.Default.AssetDiagnostic);
                string code = error.Status switch { 3 => "Malformed", 4 => "Unsupported", 5 => "Limit", _ => "NativeFailure" };
                failure = new GltfLoadException(code, address.Location, info?.Pointer ?? "", info?.Resource ?? -1);
            }
            catch (Exception)
            {
                failure = new GltfLoadException("LoadFailed", address.Location);
            }

            lock (loader._gate)
            {
                if (_ended)
                {
                    document?.Dispose();
                    AssetWorker.Requests.Release();
                    return;
                }

                _failure = failure;
                _document = document;
                foreach (var waiter in _waiters) waiter.Document = document?.Share();
                _ready = true;
            }

            if (!_manager.Post(Queue)) Abandon();
        }

        private Task<int> ReadAsync(AssetWorker worker, ModelAddress source) =>
            loader._transport.ReadAsync(source, worker.Buffer, Received, _stop.Token);

        private void Received(int length)
        {
            Interlocked.Add(ref _bytes, length);
            Report(LoadStage.Receiving);
        }

        private LoadProgress Snapshot(LoadStage stage)
        {
            long bytes = Interlocked.Read(ref _bytes);
            return new(_id, Volatile.Read(ref _completed), Volatile.Read(ref _discovered), bytes,
                stage == LoadStage.Completed ? bytes : null, stage);
        }

        private LoadProgress _latest;

        private void Report(LoadStage stage)
        {
            lock (loader._gate)
            {
                if (_ended) return;
                _latest = Snapshot(stage);
                if (_posted) return;
                _posted = true;
            }

            if (!_manager.Post(Flush)) Abandon();
        }

        private void Flush()
        {
            if (!_manager.IsOwner)
            {
                Abandon();
                return;
            }

            LoadProgress progress;
            lock (loader._gate)
            {
                if (!_posted || _ended) return;
                progress = _latest;
                _posted = false;
            }

            _manager.Notify(progress);
        }

        private void Queue()
        {
            if (!_manager.IsOwner)
            {
                Abandon();
                return;
            }

            Flush();
            lock (_signalGate)
            {
                if (Abandoned) return;
                _signal = new ManualResetEvent(false);
                _registration = ThreadPool.UnsafeRegisterWaitForSingleObject(_signal,
                    static (state, _) => ((Request)state!).Resume(), this, Timeout.Infinite, true);
            }

            _manager.Pump.Enqueue(this);
        }

        private void Cancel(Waiter waiter)
        {
            lock (loader._gate)
            {
                if (_ended || !waiter.Source.TrySetCanceled()) return;
                waiter.Disarm();
                waiter.Document?.Dispose();
                _waiters.Remove(waiter);
                if (_waiters.Count != 0) return;
                End(true);
            }

            NotifyCancellation();
        }

        internal override void Abandon()
        {
            lock (loader._gate)
            {
                if (_ended) return;
                End(true);
            }

            NotifyCancellation();
        }

        private void NotifyCancellation()
        {
            _stop.Cancel();
            _manager.Cancelled(Snapshot(LoadStage.Cancelled));
        }

        // The frame only releases a pre-registered signal. Even dispatchers that drain
        // inline cannot run terminal observers or schedule task continuations in Render.
        internal override void Deliver()
        {
            lock (_signalGate) _signal?.Set();
        }

        private void Resume()
        {
            if (!Abandoned && !_manager.Post(Publish)) Abandon();
        }

        private void Publish()
        {
            if (!_manager.IsOwner || !IsCurrent || _manager.Lifetime.IsCancellationRequested)
            {
                Abandon();
                return;
            }

            lock (loader._gate)
            {
                if (_ended) return;
                // Cancellation wins even if its signal and the publication post race.
                for (int i = _waiters.Count - 1; i >= 0; i--)
                {
                    if (_waiters[i].IsCancelled) Cancel(_waiters[i]);
                }

                if (_ended) return;
                End(false);
            }

            _manager.Notify(Snapshot(_failure is null ? LoadStage.Completed : LoadStage.Failed));
        }

        private void End(bool cancelled)
        {
            Volatile.Write(ref _ended, true);
            RaviaHotReloadRegistry.HotReloadApplied -= Reload;
            _manager.Pump.Remove(this);
            lock (_signalGate)
            {
                _shutdownWait?.Unregister(null);
                _shutdownSignal?.Dispose();
                _shutdownSignal = null;
                _registration?.Unregister(null);
                _signal?.Dispose();
                _signal = null;
            }

            loader._inFlight.Remove(address);
            _shutdown.Unregister();
            foreach (var waiter in _waiters)
            {
                waiter.Disarm();
                if (cancelled || waiter.Source.Task.IsCompleted) waiter.Document?.Dispose();
                if (waiter.Source.Task.IsCompleted) continue;
                if (cancelled) waiter.Source.TrySetCanceled();
                else if (_failure is not null) waiter.Source.TrySetException(_failure);
                else waiter.Source.TrySetResult(waiter.Document!);
            }

            _document?.Dispose();
            if (_ready) AssetWorker.Requests.Release();
        }

        private sealed class Waiter(Request request, CancellationToken token)
        {
            internal readonly TaskCompletionSource<GltfDocument> Source = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal GltfDocument? Document;
            private readonly Lock _gate = new();
            private CancellationTokenRegistration _registration;
            private ManualResetEvent? _signal;
            private RegisteredWaitHandle? _wait;
            internal bool IsCancelled => token.IsCancellationRequested;

            internal void Arm()
            {
                if (!token.CanBeCanceled) return;
                _signal = new ManualResetEvent(false);
                _wait = ThreadPool.UnsafeRegisterWaitForSingleObject(_signal,
                    static (state, _) => ((Waiter)state!).Cancel(), this, Timeout.Infinite, true);
                _registration = token.UnsafeRegister(static state => ((Waiter)state!).Signal(), this);
            }

            // Cancellation can originate from OnFrame. Do not schedule continuations,
            // run transport callbacks or create a work item on the cancelling thread.
            private void Signal()
            {
                lock (_gate) _signal?.Set();
            }

            private void Cancel() => request.Cancel(this);

            internal void Disarm()
            {
                _registration.Unregister();
                lock (_gate)
                {
                    _wait?.Unregister(null);
                    _signal?.Dispose();
                    _signal = null;
                }
            }
        }
    }
}
