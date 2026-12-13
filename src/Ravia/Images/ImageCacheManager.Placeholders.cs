using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

internal enum PlaceholderHashKind : byte
{
    None = 0,
    ThumbHash = 1,
    BlurHash = 2,
}

public sealed partial class ImageCacheManager
{
    /// <summary>Maximum number of decoded <c>ThumbHash</c> / <c>BlurHash</c> placeholders retained in the bounded LRU.</summary>
    public const int MaxPlaceholderEntries = 256;

    private readonly struct PlaceholderKey : IEquatable<PlaceholderKey>
    {
        public readonly PlaceholderHashKind Kind;
        public readonly string Hash;

        public PlaceholderKey(PlaceholderHashKind kind, string hash)
        {
            Kind = kind;
            Hash = hash;
        }

        public bool Equals(PlaceholderKey other) =>
            Kind == other.Kind &&
            string.Equals(Hash, other.Hash, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is PlaceholderKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine((byte)Kind, StringComparer.Ordinal.GetHashCode(Hash));
    }

    private struct PlaceholderEntry
    {
        public ImageHandle Handle;
        public uint LastAccessedFrame;
        public float AspectRatio;
        public bool Failed;
    }

    // Pre-sized dictionaries paired with evict-before-insert guarantee 0 B GC resize in steady state.
    private readonly Dictionary<PlaceholderKey, PlaceholderEntry> _placeholders = new(MaxPlaceholderEntries);
    private readonly Dictionary<ImageHandle, PlaceholderKey> _placeholderHandleToKey = new(MaxPlaceholderEntries);

    /// <summary>Current number of entries (live handles + syntax-negative entries) in the bounded placeholder LRU.</summary>
    public int PlaceholderEntryCount => _placeholders.Count;

    /// <summary>
    /// Resolves a cached placeholder texture handle or decodes and stages <paramref name="thumbHash"/>
    /// (preferred) / <paramref name="blurHash"/> directly from a <c>stackalloc</c> RGBA8 buffer (0 B steady-state GC).
    /// </summary>
    internal ImageHandle ResolveOrDecodePlaceholder(
        string? thumbHash,
        string? blurHash,
        uint currentFrame,
        out float thumbHashAspectRatio)
    {
        thumbHashAspectRatio = 0f;
        if (_disposed)
        {
            return ImageHandle.None;
        }

        if (!string.IsNullOrEmpty(thumbHash) &&
            TryResolveSinglePlaceholder(
                PlaceholderHashKind.ThumbHash,
                thumbHash,
                currentFrame,
                out ImageHandle thumbHandle,
                out float aspectRatio))
        {
            thumbHashAspectRatio = aspectRatio;
            return thumbHandle;
        }

        if (!string.IsNullOrEmpty(blurHash) &&
            TryResolveSinglePlaceholder(
                PlaceholderHashKind.BlurHash,
                blurHash,
                currentFrame,
                out ImageHandle blurHandle,
                out _))
        {
            return blurHandle;
        }

        return ImageHandle.None;
    }

    /// <summary>
    /// Refreshes <c>LastAccessedFrame</c> for an active placeholder handle (e.g., during cross-fade or
    /// memoized subtree replay) and returns <c>true</c> iff the handle is still live in the placeholder cache.
    /// </summary>
    internal bool TouchPlaceholderHandle(ImageHandle handle, uint currentFrame)
    {
        if (_disposed || !handle.IsValid)
        {
            return false;
        }

        if (!_placeholderHandleToKey.TryGetValue(handle, out PlaceholderKey key))
        {
            return false;
        }

        ref PlaceholderEntry entry = ref CollectionsMarshal.GetValueRefOrNullRef(_placeholders, key);
        if (Unsafe.IsNullRef(ref entry) || entry.Failed || entry.Handle != handle)
        {
            return false;
        }

        entry.LastAccessedFrame = currentFrame;
        return true;
    }

    internal bool OnPlaceholderHandleEvicted(ImageHandle handle)
    {
        if (!handle.IsValid)
        {
            return false;
        }

        if (!_placeholderHandleToKey.Remove(handle, out PlaceholderKey key))
        {
            return false;
        }

        ref PlaceholderEntry entry = ref CollectionsMarshal.GetValueRefOrNullRef(_placeholders, key);
        if (!Unsafe.IsNullRef(ref entry) && entry.Handle == handle)
        {
            _placeholders.Remove(key);
        }

        return true;
    }

    private void DisposePlaceholders()
    {
        foreach (KeyValuePair<PlaceholderKey, PlaceholderEntry> kv in _placeholders)
        {
            if (kv.Value.Handle.IsValid)
            {
                _decoder.ReleaseImage(kv.Value.Handle);
            }
        }

        _placeholders.Clear();
        _placeholderHandleToKey.Clear();
    }

    private bool TryResolveSinglePlaceholder(
        PlaceholderHashKind kind,
        string hash,
        uint currentFrame,
        out ImageHandle handle,
        out float aspectRatio)
    {
        handle = ImageHandle.None;
        aspectRatio = 0f;

        var key = new PlaceholderKey(kind, hash);
        ref PlaceholderEntry existing = ref CollectionsMarshal.GetValueRefOrNullRef(_placeholders, key);
        if (!Unsafe.IsNullRef(ref existing))
        {
            existing.LastAccessedFrame = currentFrame;
            if (existing.Failed)
            {
                return false;
            }

            handle = existing.Handle;
            aspectRatio = kind == PlaceholderHashKind.ThumbHash ? existing.AspectRatio : 0f;
            return true;
        }

        Span<byte> rgba = stackalloc byte[ThumbHashDecoder.MaxRgbaBytes];
        int width;
        int height;
        bool decoded;
        if (kind == PlaceholderHashKind.ThumbHash)
        {
            decoded = ThumbHashDecoder.TryDecodeBase64(hash.AsSpan(), rgba, out width, out height, out aspectRatio);
        }
        else
        {
            width = BlurHashDecoder.DefaultWidth;
            height = BlurHashDecoder.DefaultHeight;
            decoded = BlurHashDecoder.TryDecode(hash.AsSpan(), width, height, rgba);
        }

        if (!decoded)
        {
            // Syntax-only negative cache: never evict currentFrame entries; evict older entries before insert (0 B resize).
            if (_placeholders.Count < MaxPlaceholderEntries || TryEvictOldestPlaceholder(currentFrame))
            {
                _placeholders[key] = new PlaceholderEntry
                {
                    Handle = ImageHandle.None,
                    LastAccessedFrame = currentFrame,
                    AspectRatio = 0f,
                    Failed = true,
                };
            }

            return false;
        }

        // Never evict entries touched on currentFrame: if all 256 slots are active this frame,
        // fall back gracefully to solid Placeholder background while still returning ThumbHash aspect ratio.
        if (_placeholders.Count >= MaxPlaceholderEntries && !TryEvictOldestPlaceholder(currentFrame))
        {
            return true;
        }

        int byteCount = width * height * 4;
        if (!_decoder.TryStageRawRgba8OnUiThread(rgba[..byteCount], (uint)width, (uint)height, out ImageHandle staged) ||
            !staged.IsValid)
        {
            // Transient/backend staging rejection must NOT poison the negative cache.
            return true;
        }

        _placeholders[key] = new PlaceholderEntry
        {
            Handle = staged,
            LastAccessedFrame = currentFrame,
            AspectRatio = aspectRatio,
            Failed = false,
        };
        _placeholderHandleToKey[staged] = key;
        handle = staged;
        return true;
    }

    private bool TryEvictOldestPlaceholder(uint currentFrame)
    {
        bool found = false;
        PlaceholderKey oldestKey = default;
        ImageHandle oldestHandle = ImageHandle.None;
        uint oldestFrame = uint.MaxValue;

        foreach (KeyValuePair<PlaceholderKey, PlaceholderEntry> kv in _placeholders)
        {
            if (kv.Value.LastAccessedFrame == currentFrame)
            {
                continue;
            }

            if (!found || kv.Value.LastAccessedFrame < oldestFrame)
            {
                found = true;
                oldestKey = kv.Key;
                oldestHandle = kv.Value.Handle;
                oldestFrame = kv.Value.LastAccessedFrame;
            }
        }

        if (!found)
        {
            return false;
        }

        _placeholders.Remove(oldestKey);
        if (oldestHandle.IsValid)
        {
            _placeholderHandleToKey.Remove(oldestHandle);
            _decoder.ReleaseImage(oldestHandle);
        }

        return true;
    }
}
