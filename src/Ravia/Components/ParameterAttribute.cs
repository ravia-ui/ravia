using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Marks a property on a <see cref="RaviaComponent"/> as a component parameter bound by parent
/// <c>.razor</c> markup.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class ParameterAttribute : Attribute
{
}

/// <summary>
/// Zero-GC, non-boxing parameter equality helper called by <c>Ravia.Compiler</c> generated code
/// to detect when child component parameters have changed.
/// </summary>
public static class RaviaParameterComparer
{
    /// <summary>
    /// Captures <paramref name="current"/> into a zero-GC <see cref="ParameterSlot{T}"/> whose
    /// <typeparamref name="T"/> is locked strictly to the parameter property's declared type, allowing
    /// integer constant conversions (<c>byte</c>, <c>short</c>, <c>ushort</c>, <c>uint</c>,
    /// <c>ulong</c>), target-typed expressions (<c>null</c>, <c>default</c>, <c>new()</c>,
    /// <c>[...]</c>), and user-defined implicit conversions on <see cref="ParameterSlot{T}.HasChanged"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ParameterSlot<T> For<T>(T current) => new(current);

    /// <summary>
    /// Returns <c>true</c> when <paramref name="next"/> differs from <paramref name="current"/>
    /// using <see cref="EqualityComparer{T}.Default"/> without boxing value types.
    /// </summary>
    public static bool HasChanged<T>(T current, T next) =>
        !EqualityComparer<T>.Default.Equals(current, next);

    /// <summary>
    /// Evaluates <paramref name="next"/> once with <typeparamref name="T"/> inferred from
    /// <paramref name="current"/> and outputs the assigned value when changed.
    /// </summary>
    public static bool HasChanged<T>(T current, T next, out T assigned)
    {
        assigned = next;
        return !EqualityComparer<T>.Default.Equals(current, next);
    }

    /// <summary>Zero-GC, non-boxing parameter comparison carrier locked to <typeparamref name="T"/>.</summary>
    public readonly struct ParameterSlot<T>
    {
        private readonly T _current;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ParameterSlot(T current) => _current = current;

        /// <summary>
        /// Evaluates <paramref name="next"/> once, outputs it via <paramref name="assigned"/>, and
        /// returns <c>true</c> when it differs from the captured current parameter value.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasChanged(T next, out T assigned)
        {
            assigned = next;
            return !EqualityComparer<T>.Default.Equals(_current, next);
        }
    }
}
