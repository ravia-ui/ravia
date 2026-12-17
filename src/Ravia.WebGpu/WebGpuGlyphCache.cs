using System.Numerics;
using System.Runtime.CompilerServices;

namespace Ravia.WebGpu;

/// <summary>
/// Cached integer-texel entry for a single rasterized grapheme cluster, shaped complex-script
/// word run, color emoji cluster, or monochrome vector icon.
/// </summary>
public struct WebGpuGlyphEntry
{
    /// <summary>Lookup key stored for O(1) eviction without reverse dictionary allocations.</summary>
    internal WebGpuGlyphKey Key;

    /// <summary>True when this slot holds an active cached glyph.</summary>
    public bool Active;

    /// <summary>Integer texel X origin inside the shelf texture.</summary>
    public ushort TexX;

    /// <summary>Integer texel Y origin inside the shelf texture.</summary>
    public ushort TexY;

    /// <summary>Rasterized bitmap width in physical texels.</summary>
    public ushort WidthPx;

    /// <summary>Rasterized bitmap height in physical texels.</summary>
    public ushort HeightPx;

    /// <summary>Horizontal bearing from pen origin to left bitmap edge in physical pixels.</summary>
    public float BearingX;

    /// <summary>Vertical bearing from baseline to top bitmap edge in physical pixels.</summary>
    public float BearingY;

    /// <summary>Logical horizontal advance in points.</summary>
    public float AdvancePx;

    /// <summary>Font ascent above baseline in logical points.</summary>
    public float AscentPx;

    /// <summary>Font descent below baseline in logical points.</summary>
    public float DescentPx;

    /// <summary>Shelf generation counter when this entry was packed.</summary>
    public uint Generation;

    /// <summary>Frame number on which this entry was last accessed (for LRU eviction).</summary>
    public uint LastUsedFrame;

    /// <summary>Style/tier flags.</summary>
    public WebGpuGlyphFlags Flags;

    /// <summary>True when this entry resides in premultiplied <c>binding(6)</c> color-emoji atlas.</summary>
    public readonly bool IsColorEmoji => (Flags & WebGpuGlyphFlags.ColorEmoji) != 0;
}

/// <summary>
/// Zero-GC steady-state cache of OS-shaped grapheme clusters, complex-script word runs,
/// premultiplied color emoji, and monochrome vector icons backed by <see cref="IWebGpuBackend"/>.
/// </summary>
/// <remarks>
/// Stores integer texel coordinates so shelf growth via <c>copyTextureToTexture</c> preserves
/// all cached entries with 0 re-rasterizations. Only true max-dimension shelf overflow bumps
/// generation and triggers a bounded 1-retry frame re-emission.
/// </remarks>
public sealed class WebGpuGlyphCache
{
    private readonly IWebGpuBackend _backend;
    private readonly WebGpuAtlasOptions _options;
    private readonly int[] _buckets;
    private readonly int _bucketMask;
    private readonly int[] _slotNext;
    private readonly WebGpuGlyphEntry[] _slots;
    private readonly int[] _freeList;
    private int _freeTop;
    private int _nextUnusedSlot;
    private int _count;

    private float _glyphAtlasWidthPx;
    private float _glyphAtlasHeightPx;
    private float _emojiAtlasWidthPx;
    private float _emojiAtlasHeightPx;
    private uint _glyphGeneration = 1u;
    private uint _emojiGeneration = 1u;
    private int _totalRasterizations;

