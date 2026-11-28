using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Zero-GC, non-boxing deterministic key mixer used by <c>Ravia.Compiler</c> generated code to
/// combine compile-time element keys with <c>@key</c> values or loop indices.
/// </summary>
/// <remarks>
/// Always remaps a computed hash of <c>0</c> to <c>1</c> so valid element keys never collide with
/// the <c>0</c> sentinel used by <see cref="InteractionSnapshot"/>.
/// </remarks>
public static class RaviaKeys
{
    private const uint FnvOffsetBasis = 2166136261u;
    private const uint FnvPrime = 16777619u;

    /// <summary>Mixes <paramref name="baseKey"/> with an unsigned 32-bit key.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, uint key) => EnsureNonZero(MixUInt32(MixUInt32(FnvOffsetBasis, baseKey), key));

    /// <summary>Mixes <paramref name="baseKey"/> with a signed 32-bit key or loop index.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, int key) => Combine(baseKey, unchecked((uint)key));

    /// <summary>Mixes <paramref name="baseKey"/> with a 64-bit unsigned key.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, ulong key)
    {
        uint h = MixUInt32(FnvOffsetBasis, baseKey);
        h = MixUInt32(h, (uint)key);
        h = MixUInt32(h, (uint)(key >> 32));
        return EnsureNonZero(h);
    }

    /// <summary>Mixes <paramref name="baseKey"/> with a 64-bit signed key.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, long key) => Combine(baseKey, unchecked((ulong)key));

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="Guid"/> key without allocation.</summary>
    public static uint Combine(uint baseKey, Guid key)
    {
        Span<byte> bytes = stackalloc byte[16];
        _ = key.TryWriteBytes(bytes);
        return EnsureNonZero(MixBytes(MixUInt32(FnvOffsetBasis, baseKey), bytes));
    }

    /// <summary>Mixes <paramref name="baseKey"/> with a character span deterministically via FNV-1a.</summary>
    public static uint Combine(uint baseKey, ReadOnlySpan<char> key)
    {
        uint h = MixUInt32(FnvOffsetBasis, baseKey);
        return EnsureNonZero(MixBytes(h, MemoryMarshal.AsBytes(key)));
    }

    /// <summary>Mixes <paramref name="baseKey"/> with a nullable string deterministically via FNV-1a.</summary>
    public static uint Combine(uint baseKey, string? key) =>
        key is null ? EnsureNonZero(MixUInt32(FnvOffsetBasis, baseKey)) : Combine(baseKey, key.AsSpan());

    /// <summary>
    /// Mixes <paramref name="baseKey"/> with an arbitrary key (including nullable value or reference
    /// types) via <see cref="EqualityComparer{T}.Default"/> without boxing value types.
    /// </summary>
    public static uint Combine<T>(uint baseKey, T? key)
    {
        if (key is null)
        {
            return EnsureNonZero(MixUInt32(FnvOffsetBasis, baseKey));
        }

        int hash = EqualityComparer<T>.Default.GetHashCode(key);
        return Combine(baseKey, unchecked((uint)hash));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint MixUInt32(uint hash, uint value)
    {
        unchecked
        {
            hash ^= value & 0xFFu;
            hash *= FnvPrime;
            hash ^= (value >> 8) & 0xFFu;
            hash *= FnvPrime;
            hash ^= (value >> 16) & 0xFFu;
            hash *= FnvPrime;
            hash ^= (value >> 24) & 0xFFu;
            hash *= FnvPrime;
            return hash;
        }
    }

    private static uint MixBytes(uint hash, ReadOnlySpan<byte> bytes)
    {
        unchecked
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                hash ^= bytes[i];
                hash *= FnvPrime;
            }

            return hash;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint EnsureNonZero(uint value) => value == 0u ? 1u : value;
}
