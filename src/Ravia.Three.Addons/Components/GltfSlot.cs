using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// One model that a component shows, loaded with <see cref="GltfHooks.UseGltf"/>. Create it in the component's constructor and
/// dispose it in <c>OnUnmount</c>, which cancels the load and releases the model.
/// </summary>
/// <remarks>
/// Use it on the UI thread. A new source releases the old model before the new one loads, so the two are never in memory
/// together. When many models start at once, they wait for each other instead of failing.
/// </remarks>
public sealed class GltfSlot : IDisposable
{
    private readonly Action _changed;
    private readonly Action _start;
    private readonly Action _deviceReady;
    private readonly Lock _sync = new(); // Guards _loader, _refused and Ticket.Lost, which thread-pool items use.
    private GLTFLoader? _loader;
    private string? _src;
    private Ticket? _running;
    private ThreeState? _awaited;
    private readonly RoomPatience _patience;
    private long? _awaits; // Not null: the last try found no room for this many bytes of pixels.
    private Phase _phase;
    private bool _refused;
    private bool _reload;
    private bool _disposed;

    /// <summary>
    /// Creates an empty slot. <paramref name="changed"/> runs on the UI thread when a load ended or starts again; pass the
    /// component's <c>StateHasChanged</c>.
    /// </summary>
    public GltfSlot(Action changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        _changed = changed;
        _start = Start;
        _patience = new RoomPatience(CurrentManager, Start, Refuse);
        _deviceReady = () =>
        {
            // Inside a frame: the start goes through the thread pool, because a dispatcher may run a post at once.
            StopAwaitingDevice();
            QueueStart();
        };
    }

    private enum Phase
    {
        /// <summary>Nothing to load, or the canvas is gone.</summary>
        Idle,

        /// <summary>Waits for its turn: the previous load ends, the device becomes ready, or a place or room becomes free.</summary>
        Queued,
        Loading,
        Ready,
        Failed,
    }

    /// <summary>The loaded model, until the source changes or the slot is disposed. The slot owns it.</summary>
    public GltfAsset? Asset { get; private set; }

    /// <summary>The model's default scene.</summary>
    public GltfScene? Scene => Asset?.Scene;

    /// <summary>Why the last load failed.</summary>
    public GltfLoadException? Error { get; private set; }

    /// <summary>Whether a model is loading or waits for its turn.</summary>
    public bool IsLoading
    {
        get
        {
            if (_loader is not { Manager.Lifetime.IsCancellationRequested: false }) return false;
            if (_reload) return true;
            lock (_sync)
            {
                return _phase switch
                {
                    Phase.Queued => !_refused,
                    Phase.Loading => _running is not { Lost: true },
                    _ => false,
                };
            }
        }
    }

    /// <summary>Runs before <c>changed</c> with a new model.</summary>
    internal Action<GltfAsset>? Loaded { get; init; }

    /// <summary>Runs before <c>changed</c> with an error.</summary>
    internal Action<GltfLoadException>? Failed { get; init; }

    /// <summary>
    /// Loads the source again, also after an error. The model on screen is released by the component's next render, which shows
    /// the placeholder in the same step.
    /// </summary>
    public void Reload()
    {
        if (_disposed || _reload || _loader is null || string.IsNullOrEmpty(_src)) return;
        lock (_sync)
        {
            if (_phase is Phase.Queued && !_refused) return;
        }

        _reload = true;
        StopRunning();
        _changed();
    }

