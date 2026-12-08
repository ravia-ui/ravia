namespace Ravia;

public sealed partial class ComponentHost
{
    private sealed class LocalizationHostObserver : IRaviaObserver
    {
        private readonly ComponentHost _owner;

        public LocalizationHostObserver(ComponentHost owner) => _owner = owner;

        public void OnObservableChanged() => _owner.NotifyLocalizationChanged();
    }

    private sealed class HostActiveServiceProvider : IServiceProvider
    {
        private readonly ComponentHost _owner;

        public HostActiveServiceProvider(ComponentHost owner) => _owner = owner;

        public object? GetService(Type serviceType)
        {
            // D3 precedence:
            // 1. Explicit bridge overrides (ReplaceBridgeService<T>) always win (E2E fakes).
            if (_owner._bridge is Ravia.Bridge.IRaviaBridgeOverrideProvider overrideProvider &&
                overrideProvider.TryGetOverride(serviceType, out object? overridden))
            {
                return overridden;
            }

            // 2. Active scoped or root user IServiceProvider.
            IServiceProvider? current = _owner.ResolveCurrentRawServiceProvider();
            object? resolved = current?.GetService(serviceType);
            if (resolved is not null)
            {
                return resolved;
            }

            // 3. Host-attached ILocalization.
            if (serviceType == typeof(ILocalization))
            {
                return _owner._localization;
            }

            // 4. IRaviaBridge itself & non-overridden bridge / plugin services.
            if (serviceType == typeof(Ravia.Bridge.IRaviaBridge))
            {
                return _owner._bridge;
            }

            if (_owner._bridge is IServiceProvider bridgeServices)
            {
                return bridgeServices.GetService(serviceType);
            }

            return null;
        }
    }

    private IServiceProvider? _services;
    private Func<RaviaServiceScopeHandle>? _serviceScopeFactory;
    private IServiceProvider?[] _activeServiceStack = new IServiceProvider?[8];
    private int _activeServiceStackDepth;
    private HostActiveServiceProvider? _activeServiceAdapter;

    private ILocalization? _localization;
    private LocalizationHostObserver? _localizationObserver;
    private uint _cultureEpoch = 1u;
    private bool _hasPendingLocalizationDirty;

    /// <summary>Root <see cref="IServiceProvider"/> configured on this host, or <c>null</c>.</summary>
    public IServiceProvider? Services => _services;

    /// <summary>
    /// Active non-null <see cref="IServiceProvider"/> for the currently rendering component subtree
    /// (inheriting the nearest ancestor <see cref="RaviaScopedAttribute"/> scope, falling back to
    /// <see cref="Services"/> and <see cref="Localization"/> with 0 B steady-state GC).
    /// </summary>
    public IServiceProvider ActiveServices => _activeServiceAdapter ??= new HostActiveServiceProvider(this);

    /// <summary>Current monotonic localization culture epoch used for selective subtree memoization invalidation.</summary>
    public uint CultureEpoch => _cultureEpoch;

    /// <summary>
    /// Optional reactive <see cref="ILocalization"/> attached to this host. Switching its culture
    /// automatically invalidates localization-reading subtrees on the next demand-driven frame with
    /// <c>0 B</c> steady-state GC and thread-safe cross-thread wakeup.
    /// </summary>
    public ILocalization? Localization
    {
        get => _localization;
        set
        {
            if (ReferenceEquals(_localization, value))
            {
                return;
            }

            if (_localization is not null && _localizationObserver is not null)
            {
                _localization.Unsubscribe(_localizationObserver);
            }

            _localization = value;
            if (value is not null)
            {
                _localizationObserver ??= new LocalizationHostObserver(this);
                value.Subscribe(_localizationObserver);
            }

            BumpCultureEpochOnUiThread();
        }
    }

    /// <summary>
    /// Configures the root <see cref="IServiceProvider"/> and optional child-scope factory used by
    /// compile-time Constructor DI, <see cref="InjectAttribute"/>, and <see cref="RaviaScopedAttribute"/> components.
    /// </summary>
    public void ConfigureServices(
        IServiceProvider? services,
        Func<RaviaServiceScopeHandle>? scopeFactory = null)
    {
        _services = services;
        _serviceScopeFactory = scopeFactory;
    }

