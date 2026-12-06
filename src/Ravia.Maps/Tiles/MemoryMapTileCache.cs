namespace Ravia.Maps;

/// <summary>
/// Bounded thread-safe in-memory LRU tile cache backed by unmanaged <see cref="UnmanagedByteBuffer"/>
/// storage (zero managed LOH arrays), ideal for unit tests and pre-warmed offscreen exports.
/// </summary>
public sealed class MemoryMapTileCache : IMapTileCache, IDisposable
{
    private readonly record struct EntryKey(string Namespace, MapTileKey Tile);

    private sealed class CachedEntry
    {
        public required UnmanagedByteBuffer Buffer;
        public long LastTick;
    }

    private readonly long _maxBytes;
    private readonly Lock _lock = new();
    private readonly Dictionary<EntryKey, CachedEntry> _entries = new(64);
    private long _totalBytes;
    private long _tick;
    private bool _disposed;

    /// <summary>Creates a bounded in-memory LRU tile cache capped at <paramref name="maxBytes"/> (default <c>32 MiB</c>).</summary>
    public MemoryMapTileCache(long maxBytes = 32L * 1024 * 1024)
    {
        _maxBytes = Math.Max(64 * 1024L, maxBytes);
    }

    /// <summary>Current total unmanaged bytes held across cached tiles.</summary>
    public long TotalBytes
    {
        get
        {
            lock (_lock)
            {
                return _totalBytes;
            }
        }
    }

    /// <summary>Number of tiles currently cached.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<UnmanagedByteBuffer?> TryReadAsync(string cacheNamespace, MapTileKey key, int maxBytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask<UnmanagedByteBuffer?>(TryReadSync(cacheNamespace, key, maxBytes));
    }

    /// <inheritdoc />
    public UnmanagedByteBuffer? TryReadSync(string cacheNamespace, MapTileKey key, int maxBytes)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return null;
            }

            var lookup = new EntryKey(cacheNamespace ?? string.Empty, key);
            if (!_entries.TryGetValue(lookup, out CachedEntry? entry))
            {
                return null;
            }

            if (entry.Buffer.Length <= 0 || entry.Buffer.Length > maxBytes)
            {
                return null;
            }

            entry.LastTick = ++_tick;
            var copy = new UnmanagedByteBuffer(entry.Buffer.Length);
            if (!copy.TryAppend(entry.Buffer.WrittenSpan, maxBytes))
            {
                copy.Dispose();
                return null;
            }

            return copy;
        }
    }

    /// <inheritdoc />
    public void TryWrite(string cacheNamespace, MapTileKey key, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || data.Length > _maxBytes)
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var lookup = new EntryKey(cacheNamespace ?? string.Empty, key);
            if (_entries.Remove(lookup, out CachedEntry? existing))
            {
                _totalBytes -= existing.Buffer.Length;
                existing.Buffer.Dispose();
            }

            EvictToFit(data.Length);

            var copy = new UnmanagedByteBuffer(data.Length);
            if (!copy.TryAppend(data, (int)Math.Min(_maxBytes, int.MaxValue)))
            {
                copy.Dispose();
                return;
            }

            _entries[lookup] = new CachedEntry
            {
                Buffer = copy,
                LastTick = ++_tick,
            };
            _totalBytes += copy.Length;
        }
    }

    /// <summary>Clears all cached tile buffers and frees unmanaged memory immediately.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            foreach (KeyValuePair<EntryKey, CachedEntry> kv in _entries)
            {
                kv.Value.Buffer.Dispose();
            }

            _entries.Clear();
            _totalBytes = 0;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (KeyValuePair<EntryKey, CachedEntry> kv in _entries)
            {
                kv.Value.Buffer.Dispose();
            }

            _entries.Clear();
            _totalBytes = 0;
        }
    }

    private void EvictToFit(long incomingBytes)
    {
        while (_totalBytes + incomingBytes > _maxBytes && _entries.Count > 0)
        {
            EntryKey oldestKey = default;
            CachedEntry? oldest = null;
            foreach (KeyValuePair<EntryKey, CachedEntry> kv in _entries)
            {
                if (oldest is null || kv.Value.LastTick < oldest.LastTick)
                {
                    oldest = kv.Value;
                    oldestKey = kv.Key;
                }
            }

            if (oldest is null)
            {
                break;
            }

            _entries.Remove(oldestKey);
            _totalBytes -= oldest.Buffer.Length;
            oldest.Buffer.Dispose();
        }
    }
}
