using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Case-sensitive ordinal composite key identifying a typed <see cref="NativeViewAdapter{TProps}"/>
/// factory inside <see cref="NativeViewRegistry"/> (zero reflection, NativeAOT-safe).
/// </summary>
public readonly struct NativeViewRegistrationKey : IEquatable<NativeViewRegistrationKey>
{
    /// <summary>Creates a <see cref="NativeViewRegistrationKey"/> for <paramref name="propsType"/> and <paramref name="viewKey"/>.</summary>
    public NativeViewRegistrationKey(Type propsType, string viewKey)
    {
        ArgumentNullException.ThrowIfNull(propsType);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewKey);
        PropsType = propsType;
        ViewKey = viewKey;
    }

    /// <summary>Props CLR type for the registered adapter.</summary>
    public Type PropsType { get; }

    /// <summary>Logical case-sensitive view key referenced by <see cref="NativeView{TProps}.ViewKey"/>.</summary>
    public string ViewKey { get; }

    /// <inheritdoc />
    public bool Equals(NativeViewRegistrationKey other) =>
        PropsType == other.PropsType &&
        string.Equals(ViewKey, other.ViewKey, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NativeViewRegistrationKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(PropsType, StringComparer.Ordinal.GetHashCode(ViewKey));

    /// <summary>Equality operator.</summary>
    public static bool operator ==(NativeViewRegistrationKey left, NativeViewRegistrationKey right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(NativeViewRegistrationKey left, NativeViewRegistrationKey right) => !left.Equals(right);
}

/// <summary>
/// Zero-reflection bridge service resolving typed <see cref="NativeViewAdapter{TProps}"/> instances
/// by <see cref="NativeView{TProps}.ViewKey"/>.
/// </summary>
public interface INativeViewRegistry
{
    /// <summary>Creates a new adapter registered for <typeparamref name="TProps"/> and <paramref name="viewKey"/>.</summary>
    bool TryCreate<TProps>(string viewKey, [NotNullWhen(true)] out NativeViewAdapter<TProps>? adapter)
        where TProps : IEquatable<TProps>;

    /// <summary>Returns <c>true</c> when a factory is registered for <typeparamref name="TProps"/> and <paramref name="viewKey"/>.</summary>
    bool Contains<TProps>(string viewKey)
        where TProps : IEquatable<TProps>;
}

/// <summary>
/// Thread-safe, accumulative, NativeAOT-clean implementation of <see cref="INativeViewRegistry"/>.
/// Multiple <c>UseNativeView</c> / <c>RegisterNativeView</c> calls accumulate into one shared instance.
/// </summary>
public sealed class NativeViewRegistry : INativeViewRegistry
{
    private readonly Lock _lock = new();
    private readonly Dictionary<NativeViewRegistrationKey, Func<object>> _factories = new();
    private RaviaBridgeServices? _ownerBridge;

    internal void AttachOwnerBridge(RaviaBridgeServices bridge)
    {
        lock (_lock)
        {
            _ownerBridge ??= bridge;
        }
    }

    /// <summary>Total number of registered <c>(PropsType, ViewKey)</c> adapter factories.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _factories.Count;
            }
        }
    }

    /// <summary>Registers or replaces a zero-context factory for <paramref name="viewKey"/>.</summary>
    public void Register<TProps>(string viewKey, Func<NativeViewAdapter<TProps>> factory)
        where TProps : IEquatable<TProps>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(viewKey);
        ArgumentNullException.ThrowIfNull(factory);

        RaviaBridgeServices? ownerBridge;
        lock (_lock)
        {
            ownerBridge = _ownerBridge;
        }

        ownerBridge?.NotifyNativeViewKeyClaimed(typeof(TProps), viewKey);

        var key = new NativeViewRegistrationKey(typeof(TProps), viewKey);
        lock (_lock)
        {
            _factories[key] = factory;
        }
    }

    /// <summary>Registers or replaces a host-context factory for <paramref name="viewKey"/>.</summary>
    public void Register<TProps>(
        string viewKey,
        IBridgeHostContext hostContext,
        Func<IBridgeHostContext, NativeViewAdapter<TProps>> factory)
        where TProps : IEquatable<TProps>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(viewKey);
        ArgumentNullException.ThrowIfNull(hostContext);
        ArgumentNullException.ThrowIfNull(factory);

        RaviaBridgeServices? ownerBridge;
        lock (_lock)
        {
            ownerBridge = _ownerBridge;
        }

        ownerBridge?.NotifyNativeViewKeyClaimed(typeof(TProps), viewKey);

        var key = new NativeViewRegistrationKey(typeof(TProps), viewKey);
        lock (_lock)
        {
            _factories[key] = () => factory(hostContext);
        }
    }

    /// <inheritdoc />
    public bool TryCreate<TProps>(string viewKey, [NotNullWhen(true)] out NativeViewAdapter<TProps>? adapter)
        where TProps : IEquatable<TProps>
    {
        if (string.IsNullOrWhiteSpace(viewKey))
        {
            adapter = null;
            return false;
        }

        Func<object>? factory;
        var key = new NativeViewRegistrationKey(typeof(TProps), viewKey);
        lock (_lock)
        {
            _ = _factories.TryGetValue(key, out factory);
        }

        if (factory is not null && factory() is NativeViewAdapter<TProps> typed)
        {
            adapter = typed;
            return true;
        }

        adapter = null;
        return false;
    }

    /// <inheritdoc />
    public bool Contains<TProps>(string viewKey)
        where TProps : IEquatable<TProps>
    {
        if (string.IsNullOrWhiteSpace(viewKey))
        {
            return false;
        }

        var key = new NativeViewRegistrationKey(typeof(TProps), viewKey);
        lock (_lock)
        {
            return _factories.ContainsKey(key);
        }
    }
}