    /// <summary>
    /// Mounts a root component created inside a newly created DI scope owned by the root slot and
    /// disposed deterministically on <see cref="Clear"/>.
    /// </summary>
    public ComponentId MountScopedRoot(Func<IServiceProvider, RaviaComponent> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (_rootId.IsValid)
        {
            throw new InvalidOperationException("A root component is already mounted on this ComponentHost.");
        }

        RaviaServiceScopeHandle scope = BeginComponentScope(ComponentId.None);
        try
        {
            PushActiveServices(scope.Services);
            RaviaComponent root;
            try
            {
                root = factory(ActiveServices)
                    ?? throw new InvalidOperationException("Root component factory returned null.");
            }
            finally
            {
                PopActiveServices();
            }

            Volatile.Write(ref _uiThreadId, Environment.CurrentManagedThreadId);
            int slot = AllocateSlot(parentSlot: 0, callSiteId: 0, stableKey: 0, root);
            _entries[slot].OwnedScope = scope;
            _rootId = _entries[slot].Id;
            return _rootId;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public RaviaServiceScopeHandle BeginComponentScope(ComponentId parentId)
    {
        _ = parentId;
        if (_serviceScopeFactory is not null)
        {
            RaviaServiceScopeHandle created = _serviceScopeFactory();
            if (!created.HasServices)
            {
                created.Dispose();
                throw new InvalidOperationException("Configured serviceScopeFactory returned a RaviaServiceScopeHandle with null Services.");
            }

            return created;
        }

        IServiceProvider? current = ResolveCurrentRawServiceProvider();
        if (current?.GetService(typeof(IRaviaServiceScopeFactory)) is IRaviaServiceScopeFactory factory)
        {
            RaviaServiceScopeHandle created = factory.CreateScope();
            if (!created.HasServices)
            {
                created.Dispose();
                throw new InvalidOperationException("IRaviaServiceScopeFactory.CreateScope returned a RaviaServiceScopeHandle with null Services.");
            }

            return created;
        }

        throw new InvalidOperationException(
            "Cannot mount a [RaviaScoped] component because no service scope factory is configured. " +
            "Pass a scopeFactory delegate to ComponentHost.ConfigureServices(...) or register IRaviaServiceScopeFactory.");
    }

    /// <inheritdoc />
    public void PushActiveServiceScope(IServiceProvider services) => PushActiveServices(services);

    /// <inheritdoc />
    public void PopActiveServiceScope() => PopActiveServices();

    /// <inheritdoc />
    public ComponentId MountScopedChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance,
        RaviaServiceScopeHandle scope)
    {
        ComponentId childId = MountChild(parentId, callSiteId, stableKey, instance);
        if (TryResolveSlot(childId, out int slot))
        {
            _entries[slot].OwnedScope = scope;
        }

        return childId;
    }

    /// <inheritdoc />
    public void NotifyLocalizationRead()
    {
        int slot = _currentRenderingSlot;
        if (slot > 0 && slot <= _allocatedSlots && _entries[slot].IsActive)
        {
            _entries[slot].ReadsLocalization = true;
        }
    }

    internal IServiceProvider? ResolveCurrentRawServiceProvider() =>
        _activeServiceStackDepth > 0
            ? _activeServiceStack[_activeServiceStackDepth - 1]
            : _services;

    private bool PushScopedServicesIfOwned(int slot)
    {
        IServiceProvider? scoped = _entries[slot].OwnedScope.Services;
        if (scoped is null)
        {
            return false;
        }

        PushActiveServices(scoped);
        return true;
    }

    private void PushActiveServices(IServiceProvider? services)
    {
        if (_activeServiceStackDepth == _activeServiceStack.Length)
        {
            Array.Resize(ref _activeServiceStack, _activeServiceStack.Length * 2);
        }

        _activeServiceStack[_activeServiceStackDepth++] = services;
    }

    private void PopActiveServices()
    {
        if (_activeServiceStackDepth > 0)
        {
            _activeServiceStack[--_activeServiceStackDepth] = null;
        }
    }

    private void NotifyLocalizationChanged()
    {
        if (Environment.CurrentManagedThreadId == Volatile.Read(ref _uiThreadId))
        {
            BumpCultureEpochOnUiThread();
            return;
        }

        Action? wakeup;
        lock (_pendingLock)
        {
            Volatile.Write(ref _hasPendingLocalizationDirty, true);
            wakeup = _crossThreadWakeup;
        }

        wakeup?.Invoke();
    }

    private void BumpCultureEpochOnUiThread()
    {
        unchecked
        {
            _cultureEpoch++;
            if (_cultureEpoch == 0u)
            {
                _cultureEpoch = 1u;
            }
        }

        if (_rootId.IsValid)
        {
            MarkComponentDirtyOnUiThread(_rootId);
        }
    }

    private bool DrainPendingLocalizationDirty()
    {
        if (!Volatile.Read(ref _hasPendingLocalizationDirty))
        {
            return false;
        }

        bool pending = false;
        lock (_pendingLock)
        {
            if (_hasPendingLocalizationDirty)
            {
                Volatile.Write(ref _hasPendingLocalizationDirty, false);
                pending = true;
            }
        }

        if (pending)
        {
            BumpCultureEpochOnUiThread();
            return true;
        }

        return false;
    }
}
