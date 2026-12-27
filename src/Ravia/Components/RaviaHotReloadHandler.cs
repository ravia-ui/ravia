using System.Reflection.Metadata;

[assembly: MetadataUpdateHandler(typeof(Ravia.RaviaHotReloadHandler))]

namespace Ravia;

/// <summary>
/// CoreCLR <see cref="MetadataUpdateHandlerAttribute"/> target enabling sub-200 ms stateful
/// <c>dotnet watch</c> Hot Reload in <c>Debug</c> while trimming away cleanly under <c>Release</c>
/// <c>PublishAot=true</c> via <see cref="MetadataUpdater.IsSupported"/>.
/// </summary>
public static class RaviaHotReloadHandler
{
    /// <summary>
    /// No-op cache hook: invalidation and wakeup run exclusively in <see cref="UpdateApplication"/>
    /// so every edit triggers a single coalesced UI-thread frame.
    /// </summary>
    public static void ClearCache(Type[]? updatedTypes)
    {
        _ = updatedTypes;
    }

    /// <summary>
    /// Invoked by CoreCLR when IL metadata updates are applied; filters out tracked generated
    /// style-provider types (which commit in <c>ClearCache</c> and publish via
    /// <see cref="RaviaStyleReloadRegistry"/>) and queues invalidation on live registered
    /// <see cref="ComponentHost"/> instances for any remaining updated types.
    /// </summary>
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        if (!MetadataUpdater.IsSupported)
        {
            return;
        }

        UpdateApplicationCore(updatedTypes);
    }

    internal static void UpdateApplicationCore(Type[]? updatedTypes)
    {
        if (updatedTypes is not null)
        {
            Type[]? filtered = RaviaStyleReloadRegistry.FilterUpdatedTypes(updatedTypes, out bool allFilteredOut);
            if (allFilteredOut)
            {
                return;
            }

            RaviaHotReloadRegistry.NotifyHotReload(filtered);
            return;
        }

        RaviaHotReloadRegistry.NotifyHotReload(updatedTypes);
    }
}

/// <summary>
/// Thread-safe, <see cref="WeakReference{T}"/>-backed registry connecting live
/// <see cref="ComponentHost"/> instances to <see cref="RaviaHotReloadHandler"/> without leaking
/// undisposed hosts.
/// </summary>
public static class RaviaHotReloadRegistry
{
    private static readonly Lock s_lock = new();
    private static readonly List<Entry> s_entries = new();
    private static long s_updateCount;

    /// <summary>
    /// Monotonic count of non-empty (or full-reload <c>null</c>) Hot Reload notifications dispatched
    /// via <see cref="NotifyHotReload"/>. Reading this property is lock-free and allocates 0 bytes.
    /// </summary>
    public static long UpdateCount => Volatile.Read(ref s_updateCount);

    /// <summary>
    /// Opt-in notification raised outside the registry lock after each non-empty (or full-reload
    /// <c>null</c>) Hot Reload update is dispatched to registered hosts. Per-subscriber exceptions
    /// are isolated so a failing listener never interrupts UI wakeups; never allocates on steady-state
    /// render frames.
    /// </summary>
    public static event Action<Type[]?>? HotReloadApplied;

    /// <summary>Registers <paramref name="host"/> and optional <paramref name="postWakeup"/> for Hot Reload notifications.</summary>
    public static void Register(ComponentHost host, Action? postWakeup = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (s_lock)
        {
            PruneDeadLocked();
            for (int i = 0; i < s_entries.Count; i++)
            {
                if (s_entries[i].HostRef.TryGetTarget(out ComponentHost? existing) && ReferenceEquals(existing, host))
                {
                    s_entries[i] = new Entry(s_entries[i].HostRef, postWakeup);
                    return;
                }
            }

            s_entries.Add(new Entry(new WeakReference<ComponentHost>(host), postWakeup));
        }
    }

    /// <summary>Unregisters <paramref name="host"/> from Hot Reload notifications.</summary>
    public static void Unregister(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (s_lock)
        {
            for (int i = s_entries.Count - 1; i >= 0; i--)
            {
                if (!s_entries[i].HostRef.TryGetTarget(out ComponentHost? existing) || ReferenceEquals(existing, host))
                {
                    s_entries.RemoveAt(i);
                }
            }
        }
    }

    /// <summary>
    /// Notifies all live registered <see cref="ComponentHost"/> instances of a Hot Reload edit
    /// and invokes their wakeup callbacks and <see cref="HotReloadApplied"/> listeners outside
    /// the registry lock. Empty or all-null <paramref name="updatedTypes"/> arrays are ignored
    /// without incrementing <see cref="UpdateCount"/>.
    /// </summary>
    public static void NotifyHotReload(Type[]? updatedTypes)
    {
        if (updatedTypes is not null && !HasAnyNonNullType(updatedTypes))
        {
            return;
        }

        Interlocked.Increment(ref s_updateCount);

        List<LiveTarget>? snapshot = null;
        lock (s_lock)
        {
            for (int i = s_entries.Count - 1; i >= 0; i--)
            {
                if (s_entries[i].HostRef.TryGetTarget(out ComponentHost? host))
                {
                    snapshot ??= new List<LiveTarget>(s_entries.Count);
                    snapshot.Add(new LiveTarget(host, s_entries[i].PostWakeup));
                }
                else
                {
                    s_entries.RemoveAt(i);
                }
            }
        }

        if (snapshot is not null)
        {
            for (int i = 0; i < snapshot.Count; i++)
            {
                LiveTarget target = snapshot[i];
                if (!target.Host.EnqueueHotReload(updatedTypes))
                {
                    target.PostWakeup?.Invoke();
                }
            }
        }

        Action<Type[]?>? listeners = HotReloadApplied;
        if (listeners is not null)
        {
            foreach (Delegate handler in listeners.GetInvocationList())
            {
                try
                {
                    ((Action<Type[]?>)handler)(updatedTypes);
                }
                catch
                {
                    // Isolate observer faults so Hot Reload delivery stays deterministic.
                }
            }
        }
    }

    private static bool HasAnyNonNullType(Type[] updatedTypes)
    {
        for (int i = 0; i < updatedTypes.Length; i++)
        {
            if (updatedTypes[i] is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static void PruneDeadLocked()
    {
        for (int i = s_entries.Count - 1; i >= 0; i--)
        {
            if (!s_entries[i].HostRef.TryGetTarget(out ComponentHost? liveHost))
            {
                s_entries.RemoveAt(i);
            }
            else
            {
                _ = liveHost;
            }
        }
    }

    private readonly struct Entry
    {
        public readonly WeakReference<ComponentHost> HostRef;
        public readonly Action? PostWakeup;

        public Entry(WeakReference<ComponentHost> hostRef, Action? postWakeup)
        {
            HostRef = hostRef;
            PostWakeup = postWakeup;
        }
    }

    private readonly struct LiveTarget
    {
        public readonly ComponentHost Host;
        public readonly Action? PostWakeup;

        public LiveTarget(ComponentHost host, Action? postWakeup)
        {
            Host = host;
            PostWakeup = postWakeup;
        }
    }
}
