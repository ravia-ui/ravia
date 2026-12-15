namespace Ravia.WebGpu;

/// <summary>
/// Bounded (<c>16 MB</c> / <c>16</c>-slot default) zero-GC LRU cache of rasterized 2D <c>&lt;Canvas&gt;</c>
/// standalone <c>GPUTexture</c> surfaces keyed by <c>(ComponentId, StableKey, OccurrenceOrdinal, LayerIndex)</c>.
/// All surface texture IDs occupy the disjoint high-bit namespace <c>[0x8000_0001u .. 0x8000_FFFFu]</c>.
/// </summary>
public sealed class WebGpuCanvasSurfaceCache
{
    /// <summary>High-bit mask separating 2D <c>&lt;Canvas&gt;</c> standalone surface texture IDs from <see cref="WebGpuImageTable"/> IDs.</summary>
    public const uint CanvasSurfaceIdMask = 0x8000_0000u;

    private struct SurfaceSlot
    {
        public bool Active;
        public uint SurfaceTextureId;
        public uint ComponentId;
        public uint StableKey;
        public uint OccurrenceOrdinal;
        public ushort LayerIndex;
        public uint PhysWidth;
        public uint PhysHeight;
        public ulong HashLo;
        public ulong HashHi;
        public long VramBytes;
        public uint LastUsedFrame;
    }

    private readonly IWebGpuBackend _backend;
    private readonly WebGpuAtlasOptions _options;
    private readonly SurfaceSlot[] _slots;
    private int _activeCount;
    private long _vramBytes;
    private int _totalRasterizations;
    private int _totalCacheHits;
    private int _totalEvictions;
    private uint _nextSurfaceSeq = 1u;

    /// <summary>Creates a <see cref="WebGpuCanvasSurfaceCache"/> backed by <paramref name="backend"/>.</summary>
    public WebGpuCanvasSurfaceCache(IWebGpuBackend backend, WebGpuAtlasOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _options = options ?? backend.AtlasOptions;
        // Allocate enough table capacity so simultaneous surfaces within a single frame can never collide
        // even when MaxCanvasSurfaceCount is smaller than the number of active surfaces on screen.
        _slots = new SurfaceSlot[Math.Max(_options.MaxCanvasSurfaceCount * 2, 32)];
    }

    /// <summary>Current number of resident 2D <c>&lt;Canvas&gt;</c> standalone surfaces.</summary>
    public int ActiveSurfaceCount => _activeCount;

    /// <summary>Current resident VRAM bytes consumed by cached 2D <c>&lt;Canvas&gt;</c> surfaces.</summary>
    public long SurfaceVramBytes => _vramBytes;

    /// <summary>Cumulative number of backend 2D rasterizations executed on cache misses.</summary>
    public int TotalRasterizations => _totalRasterizations;

    /// <summary>Cumulative number of steady-state content-hash cache hits skipping re-rasterization.</summary>
    public int TotalCacheHits => _totalCacheHits;

    /// <summary>Cumulative number of LRU surface evictions executed to honor count/VRAM bounds.</summary>
    public int TotalEvictions => _totalEvictions;

    /// <summary>Returns a zero-allocation diagnostic snapshot of cache metrics.</summary>
    public WebGpuCanvasSurfaceMetrics GetMetrics() => new(
        _activeCount,
        _vramBytes,
        _totalRasterizations,
        _totalCacheHits,
        _totalEvictions);

