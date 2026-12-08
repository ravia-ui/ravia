namespace RaviaNativePlugin;

/// <summary>Deterministic in-memory <see cref="IPluginIdentService"/> for headless <c>Ravia.Testing</c>.</summary>
public sealed class InMemoryPluginIdentService : IPluginIdentService
{
    private int _pingCount;

    /// <summary>Total number of <see cref="PingAsync"/> invocations recorded.</summary>
    public int PingCount => Volatile.Read(ref _pingCount);

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = Interlocked.Increment(ref _pingCount);
        return ValueTask.FromResult(unchecked(seed + 1));
    }
}

/// <summary>Allocation-free unsupported fallback singleton for platforms without a native adapter.</summary>
public sealed class UnsupportedPluginIdentService : IPluginIdentService
{
    /// <summary>Shared singleton instance.</summary>
    public static readonly UnsupportedPluginIdentService Instance = new();

    private UnsupportedPluginIdentService()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(seed);
}
