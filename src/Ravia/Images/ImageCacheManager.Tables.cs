using System.Diagnostics.CodeAnalysis;

namespace Ravia;

public sealed partial class ImageCacheManager
{
    /// <summary>
    /// Zero-boxing flat table for <see cref="CacheKey"/> -> <see cref="CacheEntry"/> avoiding
    /// <see cref="EqualityComparer{T}.Default"/> boxing on Mono WASM interpreter.
    /// </summary>
    private sealed class CacheEntryMap
    {
        private CacheKey[] _keys;
        private CacheEntry[] _values;
        private int _count;

        public CacheEntryMap(int capacity)
        {
            int cap = Math.Max(capacity, 8);
            _keys = new CacheKey[cap];
            _values = new CacheEntry[cap];
        }

        public int Count => _count;

        public CacheEntry this[CacheKey key]
        {
            set
            {
                for (int i = 0; i < _count; i++)
                {
                    if (_keys[i].Equals(key))
                    {
                        _values[i] = value;
                        return;
                    }
                }

                if (_count == _keys.Length)
                {
                    int next = _keys.Length * 2;
                    Array.Resize(ref _keys, next);
                    Array.Resize(ref _values, next);
                }

                _keys[_count] = key;
                _values[_count] = value;
                _count++;
            }
        }

        public bool TryGetValue(CacheKey key, [NotNullWhen(true)] out CacheEntry? value)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_keys[i].Equals(key))
                {
                    value = _values[i];
                    return true;
                }
            }

            value = null;
            return false;
        }

        public bool Remove(CacheKey key) => Remove(key, out _);

        public bool Remove(CacheKey key, [NotNullWhen(true)] out CacheEntry? value)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_keys[i].Equals(key))
                {
                    value = _values[i];
                    int last = _count - 1;
                    if (i != last)
                    {
                        _keys[i] = _keys[last];
                        _values[i] = _values[last];
                    }

                    _keys[last] = default;
                    _values[last] = null!;
                    _count = last;
                    return true;
                }
            }

            value = null;
            return false;
        }

        public Enumerator GetEnumerator() => new(this);

        public struct Enumerator
        {
            private readonly CacheEntryMap _map;
            private int _index;

            internal Enumerator(CacheEntryMap map)
            {
                _map = map;
                _index = -1;
            }

            public KeyValuePair<CacheKey, CacheEntry> Current =>
                new(_map._keys[_index], _map._values[_index]);

            public bool MoveNext()
            {
                int next = _index + 1;
                if (next < _map._count)
                {
                    _index = next;
                    return true;
                }

                return false;
            }
        }
    }

    /// <summary>Zero-boxing table for <see cref="ImageHandle"/> -> <see cref="CacheKey"/>.</summary>
    private sealed class HandleKeyMap
    {
        private ulong[] _handleKeys;
        private CacheKey[] _keys;
        private int _count;

        public HandleKeyMap(int capacity)
        {
            int cap = Math.Max(capacity, 8);
            _handleKeys = new ulong[cap];
            _keys = new CacheKey[cap];
        }

        public int Count => _count;

        private static ulong PackHandle(ImageHandle handle) =>
            ((ulong)handle.Generation << 32) | handle.Id;

        public CacheKey this[ImageHandle handle]
        {
            set
            {
                ulong packed = PackHandle(handle);
                for (int i = 0; i < _count; i++)
                {
                    if (_handleKeys[i] == packed)
                    {
                        _keys[i] = value;
                        return;
                    }
                }

                if (_count == _handleKeys.Length)
                {
                    int next = _handleKeys.Length * 2;
                    Array.Resize(ref _handleKeys, next);
                    Array.Resize(ref _keys, next);
                }

                _handleKeys[_count] = packed;
                _keys[_count] = value;
                _count++;
            }
        }

        public bool ContainsKey(ImageHandle handle)
        {
            ulong packed = PackHandle(handle);
            for (int i = 0; i < _count; i++)
            {
                if (_handleKeys[i] == packed)
                {
                    return true;
                }
            }

            return false;
        }

        public bool Remove(ImageHandle handle) => Remove(handle, out _);

        public bool Remove(ImageHandle handle, out CacheKey key)
        {
            ulong packed = PackHandle(handle);
            for (int i = 0; i < _count; i++)
            {
                if (_handleKeys[i] == packed)
                {
                    key = _keys[i];
                    int last = _count - 1;
                    if (i != last)
                    {
                        _handleKeys[i] = _handleKeys[last];
                        _keys[i] = _keys[last];
                    }

                    _handleKeys[last] = 0UL;
                    _keys[last] = default;
                    _count = last;
                    return true;
                }
            }

            key = default;
            return false;
        }
    }

    /// <summary>Zero-boxing table for <see cref="NaturalSizeKey"/> -> <see cref="DecodedImageMetadata"/>.</summary>
    private sealed class NaturalSizeMap
    {
        private NaturalSizeKey[] _keys;
        private DecodedImageMetadata[] _values;
        private int _count;

        public NaturalSizeMap(int capacity)
        {
            int cap = Math.Max(capacity, 8);
            _keys = new NaturalSizeKey[cap];
            _values = new DecodedImageMetadata[cap];
        }

        public int Count => _count;

        public DecodedImageMetadata this[NaturalSizeKey key]
        {
            set
            {
                for (int i = 0; i < _count; i++)
                {
                    if (_keys[i].Equals(key))
                    {
                        _values[i] = value;
                        return;
                    }
                }

                if (_count == _keys.Length)
                {
                    int next = _keys.Length * 2;
                    Array.Resize(ref _keys, next);
                    Array.Resize(ref _values, next);
                }

                _keys[_count] = key;
                _values[_count] = value;
                _count++;
            }
        }

        public bool TryGetValue(NaturalSizeKey key, out DecodedImageMetadata value)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_keys[i].Equals(key))
                {
                    value = _values[i];
                    return true;
                }
            }

            value = default;
            return false;
        }

        public void Clear()
        {
            Array.Clear(_keys, 0, _count);
            Array.Clear(_values, 0, _count);
            _count = 0;
        }
    }
}