    /// <summary>
    /// Resolves a cached 2D <c>&lt;Canvas&gt;</c> surface for the given composite key and content hash,
    /// or rasterizes and uploads a straight-alpha standalone texture on miss while enforcing
    /// <see cref="WebGpuAtlasOptions.MaxCanvasSurfaceCount"/> and <see cref="WebGpuAtlasOptions.MaxCanvasSurfaceVramBytes"/>
    /// without ever evicting surfaces already referenced on <paramref name="currentFrame"/> (0 B steady-state GC).
    /// </summary>
    public bool TryResolveOrRasterize(
        uint componentId,
        uint stableKey,
        uint occurrenceOrdinal,
        ushort layerIndex,
        uint physWidth,
        uint physHeight,
        float dpiScale,
        ReadOnlySpan<byte> encodedCommands,
        ulong hashLo,
        ulong hashHi,
        uint currentFrame,
        out uint surfaceTextureId)
    {
        surfaceTextureId = 0u;
        if (physWidth == 0 || physHeight == 0 || encodedCommands.IsEmpty)
        {
            return false;
        }

        uint clampedW = Math.Clamp(physWidth, 1u, 4096u);
        uint clampedH = Math.Clamp(physHeight, 1u, 4096u);
        long neededBytes = (long)clampedW * clampedH * 4L;

        int existingIdx = FindSlotIndex(componentId, stableKey, occurrenceOrdinal, layerIndex);
        if (existingIdx >= 0)
        {
            ref SurfaceSlot existing = ref _slots[existingIdx];
            if (existing.PhysWidth == clampedW &&
                existing.PhysHeight == clampedH &&
                existing.HashLo == hashLo &&
                existing.HashHi == hashHi)
            {
                existing.LastUsedFrame = currentFrame;
                _totalCacheHits++;
                surfaceTextureId = existing.SurfaceTextureId;
                return true;
            }

            // Content or dimensions changed on this key -> update in-place after enforcing VRAM cap.
            long deltaBytes = Math.Max(0L, neededBytes - existing.VramBytes);
            EvictUntilFits(deltaBytes, addingNewSlot: false, currentFrame, excludeIndex: existingIdx);

            if (!_backend.TryRasterizeCanvas2D(
                existing.SurfaceTextureId,
                clampedW,
                clampedH,
                dpiScale,
                encodedCommands,
                currentFrame,
                out WebGpuImageUploadResult updatedResult) ||
                updatedResult.ImageTier == WebGpuImageTier.None)
            {
                return false;
            }

            _vramBytes = Math.Max(0L, _vramBytes - existing.VramBytes) + neededBytes;
            existing.PhysWidth = clampedW;
            existing.PhysHeight = clampedH;
            existing.HashLo = hashLo;
            existing.HashHi = hashHi;
            existing.VramBytes = neededBytes;
            existing.LastUsedFrame = currentFrame;
            _totalRasterizations++;
            surfaceTextureId = existing.SurfaceTextureId;
            return true;
        }

        // New key -> evict cold slots first to respect MaxCanvasSurfaceCount & MaxCanvasSurfaceVramBytes.
        EvictUntilFits(neededBytes, addingNewSlot: true, currentFrame, excludeIndex: -1);

        int freeIdx = FindFreeSlotIndex();
        if (freeIdx < 0)
        {
            // All table slots are active; try evicting oldest cold slot even if within VRAM cap.
            freeIdx = EvictOldestColdSlot(currentFrame, excludeIndex: -1);
            if (freeIdx < 0)
            {
                return false;
            }
        }

        uint newTextureId = AllocateSurfaceTextureId();
        if (!_backend.TryRasterizeCanvas2D(
            newTextureId,
            clampedW,
            clampedH,
            dpiScale,
            encodedCommands,
            currentFrame,
            out WebGpuImageUploadResult result) ||
            result.ImageTier == WebGpuImageTier.None)
        {
            return false;
        }

        _slots[freeIdx] = new SurfaceSlot
        {
            Active = true,
            SurfaceTextureId = newTextureId,
            ComponentId = componentId,
            StableKey = stableKey,
            OccurrenceOrdinal = occurrenceOrdinal,
            LayerIndex = layerIndex,
            PhysWidth = clampedW,
            PhysHeight = clampedH,
            HashLo = hashLo,
            HashHi = hashHi,
            VramBytes = neededBytes,
            LastUsedFrame = currentFrame,
        };
        _activeCount++;
        _vramBytes += neededBytes;
        _totalRasterizations++;
        surfaceTextureId = newTextureId;
        return true;
    }