    /// <summary>Cancels the load and releases the model.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWaiting();
        StopRunning();
        Release();
        _phase = Phase.Idle;
        lock (_sync) _loader = null;
    }

    /// <summary>Loads <paramref name="src"/> if it differs from the last call; otherwise it does nothing (0 bytes).</summary>
    internal void Update(GLTFLoader? loader, string? src)
    {
        if (_disposed || (!_reload && ReferenceEquals(loader, _loader) && string.Equals(src, _src, StringComparison.Ordinal))) return;
        _reload = false;
        StopWaiting();
        StopRunning();
        Release();
        _src = src;
        lock (_sync)
        {
            _loader = loader;
            _refused = false;
            if (_running is { Lost: true }) _running = null;
        }

        if (loader is null || string.IsNullOrEmpty(src))
        {
            _phase = Phase.Idle;
            return;
        }

        // The cancelled load ends first; its receiver starts this one. Otherwise the new load could join the one it cancels.
        _phase = Phase.Queued;
        if (_running is null) QueueStart();
    }

    /// <summary>Asks the owner to try the start. Safe on any thread but not inside a frame (a post may run at once).</summary>
    internal void PostStart()
    {
        GLTFLoader? loader;
        lock (_sync) loader = _loader;
        if (loader is null || loader.Manager.Post(_start)) return;
        lock (_sync) _refused |= ReferenceEquals(loader, _loader);
    }

    private LoadingManager? CurrentManager()
    {
        lock (_sync) return _loader?.Manager;
    }

    /// <summary>The owner cannot be reached. Nothing wakes a queued slot now, so <see cref="Reload"/> may try again.</summary>
    private void Refuse(LoadingManager? manager)
    {
        lock (_sync) _refused |= ReferenceEquals(manager, _loader?.Manager); // Not if the loader changed meanwhile.
    }

    private void QueueStart() =>
        ThreadPool.UnsafeQueueUserWorkItem(static slot => slot.PostStart(), this, preferLocal: false);

    private void Start()
    {
        if (_disposed || _phase != Phase.Queued || _running is not null || _loader is not { } loader) return;
        if (!loader.Manager.IsOwner)
        {
            Refuse(loader.Manager); // The app's dispatcher runs posts on another thread: nothing can be loaded there.
            return;
        }

        if (loader.Manager.Lifetime.IsCancellationRequested)
        {
            StopWaiting();
            _phase = Phase.Idle;
            return;
        }

        lock (_sync) _refused = false; // A post went through again.

        // A free place does not help a model that waits for room. Its own refusal frees one, so it would never stop trying.
        if (_awaits is { } bytes && !DecodeScheduler.HasRoom(bytes))
        {
            _patience.Start(bytes);
            return;
        }

        if (AwaitsDevice(loader)) return;
        var ticket = new Ticket(this);
        GltfLoadQueue.Join(this);
        _running = ticket;
        _phase = Phase.Loading;
        bool accepted = false;
        try
        {
            accepted = loader.TryReceive(_src!, ticket, ticket.Stop.Token);
            if (!accepted)
            {
                // Stays in the queue: the next free place tries again.
                _running = null;
                _phase = Phase.Queued;
                return;
            }

            StopWaiting();
        }
        catch (GltfLoadException error)
        {
            StopWaiting();
            _running = null;
            Deliver(null, error);
        }
        catch (OperationCanceledException)
        {
            // The manager ended on another thread just now.
            StopWaiting();
            _running = null;
            _phase = Phase.Idle;
        }
        finally
        {
            if (!accepted) ticket.Stop.Dispose(); // Otherwise its end does.
        }
    }

    /// <summary>
    /// A KTX2 image keeps the format chosen when it loads, so the model waits until this canvas knows what its device samples.
    /// The signal comes from a frame the view draws anyway.
    /// </summary>
    private bool AwaitsDevice(GLTFLoader loader)
    {
        if (loader.Manager.State is not { IsDisposed: false } canvas ||
            loader.Ktx2?.Renderer is not { IsAvailable: true, DeviceReady: false } renderer ||
            !ReferenceEquals(renderer, canvas.Renderer))
        {
            return false;
        }

        if (_awaited is null)
        {
            _awaited = canvas;
            canvas.DeviceBecameReady += _deviceReady;
        }

        return true;
    }

    private void StopAwaitingDevice()
    {
        if (_awaited is null) return;
        _awaited.DeviceBecameReady -= _deviceReady;
        _awaited = null;
    }

    /// <summary>
    /// Other pixels take the room for this model: those of a loaded model until they are drawn, or an image that is being
    /// fetched or decoded. The end of either wakes this slot (<see cref="DecodeScheduler.RoomChanged"/>).
    /// </summary>
    private void AwaitRoom(long bytes)
    {
        _phase = Phase.Queued;
        _awaits = bytes;
        GltfLoadQueue.Join(this);
        QueueStart();
    }

    private void StopWaiting()
    {
        StopAwaitingDevice();
        _patience.Stop();
        _awaits = null;
        GltfLoadQueue.Leave(this);
    }

    private void StopRunning()
    {
        if (_running is not { Stale: false } running) return;
        running.Stale = true;
        running.Stop.Cancel();
    }

    private void Release()
    {
        Asset?.Dispose();
        Asset = null;
        Error = null;
    }

    private void Deliver(GltfAsset? asset, GltfLoadException? error)
    {
        try
        {
            if (asset is not null)
            {
                Asset = asset;
                _phase = Phase.Ready;
                Loaded?.Invoke(asset);
            }
            else
            {
                Error = error;
                _phase = Phase.Failed;
                Failed?.Invoke(error!);
            }
        }
        finally
        {
            // App code ran: it may have unmounted the component. A model whose callback threw is still shown.
            if (!_disposed) _changed();
        }
    }

    private void Received(Ticket ticket, GltfAsset? asset, GltfLoadException? error)
    {
        bool wanted = Finish(ticket);
        if (wanted && !ticket.Manager!.Lifetime.IsCancellationRequested)
        {
            if (error is { Awaits: { } bytes }) AwaitRoom(bytes);
            else Deliver(asset, error);
            return;
        }

        asset?.Dispose();
        if (wanted) _phase = Phase.Idle;
        else if (_phase == Phase.Queued) QueueStart();
    }

    private void Ended(Ticket ticket, GLTFLoader loader)
    {
        if (!loader.Manager.IsOwner)
        {
            // The app's dispatcher runs posts on another thread.
            if (!Lose(ticket, loader)) PostEnded(ticket);
            return;
        }

        if (!ReferenceEquals(_running, ticket)) return;
        if (!Finish(ticket))
        {
            if (_phase == Phase.Queued) QueueStart();
            return;
        }

        _phase = Phase.Idle;
        if (ticket.Updates == RaviaHotReloadRegistry.UpdateCount || ticket.Manager!.Lifetime.IsCancellationRequested) return;

        // A hot reload drops every load in flight, but renders only the components that were edited.
        _reload = true;
        _changed();
    }

    /// <summary>Whether the slot still wants what <paramref name="ticket"/> loaded.</summary>
    private bool Finish(Ticket ticket)
    {
        if (ReferenceEquals(_running, ticket)) _running = null;
        ticket.Stop.Dispose();
        return !_disposed && !ticket.Stale;
    }

    /// <summary>Tells the owner that a load ended without a result, through the manager the slot uses now.</summary>
    private void PostEnded(Ticket ticket)
    {
        GLTFLoader? loader;
        do
        {
            lock (_sync) loader = _loader;
            if (loader is { } target && target.Manager.Post(() => Ended(ticket, target))) return;
        }
        while (!Lose(ticket, loader));
    }

    /// <summary>
    /// The owner never hears of this end: the next source or <see cref="Reload"/> finds the mark. False if the loader changed
    /// meanwhile; then its manager is told instead.
    /// </summary>
    private bool Lose(Ticket ticket, GLTFLoader? loader)
    {
        lock (_sync)
        {
            if (!ReferenceEquals(loader, _loader)) return false;
            ticket.Lost = _refused = true;
            return true;
        }
    }

    /// <summary>One load of this slot. It is current while it is <see cref="_running"/> and not stale.</summary>
    private sealed class Ticket(GltfSlot slot) : GltfReceiver
    {
        internal readonly CancellationTokenSource Stop = new();
        internal readonly long Updates = RaviaHotReloadRegistry.UpdateCount;
        internal readonly LoadingManager? Manager = slot._loader?.Manager;
        internal bool Stale;
        internal bool Lost;

        internal override void Receive(GltfAsset? asset, GltfLoadException? error) => slot.Received(this, asset, error);

        internal override void Cancelled() =>
            ThreadPool.UnsafeQueueUserWorkItem(static ticket => ticket.PostEnded(), this, preferLocal: false);

        private void PostEnded() => slot.PostEnded(this);
    }
}
