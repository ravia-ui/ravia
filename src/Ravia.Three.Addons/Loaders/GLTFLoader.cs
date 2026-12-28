using System.Runtime.ExceptionServices;
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Validates glTF 2.0 and GLB documents on a bounded worker. Invoke on the manager's owner thread.</summary>
/// <remarks>Network access is disabled unless a trusted client is supplied. Disable automatic redirects,
/// default credentials, cookies and URL rewriting on that client. The caller retains ownership of it.</remarks>
public sealed partial class GLTFLoader : Loader
{
    private static long s_nextId;
    private readonly LoadingManager _manager;
    private readonly GltfTransport _transport;
    private readonly Dictionary<ModelAddress, Request> _inFlight = [];
    private readonly Lock _gate = new();
    private KTX2Loader? _ktx2;

    /// <summary>Uses the generated ModelAssets.Open delegate and the supplied owner scheduler.</summary>
    public GLTFLoader(ModelAssetOpen assets, LoadingManager manager, HttpClient? http = null)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(manager);
        _manager = manager;
        _transport = new GltfTransport(assets, http);
    }

    /// <summary>
    /// Reads <c>KHR_texture_basisu</c> images with <paramref name="loader"/> (three.js <c>setKTX2Loader</c>). Basis
    /// Universal payloads (ETC1S, UASTC) are transcoded for the device; precompressed KTX2 payloads are also accepted,
    /// with a warning. An image that cannot be read here, or every such image without a KTX2 loader, falls back to the
    /// texture's ordinary <c>source</c> (warned), or the load fails with <c>UnsupportedFormat</c> when there is none or
    /// the model requires the extension.
    /// </summary>
    /// <returns>This loader.</returns>
    public GLTFLoader SetKTX2Loader(KTX2Loader? loader)
    {
        _ktx2 = loader;
        return this;
    }

    /// <summary>Forwards <paramref name="renderer"/> to the KTX2 loader's <see cref="KTX2Loader.DetectSupport"/>, if one is set.</summary>
    /// <returns>This loader.</returns>
    public GLTFLoader DetectSupport(WebGPURenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        _ktx2?.DetectSupport(renderer);
        return this;
    }

    /// <summary>Returns a disposable validated document, without creating scene or GPU objects.</summary>
    public Task<GltfDocument> ParseAsync(string src, CancellationToken cancellationToken = default) =>
        (Task<GltfDocument>)(Subscribe(src, cancellationToken, scene: false) ?? Limit(scene: false));

    /// <summary>
    /// Loads a scene for <paramref name="receiver"/>, which hears the end exactly once if this returns
    /// <see langword="true"/>. It returns <see langword="false"/> while every place is taken: join
    /// <see cref="GltfLoadQueue"/> first, then a place freed in between is not missed.
    /// </summary>
    /// <exception cref="GltfLoadException"><paramref name="src"/> is not a valid source.</exception>
    internal bool TryReceive(string src, GltfReceiver receiver, CancellationToken cancellationToken) =>
        Subscribe(src, cancellationToken, scene: true, receiver) is not null;

    internal LoadingManager Manager => _manager;

    internal KTX2Loader? Ktx2 => _ktx2;

    /// <summary>Returns a place to the process-wide limit and wakes the models that wait for one.</summary>
    private static void ReleaseRequest()
    {
        AssetWorker.Requests.Release();
        GltfLoadQueue.Signal();
    }

    /// <summary>The task of the result, or <see langword="null"/> while the limits leave no place.</summary>
    private Task? Subscribe(string src, CancellationToken cancellationToken, bool scene, GltfReceiver? receiver = null)
    {
        _manager.CheckOwner();
        ArgumentException.ThrowIfNullOrEmpty(src);
        if (cancellationToken.IsCancellationRequested && receiver is not null)
        {
            receiver.Cancelled();
            return Task.CompletedTask;
        }

        if (cancellationToken.IsCancellationRequested) return scene ? Task.FromCanceled<GltfAsset>(cancellationToken) : Task.FromCanceled<GltfDocument>(cancellationToken);
        if (src.StartsWith('/') || src.StartsWith('\\')) throw new GltfLoadException("InvalidSource", "model");
        string source = src.Contains("://", StringComparison.Ordinal) || Path.Length == 0
            ? src : Path.TrimEnd('/') + "/" + src;
        var address = ModelAddress.Resolve(source);
        Request request;
        Task? task;
        lock (_gate)
        {
            if (_inFlight.TryGetValue(address, out Request? existing))
            {
                if (!existing.IsCurrent) existing.Abandon();
                else if (!scene || !existing.DocumentOnly) return existing.Subscribe(cancellationToken, scene, receiver);
            }

            if (!AssetWorker.Requests.Wait(0)) return null;
            request = new Request(this, address);
            _inFlight[address] = request;
            task = request.Subscribe(cancellationToken, scene, receiver);
        }

        request.Start();
        return task;
    }

    private static Task Limit(bool scene) => scene ? Task.FromException<GltfAsset>(new GltfLoadException("Limit", "model")) :
        Task.FromException<GltfDocument>(new GltfLoadException("Limit", "model"));

    private sealed partial class Request(GLTFLoader loader, ModelAddress address) : AssetDelivery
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

        internal Task? Subscribe(CancellationToken token, bool scene, GltfReceiver? receiver)
        {
            if (_waiters.Count == 8) return null;
            var waiter = new Waiter(this, token, scene, receiver) { Document = _joinableDocument?.Share() };
            _waiters.Add(waiter);
            waiter.Arm();
            return waiter.Task;
        }

        internal void Start()
        {
            if (Abandoned)
            {
                ReleaseRequest();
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
                    using (var worker = new AssetWorker(_stop.Token))
                    {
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
                    Prepare(loader, address, document);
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
                failure = Failure(error, address.Location);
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
                    ReleaseRequest();
                    return;
                }

                _failure = failure;
                _document = document;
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
                // The manager stopped or every caller cancelled, but a pool thread has not ended the request yet.
                // Report nothing more, unless a new caller joins.
                if (_manager.Lifetime.IsCancellationRequested || _waiters.TrueForAll(static waiter => waiter.IsCancelled)) return;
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
                if (_ended || !waiter.TryCancel()) return;
                waiter.Disarm();
                waiter.Release();
                _waiters.Remove(waiter);
                if (waiter.WantsScene && _sceneStop is not null &&
                    !_waiters.Exists(static w => w.WantsScene && !w.IsCancelled))
                    _sceneStop.Cancel();
                if (_waiters.Count != 0)
                {
                    GltfLoadQueue.Signal(); // A full request has room again.
                    return;
                }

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

            List<Waiter>? receivers = null;
            lock (loader._gate)
            {
                if (_ended) return;
                // Cancellation wins even if its signal and the publication post race.
                for (int i = _waiters.Count - 1; i >= 0; i--)
                {
                    if (_waiters[i].IsCancelled) Cancel(_waiters[i]);
                }

                if (_ended) return;
                bool scenes = _waiters.Exists(static waiter => waiter.WantsScene);
                if (!scenes) _sceneFailure = null;
                if (scenes && _failure is null && _sceneFailure is null) _images?.Publish();
                for (int i = 0; i < _waiters.Count; i++)
                {
                    if (_waiters[i].Receiver is null) continue;
                    _waiters[i].Disarm();
                    (receivers ??= new(_waiters.Count)).Add(_waiters[i]);
                    _waiters.RemoveAt(i--);
                }

                End(false);
            }

            GltfLoadException? failure = _failure ?? _sceneFailure;
            ExceptionDispatchInfo? thrown = receivers is null ? null : Hand(receivers, failure);
            _manager.Notify(Snapshot(failure is null ? LoadStage.Completed : LoadStage.Failed));
            thrown?.Throw();
        }

        /// <summary>
        /// Calls the receivers outside every lock: they run app code, which may start, cancel or end loads. One that throws
        /// does not keep the others from their model.
        /// </summary>
        private static ExceptionDispatchInfo? Hand(List<Waiter> receivers, GltfLoadException? failure)
        {
            ExceptionDispatchInfo? thrown = null;
            foreach (Waiter waiter in receivers)
            {
                if (failure is not null) waiter.Release();
                try
                {
                    waiter.Receiver!.Receive(failure is null ? waiter.Asset : null, failure);
                }
                catch (Exception error)
                {
                    thrown ??= ExceptionDispatchInfo.Capture(error);
                }
            }

            return thrown;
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

            if (loader._inFlight.TryGetValue(address, out var current) && ReferenceEquals(current, this))
                loader._inFlight.Remove(address);
            _shutdown.Unregister();
            foreach (var waiter in _waiters)
            {
                waiter.Disarm();
                var failure = _failure ?? (waiter.WantsScene ? _sceneFailure : null);
                if (cancelled || failure is not null) waiter.Release();
                if (cancelled) waiter.TryCancel();
                else if (waiter.Scene is { } scene)
                {
                    if (failure is not null) scene.TrySetException(failure);
                    else scene.TrySetResult(waiter.Asset!);
                }
                else if (failure is not null) waiter.Source!.TrySetException(failure);
                else waiter.Source!.TrySetResult(waiter.Document!);
            }

            _document?.Dispose();
            if (_ready) ReleaseRequest();
        }

        private sealed class Waiter(Request request, CancellationToken token, bool scene, GltfReceiver? receiver)
        {
            // One of the three gets the result.
            internal readonly TaskCompletionSource<GltfDocument>? Source = scene ? null : new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource<GltfAsset>? Scene = scene && receiver is null ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;
            internal readonly GltfReceiver? Receiver = receiver;
            internal bool WantsScene => scene;
            internal Task Task => Scene?.Task ?? Source?.Task ?? Task.CompletedTask;
            internal GltfAsset? Asset;
            private bool _cancelled;

            /// <summary>Called under the loader's gate.</summary>
            internal bool TryCancel()
            {
                if (Receiver is null) return Scene?.TrySetCanceled() ?? Source!.TrySetCanceled();
                if (_cancelled) return false;
                _cancelled = true;
                Receiver.Cancelled();
                return true;
            }

            internal void Release()
            {
                Document?.Dispose();
                Asset?.Dispose();
            }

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
