using Ravia.Three.Addons.Components;

namespace Ravia.Three.Addons.Loaders;

/// <summary>
/// The models that wait for one of the process-wide places of <see cref="GLTFLoader"/>, or for room to read a file: the
/// pixels of a loaded model take it until they are drawn, and other images while they are fetched and decoded. Whatever becomes
/// free wakes all of them and each checks for itself: a cancelled model, a closed canvas or a lost post cannot swallow the
/// wake-up, and nothing polls.
/// </summary>
internal static class GltfLoadQueue
{
    private static readonly Lock s_gate = new();
    private static readonly List<GltfSlot> s_waiting = [];
    private static int s_count;

    static GltfLoadQueue() => DecodeScheduler.RoomChanged += Signal;

    /// <summary>Waits from now on. Join before asking, so that what becomes free in between is not missed.</summary>
    internal static void Join(GltfSlot slot)
    {
        lock (s_gate)
        {
            if (!s_waiting.Contains(slot)) s_waiting.Add(slot);
            _ = Interlocked.Exchange(ref s_count, s_waiting.Count);
        }
    }

    internal static void Leave(GltfSlot slot)
    {
        lock (s_gate)
        {
            _ = s_waiting.Remove(slot);
            _ = Interlocked.Exchange(ref s_count, s_waiting.Count);
        }
    }

    internal static int Count => Volatile.Read(ref s_count);

    /// <summary>
    /// Something is free. Safe on any thread, inside a frame and under the loader's lock: a thread-pool item wakes the slots.
    /// Without a waiting slot it does nothing.
    /// </summary>
    internal static void Signal()
    {
        if (Count != 0) ThreadPool.UnsafeQueueUserWorkItem(static _ => Wake(), null);
    }

    private static void Wake()
    {
        GltfSlot[] waiting;
        lock (s_gate)
        {
            if (s_waiting.Count == 0) return;
            waiting = [.. s_waiting];
        }

        foreach (GltfSlot slot in waiting) slot.PostStart();
    }
}
