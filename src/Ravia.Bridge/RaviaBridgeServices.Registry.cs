using System.Diagnostics.CodeAnalysis;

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
    }

    private readonly Lock _initLock = new();
    private readonly Dictionary<Type, int> _typeToSlot = new();
    private object?[] _instances = Array.Empty<object?>();
    private SlotMeta[] _metas = Array.Empty<SlotMeta>();
    private int _nextRegistrationOrder;
    private bool _disposed;
    private IPluginClaimObserver? _activePluginClaimObserver;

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
    /// </summary>
    public void RegisterDefaultIfMissing<TService>(TService instance, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        SetSlot(ServiceSlot<TService>.Index, typeof(TService), instance, factory: null, ownsLifetime, mode: RegistrationMode.DefaultIfMissing);
    }

    /// <summary>
    /// Registers a strictly lazy fallback default <paramref name="factory"/> for <typeparamref name="TService"/>
    /// only if no default, service, or override is already registered for <typeparamref name="TService"/>.
    /// </summary>
    public void RegisterDefaultIfMissing<TService>(Func<TService> factory, bool ownsLifetime = true)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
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
        int idx = ServiceSlot<TService>.Index;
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
    /// all 13 built-in bridge capabilities (returning allocation-free <c>Unsupported*</c> /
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

        int idx = 0;
        bool hasSlot;
        lock (_initLock)
        {
            hasSlot = !_disposed && _typeToSlot.TryGetValue(serviceType, out idx);
        }

        if (hasSlot)
        {
            object? resolved = TryMaterializeSlot(idx);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return GetBuiltInFallbackOrNull(serviceType);
    }

    /// <summary>
    /// Disposes all instantiated, owned <see cref="IDisposable"/> services in reverse registration order
    /// without triggering uninitialized lazy factories or disposing shared <c>Unsupported*</c> singletons.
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
        for (int i = 0; i < toDispose.Count; i++)
        {
            DisposeIfOwned(toDispose[i].Instance);
        }
    }

    private TService GetBuiltIn<TService>(TService fallback)
        where TService : class =>
        TryGetService<TService>(out TService? service) ? service : fallback;

    private object? GetBuiltInFallbackOrNull(Type serviceType)
    {
        if (serviceType == typeof(IClipboard))
        {
            return NullClipboard.Instance;
        }

        if (serviceType == typeof(IFileDialog))
        {
            return UnsupportedFileDialog.Instance;
        }

        if (serviceType == typeof(ISecureStore))
        {
            return UnsupportedSecureStore.Instance;
        }

        if (serviceType == typeof(IShare))
        {
            return UnsupportedShare.Instance;
        }

        if (serviceType == typeof(INotifications))
        {
            return UnsupportedNotifications.Instance;
        }

        if (serviceType == typeof(IMenuBar))
        {
            return UnsupportedMenuBar.Instance;
        }

        if (serviceType == typeof(ITrayIcon))
        {
            return UnsupportedTrayIcon.Instance;
        }

        if (serviceType == typeof(IHaptics))
        {
            return UnsupportedHaptics.Instance;
        }

        if (serviceType == typeof(IAppDirectories))
        {
            return UnsupportedAppDirectories.Instance;
        }

        if (serviceType == typeof(IWebAuthenticator))
        {
            return UnsupportedWebAuthenticator.Instance;
        }

        if (serviceType == typeof(IDeepLinkService))
        {
            return UnsupportedDeepLinkService.Instance;
        }

        if (serviceType == typeof(IMediaPicker))
        {
            return UnsupportedMediaPicker.Instance;
        }

        if (serviceType == typeof(IPrintService))
        {
            return UnsupportedPrintService.Instance;
        }

        if (serviceType == typeof(ILauncher))
        {
            return UnsupportedLauncher.Instance;
        }

        if (serviceType == typeof(IPreferences))
        {
            return UnsupportedPreferences.Instance;
        }

        if (serviceType == typeof(IConnectivity))
        {
            return UnsupportedConnectivity.Instance;
        }

        if (serviceType == typeof(IAppInfo))
        {
            return UnsupportedAppInfo.Instance;
        }

        if (serviceType == typeof(IDeviceInfo))
        {
            return UnsupportedDeviceInfo.Instance;
        }

        if (serviceType == typeof(IPermissions))
        {
            return UnsupportedPermissions.Instance;
        }

        if (serviceType == typeof(IGeolocation))
        {
            return UnsupportedGeolocation.Instance;
        }

        if (serviceType == typeof(ISensors))
        {
            return UnsupportedSensors.Instance;
        }

        if (serviceType == typeof(IWakelock))
        {
            return UnsupportedWakelock.Instance;
        }

        if (serviceType == typeof(IBiometrics))
        {
            return UnsupportedBiometrics.Instance;
        }

        if (serviceType == typeof(IWindowManager))
        {
            return UnsupportedWindowManager.Instance;
        }

        if (serviceType == typeof(IAccessibilityAnnouncer))
        {
            return UnsupportedAccessibilityAnnouncer.Instance;
        }

        if (serviceType == typeof(IRestorationState))
        {
            return UnsupportedRestorationState.Instance;
        }

        if (serviceType == typeof(IBackgroundTasks))
        {
            return UnsupportedBackgroundTasks.Instance;
        }

        if (serviceType == typeof(IRaviaCrashReporter))
        {
            return NullCrashReporter.Instance;
        }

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
