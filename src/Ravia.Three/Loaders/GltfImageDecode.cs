using Ravia.Three.Interop;

namespace Ravia.Three.Loaders;

/// <summary>A unique immutable encoded range, kept alive by its document owner.</summary>
internal sealed class GltfImageDecode(ReadOnlyMemory<byte> encoded, int index) : IDisposable
{
    private readonly ReadOnlyMemory<byte> _bytes = encoded;
    private readonly int _index = index;
    // Capture once, before admission. Recovery uses a different worker without ExecutionContext.
    internal GltfImageStorage Storage { get; } = GltfImageStorage.OverrideForTests.Value ?? GltfImageStorage.Shared;
    private int _width;
    private int _height;
    private uint _quote;
    private int _warnings = -1;
    private DecodedImageHandle? _handle;

    internal int Warnings => _warnings;
    internal int Width => _width;
    internal int Height => _height;
    private long Pixels => 4L * _width * _height;
    private static uint Platform => WebGPURenderer.IsMobilePlatform ? 0u : 0x80000000u;

    // Caller holds AssetWorker.Worker. No waits while holding Heavy.
    internal static void Decode(ReadOnlySpan<GltfImageDecode> images, CancellationToken token, GltfImageOrigin? recovery = null,
        GltfImageStorage? storage = null)
    {
        if (images.Length == 0) return;
        storage ??= images[0].Storage;
        if (storage.Faulted) throw new AssetFailure(7, string.Empty);
        int unit = GltfImageStorage.Granularity;
        if (unit == 0) throw new AssetFailure(4, string.Empty);
        long remaining = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
        if (remaining < GltfImageStorage.Allowance) throw new AssetFailure(5, string.Empty);
        AssetWorker.ReserveTransient(remaining);
        bool batch = false, heavy = false, success = false;
        // A prior reader may fault concurrently. Only this batch's failed cleanup overrides cancellation.
        bool cleanupFailed = false;
        int status = 0;
        GltfImageDecode? current = null;
        try
        {
            F3Admission.Heavy.Wait(token);
            heavy = true;
            status = InspectBatch(images, token, unit, remaining, ref current, out long total, out long workspace);
            if (status == 0 && !token.IsCancellationRequested)
            {
                status = DecodeScheduler.BeginBatch(total, recovery, storage);
                batch = status == 0;
            }

            if (batch && !token.IsCancellationRequested)
            {
                current = images[0];
                status = storage.Acquire(workspace, ref remaining, ref cleanupFailed, out nint work);
                if (status == 0)
                {
                    try
                    {
                        foreach (var image in images)
                        {
                            current = image;
                            if (token.IsCancellationRequested) break;
                            status = image.Produce(token, storage, work, unit, ref remaining, ref cleanupFailed);
                            if (status != 0 || cleanupFailed) break;
                        }
                    }
                    finally
                    {
                        if (!storage.ReleaseTemporary(work, workspace, ref remaining)) cleanupFailed = true;
                    }
                }
            }

            success = !cleanupFailed && status == 0 && !token.IsCancellationRequested;
        }
        finally
        {
            try
            {
                if (heavy) F3Admission.Heavy.Release();
            }
            finally
            {
                try
                {
                    if (!success)
                    {
                        foreach (var image in images) cleanupFailed |= image.Rollback();
                    }
                }
                finally
                {
                    try { AssetWorker.ReleaseTransient(remaining); }
                    finally { if (batch) DecodeScheduler.EndBatch(); }
                }
            }
        }

        if (success) return;
        if (cleanupFailed) throw current?.Error(7) ?? new AssetFailure(7, string.Empty);
        token.ThrowIfCancellationRequested();
        throw current?.Error(status) ?? new AssetFailure(status, string.Empty);
    }

    internal AssetFailure Error(int status) => new(status == 2 ? 4 : status,
        $"{{\"pointer\":\"/images/{_index}\",\"resource\":{_index}}}");

    private unsafe int Call(uint operation, ulong descriptor, uint grant, out ulong value)
    {
        value = 0;
        fixed (byte* bytes = _bytes.Span)
        {
            return ThreeNative.AssetStep(ThreeNative.ImageVersion, operation, descriptor, Platform | grant,
                (ulong)bytes, (ulong)_bytes.Length, out value);
        }
    }

