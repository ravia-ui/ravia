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
    /// Invoked by CoreCLR when IL metadata updates are applied; queues invalidation on all
    /// live registered <see cref="ComponentHost"/> instances and wakes sleeping UI loops.
    /// </summary>
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        if (!MetadataUpdater.IsSupported)
        {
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
    /// and invokes their wakeup callbacks outside the registry lock.
    /// </summary>
    public static void NotifyHotReload(Type[]? updatedTypes)
    {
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

        if (snapshot is null)
        {
            return;
        }

        for (int i = 0; i < snapshot.Count; i++)
        {
            LiveTarget target = snapshot[i];
            if (!target.Host.EnqueueHotReload(updatedTypes))
            {
                target.PostWakeup?.Invoke();
            }
        }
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
