namespace Ravia.Three;

public sealed partial class Raycaster
{
    private PickingCache? _cache;
    private bool _disposed;

    internal WebGPURenderer? WakeRenderer { get; init; }
    internal int AcceleratedQueries => _cache?.AcceleratedQueries ?? 0;
    internal PickingState StateOf(BufferGeometry geometry) => _cache?.StateOf(geometry) ?? PickingState.None;
    internal void PublishReady() => _cache?.PublishReady();

    /// <summary>
    /// Copies a geometry snapshot on the owner thread and requests optional worker acceleration.
    /// Call during setup, outside input and frame loops. Returns false when exact picking suffices
    /// or capacity is exhausted. After changing vertex data mark NeedsUpdate and prepare again.
    /// </summary>
    public bool Prepare(BufferGeometry geometry)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(geometry);
        return Request(geometry, wakeWhenFree: false) == PickingStart.Started;
    }

    private PickingStart Request(BufferGeometry geometry, bool wakeWhenFree)
    {
        if (geometry.GetAttribute("position") is not { ItemSize: 3 } positions ||
            !ValidView(positions) || !ValidView(geometry.Index) || geometry.Index is { ItemSize: not 1 } || (geometry.Index?.Count ?? positions.Count) < AcceleratedIndices)
        {
            return PickingStart.Refused;
        }

        _cache ??= PickingCache.Create();
        return _cache?.Prepare(geometry, positions, WakeRenderer, wakeWhenFree) ?? PickingStart.Refused;
    }

    /// <summary>Cancels pending work and releases owned acceleration without disposing source assets.</summary>
    public void Dispose()
    {
        _disposed = true;
        _cache?.Dispose();
        _cache = null;
    }
}
