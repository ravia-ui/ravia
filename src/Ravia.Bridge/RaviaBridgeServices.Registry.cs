using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;

namespace Ravia.Bridge;

public sealed partial class RaviaBridgeServices
{
    private static int s_nextSlotIndex;

    private static class ServiceSlot<TService>
        where TService : class
    {
        internal static readonly int Index = Interlocked.Increment(ref s_nextSlotIndex) - 1;
    }

    private struct SlotMeta
    {
        public Func<object?>? Factory;
        public Type? ServiceType;
        public int RegistrationOrder;
        public bool HasRegistered;
        public bool OwnsLifetime;
        public bool IsOverride;
        public bool IsFallbackDefault;
    }

    private readonly Lock _initLock = new();
    private readonly Dictionary<Type, int> _typeToSlot = new();
    private readonly IRaviaBridge? _fallback;
    private object?[] _instances = Array.Empty<object?>();
    private SlotMeta[] _metas = Array.Empty<SlotMeta>();
    private int _nextRegistrationOrder;
    private bool _disposed;
    private IPluginClaimObserver? _activePluginClaimObserver;

    /// <summary>
    /// Creates a scoped <see cref="RaviaBridgeServices"/> whose reads fall through to <paramref name="fallback"/>
    /// (preserving explicit override precedence) while all registrations, overrides, and <see cref="Dispose"/>
    /// ownership remain strictly local and never mutate or dispose <paramref name="fallback"/>.
    /// </summary>
    public static RaviaBridgeServices CreateScoped(IRaviaBridge fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return new RaviaBridgeServices(fallback);
    }

    private RaviaBridgeServices(IRaviaBridge fallback)
    {
        _fallback = fallback;
    }

    /// <summary>
    /// Startup-only internal observer notified during <c>RaviaAppConfiguration.ApplyToHost</c>
    /// plugin registration so unrelated service and native-view key collisions fail with <c>RAVPLG003</c>.
    /// </summary>
    internal interface IPluginClaimObserver
    {
        void OnServiceClaimed(Type serviceType, bool isFallbackOnly);

        void OnNativeViewKeyClaimed(Type propsType, string viewKey);
    }

    internal void SetPluginClaimObserver(IPluginClaimObserver? observer)
    {
        lock (_initLock)
        {
            _activePluginClaimObserver = observer;
        }
    }