/// <summary>
/// Accumulative registration helpers for wiring <see cref="NativeViewAdapter{TProps}"/> factories into
/// <see cref="RaviaAppBuilder"/> and <see cref="RaviaBridgeServices"/> with zero reflection.
/// </summary>
public static class NativeViewRegistryExtensions
{
    /// <summary>
    /// Registers a host-context <see cref="NativeViewAdapter{TProps}"/> factory on <paramref name="builder"/>.
    /// Multiple calls accumulate into a single shared <see cref="INativeViewRegistry"/>.
    /// </summary>
    public static RaviaAppBuilder UseNativeView<TProps>(
        this RaviaAppBuilder builder,
        string viewKey,
        Func<IBridgeHostContext, NativeViewAdapter<TProps>> factory)
        where TProps : IEquatable<TProps>
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewKey);
        ArgumentNullException.ThrowIfNull(factory);

        return builder.ConfigureBridge((services, context) =>
            services.RegisterNativeView(viewKey, context, factory));
    }

    /// <summary>
    /// Registers a zero-context <see cref="NativeViewAdapter{TProps}"/> factory on <paramref name="builder"/>.
    /// Multiple calls accumulate into a single shared <see cref="INativeViewRegistry"/>.
    /// </summary>
    public static RaviaAppBuilder UseNativeView<TProps>(
        this RaviaAppBuilder builder,
        string viewKey,
        Func<NativeViewAdapter<TProps>> factory)
        where TProps : IEquatable<TProps>
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewKey);
        ArgumentNullException.ThrowIfNull(factory);

        return builder.ConfigureBridge((services, _) =>
            services.RegisterNativeView(viewKey, factory));
    }

    /// <summary>
    /// Registers a host-context <see cref="NativeViewAdapter{TProps}"/> factory on <paramref name="services"/>
    /// inside a <c>BridgeFactory</c>, accumulating into one shared <see cref="INativeViewRegistry"/>.
    /// </summary>
    public static RaviaBridgeServices RegisterNativeView<TProps>(
        this RaviaBridgeServices services,
        string viewKey,
        IBridgeHostContext hostContext,
        Func<IBridgeHostContext, NativeViewAdapter<TProps>> factory)
        where TProps : IEquatable<TProps>
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewKey);
        ArgumentNullException.ThrowIfNull(hostContext);
        ArgumentNullException.ThrowIfNull(factory);

        NativeViewRegistry registry = GetOrCreateRegistry(services);
        registry.Register(viewKey, hostContext, factory);
        return services;
    }

    /// <summary>
    /// Registers a zero-context <see cref="NativeViewAdapter{TProps}"/> factory on <paramref name="services"/>
    /// inside a <c>BridgeFactory</c>, accumulating into one shared <see cref="INativeViewRegistry"/>.
    /// </summary>
    public static RaviaBridgeServices RegisterNativeView<TProps>(
        this RaviaBridgeServices services,
        string viewKey,
        Func<NativeViewAdapter<TProps>> factory)
        where TProps : IEquatable<TProps>
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewKey);
        ArgumentNullException.ThrowIfNull(factory);

        NativeViewRegistry registry = GetOrCreateRegistry(services);
        registry.Register(viewKey, factory);
        return services;
    }

    private static NativeViewRegistry GetOrCreateRegistry(RaviaBridgeServices services)
    {
        if (services.TryGetService<INativeViewRegistry>(out INativeViewRegistry? existing))
        {
            if (existing is NativeViewRegistry concrete)
            {
                concrete.AttachOwnerBridge(services);
                return concrete;
            }

            throw new InvalidOperationException(
                "An incompatible custom INativeViewRegistry is already registered on this RaviaBridgeServices.");
        }

        var created = new NativeViewRegistry();
        created.AttachOwnerBridge(services);
        services.RegisterInfrastructureDefault<INativeViewRegistry>(created, ownsLifetime: false);
        return created;
    }
}

