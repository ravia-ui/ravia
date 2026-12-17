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

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="bool"/> key without boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, bool key) => Combine(baseKey, key ? 1u : 0u);

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="byte"/> key without boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, byte key) => Combine(baseKey, (uint)key);

    /// <summary>Mixes <paramref name="baseKey"/> with an <see cref="sbyte"/> key without boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, sbyte key) => Combine(baseKey, unchecked((uint)key));

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="short"/> key without boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, short key) => Combine(baseKey, unchecked((uint)key));

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="ushort"/> key without boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, ushort key) => Combine(baseKey, (uint)key);

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="char"/> key without boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, char key) => Combine(baseKey, (uint)key);

    /// <summary>Mixes <paramref name="baseKey"/> with a canonicalized <see cref="float"/> key (<c>-0f == +0f</c>, canonical <c>NaN</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, float key)
    {
        float canonical = key == 0f ? 0f : (float.IsNaN(key) ? float.NaN : key);
        return Combine(baseKey, BitConverter.SingleToUInt32Bits(canonical));
    }

    /// <summary>Mixes <paramref name="baseKey"/> with a canonicalized <see cref="double"/> key (<c>-0d == +0d</c>, canonical <c>NaN</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, double key)
    {
        double canonical = key == 0d ? 0d : (double.IsNaN(key) ? double.NaN : key);
        return Combine(baseKey, BitConverter.DoubleToUInt64Bits(canonical));
    }

    /// <summary>Mixes <paramref name="baseKey"/> with a canonical <see cref="decimal"/> key (<c>1.0m == 1.00m</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, decimal key) => Combine(baseKey, unchecked((uint)key.GetHashCode()));

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="DateTime"/> key using canonical <see cref="DateTime.Ticks"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, DateTime key) => Combine(baseKey, unchecked((ulong)key.Ticks));

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="DateTimeOffset"/> key using canonical <see cref="DateTimeOffset.UtcTicks"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, DateTimeOffset key) => Combine(baseKey, unchecked((ulong)key.UtcTicks));

    /// <summary>Mixes <paramref name="baseKey"/> with a <see cref="TimeSpan"/> key using <see cref="TimeSpan.Ticks"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine(uint baseKey, TimeSpan key) => Combine(baseKey, unchecked((ulong)key.Ticks));

    /// <summary>Mixes <paramref name="baseKey"/> with a nullable value-type key without hashing <see cref="Nullable{T}"/> padding bytes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Combine<T>(uint baseKey, T? key)
        where T : struct =>
        key.HasValue ? Combine(baseKey, key.Value) : EnsureNonZero(MixUInt32(FnvOffsetBasis, baseKey));

    /// <summary>
    /// Mixes <paramref name="baseKey"/> with an arbitrary key (including enums, primitives, or reference
    /// types) without boxing built-in primitives/enums or hashing arbitrary struct padding bytes.
    /// </summary>
    public static uint Combine<T>(uint baseKey, T? key)
    {
        if (!typeof(T).IsValueType)
        {
            return key is null
                ? EnsureNonZero(MixUInt32(FnvOffsetBasis, baseKey))
                : Combine(baseKey, unchecked((uint)key.GetHashCode()));
        }

        if (typeof(T) == typeof(int)) return Combine(baseKey, Unsafe.As<T, int>(ref key!));
        if (typeof(T) == typeof(uint)) return Combine(baseKey, Unsafe.As<T, uint>(ref key!));
        if (typeof(T) == typeof(long)) return Combine(baseKey, Unsafe.As<T, long>(ref key!));
        if (typeof(T) == typeof(ulong)) return Combine(baseKey, Unsafe.As<T, ulong>(ref key!));
        if (typeof(T) == typeof(Guid)) return Combine(baseKey, Unsafe.As<T, Guid>(ref key!));
        if (typeof(T) == typeof(bool)) return Combine(baseKey, Unsafe.As<T, bool>(ref key!));
        if (typeof(T) == typeof(byte)) return Combine(baseKey, Unsafe.As<T, byte>(ref key!));
        if (typeof(T) == typeof(sbyte)) return Combine(baseKey, Unsafe.As<T, sbyte>(ref key!));
        if (typeof(T) == typeof(short)) return Combine(baseKey, Unsafe.As<T, short>(ref key!));
        if (typeof(T) == typeof(ushort)) return Combine(baseKey, Unsafe.As<T, ushort>(ref key!));
        if (typeof(T) == typeof(char)) return Combine(baseKey, Unsafe.As<T, char>(ref key!));
        if (typeof(T) == typeof(float)) return Combine(baseKey, Unsafe.As<T, float>(ref key!));
        if (typeof(T) == typeof(double)) return Combine(baseKey, Unsafe.As<T, double>(ref key!));
        if (typeof(T) == typeof(decimal)) return Combine(baseKey, Unsafe.As<T, decimal>(ref key!));
        if (typeof(T) == typeof(DateTime)) return Combine(baseKey, Unsafe.As<T, DateTime>(ref key!));
        if (typeof(T) == typeof(DateTimeOffset)) return Combine(baseKey, Unsafe.As<T, DateTimeOffset>(ref key!));
        if (typeof(T) == typeof(TimeSpan)) return Combine(baseKey, Unsafe.As<T, TimeSpan>(ref key!));

        if (typeof(T).IsEnum)
        {
            ReadOnlySpan<byte> bytes = MemoryMarshal.CreateReadOnlySpan(
                ref Unsafe.As<T, byte>(ref key!),
                Unsafe.SizeOf<T>());
            return EnsureNonZero(MixBytes(MixUInt32(FnvOffsetBasis, baseKey), bytes));
        }

        if (key is null)
        {
            return EnsureNonZero(MixUInt32(FnvOffsetBasis, baseKey));
        }

        int hash = EqualityComparer<T>.Default.GetHashCode(key);
        return Combine(baseKey, unchecked((uint)hash));
    }

    /// <summary>Converts an explicit <c>@key</c> unsigned integer to a user key without hashing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ToUserKey(uint key) => key;

    /// <summary>Converts an explicit <c>@key</c> signed integer to a user key without hashing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ToUserKey(int key) => unchecked((uint)key);

    /// <summary>Converts an explicit <c>@key</c> 64-bit unsigned integer to a deterministic non-zero user key.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ToUserKey(ulong key) => Combine(0u, key);

    /// <summary>Converts an explicit <c>@key</c> 64-bit signed integer to a deterministic non-zero user key.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ToUserKey(long key) => Combine(0u, key);

    /// <summary>Converts an explicit <c>@key</c> <see cref="Guid"/> to a deterministic non-zero user key.</summary>
    public static uint ToUserKey(Guid key) => Combine(0u, key);

    /// <summary>Converts an explicit <c>@key</c> span to a deterministic non-zero user key.</summary>
    public static uint ToUserKey(ReadOnlySpan<char> key) => Combine(0u, key);

    /// <summary>Converts an explicit <c>@key</c> string to a deterministic non-zero user key.</summary>
    public static uint ToUserKey(string? key) => Combine(0u, key);

    /// <summary>Converts a nullable value-type explicit <c>@key</c> to a deterministic non-zero user key without hashing padding bytes.</summary>
    public static uint ToUserKey<T>(T? key)
        where T : struct =>
        Combine(0u, key);

    /// <summary>Converts an arbitrary explicit <c>@key</c> value to a deterministic non-zero user key without boxing.</summary>
    public static uint ToUserKey<T>(T? key) => Combine(0u, key);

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