    /// <summary>Creates a <see cref="WebGpuGlyphCache"/> backed by <paramref name="backend"/>.</summary>
    public WebGpuGlyphCache(IWebGpuBackend backend, WebGpuAtlasOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _options = options ?? backend.AtlasOptions;
        int cap = _options.MaxCachedGlyphEntries;
        int bucketCount = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(cap * 2, 16));
        _buckets = new int[bucketCount];
        _bucketMask = bucketCount - 1;
        _slotNext = new int[cap];
        Array.Fill(_buckets, -1);
        Array.Fill(_slotNext, -1);
        _slots = new WebGpuGlyphEntry[cap];
        _freeList = new int[cap];
        _glyphAtlasWidthPx = _options.EffectiveInitialGlyphDim;
        _glyphAtlasHeightPx = _options.EffectiveInitialGlyphDim;
        _emojiAtlasWidthPx = _options.EffectiveInitialEmojiDim;
        _emojiAtlasHeightPx = _options.EffectiveInitialEmojiDim;
    }

    /// <summary>Current number of cached glyph/icon entries.</summary>
    public int EntryCount => _count;

    /// <summary>Live monochrome <c>binding(2)</c> glyph atlas width in texels.</summary>
    public float GlyphAtlasWidthPx => _glyphAtlasWidthPx;

    /// <summary>Live monochrome <c>binding(2)</c> glyph atlas height in texels.</summary>
    public float GlyphAtlasHeightPx => _glyphAtlasHeightPx;

    /// <summary>Live premultiplied <c>binding(6)</c> color-emoji atlas width in texels.</summary>
    public float ColorEmojiAtlasWidthPx => _emojiAtlasWidthPx;

    /// <summary>Live premultiplied <c>binding(6)</c> color-emoji atlas height in texels.</summary>
    public float ColorEmojiAtlasHeightPx => _emojiAtlasHeightPx;

    /// <summary>Live monochrome glyph atlas generation counter.</summary>
    public uint GlyphAtlasGeneration => _glyphGeneration;

    /// <summary>Live color-emoji atlas generation counter.</summary>
    public uint ColorEmojiAtlasGeneration => _emojiGeneration;

    /// <summary>Cumulative number of cache-miss backend rasterizations performed.</summary>
    public int TotalRasterizations => _totalRasterizations;

    /// <summary>
    /// Resolves or lazily rasterizes a UTF-8 grapheme cluster or shaped complex-script word run
    /// with 0 B GC on steady-state cache hits.
    /// </summary>
    public bool TryGetOrRasterizeCluster(
        ReadOnlySpan<byte> utf8Cluster,
        ushort fontFamilyId,
        float fontSizePt,
        ushort fontWeight,
        WebGpuGlyphFlags flags,
        float dpiScale,
        uint currentFrame,
        out WebGpuGlyphEntry entry,
        out bool atlasGenerationChanged)
    {
        atlasGenerationChanged = false;
        if (utf8Cluster.IsEmpty)
        {
            entry = default;
            return false;
        }

        float safeFont = fontSizePt > 0f && float.IsFinite(fontSizePt) ? fontSizePt : 14f;
        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        ushort safeWeight = fontWeight > 0 ? fontWeight : (ushort)400;

        WebGpuGlyphKey.HashUtf8(utf8Cluster, out ulong lo, out ulong hi);
        var key = new WebGpuGlyphKey(
            lo,
            hi,
            fontFamilyId,
            WebGpuGlyphKey.Quantize16(safeFont),
            safeWeight,
            WebGpuGlyphKey.Quantize16(safeDpi),
            flags,
            (ushort)Math.Min(utf8Cluster.Length, ushort.MaxValue));

        int slotIdx = FindSlotIndex(in key);
        if (slotIdx >= 0)
        {
            ref WebGpuGlyphEntry cached = ref _slots[slotIdx];
            uint expectedGen = (flags & WebGpuGlyphFlags.ColorEmoji) != 0 ? _emojiGeneration : _glyphGeneration;
            if (cached.Active && cached.Generation == expectedGen)
            {
                cached.LastUsedFrame = currentFrame;
                entry = cached;
                return true;
            }
        }

        if (!_backend.TryRasterizeGlyph(utf8Cluster, fontFamilyId, safeFont, safeWeight, flags, safeDpi, out WebGpuGlyphMetrics metrics))
        {
            // Headless / custom IWebGpuBackend without glyph rasterization: synthesize deterministic metrics.
            entry = CreateFallbackMetrics(utf8Cluster.Length, safeFont, safeDpi, flags, currentFrame);
            return true;
        }

        _totalRasterizations++;
        bool isEmoji = metrics.IsColorEmoji || (flags & WebGpuGlyphFlags.ColorEmoji) != 0;
        WebGpuGlyphFlags effectiveFlags = isEmoji ? (flags | WebGpuGlyphFlags.ColorEmoji) : (flags & ~WebGpuGlyphFlags.ColorEmoji);
        atlasGenerationChanged = UpdateAtlasState(isEmoji, in metrics);

        entry = StoreEntry(in key, in metrics, effectiveFlags, currentFrame);
        return true;
    }

    /// <summary>
    /// Resolves or lazily rasterizes a built-in or custom monochrome SVG <c>&lt;Icon&gt;</c> into
    /// <c>binding(2)</c> (<c>r8unorm</c>) with 0 B GC on steady-state cache hits.
    /// </summary>
    public bool TryGetOrRasterizeIcon(
        RaviaIcon iconId,
        ReadOnlySpan<byte> customPathUtf8,
        float viewBox,
        float strokeWidth,
        float physWidth,
        float physHeight,
        uint currentFrame,
        out WebGpuGlyphEntry entry,
        out bool atlasGenerationChanged)
    {
        atlasGenerationChanged = false;
        ReadOnlySpan<byte> pathUtf8;
        float effectiveStroke = strokeWidth;
        if (!customPathUtf8.IsEmpty)
        {
            pathUtf8 = customPathUtf8;
        }
        else if (WebGpuBuiltinIcons.TryGetBuiltinIcon(iconId, out ReadOnlySpan<byte> builtinPath, out float defaultStroke))
        {
            pathUtf8 = builtinPath;
            if (effectiveStroke <= 0f)
            {
                effectiveStroke = defaultStroke;
            }
        }
        else
        {
            entry = default;
            return false;
        }

        float safeViewBox = viewBox > 0f && float.IsFinite(viewBox) ? viewBox : 24f;
        float safeStroke = effectiveStroke >= 0f && float.IsFinite(effectiveStroke) ? effectiveStroke : 0f;
        int pw = Math.Clamp((int)MathF.Round(physWidth), 1, ushort.MaxValue);
        int ph = Math.Clamp((int)MathF.Round(physHeight), 1, ushort.MaxValue);

        WebGpuGlyphKey.HashUtf8(pathUtf8, out ulong lo, out ulong hi);
        var key = new WebGpuGlyphKey(
            lo,
            hi,
            WebGpuGlyphKey.Quantize16(safeViewBox),
            (ushort)pw,
            WebGpuGlyphKey.Quantize16(safeStroke),
            (ushort)ph,
            WebGpuGlyphFlags.Icon,
            (ushort)Math.Min(pathUtf8.Length, ushort.MaxValue));

        int slotIdx = FindSlotIndex(in key);
        if (slotIdx >= 0)
        {
            ref WebGpuGlyphEntry cached = ref _slots[slotIdx];
            if (cached.Active && cached.Generation == _glyphGeneration)
            {
                cached.LastUsedFrame = currentFrame;
                entry = cached;
                return true;
            }
        }

        if (!_backend.TryRasterizeIcon(pathUtf8, safeViewBox, safeStroke, pw, ph, out WebGpuGlyphMetrics metrics))
        {
            entry = new WebGpuGlyphEntry
            {
                Active = true,
                TexX = 0,
                TexY = 0,
                WidthPx = (ushort)pw,
                HeightPx = (ushort)ph,
                AdvancePx = pw,
                AscentPx = ph,
                Generation = _glyphGeneration,
                LastUsedFrame = currentFrame,
                Flags = WebGpuGlyphFlags.Icon,
            };
            return true;
        }

        _totalRasterizations++;
        atlasGenerationChanged = UpdateAtlasState(isColorEmoji: false, in metrics);
        entry = StoreEntry(in key, in metrics, WebGpuGlyphFlags.Icon, currentFrame);
        return true;
    }

    /// <summary>Computes normalized UVs for <paramref name="entry"/> using the live shelf dimensions.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ComputeUv(in WebGpuGlyphEntry entry, out float u0, out float v0, out float u1, out float v1)
    {
        float invW = 1f / MathF.Max(1f, entry.IsColorEmoji ? _emojiAtlasWidthPx : _glyphAtlasWidthPx);
        float invH = 1f / MathF.Max(1f, entry.IsColorEmoji ? _emojiAtlasHeightPx : _glyphAtlasHeightPx);
        u0 = entry.TexX * invW;
        v0 = entry.TexY * invH;
        u1 = (entry.TexX + entry.WidthPx) * invW;
        v1 = (entry.TexY + entry.HeightPx) * invH;
    }

    /// <summary>Clears all cached entries and resets atlas dimensions/generations to initial defaults (e.g., on device loss or disposal).</summary>
    public void Clear()
    {
        Array.Fill(_buckets, -1);
        Array.Fill(_slotNext, -1);
        Array.Clear(_slots);
        _freeTop = 0;
        _nextUnusedSlot = 0;
        _count = 0;
        _glyphAtlasWidthPx = _options.EffectiveInitialGlyphDim;
        _glyphAtlasHeightPx = _options.EffectiveInitialGlyphDim;
        _emojiAtlasWidthPx = _options.EffectiveInitialEmojiDim;
        _emojiAtlasHeightPx = _options.EffectiveInitialEmojiDim;
        _glyphGeneration = 1u;
        _emojiGeneration = 1u;
    }

    private bool UpdateAtlasState(bool isColorEmoji, in WebGpuGlyphMetrics metrics)
    {
        float aw = metrics.AtlasWidthPx > 0f ? metrics.AtlasWidthPx : (isColorEmoji ? _emojiAtlasWidthPx : _glyphAtlasWidthPx);
        float ah = metrics.AtlasHeightPx > 0f ? metrics.AtlasHeightPx : (isColorEmoji ? _emojiAtlasHeightPx : _glyphAtlasHeightPx);
        uint gen = metrics.Generation > 0u ? metrics.Generation : (isColorEmoji ? _emojiGeneration : _glyphGeneration);

        if (isColorEmoji)
        {
            bool dimChanged = aw != _emojiAtlasWidthPx || ah != _emojiAtlasHeightPx;
            _emojiAtlasWidthPx = aw;
            _emojiAtlasHeightPx = ah;
            if (gen != _emojiGeneration)
            {
                InvalidateByAtlas(isColorEmoji: true, oldGeneration: _emojiGeneration);
                _emojiGeneration = gen;
                return true;
            }

            return dimChanged;
        }

        bool glyphDimChanged = aw != _glyphAtlasWidthPx || ah != _glyphAtlasHeightPx;
        _glyphAtlasWidthPx = aw;
        _glyphAtlasHeightPx = ah;
        if (gen != _glyphGeneration)
        {
            InvalidateByAtlas(isColorEmoji: false, oldGeneration: _glyphGeneration);
            _glyphGeneration = gen;
            return true;
        }

        return glyphDimChanged;
    }

    private void InvalidateByAtlas(bool isColorEmoji, uint oldGeneration)
    {
        for (int i = 0; i < _nextUnusedSlot; i++)
        {
            ref WebGpuGlyphEntry slot = ref _slots[i];
            if (slot.Active && slot.IsColorEmoji == isColorEmoji && slot.Generation == oldGeneration)
            {
                UnlinkSlot(i, in slot.Key);
                slot = default;
                _freeList[_freeTop++] = i;
                _count--;
            }
        }
    }

    private WebGpuGlyphEntry StoreEntry(
        in WebGpuGlyphKey key,
        in WebGpuGlyphMetrics metrics,
        WebGpuGlyphFlags flags,
        uint currentFrame)
    {
        uint gen = metrics.Generation > 0u
            ? metrics.Generation
            : ((flags & WebGpuGlyphFlags.ColorEmoji) != 0 ? _emojiGeneration : _glyphGeneration);

        var entry = new WebGpuGlyphEntry
        {
            Key = key,
            Active = true,
            TexX = metrics.TexX,
            TexY = metrics.TexY,
            WidthPx = metrics.WidthPx,
            HeightPx = metrics.HeightPx,
            BearingX = metrics.BearingX,
            BearingY = metrics.BearingY,
            AdvancePx = metrics.AdvancePx,
            AscentPx = metrics.AscentPx,
            DescentPx = metrics.DescentPx,
            Generation = gen,
            LastUsedFrame = currentFrame,
            Flags = flags,
        };

        int existingIdx = FindSlotIndex(in key);
        if (existingIdx >= 0)
        {
            _slots[existingIdx] = entry;
            return entry;
        }

        int targetSlot;
        if (_freeTop > 0)
        {
            targetSlot = _freeList[--_freeTop];
            _count++;
        }
        else if (_nextUnusedSlot < _slots.Length)
        {
            targetSlot = _nextUnusedSlot++;
            _count++;
        }
        else
        {
            targetSlot = EvictLruSlot(currentFrame);
        }

        _slots[targetSlot] = entry;
        LinkSlot(targetSlot, in key);
        return entry;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int FindSlotIndex(in WebGpuGlyphKey key)
    {
        int idx = _buckets[key.GetHashCode() & _bucketMask];
        while (idx >= 0)
        {
            if (_slots[idx].Key.Equals(key))
            {
                return idx;
            }

            idx = _slotNext[idx];
        }

        return -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void LinkSlot(int slotIdx, in WebGpuGlyphKey key)
    {
        int bucket = key.GetHashCode() & _bucketMask;
        _slotNext[slotIdx] = _buckets[bucket];
        _buckets[bucket] = slotIdx;
    }

    private void UnlinkSlot(int slotIdx, in WebGpuGlyphKey key)
    {
        int bucket = key.GetHashCode() & _bucketMask;
        int cur = _buckets[bucket];
        int prev = -1;
        while (cur >= 0)
        {
            if (cur == slotIdx)
            {
                if (prev < 0)
                {
                    _buckets[bucket] = _slotNext[cur];
                }
                else
                {
                    _slotNext[prev] = _slotNext[cur];
                }

                _slotNext[cur] = -1;
                return;
            }

            prev = cur;
            cur = _slotNext[cur];
        }
    }

    private int EvictLruSlot(uint currentFrame)
    {
        int oldestCold = -1;
        uint oldestColdFrame = uint.MaxValue;
        int oldestAny = 0;
        uint oldestAnyFrame = uint.MaxValue;

        for (int i = 0; i < _nextUnusedSlot; i++)
        {
            ref readonly WebGpuGlyphEntry s = ref _slots[i];
            if (!s.Active) continue;
            if (s.LastUsedFrame < oldestAnyFrame)
            {
                oldestAnyFrame = s.LastUsedFrame;
                oldestAny = i;
            }

            if (s.LastUsedFrame != currentFrame && s.LastUsedFrame < oldestColdFrame)
            {
                oldestColdFrame = s.LastUsedFrame;
                oldestCold = i;
            }
        }

        int victim = oldestCold >= 0 ? oldestCold : oldestAny;
        if (_slots[victim].Active)
        {
            UnlinkSlot(victim, in _slots[victim].Key);
            _slots[victim] = default;
        }

        return victim;
    }

    private WebGpuGlyphEntry CreateFallbackMetrics(
        int utf8ByteLen,
        float fontSizePt,
        float dpiScale,
        WebGpuGlyphFlags flags,
        uint currentFrame)
    {
        float adv = MathF.Max(fontSizePt * 0.35f, utf8ByteLen * fontSizePt * 0.56f);
        return new WebGpuGlyphEntry
        {
            Active = true,
            TexX = 0,
            TexY = 0,
            WidthPx = (ushort)Math.Clamp((int)MathF.Ceiling(adv * dpiScale), 1, 1024),
            HeightPx = (ushort)Math.Clamp((int)MathF.Ceiling(fontSizePt * 1.2f * dpiScale), 1, 1024),
            BearingX = 0f,
            BearingY = fontSizePt * 0.85f * dpiScale,
            AdvancePx = adv,
            AscentPx = fontSizePt * 0.85f,
            DescentPx = fontSizePt * 0.25f,
            Generation = (flags & WebGpuGlyphFlags.ColorEmoji) != 0 ? _emojiGeneration : _glyphGeneration,
            LastUsedFrame = currentFrame,
            Flags = flags,
        };
    }
}