    internal void RegisterInfrastructureDefault<TService>(TService instance, bool ownsLifetime = false)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance, factory: null, ownsLifetime, mode: RegistrationMode.DefaultLayer, notifyObserver: false);
    }

    internal void NotifyNativeViewKeyClaimed(Type propsType, string viewKey)
    {
        IPluginClaimObserver? observer;
        lock (_initLock)
        {
            observer = _activePluginClaimObserver;
        }

        observer?.OnNativeViewKeyClaimed(propsType, viewKey);
    }

    /// <summary>
    /// Registers a concrete singleton <paramref name="instance"/> for <typeparamref name="TService"/>.
    /// Throws <see cref="InvalidOperationException"/> if <typeparamref name="TService"/> is already registered;
    /// use <see cref="RegisterOrUpdateDefault{TService}(TService, bool)"/> for layered defaults or
    /// <see cref="ReplaceService{TService}(TService, bool)"/> for explicit E2E/app overrides.
    /// </summary>
    public void RegisterService<TService>(TService instance, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance, factory: null, ownsLifetime, mode: RegistrationMode.StrictNew);
    }

    /// <summary>
    /// Registers a strictly lazy <paramref name="factory"/> for <typeparamref name="TService"/>.
    /// Throws <see cref="InvalidOperationException"/> if <typeparamref name="TService"/> is already registered.
    /// </summary>
    public void RegisterService<TService>(Func<TService> factory, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance: null, factory, ownsLifetime, mode: RegistrationMode.StrictNew);
    }

    /// <summary>
    /// Registers or layers a platform/plugin default <paramref name="instance"/> for <typeparamref name="TService"/>
    /// (<c>IsOverride = false</c>). Never clobbers an explicit override registered via <see cref="ReplaceService{TService}(TService, bool)"/>.
    /// </summary>
    public void RegisterOrUpdateDefault<TService>(TService instance, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance, factory: null, ownsLifetime, mode: RegistrationMode.DefaultLayer);
    }

    /// <summary>
    /// Registers or layers a strictly lazy platform/plugin default <paramref name="factory"/> for <typeparamref name="TService"/>
    /// (<c>IsOverride = false</c>). Never clobbers an explicit override registered via <see cref="ReplaceService{TService}(Func{TService}, bool)"/>.
    /// </summary>
    public void RegisterOrUpdateDefault<TService>(Func<TService> factory, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance: null, factory, ownsLifetime, mode: RegistrationMode.DefaultLayer);
    }

    /// <summary>
    /// Registers a concrete fallback default <paramref name="instance"/> for <typeparamref name="TService"/>
    /// only if no default, service, or override is already registered for <typeparamref name="TService"/>.
    /// Never eagerly materializes lazy factories on a fallback <see cref="IRaviaBridge"/>.
    /// </summary>
    public void RegisterDefaultIfMissing<TService>(TService instance, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (HasLocalOrKnownFallbackRegistration(ServiceSlot<TService>.Index, typeof(TService)))
        {
            return;
        }

        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance, factory: null, ownsLifetime, mode: RegistrationMode.DefaultIfMissing);
    }

    /// <summary>
    /// Registers a strictly lazy fallback default <paramref name="factory"/> for <typeparamref name="TService"/>
    /// only if no default, service, or override is already registered for <typeparamref name="TService"/>.
    /// Never eagerly materializes lazy factories on a fallback <see cref="IRaviaBridge"/>.
    /// </summary>
    public void RegisterDefaultIfMissing<TService>(Func<TService> factory, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (HasLocalOrKnownFallbackRegistration(ServiceSlot<TService>.Index, typeof(TService)))
        {
            return;
        }

        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance: null, factory, ownsLifetime, mode: RegistrationMode.DefaultIfMissing);
    }

    /// <summary>
    /// Explicitly overrides <typeparamref name="TService"/> with <paramref name="instance"/> (<c>IsOverride = true</c>),
    /// taking precedence over host defaults and user DI container registrations (e.g., for deterministic E2E test fakes).
    /// Disposes any previously instantiated owned <see cref="IDisposable"/> service when replacing.
    /// </summary>
    public void ReplaceService<TService>(TService instance, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance, factory: null, ownsLifetime, mode: RegistrationMode.ExplicitOverride);
    }

    /// <summary>
    /// Explicitly overrides <typeparamref name="TService"/> with a lazy <paramref name="factory"/> (<c>IsOverride = true</c>).
    /// Disposes any previously instantiated owned <see cref="IDisposable"/> service when replacing.
    /// </summary>
    public void ReplaceService<TService>(Func<TService> factory, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance: null, factory, ownsLifetime, mode: RegistrationMode.ExplicitOverride);
    }

    /// <inheritdoc />
    public bool TryGetService<TService>([MaybeNullWhen(false)] out TService service)
        where TService : class
    {
        if (Volatile.Read(ref _disposed))
        {
            service = null;
            return false;
        }

        int idx = ServiceSlot<TService>.Index;
        if (_fallback is null)
        {
            object?[] instances = Volatile.Read(ref _instances);
            if ((uint)idx < (uint)instances.Length)
            {
                object? fast = Volatile.Read(ref instances[idx]);
                if (fast is TService typedFast)
                {
                    service = typedFast;
                    return true;
                }
            }

            object? resolved = TryMaterializeSlot(idx);
            if (resolved is TService typed)
            {
                service = typed;
                return true;
            }

            service = null;
            return false;
        }

        bool hasLocal;
        bool isLocalOverride;
        bool isLocalFallbackDefault;
        lock (_initLock)
        {
            if (_disposed)
            {
                service = null;
                return false;
            }

            if ((uint)idx < (uint)_metas.Length && _metas[idx].HasRegistered)
            {
                hasLocal = true;
                isLocalOverride = _metas[idx].IsOverride;
                isLocalFallbackDefault = _metas[idx].IsFallbackDefault;
            }
            else
            {
                hasLocal = false;
                isLocalOverride = false;
                isLocalFallbackDefault = false;
            }
        }

        if (isLocalOverride && TryMaterializeSlot(idx) is TService typedLocalOverride)
        {
            service = typedLocalOverride;
            return true;
        }

        if (_fallback is IRaviaBridgeOverrideProvider fallbackOverrides &&
            fallbackOverrides.TryGetOverride(typeof(TService), out object? fallbackOverride) &&
            fallbackOverride is TService typedFallbackOverride)
        {
            service = typedFallbackOverride;
            return true;
        }

        if (hasLocal && !isLocalFallbackDefault && TryMaterializeSlot(idx) is TService typedLocal)
        {
            service = typedLocal;
            return true;
        }

        if (_fallback.TryGetService(out service))
        {
            return true;
        }

        if (_fallback is not RaviaBridgeServices)
        {
            if (_fallback is IServiceProvider fallbackProvider &&
                fallbackProvider.GetService(typeof(TService)) is TService typedFallbackProvider &&
                !IsSharedFallbackSingleton(typedFallbackProvider))
            {
                service = typedFallbackProvider;
                return true;
            }

            if (TryGetFallbackBuiltInProperty(_fallback, typeof(TService), out object? fallbackProp) &&
                fallbackProp is TService typedFallbackProp)
            {
                service = typedFallbackProp;
                return true;
            }
        }

        if (hasLocal && isLocalFallbackDefault && TryMaterializeSlot(idx) is TService typedLocalDefault)
        {
            service = typedLocalDefault;
            return true;
        }

        service = null;
        return false;
    }

    /// <inheritdoc />
    public TService? GetService<TService>()
        where TService : class =>
        TryGetService<TService>(out TService? service) ? service : null;

    /// <inheritdoc />
    public TService GetRequiredService<TService>()
        where TService : class
    {
        if (TryGetService<TService>(out TService? service))
        {
            return service;
        }

        throw new InvalidOperationException(
            $"Required bridge service '{typeof(TService).FullName}' is not registered on this RaviaBridgeServices.");
    }

    /// <inheritdoc />
    public bool TryGetOverride(Type serviceType, [MaybeNullWhen(false)] out object value)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (TryGetLocalOverride(serviceType, out value))
        {
            return true;
        }

        if (!Volatile.Read(ref _disposed) && _fallback is IRaviaBridgeOverrideProvider fallbackOverrides)
        {
            return fallbackOverrides.TryGetOverride(serviceType, out value);
        }

        value = null;
        return false;
    }

    private bool TryGetLocalOverride(Type serviceType, [MaybeNullWhen(false)] out object value)
    {
        int idx;
        lock (_initLock)
        {
            if (_disposed || !_typeToSlot.TryGetValue(serviceType, out idx) || !_metas[idx].IsOverride)
            {
                value = null;
                return false;
            }
        }

        object? resolved = TryMaterializeSlot(idx);
        if (resolved is not null)
        {
            value = resolved;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Zero-reflection <see cref="IServiceProvider"/> lookup supporting <see cref="IRaviaBridge"/>,
    /// all built-in bridge capabilities (returning allocation-free <c>Unsupported*</c> /
    /// <see cref="NullClipboard.Instance"/> singletons when unconfigured), and every explicitly
    /// registered custom plugin interface.
    /// </summary>
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(IRaviaBridge) || serviceType == typeof(RaviaBridgeServices))
        {
            return this;
        }

        if (TryGetRegisteredServiceByType(serviceType, out object? resolved))
        {
            return resolved;
        }

        return GetBuiltInFallbackOrNull(serviceType);
    }

    private bool TryGetRegisteredServiceByType(Type serviceType, [MaybeNullWhen(false)] out object value)
    {
        if (Volatile.Read(ref _disposed))
        {
            value = null;
            return false;
        }

        if (TryGetBuiltInServiceByType(serviceType, out bool isBuiltIn, out value))
        {
            return true;
        }

        if (isBuiltIn)
        {
            return false;
        }

        int idx;
        bool hasLocal;
        bool isLocalOverride = false;
        bool isLocalFallbackDefault = false;
        lock (_initLock)
        {
            if (_disposed)
            {
                value = null;
                return false;
            }

            hasLocal = _typeToSlot.TryGetValue(serviceType, out idx);
            if (hasLocal)
            {
                isLocalOverride = _metas[idx].IsOverride;
                isLocalFallbackDefault = _metas[idx].IsFallbackDefault;
            }
        }

        if (_fallback is null)
        {
            if (hasLocal && TryMaterializeSlot(idx) is { } localResolved)
            {
                value = localResolved;
                return true;
            }

            value = null;
            return false;
        }

        if (isLocalOverride && TryMaterializeSlot(idx) is { } localOverride)
        {
            value = localOverride;
            return true;
        }

        if (_fallback is IRaviaBridgeOverrideProvider fallbackOverrides &&
            fallbackOverrides.TryGetOverride(serviceType, out object? fallbackOverride))
        {
            value = fallbackOverride;
            return true;
        }

        if (hasLocal && !isLocalFallbackDefault && TryMaterializeSlot(idx) is { } localService)
        {
            value = localService;
            return true;
        }

        if (TryGetFromFallbackByType(_fallback, serviceType, out object? fallbackService))
        {
            value = fallbackService;
            return true;
        }

        if (hasLocal && isLocalFallbackDefault && TryMaterializeSlot(idx) is { } localDefault)
        {
            value = localDefault;
            return true;
        }

        value = null;
        return false;
    }

    private bool HasLocalOrKnownFallbackRegistration(int idx, Type serviceType)
    {
        lock (_initLock)
        {
            if (_disposed)
            {
                return false;
            }

            if ((uint)idx < (uint)_metas.Length && _metas[idx].HasRegistered)
            {
                return true;
            }
        }

        return _fallback is RaviaBridgeServices fallbackRegistry &&
               fallbackRegistry.HasRegistration(serviceType);
    }

    private bool HasRegistration(Type serviceType)
    {
        lock (_initLock)
        {
            if (_disposed)
            {
                return false;
            }

            if (_typeToSlot.ContainsKey(serviceType))
            {
                return true;
            }
        }

        return _fallback is RaviaBridgeServices nextFallback && nextFallback.HasRegistration(serviceType);
    }

    private static bool TryGetFromFallbackByType(
        IRaviaBridge fallback,
        Type serviceType,
        [MaybeNullWhen(false)] out object value)
    {
        if (fallback is RaviaBridgeServices fallbackRegistry)
        {
            return fallbackRegistry.TryGetRegisteredServiceByType(serviceType, out value);
        }

        if (fallback is IServiceProvider fallbackProvider)
        {
            object? resolved = fallbackProvider.GetService(serviceType);
            if (resolved is not null && !IsSharedFallbackSingleton(resolved))
            {
                value = resolved;
                return true;
            }
        }

        return TryGetFallbackBuiltInProperty(fallback, serviceType, out value);
    }

    private static bool TryGetFallbackBuiltInProperty(
        IRaviaBridge fallback,
        Type serviceType,
        [MaybeNullWhen(false)] out object value)
    {
        object? prop = TryReadBuiltInProperty(fallback, serviceType);
        if (prop is not null && !IsSharedFallbackSingleton(prop))
        {
            value = prop;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Disposes all instantiated, owned <see cref="IDisposable"/> services in reverse registration order
    /// without triggering uninitialized lazy factories or disposing shared <c>Unsupported*</c> singletons.
    /// Each service disposal is isolated so a throwing service never prevents cleanup of its peers.
    /// </summary>
    public void Dispose()
    {
        List<(int Order, object Instance)>? toDispose = null;

        lock (_initLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            object?[] instances = _instances;
            SlotMeta[] metas = _metas;
            int count = Math.Min(instances.Length, metas.Length);
            for (int i = 0; i < count; i++)
            {
                object? inst = instances[i];
                if (inst is not null && metas[i].OwnsLifetime)
                {
                    toDispose ??= new List<(int, object)>();
                    toDispose.Add((metas[i].RegistrationOrder, inst));
                }

                instances[i] = null;
                metas[i] = default;
            }

            _typeToSlot.Clear();
        }

        if (toDispose is null)
        {
            return;
        }

        toDispose.Sort(static (a, b) => b.Order.CompareTo(a.Order));
        List<Exception>? exceptions = null;
        for (int i = 0; i < toDispose.Count; i++)
        {
            try
            {
                DisposeIfOwned(toDispose[i].Instance);
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>();
                exceptions.Add(ex);
            }
        }

        if (exceptions is not null)
        {
            if (exceptions.Count == 1)
            {
                ExceptionDispatchInfo.Throw(exceptions[0]);
            }

            throw new AggregateException("One or more owned bridge services threw during Dispose().", exceptions);
        }
    }

    private TService GetBuiltIn<TService>(TService fallback)
        where TService : class =>
        TryGetService<TService>(out TService? service) ? service : fallback;

    private bool TryGetBuiltInAsObject<TService>([MaybeNullWhen(false)] out object resolved)
        where TService : class
    {
        if (TryGetService<TService>(out TService? typed))
        {
            resolved = typed;
            return true;
        }

        resolved = null;
        return false;
    }

    private bool TryGetBuiltInServiceByType(Type serviceType, out bool isBuiltIn, [MaybeNullWhen(false)] out object value)
    {
        isBuiltIn = true;
        if (serviceType == typeof(IClipboard)) return TryGetBuiltInAsObject<IClipboard>(out value);
        if (serviceType == typeof(IFileDialog)) return TryGetBuiltInAsObject<IFileDialog>(out value);
        if (serviceType == typeof(ISecureStore)) return TryGetBuiltInAsObject<ISecureStore>(out value);
        if (serviceType == typeof(IShare)) return TryGetBuiltInAsObject<IShare>(out value);
        if (serviceType == typeof(INotifications)) return TryGetBuiltInAsObject<INotifications>(out value);
        if (serviceType == typeof(IMenuBar)) return TryGetBuiltInAsObject<IMenuBar>(out value);
        if (serviceType == typeof(ITrayIcon)) return TryGetBuiltInAsObject<ITrayIcon>(out value);
        if (serviceType == typeof(IHaptics)) return TryGetBuiltInAsObject<IHaptics>(out value);
        if (serviceType == typeof(IAppDirectories)) return TryGetBuiltInAsObject<IAppDirectories>(out value);
        if (serviceType == typeof(IWebAuthenticator)) return TryGetBuiltInAsObject<IWebAuthenticator>(out value);
        if (serviceType == typeof(IDeepLinkService)) return TryGetBuiltInAsObject<IDeepLinkService>(out value);
        if (serviceType == typeof(IMediaPicker)) return TryGetBuiltInAsObject<IMediaPicker>(out value);
        if (serviceType == typeof(IPrintService)) return TryGetBuiltInAsObject<IPrintService>(out value);
        if (serviceType == typeof(ILauncher)) return TryGetBuiltInAsObject<ILauncher>(out value);
        if (serviceType == typeof(IPreferences)) return TryGetBuiltInAsObject<IPreferences>(out value);
        if (serviceType == typeof(IConnectivity)) return TryGetBuiltInAsObject<IConnectivity>(out value);
        if (serviceType == typeof(IAppInfo)) return TryGetBuiltInAsObject<IAppInfo>(out value);
        if (serviceType == typeof(IDeviceInfo)) return TryGetBuiltInAsObject<IDeviceInfo>(out value);
        if (serviceType == typeof(IPermissions)) return TryGetBuiltInAsObject<IPermissions>(out value);
        if (serviceType == typeof(IGeolocation)) return TryGetBuiltInAsObject<IGeolocation>(out value);
        if (serviceType == typeof(ISensors)) return TryGetBuiltInAsObject<ISensors>(out value);
        if (serviceType == typeof(IWakelock)) return TryGetBuiltInAsObject<IWakelock>(out value);
        if (serviceType == typeof(IBiometrics)) return TryGetBuiltInAsObject<IBiometrics>(out value);
        if (serviceType == typeof(IWindowManager)) return TryGetBuiltInAsObject<IWindowManager>(out value);
        if (serviceType == typeof(IAccessibilityAnnouncer)) return TryGetBuiltInAsObject<IAccessibilityAnnouncer>(out value);
        if (serviceType == typeof(IRestorationState)) return TryGetBuiltInAsObject<IRestorationState>(out value);
        if (serviceType == typeof(IBackgroundTasks)) return TryGetBuiltInAsObject<IBackgroundTasks>(out value);
        if (serviceType == typeof(IRaviaCrashReporter)) return TryGetBuiltInAsObject<IRaviaCrashReporter>(out value);
        isBuiltIn = false;
        value = null;
        return false;
    }

    private object? GetBuiltInFallbackOrNull(Type serviceType)
    {
        if (serviceType == typeof(IClipboard)) return NullClipboard.Instance;
        if (serviceType == typeof(IFileDialog)) return UnsupportedFileDialog.Instance;
        if (serviceType == typeof(ISecureStore)) return UnsupportedSecureStore.Instance;
        if (serviceType == typeof(IShare)) return UnsupportedShare.Instance;
        if (serviceType == typeof(INotifications)) return UnsupportedNotifications.Instance;
        if (serviceType == typeof(IMenuBar)) return UnsupportedMenuBar.Instance;
        if (serviceType == typeof(ITrayIcon)) return UnsupportedTrayIcon.Instance;
        if (serviceType == typeof(IHaptics)) return UnsupportedHaptics.Instance;
        if (serviceType == typeof(IAppDirectories)) return UnsupportedAppDirectories.Instance;
        if (serviceType == typeof(IWebAuthenticator)) return UnsupportedWebAuthenticator.Instance;
        if (serviceType == typeof(IDeepLinkService)) return UnsupportedDeepLinkService.Instance;
        if (serviceType == typeof(IMediaPicker)) return UnsupportedMediaPicker.Instance;
        if (serviceType == typeof(IPrintService)) return UnsupportedPrintService.Instance;
        if (serviceType == typeof(ILauncher)) return UnsupportedLauncher.Instance;
        if (serviceType == typeof(IPreferences)) return UnsupportedPreferences.Instance;
        if (serviceType == typeof(IConnectivity)) return UnsupportedConnectivity.Instance;
        if (serviceType == typeof(IAppInfo)) return UnsupportedAppInfo.Instance;
        if (serviceType == typeof(IDeviceInfo)) return UnsupportedDeviceInfo.Instance;
        if (serviceType == typeof(IPermissions)) return UnsupportedPermissions.Instance;
        if (serviceType == typeof(IGeolocation)) return UnsupportedGeolocation.Instance;
        if (serviceType == typeof(ISensors)) return UnsupportedSensors.Instance;
        if (serviceType == typeof(IWakelock)) return UnsupportedWakelock.Instance;
        if (serviceType == typeof(IBiometrics)) return UnsupportedBiometrics.Instance;
        if (serviceType == typeof(IWindowManager)) return UnsupportedWindowManager.Instance;
        if (serviceType == typeof(IAccessibilityAnnouncer)) return UnsupportedAccessibilityAnnouncer.Instance;
        if (serviceType == typeof(IRestorationState)) return UnsupportedRestorationState.Instance;
        if (serviceType == typeof(IBackgroundTasks)) return UnsupportedBackgroundTasks.Instance;
        if (serviceType == typeof(IRaviaCrashReporter)) return NullCrashReporter.Instance;
        return null;
    }

    private enum RegistrationMode : byte
    {
        StrictNew = 0,
        DefaultLayer = 1,
        ExplicitOverride = 2,
        DefaultIfMissing = 3,
    }

    private void SetSlot(
        int idx,
        Type serviceType,
        object? instance,
        Func<object?>? factory,
        bool ownsLifetime,
        RegistrationMode mode,
        bool notifyObserver = true)
    {
        IPluginClaimObserver? observer = null;
        if (notifyObserver)
        {
            lock (_initLock)
            {
                observer = _activePluginClaimObserver;
            }

            // Validate plugin ownership conflict BEFORE mutating the slot so a rejected plugin
            // leaves previously registered services intact. Fallback-only registrations are reported
            // only if they actually populate an empty slot below.
            if (mode != RegistrationMode.DefaultIfMissing)
            {
                observer?.OnServiceClaimed(serviceType, isFallbackOnly: false);
            }
        }

        object? previousOwned = null;

        lock (_initLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureCapacityLocked(idx + 1);

            ref SlotMeta meta = ref _metas[idx];
            if (meta.HasRegistered)
            {
                if (mode == RegistrationMode.StrictNew)
                {
                    throw new InvalidOperationException(
                        $"Service '{serviceType.FullName}' is already registered on this RaviaBridgeServices. Use ReplaceService or RegisterOrUpdateDefault instead.");
                }

                if (mode == RegistrationMode.DefaultIfMissing)
                {
                    return;
                }

                if (mode == RegistrationMode.DefaultLayer && meta.IsOverride)
                {
                    // Explicit E2E/app overrides are never clobbered by default/plugin registrations.
                    return;
                }

                object? existing = _instances[idx];
                if (existing is not null && meta.OwnsLifetime && !ReferenceEquals(existing, instance))
                {
                    previousOwned = existing;
                }
            }

            Volatile.Write(ref _instances[idx], instance);
            meta = new SlotMeta
            {
                Factory = factory,
                ServiceType = serviceType,
                RegistrationOrder = ++_nextRegistrationOrder,
                HasRegistered = true,
                OwnsLifetime = ownsLifetime,
                IsOverride = mode == RegistrationMode.ExplicitOverride,
                IsFallbackDefault = mode == RegistrationMode.DefaultIfMissing,
            };
            _typeToSlot[serviceType] = idx;
        }

        if (mode == RegistrationMode.DefaultIfMissing && observer is not null)
        {
            observer.OnServiceClaimed(serviceType, isFallbackOnly: true);
        }

        if (previousOwned is not null)
        {
            DisposeIfOwned(previousOwned);
        }
    }

    private object? TryMaterializeSlot(int idx)
    {
        lock (_initLock)
        {
            if (_disposed || (uint)idx >= (uint)_metas.Length)
            {
                return null;
            }

            object? existing = _instances[idx];
            if (existing is not null)
            {
                return existing;
            }

            Func<object?>? factory = _metas[idx].Factory;
            if (factory is null)
            {
                return null;
            }

            object? created = factory();
            if (created is not null)
            {
                Volatile.Write(ref _instances[idx], created);
                _metas[idx].Factory = null;
            }

            return created;
        }
    }

    private void EnsureCapacityLocked(int requiredLength)
    {
        if (requiredLength <= _instances.Length)
        {
            return;
        }

        int newLen = Math.Max(16, _instances.Length * 2);
        while (newLen < requiredLength)
        {
            newLen *= 2;
        }

        var nextInstances = new object?[newLen];
        if (_instances.Length > 0)
        {
            Array.Copy(_instances, nextInstances, _instances.Length);
        }

        var nextMetas = new SlotMeta[newLen];
        if (_metas.Length > 0)
        {
            Array.Copy(_metas, nextMetas, _metas.Length);
        }

        _metas = nextMetas;
        Volatile.Write(ref _instances, nextInstances);
    }

    private static void DisposeIfOwned(object? instance)
    {
        if (instance is IDisposable disposable && !IsSharedFallbackSingleton(instance))
        {
            disposable.Dispose();
        }
    }

    private static bool IsSharedFallbackSingleton(object instance) =>
        ReferenceEquals(instance, NullClipboard.Instance) ||
        ReferenceEquals(instance, UnsupportedFileDialog.Instance) ||
        ReferenceEquals(instance, UnsupportedSecureStore.Instance) ||
        ReferenceEquals(instance, UnsupportedShare.Instance) ||
        ReferenceEquals(instance, UnsupportedNotifications.Instance) ||
        ReferenceEquals(instance, UnsupportedMenuBar.Instance) ||
        ReferenceEquals(instance, UnsupportedTrayIcon.Instance) ||
        ReferenceEquals(instance, UnsupportedHaptics.Instance) ||
        ReferenceEquals(instance, UnsupportedAppDirectories.Instance) ||
        ReferenceEquals(instance, UnsupportedWebAuthenticator.Instance) ||
        ReferenceEquals(instance, UnsupportedDeepLinkService.Instance) ||
        ReferenceEquals(instance, UnsupportedMediaPicker.Instance) ||
        ReferenceEquals(instance, UnsupportedPrintService.Instance) ||
        ReferenceEquals(instance, UnsupportedLauncher.Instance) ||
        ReferenceEquals(instance, UnsupportedPreferences.Instance) ||
        ReferenceEquals(instance, UnsupportedConnectivity.Instance) ||
        ReferenceEquals(instance, UnsupportedAppInfo.Instance) ||
        ReferenceEquals(instance, UnsupportedDeviceInfo.Instance) ||
        ReferenceEquals(instance, UnsupportedPermissions.Instance) ||
        ReferenceEquals(instance, UnsupportedGeolocation.Instance) ||
        ReferenceEquals(instance, UnsupportedSensors.Instance) ||
        ReferenceEquals(instance, UnsupportedWakelock.Instance) ||
        ReferenceEquals(instance, UnsupportedBiometrics.Instance) ||
        ReferenceEquals(instance, UnsupportedWindowManager.Instance) ||
        ReferenceEquals(instance, UnsupportedAccessibilityAnnouncer.Instance) ||
        ReferenceEquals(instance, UnsupportedRestorationState.Instance) ||
        ReferenceEquals(instance, UnsupportedBackgroundTasks.Instance) ||
        ReferenceEquals(instance, NullCrashReporter.Instance);
}
