namespace Ravia.Three;

/// <summary>
/// The process-wide 3D texture budget (plan m10b F2b B3/D10): C# is the sole authority. Every renderer's resident
/// textures are counted here (per <see cref="Texture"/> per renderer, with the native byte formula); native only
/// mirrors the bytes in <c>Info.texture_bytes</c>. Before an upload that would exceed <see cref="MaxBytes"/> the least
/// recently used textures unused for ≥ <see cref="IdleRenders"/> renders are released (in any renderer); if still
/// over, the upload is skipped and the texture samples the 1 × 1 default until bytes are freed.
/// </summary>
/// <remarks>UI thread only, like the renderers. Steady-state renders allocate nothing here.</remarks>
internal static partial class TextureBudget
{
    /// <summary>Renders (process-wide) a texture must have gone undrawn before the LRU or a Warning may evict it.</summary>
    internal const int IdleRenders = 120;

    private const long MiB = 1024 * 1024;

    private static long s_maxBytes = DefaultMaxBytes(WebGPURenderer.IsMobilePlatform);
    private static long s_used;
    private static long s_evicting;
    private static TextureSlot?[] s_slots = new TextureSlot?[64];
    private static int s_count;
    private static ResourceTracker?[] s_waiting = new ResourceTracker?[4];
    private static int s_waitingCount;

    /// <summary>The cap in bytes (default 256 MiB on desktop, 96 MiB on iOS/Android). Last write wins.</summary>
    internal static long MaxBytes
    {
        get => s_maxBytes;
        set
        {
            s_maxBytes = value;
            FreedEpoch++;
            NotifyWaiting();
        }
    }

    /// <summary>Bytes counted for every renderer's resident (or staged) textures.</summary>
    internal static long UsedBytes => s_used;

    /// <summary>Bytes of textures queued for release by a cross-renderer eviction (still counted until applied).</summary>
    internal static long EvictingBytes => s_evicting;

    /// <summary>Number of counted texture slots (tests).</summary>
    internal static int CountedSlots => s_count;

    /// <summary>The global render counter (every <see cref="WebGPURenderer.Render"/> of any renderer increments it).</summary>
    internal static long RenderCounter { get; private set; }

    /// <summary>Bumped whenever bytes are returned (or the cap rises): skipped textures retry only after it changes.</summary>
    internal static long FreedEpoch { get; private set; }

    /// <summary>The default cap for a mobile or desktop process.</summary>
    internal static long DefaultMaxBytes(bool mobile) => (mobile ? 96 : 256) * MiB;

    /// <summary>Advances the global render counter (start of every render).</summary>
    internal static void Tick() => RenderCounter++;

    /// <summary>
    /// GPU bytes of a texture with the native formula: Σ levels <c>max(1, w &gt;&gt; l) · max(1, h &gt;&gt; l) · bpp</c>, with
    /// <c>floor(log2(max(w, h))) + 1</c> levels when <paramref name="mipmaps"/> is set.
    /// </summary>
    internal static long BytesOf(int width, int height, int gpuBpp, bool mipmaps)
    {
        int levels = mipmaps ? MipLevels(width, height) : 1;
        long total = 0;
        for (int l = 0; l < levels; l++)
        {
            total += (long)Math.Max(1, width >> l) * Math.Max(1, height >> l) * gpuBpp;
        }

        return total;
    }

    /// <summary>r186 <c>getMipLevels</c>: <c>floor(log2(max(w, h))) + 1</c>.</summary>
    internal static int MipLevels(int width, int height) => (int)Math.Log2((uint)Math.Max(Math.Max(width, height), 1)) + 1;