    private static int InspectBatch(ReadOnlySpan<GltfImageDecode> images, CancellationToken token, int unit,
        long remaining, ref GltfImageDecode? current, out long total, out long workspace)
    {
        total = workspace = 0;
        long backing = 0, scratch = 0, encodedBytes = 0;
        foreach (var image in images) encodedBytes = checked(encodedBytes + image._bytes.Length);
        if (encodedBytes > AssetWorker.Transient.Limit / 4) return 5;
        foreach (var image in images)
        {
            current = image;
            if (token.IsCancellationRequested) return 0;
            int status = image.Inspect();
            if (status != 0) return status;
            total = checked(total + image.Pixels);
            backing = checked(backing + GltfImageStorage.Round(image.Pixels, unit) + GltfImageStorage.OwnerBytes);
            scratch = Math.Max(scratch, image._quote);
        }

        current = null;
        workspace = GltfImageStorage.Round(scratch, unit);
        return workspace - scratch > 131072 || backing + scratch + GltfImageStorage.Allowance > remaining ? 5 : 0;
    }

    internal int InspectStatus(int status) => status == 1 && !_bytes.IsEmpty ? 4 : status;

    private int Inspect()
    {
        int status = Call(ThreeNative.InspectImage, 0, 0, out ulong value);
        // An older image protocol rejects an otherwise valid v2 inspect as invalid.
        if (status != 0) return InspectStatus(status);
        int width = (ushort)value;
        int height = (ushort)(value >> 16);
        uint quote = (uint)(value >> 32);
        if (width == 0 || height == 0 || quote == 0 ||
            _quote != 0 && (_width != width || _height != height || quote != _quote)) return 3;
        if (width > DecodeScheduler.MaxDecodeEdge || height > DecodeScheduler.MaxDecodeEdge ||
            quote > AssetWorker.Transient.Limit) return 5;
        _width = width;
        _height = height;
        _quote = quote;
        return 0;
    }

    private unsafe int Produce(CancellationToken token, GltfImageStorage storage, nint work, int unit, ref long remaining,
        ref bool cleanupFailed)
    {
        DecodedImageHandle shell;
        try
        {
            shell = storage.Shell(_width, _height);
        }
        catch (OutOfMemoryException)
        {
            return 5;
        }

        long bytes = GltfImageStorage.Round(Pixels, unit);
        long charge = bytes + GltfImageStorage.OwnerBytes;
        nint pointer = 0;
        int status = 0;
        try
        {
            if (token.IsCancellationRequested) return 0;
            status = storage.Acquire(bytes, ref remaining, ref cleanupFailed, out nint output);
            if (status != 0) return status;
            pointer = output;
            ulong* descriptor = stackalloc ulong[5];
            descriptor[0] = (ulong)pointer;
            descriptor[1] = (ulong)Pixels;
            descriptor[2] = (ulong)work;
            descriptor[3] = _quote;
            descriptor[4] = (uint)_width | (ulong)_height << 16 | (ulong)_quote << 32;
            uint grant = (uint)(Pixels + _quote + GltfImageStorage.Allowance);
            ulong value = 0;
            status = token.IsCancellationRequested ? 0 : Call(ThreeNative.DecodeImage, (ulong)descriptor, grant, out value);
            if (status is 0 or 8 or 16 or 24)
            {
                if (token.IsCancellationRequested) status = 0;
                else if (value != (ulong)Pixels || _warnings >= 0 && status != _warnings) status = 3;
                else if (!DecodeScheduler.Adopt(shell, pointer, charge, storage)) status = 7;
                else
                {
                    pointer = 0;
                    remaining -= charge;
                    _warnings = status;
                    _handle = shell;
                    status = 0;
                }
            }
        }
        finally
        {
            if (pointer != 0 && !storage.ReleaseTemporary(pointer, bytes, ref remaining)) cleanupFailed = true;
            if (_handle != shell) shell.Dispose();
        }

        return status;
    }

    private bool Rollback()
    {
        var handle = Interlocked.Exchange(ref _handle, null);
        handle?.Dispose();
        return handle?.ReleaseFailed == true;
    }

    internal DecodedImageHandle Take() => Interlocked.Exchange(ref _handle, null) ?? throw Error(7);
    public void Dispose() => Interlocked.Exchange(ref _handle, null)?.Dispose();
}

