namespace Ravia.Three;

/// <summary>
/// A decoded attribute's identity. Copy can replace storage without incrementing Version.
/// Weak storage keeps renderer slots and prepared trees from extending asset lifetimes.
/// </summary>
internal readonly struct AttributeStamp
{
    private readonly WeakReference<Array>? _storage;
    private readonly int _id;
    private readonly int _version;
    private readonly int _size;
    private readonly int _stride;
    private readonly bool _normalized;

    internal bool Present => _storage is not null;

    private AttributeStamp(BufferAttribute attr, WeakReference<Array> storage)
    {
        _storage = storage;
        _id = attr.Id;
        _version = attr.Version;
        _size = attr.ItemSize;
        _stride = (attr as InterleavedBufferAttribute)?.Data.Stride ?? 0;
        _normalized = attr.Normalized;
    }

    private static Array Storage(BufferAttribute a) => a switch
    {
        Float32BufferAttribute f => f.Array,
        Uint16BufferAttribute u => u.Array,
        Uint32BufferAttribute u => u.Array,
        InterleavedBufferAttribute i => i.Array,
        _ => throw new ArgumentException("Unsupported buffer type.", nameof(a)),
    };

    // ID fixes the concrete type and offset. Storage, item size and stride fix Count.
    internal bool Matches(BufferAttribute? a) => a is null ? !Present :
        _id == a.Id && _version == a.Version && _size == a.ItemSize && _normalized == a.Normalized &&
        _stride == ((a as InterleavedBufferAttribute)?.Data.Stride ?? 0) &&
        _storage is not null && _storage.TryGetTarget(out Array? array) && ReferenceEquals(array, Storage(a));

    internal AttributeStamp Capture(BufferAttribute? a)
    {
        if (a is null) return default;
        Array storage = Storage(a);
        return new AttributeStamp(a, _storage is not null && _storage.TryGetTarget(out Array? previous) &&
            ReferenceEquals(previous, storage) ? _storage : new WeakReference<Array>(storage));
    }
}