    /// <summary>
    /// Makes room for <paramref name="bytes"/> in <paramref name="slot"/> (replacing what it holds) and counts them;
    /// returns <see langword="false"/> when the upload must be skipped (over budget). Idle textures of
    /// <paramref name="requester"/> are released in this very submit; other renderers' are queued and those renderers
    /// redrawn, their bytes counted until the release applies.
    /// </summary>
    internal static bool TryReserve(ResourceTracker requester, TextureSlot slot, long bytes, DrawListWriter writer)
    {
        long own = slot.BytesCounted ? slot.Bytes : 0;
        if (s_used + s_work - own + bytes > s_maxBytes)
        {
            ReclaimOrphans();
        }

        while (s_used + s_work - own + bytes > s_maxBytes)
        {
            if (s_used + s_work - s_evicting - own + bytes <= s_maxBytes)
            {
                // Enough is already queued for release in other renderers: wait for those releases to apply.
                return false;
            }

            TextureSlot? victim = OldestIdle(slot);
            if (victim is null)
            {
                return false;
            }

            // The texture making room is about to be replaced: it is not evicted with a group it leaves.
            if (ReferenceEquals(slot.ShareOwner, victim)) slot.LeaveEvictedShare();
            victim.Owner.EvictTexture(victim, requester, writer);
        }

        Count(slot, bytes);
        return true;
    }

    /// <summary>Counts <paramref name="bytes"/> for <paramref name="slot"/> (replacing what it held).</summary>
    internal static void Count(TextureSlot slot, long bytes)
    {
        if (slot.BytesCounted)
        {
            s_used -= slot.Bytes;
        }
        else
        {
            slot.BytesCounted = true;
            Add(slot);
        }

        slot.Bytes = bytes;
        s_used += bytes;
    }

    /// <summary>Returns the bytes of <paramref name="slot"/> (released, purged, rolled back or its renderer disposed).</summary>
    internal static void Uncount(TextureSlot slot)
    {
        if (slot.Evicting)
        {
            slot.Evicting = false;
            if (slot.BytesCounted)
            {
                s_evicting -= slot.Bytes;
            }
        }

        if (!slot.BytesCounted)
        {
            return;
        }

        slot.BytesCounted = false;
        s_used -= slot.Bytes;
        Remove(slot);
        if (slot.Bytes > 0)
        {
            FreedEpoch++;
            NotifyWaiting();
        }
    }

    /// <summary>Moves the count of <paramref name="from"/> to <paramref name="to"/>, which shares its GPU texture and counts nothing.</summary>
    internal static void Move(TextureSlot from, TextureSlot to)
    {
        if (!from.BytesCounted) return;
        if (from.Evicting)
        {
            from.Evicting = false;
            s_evicting -= from.Bytes;
        }

        s_slots[from.BudgetIndex] = to;
        (to.BudgetIndex, to.Bytes, to.BytesCounted) = (from.BudgetIndex, from.Bytes, true);
        (from.BudgetIndex, from.Bytes, from.BytesCounted) = (-1, 0, false);
    }

    /// <summary>Marks <paramref name="slot"/> queued for release in its own renderer (bytes stay counted until applied).</summary>
    internal static void MarkEvicting(TextureSlot slot)
    {
        if (!slot.Evicting && slot.BytesCounted)
        {
            slot.Evicting = true;
            s_evicting += slot.Bytes;
        }
    }

    /// <summary>
    /// Memory warning (plan D10): releases every texture unused for ≥ <see cref="IdleRenders"/> renders, in every
    /// renderer; returns how many were queued.
    /// </summary>
    internal static int EvictIdle()
    {
        ReclaimOrphans();
        int evicted = 0;
        for (int i = s_count - 1; i >= 0; i--)
        {
            if (i >= s_count)
            {
                continue;
            }

            TextureSlot slot = s_slots[i]!;
            if (IsIdle(slot))
            {
                slot.Owner.EvictTexture(slot, requester: null, writer: null);
                evicted++;
            }
        }

        return evicted;
    }

    /// <summary>Asks <paramref name="tracker"/>'s renderer to render again once bytes are freed (it skipped an upload).</summary>
    internal static void Wait(ResourceTracker tracker)
    {
        for (int i = 0; i < s_waitingCount; i++)
        {
            if (ReferenceEquals(s_waiting[i], tracker))
            {
                return;
            }
        }

        if (s_waitingCount == s_waiting.Length)
        {
            Array.Resize(ref s_waiting, s_waiting.Length * 2);
        }

        s_waiting[s_waitingCount++] = tracker;
    }

