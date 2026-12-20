#if !ANDROID
using System.Runtime.InteropServices;
#endif

namespace Ravia.Verification.Timeout;

internal sealed class ProbeViewport(ProbeState state) : IGpuViewport
{
    private IGpuViewportInvalidationHost? _host;
    private bool _alternate;

    public bool WantsAnimationTick => false;
    public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;

#if TIMEOUT_OBSERVER
    private Gpu.TimeoutObserver.Binding? _queuedBinding;
    private long _queuedEpoch;
#endif
    private bool _queued;

    internal void Queue(DeferredRedraw deferred)
    {
        if (_queued) return;
        _queued = true;
#if TIMEOUT_OBSERVER
        _queuedBinding = state.Binding;
        _queuedEpoch = _queuedBinding?.Epoch ?? -1;
#endif
        deferred.Post();
    }

    internal void Deliver()
    {
        _queued = false;
#if TIMEOUT_OBSERVER
        var queued = _queuedBinding;
        _queuedBinding = null;
        if (queued is null || queued != state.Binding || queued.Epoch != _queuedEpoch) return;
#endif
        Redraw();
    }

    internal void Redraw()
    {
        if (_host is null) return;
#if TIMEOUT_OBSERVER
        state.Binding?.Request(true);
#endif
        _alternate = !_alternate;
        _host.RequestRedraw(this);
    }

    public void Render(ref GpuViewportRenderContext context)
    {
        state.Viewport.Begin();
        context.Clear(_alternate ? 0.9f : 0.1f, 0.3f, _alternate ? 0.1f : 0.9f, 1);
        state.ViewportFrames++;
        state.Viewport.End();
    }
}

#if !ANDROID
// Post once, outside the input layout pass. A pending slot cannot be reused until delivery.
internal sealed unsafe partial class DeferredRedraw(Action redraw) : IDisposable
{
    private static readonly DeferredRedraw?[] Slots = new DeferredRedraw[8];
    private bool _disposed, _pending;

    internal void Post()
    {
        if (_pending || _disposed) return;
        int slot = Array.IndexOf(Slots, null);
        if (slot < 0) throw new InvalidOperationException("Too many pending viewport requests.");
        Slots[slot] = this;
        _pending = true;
        DispatchAfter(DispatchTime(0, 250_000_000), MainQueue(), slot, &Deliver);
    }

    [UnmanagedCallersOnly]
    private static void Deliver(nint context)
    {
        int index = (int)context;
        DeferredRedraw item = Slots[index]!;
        Slots[index] = null;
        item._pending = false;
        if (!item._disposed) item.Fire();
    }

    private void Fire() => redraw();
    public void Dispose() => _disposed = true;

    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
    private static nint MainQueue() => Queue;

    private static readonly nint Queue = NativeLibrary.GetExport(
        NativeLibrary.Load(SystemLibrary), "_dispatch_main_q");

    static DeferredRedraw() { }

    [LibraryImport(SystemLibrary, EntryPoint = "dispatch_time")]
    private static partial ulong DispatchTime(ulong when, long delta);

    [LibraryImport(SystemLibrary, EntryPoint = "dispatch_after_f")]
    private static partial void DispatchAfter(ulong when, nint queue, nint context, delegate* unmanaged<nint, void> callback);
}
#endif
