namespace Ravia;

/// <summary>
/// Static thunk delegate backing a parameterless zero-GC <see cref="RaviaCallback"/>.
/// </summary>
/// <param name="owner">Owning parent component or target instance.</param>
public delegate void RaviaCallbackDelegate(object owner);

/// <summary>
/// Static thunk delegate backing a typed zero-GC <see cref="RaviaCallback{T}"/> (such as
/// compiler-generated <c>@bind-&lt;Prop&gt;</c> <c>&lt;Prop&gt;Changed</c> callbacks).
/// </summary>
/// <typeparam name="T">Payload type delivered to the callback.</typeparam>
/// <param name="owner">Owning parent component or target instance.</param>
/// <param name="value">Updated value delivered by the child control.</param>
public delegate void RaviaCallbackDelegate<T>(object owner, T value);

/// <summary>
/// Zero-GC, Hot-Reload-safe parameterless component callback handle paired with an explicit owner
/// and a named static thunk (no capturing closures, memoization-friendly <see cref="IEquatable{T}"/>).
/// </summary>
public readonly struct RaviaCallback : IEquatable<RaviaCallback>
{
    /// <summary>Empty callback that performs no action when invoked.</summary>
    public static readonly RaviaCallback None;

    private readonly object? _owner;
    private readonly RaviaCallbackDelegate? _callback;

    /// <summary>Creates a <see cref="RaviaCallback"/> targeting <paramref name="owner"/> via static <paramref name="callback"/>.</summary>
    public RaviaCallback(object owner, RaviaCallbackDelegate callback)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(callback);
        _owner = owner;
        _callback = callback;
    }

    /// <summary>True when this handle carries a live callback target.</summary>
    public bool HasValue => _owner is not null && _callback is not null;

    /// <summary>Invokes the bound callback if present (0 B GC).</summary>
    public void Invoke()
    {
        if (_owner is not null && _callback is not null)
        {
            _callback(_owner);
        }
    }

    /// <inheritdoc />
    public bool Equals(RaviaCallback other) =>
        ReferenceEquals(_owner, other._owner) &&
        (ReferenceEquals(_callback, other._callback) || Equals(_callback, other._callback));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaCallback other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_owner, _callback);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaCallback left, RaviaCallback right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaCallback left, RaviaCallback right) => !left.Equals(right);
}

/// <summary>
/// Zero-GC, Hot-Reload-safe typed component callback handle paired with an explicit owner and a
/// named static thunk. Declare <c>[Parameter] public RaviaCallback&lt;T&gt; ValueChanged { get; set; }</c>
/// alongside <c>[Parameter] public T Value { get; set; }</c> to enable <c>@bind-Value="..."</c>.
/// </summary>
/// <typeparam name="T">Value type passed back to the parent component.</typeparam>
public readonly struct RaviaCallback<T> : IEquatable<RaviaCallback<T>>
{
    /// <summary>Empty callback that performs no action when invoked.</summary>
    public static readonly RaviaCallback<T> None;

    private readonly object? _owner;
    private readonly RaviaCallbackDelegate<T>? _callback;
    internal bool Live => HasValue && _owner is not RaviaComponent { IsUnmounted: true };

    /// <summary>Creates a <see cref="RaviaCallback{T}"/> targeting <paramref name="owner"/> via static <paramref name="callback"/>.</summary>
    public RaviaCallback(object owner, RaviaCallbackDelegate<T> callback)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(callback);
        _owner = owner;
        _callback = callback;
    }

    /// <summary>True when this handle carries a live callback target.</summary>
    public bool HasValue => _owner is not null && _callback is not null;

    /// <summary>Invokes the bound callback with <paramref name="value"/> if present (0 B GC, zero boxing).</summary>
    public void Invoke(T value)
    {
        if (_owner is not null && _callback is not null)
        {
            _callback(_owner, value);
        }
    }

    /// <inheritdoc />
    public bool Equals(RaviaCallback<T> other) =>
        ReferenceEquals(_owner, other._owner) &&
        (ReferenceEquals(_callback, other._callback) || Equals(_callback, other._callback));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaviaCallback<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_owner, _callback);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(RaviaCallback<T> left, RaviaCallback<T> right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(RaviaCallback<T> left, RaviaCallback<T> right) => !left.Equals(right);
}