/// <summary>One persistent, demand-triggered recovery registration per distinct encoded source.</summary>
internal sealed class GltfImageOrigin : IDisposable
{
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly RegisteredWaitHandle _wait;
    private readonly GltfImageDecode _image;
    private readonly TextureImage _metadata;
    private readonly IDisposable _retained;
    private readonly LoadingManager _manager;
    private readonly long _generation = RaviaHotReloadRegistry.UpdateCount;
    private readonly CancellationTokenSource _stop;
    private readonly CancellationTokenRegistration _shutdown;
    private static readonly Lock s_retryGate = new();
    private static readonly LinkedList<WeakReference<GltfImageOrigin>> s_retry = new();
    private readonly LinkedListNode<WeakReference<GltfImageOrigin>> _retry;
    private readonly LinkedList<WeakReference<WebGPURenderer>> _waiters = new();
    private bool _pending;
    private bool _closing;
    private bool _running;
    private bool _failed;
    internal TextureSource Source { get; }
    internal LinkedListNode<GltfImageOrigin> Ticket { get; }

    internal GltfImageOrigin(GltfImageDecode image, IDisposable retained, LoadingManager manager)
    {
        _image = image;
        _retained = retained;
        _manager = manager;
        try
        {
            _stop = CancellationTokenSource.CreateLinkedTokenSource(manager.Lifetime);
            Ticket = new(this);
            _metadata = new TextureImage(image.Width, image.Height);
            Source = new TextureSource(_metadata)
            {
                Imported = this,
                DecodeGeneration = 1
            };
            _retry = new(new WeakReference<GltfImageOrigin>(this));
            _shutdown = manager.Lifetime.UnsafeRegister(static value => ((GltfImageOrigin)value!).Reject(), this);
            _wait = image.Storage.RegisterRecovery(_signal,
                static (state, _) => ((GltfImageOrigin)state!).Recover(), this);
            Source.DecodedImage = image.Take();
        }
        catch
        {
            _wait?.Unregister(null);
            _shutdown.Unregister();
            _stop?.Dispose();
            _signal.Dispose();
            throw;
        }
    }

    // Loader descriptors are mutable. Restore the encoded dimensions before
    // deciding to recover, but leave application-supplied pixel arrays alone.
    internal TextureImage RestoreMetadata()
    {
        var data = Source.Data;
        if (data is { Data: not null }) return data;
        if (data is not null && data.Width == _image.Width && data.Height == _image.Height) return data;
        _metadata.Width = _metadata.NaturalWidth = _image.Width;
        _metadata.Height = _metadata.NaturalHeight = _image.Height;
        _metadata.Data = null;
        return Source.Data = _metadata;
    }

    internal void Request(LinkedListNode<WeakReference<WebGPURenderer>>? waiter)
    {
        if (Source.DecodedImage is { IsClosed: false }) return;
        // The owner thread may submit many views while the worker is
        // finishing. Joining an existing request must not contend with its
        // completion lock (a contended Lock can allocate its wait handle).
        if (waiter is not null) RegisterWaiter(waiter);
        if (Source.LoadState is TextureLoadState.Reloading or TextureLoadState.Failed) return;
        lock (_gate)
        {
            if (_closing || _stop.IsCancellationRequested) return;
            if (_running || _pending || Source.LoadState is TextureLoadState.Reloading or TextureLoadState.Failed) return;
            // A permanent release failure cannot be retried on this process.
            // Avoid queueing or signaling a worker behind an admitted batch.
            if (_image.Storage.Faulted)
            {
                Source.LoadState = TextureLoadState.Failed;
                return;
            }

            _running = true;
            Source.LoadState = TextureLoadState.Reloading;
            DecodeScheduler.QueueRecovery(this);
        }
    }

    private void RegisterWaiter(LinkedListNode<WeakReference<WebGPURenderer>> waiter)
    {
        // A view may have changed Source since the previous frame. Reuse
        // its cold slot registration. Each renderer needs only one wake.
        lock (s_retryGate)
        {
            if (_stop.IsCancellationRequested || waiter.List == _waiters) return;
            waiter.List?.Remove(waiter);
            _waiters.AddLast(waiter);
        }
    }

    internal static void Detach(LinkedListNode<WeakReference<WebGPURenderer>>? waiter)
    {
        if (waiter is null) return;
        lock (s_retryGate) waiter.List?.Remove(waiter);
    }