    /// <summary>Forgets <paramref name="tracker"/> (its renderer was disposed).</summary>
    internal static void Forget(ResourceTracker tracker)
    {
        for (int i = 0; i < s_waitingCount; i++)
        {
            if (ReferenceEquals(s_waiting[i], tracker))
            {
                s_waiting[i] = s_waiting[--s_waitingCount];
                s_waiting[s_waitingCount] = null;
                return;
            }
        }
    }

    /// <summary>
    /// Whether <see cref="TryReserve"/> could make room for <paramref name="bytes"/> in <paramref name="slot"/> right now
    /// (releasing idle textures; bytes already queued for release still count). Lets a skipped texture stay gated
    /// until enough is free. Allocation-free.
    /// </summary>
    internal static bool CouldFit(TextureSlot slot, long bytes)
    {
        long own = slot.BytesCounted ? slot.Bytes : 0;
        long needed = s_used + s_work - own + bytes - s_maxBytes;
        for (int i = 0; i < s_count && needed > 0; i++)
        {
            TextureSlot candidate = s_slots[i]!;
            if (!ReferenceEquals(candidate, slot) && IsIdle(candidate))
            {
                needed -= candidate.Bytes;
            }
        }

        return needed <= 0;
    }

    /// <summary>
    /// The first future render at which a counted texture not yet idle becomes evictable (its last use +
    /// <see cref="IdleRenders"/>); <see cref="long.MaxValue"/> when none can. A skipped upload retries then even if no
    /// bytes were freed. Textures already idle are left out: the skip already counted them (<see cref="TryReserve"/>
    /// released them, or <see cref="CouldFit"/> found them too small), so retrying before a new one turns idle (or
    /// <see cref="FreedEpoch"/> moves) would only repeat this O(n) work every render.
    /// </summary>
    internal static long EarliestIdleRender()
    {
        long earliest = long.MaxValue;
        for (int i = 0; i < s_count; i++)
        {
            TextureSlot slot = s_slots[i]!;
            long idleAt = slot.LastUsed + IdleRenders;
            if (slot.Resident && !slot.Evicting && idleAt > RenderCounter)
            {
                earliest = Math.Min(earliest, idleAt);
            }
        }

        return earliest;
    }

    /// <summary>Returns the bytes of renderers collected without <c>Dispose</c> (their native textures are gone).</summary>
    private static void ReclaimOrphans()
    {
        for (int i = s_count - 1; i >= 0; i--)
        {
            if (i < s_count && s_slots[i]!.Owner is { IsOrphaned: true } tracker)
            {
                tracker.ReclaimOrphan();
            }
        }
    }

    private static bool IsIdle(TextureSlot slot) =>
        slot.Resident && !slot.Evicting && RenderCounter - slot.LastUsed >= IdleRenders;

    private static TextureSlot? OldestIdle(TextureSlot exclude)
    {
        TextureSlot? best = null;
        for (int i = 0; i < s_count; i++)
        {
            TextureSlot candidate = s_slots[i]!;
            if (!ReferenceEquals(candidate, exclude) && IsIdle(candidate) && (best is null || candidate.LastUsed < best.LastUsed))
            {
                best = candidate;
            }
        }

        return best;
    }

    private static void NotifyWaiting()
    {
        int count = s_waitingCount;
        if (count == 0)
        {
            return;
        }

        s_waitingCount = 0;
        for (int i = 0; i < count; i++)
        {
            ResourceTracker tracker = s_waiting[i]!;
            s_waiting[i] = null;
            tracker.RequestRedraw();
        }
    }

    private static void Add(TextureSlot slot)
    {
        if (s_count == s_slots.Length)
        {
            Array.Resize(ref s_slots, s_slots.Length * 2);
        }

        slot.BudgetIndex = s_count;
        s_slots[s_count++] = slot;
    }

    private static void Remove(TextureSlot slot)
    {
        int index = slot.BudgetIndex;
        if (index < 0 || index >= s_count || !ReferenceEquals(s_slots[index], slot))
        {
            return;
        }

        TextureSlot last = s_slots[--s_count]!;
        s_slots[index] = last;
        last.BudgetIndex = index;
        s_slots[s_count] = null;
        slot.BudgetIndex = -1;
    }
}