/// <summary>
/// Headless, zero-GC in-memory <see cref="NativeViewAdapter{TProps}"/> test double and reference
/// implementation for unit tests, Learn snippets, and desktop preview harnesses.
/// </summary>
/// <typeparam name="TProps">Value-equatable props type.</typeparam>
public sealed class InMemoryNativeViewAdapter<TProps> : NativeViewAdapter<TProps>
    where TProps : IEquatable<TProps>
{
    private readonly nint _simulatedViewHandle;
    private readonly nint _simulatedViewControllerHandle;
    private readonly Func<bool>? _canCreate;
    private readonly Action<TProps, TProps, bool>? _onPropsUpdated;

    /// <summary>Creates an <see cref="InMemoryNativeViewAdapter{TProps}"/> with optional simulated handles and callbacks.</summary>
    public InMemoryNativeViewAdapter(
        nint simulatedViewHandle = 0x1001,
        nint simulatedViewControllerHandle = 0,
        Func<bool>? canCreate = null,
        Action<TProps, TProps, bool>? onPropsUpdated = null)
    {
        _simulatedViewHandle = simulatedViewHandle;
        _simulatedViewControllerHandle = simulatedViewControllerHandle;
        _canCreate = canCreate;
        _onPropsUpdated = onPropsUpdated;
    }

    /// <summary>Number of times <see cref="TryEnsureNativeViewCreated"/> succeeded.</summary>
    public int CreateCount { get; private set; }

    /// <summary>Number of times this adapter attached to a backend.</summary>
    public int AttachCount { get; private set; }

    /// <summary>Number of times this adapter detached from a backend.</summary>
    public int DetachCount { get; private set; }

    /// <summary>Total number of <see cref="OnPropsUpdated"/> deliveries.</summary>
    public int PropsUpdateCount { get; private set; }

    /// <summary>Number of <see cref="OnPropsUpdated"/> deliveries with <c>isInitial == true</c>.</summary>
    public int InitialPropsUpdateCount { get; private set; }

    /// <summary>Number of placement updates delivered by <see cref="NativeHostManager"/>.</summary>
    public int PlacementUpdateCount { get; private set; }

    /// <summary>Number of occlusion state transitions observed.</summary>
    public int OcclusionChangeCount { get; private set; }

    /// <summary>Number of times <see cref="DisposeNativeView"/> executed.</summary>
    public int DisposeCount { get; private set; }

    /// <summary>Most recent <c>previous</c> value passed to <see cref="OnPropsUpdated"/>.</summary>
    public TProps LastPreviousProps { get; private set; } = default!;

    /// <summary>Most recent <c>next</c> value passed to <see cref="OnPropsUpdated"/>.</summary>
    public TProps LastAppliedProps { get; private set; } = default!;

    /// <summary>Whether the latest <see cref="OnPropsUpdated"/> call had <c>isInitial == true</c>.</summary>
    public bool LastWasInitial { get; private set; }

    /// <inheritdoc />
    protected override bool TryEnsureNativeViewCreated()
    {
        if (_canCreate is not null && !_canCreate())
        {
            return false;
        }

        CreateCount++;
        return true;
    }

    /// <inheritdoc />
    protected override nint GetNativeViewHandle() => IsCreated && !IsDisposed ? _simulatedViewHandle : 0;

    /// <inheritdoc />
    protected override nint GetNativeViewControllerHandle() => IsCreated && !IsDisposed ? _simulatedViewControllerHandle : 0;

    /// <inheritdoc />
    protected override void OnNativeAttached(nint parentContainerHandle) => AttachCount++;

    /// <inheritdoc />
    protected override void OnNativeDetached() => DetachCount++;

    /// <inheritdoc />
    protected override void OnPropsUpdated(in TProps previous, in TProps next, bool isInitial)
    {
        PropsUpdateCount++;
        if (isInitial)
        {
            InitialPropsUpdateCount++;
        }

        LastPreviousProps = previous;
        LastAppliedProps = next;
        LastWasInitial = isInitial;
        _onPropsUpdated?.Invoke(previous, next, isInitial);
    }

    /// <inheritdoc />
    protected override void OnNativePlacementUpdated(in NativeHostPlacement placement) => PlacementUpdateCount++;

    /// <inheritdoc />
    protected override void OnNativeOcclusionChanged(bool occluded) => OcclusionChangeCount++;

    /// <inheritdoc />
    protected override void DisposeNativeView() => DisposeCount++;
}
