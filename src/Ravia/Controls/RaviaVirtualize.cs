using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-boxing collection count helpers emitted by <c>Ravia.Compiler</c> for
/// <c>&lt;Virtualize Items="..."&gt;</c> over arrays,
/// <see cref="List{T}"/>, <see cref="ReadOnlySpan{T}"/>, and <see cref="IReadOnlyList{T}"/>.
/// </summary>
public static class RaviaVirtualize
{
    /// <summary>Returns the element count of an array with zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Count<T>(T[]? items) => items is null ? 0 : items.Length;

    /// <summary>Returns the element count of a <see cref="List{T}"/> with zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Count<T>(List<T>? items) => items is null ? 0 : items.Count;

    /// <summary>Returns the element count of a <see cref="ReadOnlySpan{T}"/> with zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Count<T>(ReadOnlySpan<T> items) => items.Length;

    /// <summary>Returns the element count of a <see cref="Span{T}"/> with zero boxing.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Count<T>(Span<T> items) => items.Length;

    /// <summary>Returns the element count of an <see cref="IReadOnlyList{T}"/> without enumerator allocation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Count<T>(IReadOnlyList<T>? items) => items is null ? 0 : items.Count;
}
