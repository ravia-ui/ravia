namespace Ravia.Bridge;

/// <summary>
/// Ref-counted display sleep prevention bridge (<c>IOKit</c> <c>PreventUserIdleDisplaySleep</c> on macOS,
/// <c>DeviceDisplay.KeepScreenOn</c> on iOS/Android).
/// Reading <see cref="IsActive"/> is guaranteed 0 B GC.
/// </summary>
public interface IWakelock
{
    /// <summary>True when this host can prevent display idle sleep.</summary>
    bool IsSupported { get; }

    /// <summary>True while one or more wakelock holds are active (0 B GC).</summary>
    bool IsActive { get; }

    /// <summary>Increments the wakelock reference count and activates display sleep prevention on the 0 -&gt; 1 transition.</summary>
    void Acquire();

    /// <summary>Decrements the wakelock reference count (clamped at 0) and releases sleep prevention on the 1 -&gt; 0 transition.</summary>
    void Release();

    /// <summary>
    /// Acquires a wakelock hold and returns a single-use, double-dispose-idempotent <see cref="IDisposable"/>
    /// that calls <see cref="Release"/> at most once when disposed.
    /// </summary>
    IDisposable AcquireScope();
}

/// <summary>
/// Single-use, thread-safe, double-dispose-idempotent <see cref="IDisposable"/> scope for <see cref="IWakelock"/>.
/// </summary>
public sealed class WakelockScope : IDisposable
{
    private IWakelock? _owner;

    /// <summary>Creates a scope bound to <paramref name="owner"/> (caller must already have invoked <see cref="IWakelock.Acquire"/>).</summary>
    public WakelockScope(IWakelock owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IWakelock? owner = Interlocked.Exchange(ref _owner, null);
        owner?.Release();
    }
}