    internal void NotifyWaiters(bool redraw)
    {
        int count;
        lock (s_retryGate) count = _waiters.Count;
        while (count-- > 0)
        {
            WeakReference<WebGPURenderer> weak;
            lock (s_retryGate)
            {
                if (_waiters.First is not { } first) break;
                weak = first.Value;
                _waiters.RemoveFirst();
                // Keep all views registered until notification. One view may
                // have been rebound or released without losing the others.
                for (var node = _waiters.First; node is not null;)
                {
                    var next = node.Next;
                    if (ReferenceEquals(node.Value, weak))
                    {
                        _waiters.Remove(node);
                        count--;
                    }
                    node = next;
                }
            }

            if (!weak.TryGetTarget(out var renderer)) continue;
            if (redraw) renderer.RequestRedraw();
            else renderer.OnTextureReady();
        }
    }

    private void Fail()
    {
        lock (s_retryGate)
        {
            if (!_image.Storage.Faulted && !_stop.IsCancellationRequested &&
                _generation == RaviaHotReloadRegistry.UpdateCount && _retry.List is null)
                s_retry.AddLast(_retry);
            Source.LoadState = TextureLoadState.Failed;
        }
    }

    internal static int RetryFailed()
    {
        int count;
        int retried = 0;
        lock (s_retryGate) count = s_retry.Count;
        while (count-- > 0)
        {
            WeakReference<GltfImageOrigin> weak;
            lock (s_retryGate)
            {
                if (s_retry.First is not { } first) break;
                weak = first.Value;
                s_retry.RemoveFirst();
            }

            if (!weak.TryGetTarget(out var origin)) continue;
            lock (origin._gate)
            {
                if (origin._closing || origin._image.Storage.Faulted || origin._stop.IsCancellationRequested ||
                    origin._generation != RaviaHotReloadRegistry.UpdateCount ||
                    origin.Source.LoadState != TextureLoadState.Failed) continue;
                origin.Source.LoadState = TextureLoadState.Unloaded;
            }

            origin.NotifyWaiters(redraw: true);
            retried++;
        }

        return retried;
    }

    internal void Signal() => _signal.Set();

    private void Recover()
    {
        bool acquired = false;
        try
        {
            if (_image.Storage.Faulted) throw new AssetFailure(7, string.Empty);
            AssetWorker.Worker.Wait(_stop.Token);
            acquired = true;
            _stop.Token.ThrowIfCancellationRequested();
            if (_generation != RaviaHotReloadRegistry.UpdateCount) throw new OperationCanceledException();
            GltfImageDecode.Decode([_image], _stop.Token, this);
            _failed = false;
        }
        catch (Exception)
        {
            _failed = true;
        }
        finally
        {
            if (acquired) AssetWorker.Worker.Release();
            DecodeScheduler.FinishRecovery(this);
        }

        lock (_gate)
        {
            _running = false;
            if (_closing)
            {
                Close();
                return;
            }
            _pending = true;
        }

        if (!_manager.Post(Publish)) Reject();
    }

    private void Reject()
    {
        lock (_gate)
        {
            if (!_pending) return;
            _pending = false;
            _image.Dispose();
            if (_closing) return;
            Fail();
        }
    }

    private void Publish()
    {
        lock (_gate)
        {
            if (!_pending) return;
            if (_closing || !_manager.IsOwner || _manager.Lifetime.IsCancellationRequested ||
                _generation != RaviaHotReloadRegistry.UpdateCount)
            {
                Reject();
                return;
            }

            _pending = false;
            if (_failed)
            {
                Fail();
                return;
            }

            RestoreMetadata();
            Source.DecodedImage = _image.Take();
            Source.LoadState = TextureLoadState.Ready;
            Source.UploadedOnce = false;
        }

        DecodeScheduler.PublishImported(Source);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closing) return;
            _closing = true;
            _stop.Cancel();
            _pending = false;
            _shutdown.Unregister();
            lock (s_retryGate)
            {
                _retry.List?.Remove(_retry);
                _waiters.Clear();
            }
            if (!Source.HasClaims) DecodeScheduler.FreeDecoded(Source, true);
            if (!_running || DecodeScheduler.RemoveRecovery(this)) Close();
        }
    }

    private void Close()
    {
        _wait.Unregister(null);
        _signal.Dispose();
        _stop.Dispose();
        _image.Dispose();
        _retained.Dispose();
    }
}