    /// <summary>
    /// Releases surfaces whose <c>LastUsedFrame != currentFrame</c> when the cache has grown beyond
    /// <see cref="WebGpuAtlasOptions.MaxCanvasSurfaceCount"/> or after components unmount/hide.
    /// </summary>
    public int PruneUnvisited(uint currentFrame)
    {
        int pruned = 0;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].LastUsedFrame != currentFrame)
            {
                ReleaseSlotAt(i, countAsEviction: false);
                pruned++;
            }
        }

        return pruned;
    }

    /// <summary>Releases every cached surface and shrinks scratch 2D buffers on visibility hide.</summary>
    public void PurgeAll()
    {
        ClearSlots();
        _backend.PurgeCanvasSurfaces();
    }

    /// <summary>Invalidates all cached surface slots and releases backend GPU textures (e.g., on <c>device.lost</c> or disposal).</summary>
    public void Clear()
    {
        ClearSlots();
        _backend.PurgeCanvasSurfaces();
    }

    private void ClearSlots()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            _slots[i] = default;
        }

        _activeCount = 0;
        _vramBytes = 0L;
    }

    private void EvictUntilFits(long incomingBytes, bool addingNewSlot, uint currentFrame, int excludeIndex)
    {
        int maxCount = _options.MaxCanvasSurfaceCount;
        long maxVram = _options.MaxCanvasSurfaceVramBytes;
        int projectedCount = _activeCount + (addingNewSlot ? 1 : 0);

        while (_activeCount > 0 &&
               (projectedCount > maxCount || _vramBytes + incomingBytes > maxVram))
        {
            int victim = EvictOldestColdSlot(currentFrame, excludeIndex);
            if (victim < 0)
            {
                // All resident slots are pinned on currentFrame — never destroy active-frame textures.
                break;
            }

            projectedCount = _activeCount + (addingNewSlot ? 1 : 0);
        }
    }

    private int EvictOldestColdSlot(uint currentFrame, int excludeIndex)
    {
        int oldestIdx = -1;
        uint oldestFrame = uint.MaxValue;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (i == excludeIndex || !_slots[i].Active)
            {
                continue;
            }

            if (_slots[i].LastUsedFrame != currentFrame && _slots[i].LastUsedFrame < oldestFrame)
            {
                oldestFrame = _slots[i].LastUsedFrame;
                oldestIdx = i;
            }
        }

        if (oldestIdx >= 0)
        {
            ReleaseSlotAt(oldestIdx, countAsEviction: true);
        }

        return oldestIdx;
    }

    private void ReleaseSlotAt(int index, bool countAsEviction)
    {
        uint texId = _slots[index].SurfaceTextureId;
        long bytes = _slots[index].VramBytes;
        _slots[index] = default;
        _activeCount = Math.Max(0, _activeCount - 1);
        _vramBytes = Math.Max(0L, _vramBytes - bytes);
        if (countAsEviction)
        {
            _totalEvictions++;
        }

        if (texId != 0)
        {
            _backend.ReleaseCanvasSurface(texId);
        }
    }

    private int FindSlotIndex(uint componentId, uint stableKey, uint occurrenceOrdinal, ushort layerIndex)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly SurfaceSlot s = ref _slots[i];
            if (s.Active &&
                s.ComponentId == componentId &&
                s.StableKey == stableKey &&
                s.OccurrenceOrdinal == occurrenceOrdinal &&
                s.LayerIndex == layerIndex)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindFreeSlotIndex()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                return i;
            }
        }

        return -1;
    }

    private uint AllocateSurfaceTextureId()
    {
        // Search for an unused ID in [0x8000_0001u .. 0x8000_FFFFu].
        for (int attempt = 0; attempt < 65535; attempt++)
        {
            uint seq = _nextSurfaceSeq++;
            if (_nextSurfaceSeq > 0xFFFFu || _nextSurfaceSeq == 0u)
            {
                _nextSurfaceSeq = 1u;
            }

            uint candidate = CanvasSurfaceIdMask | seq;
            bool inUse = false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active && _slots[i].SurfaceTextureId == candidate)
                {
                    inUse = true;
                    break;
                }
            }

            if (!inUse)
            {
                return candidate;
            }
        }

        return CanvasSurfaceIdMask | 1u;
    }
}
