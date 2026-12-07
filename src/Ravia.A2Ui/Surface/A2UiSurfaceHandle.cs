namespace Ravia.A2Ui;

/// <summary>
/// Stable, zero-GC <see cref="RaviaObservable"/> handle bound to a <c>surfaceId</c> on an <see cref="A2UiSession"/>.
/// Survives before <c>createSurface</c> arrives and across <c>deleteSurface</c>/recreate lifecycles so
/// <see cref="A2UiSurface"/> always wakes up cleanly without re-subscribing.
/// </summary>
public sealed class A2UiSurfaceHandle : RaviaObservable
{
    private A2UiSurfaceState? _state;
    private uint _generation;

    internal A2UiSurfaceHandle(string surfaceId)
    {
        SurfaceId = surfaceId;
    }

    /// <summary>Target surface identifier.</summary>
    public string SurfaceId { get; }

    /// <summary>Currently active surface state, or <c>null</c> before <c>createSurface</c> or after <c>deleteSurface</c>.</summary>
    public A2UiSurfaceState? State => Volatile.Read(ref _state);

    /// <summary>Monotonic surface lifecycle generation incremented on every <c>createSurface</c> and <c>deleteSurface</c>.</summary>
    public uint Generation => Volatile.Read(ref _generation);

    internal void SetState(A2UiSurfaceState? next, bool bumpGeneration)
    {
        Volatile.Write(ref _state, next);
        if (bumpGeneration)
        {
            Interlocked.Increment(ref _generation);
        }
    }

    internal void RaiseChanged() => NotifyChanged();
}
