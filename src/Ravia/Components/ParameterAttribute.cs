using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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
    /// <summary>Zero-boxing by-ref equality predicate registered for reference-containing struct parameters.</summary>
    public delegate bool RaviaByRefEquality<T>(in T left, in T right);

    private static class RegisteredEquality<T>
    {
        public static RaviaByRefEquality<T>? Comparer;
    }

    /// <summary>
    /// Registers a concrete zero-boxing equality predicate for <typeparamref name="T"/> so value types
    /// containing references avoid <see cref="EqualityComparer{T}.Default"/> boxing on Mono WASM interpreter.
    /// </summary>
    public static void RegisterFastEquality<T>(RaviaByRefEquality<T> comparer)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        Volatile.Write(ref RegisteredEquality<T>.Comparer, comparer);
    }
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
    /// Captures a typed <see cref="RenderFragment{TContext}"/> parameter without invoking
    /// <see cref="EqualityComparer{T}.Default"/> (which boxes value-type structs on Mono WASM interpreter).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RenderFragmentParameterSlot<TContext> For<TContext>(RenderFragment<TContext> current) => new(current);

    /// <summary>
    /// Captures a nullable typed <see cref="RenderFragment{TContext}"/> parameter without invoking
    /// <see cref="EqualityComparer{T}.Default"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static NullableRenderFragmentParameterSlot<TContext> For<TContext>(RenderFragment<TContext>? current) => new(current);

    /// <summary>
    /// Captures a typed <see cref="RaviaCallback{TArg}"/> parameter without invoking
    /// <see cref="EqualityComparer{T}.Default"/> (which boxes value-type structs on Mono WASM interpreter).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RaviaCallbackParameterSlot<TArg> For<TArg>(RaviaCallback<TArg> current) => new(current);

    /// <summary>
    /// Captures a nullable typed <see cref="RaviaCallback{TArg}"/> parameter without invoking
    /// <see cref="EqualityComparer{T}.Default"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static NullableRaviaCallbackParameterSlot<TArg> For<TArg>(RaviaCallback<TArg>? current) => new(current);

    /// <summary>
    /// Returns <c>true</c> when <paramref name="next"/> differs from <paramref name="current"/>
    /// without boxing value types on CoreCLR, NativeAOT, or Mono WASM interpreter.
    /// </summary>
    public static bool HasChanged<T>(T current, T next) =>
        !ValuesEqual(in current, in next);

    /// <summary>
    /// Evaluates <paramref name="next"/> once with <typeparamref name="T"/> inferred from
    /// <paramref name="current"/> and outputs the assigned value when changed.
    /// </summary>
    public static bool HasChanged<T>(T current, T next, out T assigned)
    {
        assigned = next;
        return !ValuesEqual(in current, in next);
    }

    /// <summary>
    /// Zero-boxing equality check safe across CoreCLR, NativeAOT, and Mono WASM interpreter
    /// (where <see cref="EqualityComparer{T}.Default"/> boxes value types via gsharedvt).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool ValuesEqual<T>(in T left, in T right)
    {
        if (typeof(T) == typeof(int))
        {
            return Unsafe.As<T, int>(ref Unsafe.AsRef(in left)) == Unsafe.As<T, int>(ref Unsafe.AsRef(in right));
        }

        if (typeof(T) == typeof(bool))
        {
            return Unsafe.As<T, bool>(ref Unsafe.AsRef(in left)) == Unsafe.As<T, bool>(ref Unsafe.AsRef(in right));
        }

        if (typeof(T) == typeof(float))
        {
            return Unsafe.As<T, float>(ref Unsafe.AsRef(in left)).Equals(Unsafe.As<T, float>(ref Unsafe.AsRef(in right)));
        }

        if (typeof(T) == typeof(double))
        {
            return Unsafe.As<T, double>(ref Unsafe.AsRef(in left)).Equals(Unsafe.As<T, double>(ref Unsafe.AsRef(in right)));
        }

        if (typeof(T) == typeof(ViewportInfo))
        {
            return Unsafe.As<T, ViewportInfo>(ref Unsafe.AsRef(in left))
                .Equals(Unsafe.As<T, ViewportInfo>(ref Unsafe.AsRef(in right)));
        }

        if (typeof(T) == typeof(AccessibilityPreferences))
        {
            return Unsafe.As<T, AccessibilityPreferences>(ref Unsafe.AsRef(in left))
                .Equals(Unsafe.As<T, AccessibilityPreferences>(ref Unsafe.AsRef(in right)));
        }

        if (typeof(T) == typeof(RenderFragment))
        {
            return Unsafe.As<T, RenderFragment>(ref Unsafe.AsRef(in left))
                .Equals(Unsafe.As<T, RenderFragment>(ref Unsafe.AsRef(in right)));
        }

        if (typeof(T) == typeof(RenderFragment?))
        {
            RenderFragment? l = Unsafe.As<T, RenderFragment?>(ref Unsafe.AsRef(in left));
            RenderFragment? r = Unsafe.As<T, RenderFragment?>(ref Unsafe.AsRef(in right));
            return l.HasValue == r.HasValue && (!l.HasValue || l.GetValueOrDefault().Equals(r.GetValueOrDefault()));
        }

        if (typeof(T) == typeof(ImageSource))
        {
            return Unsafe.As<T, ImageSource>(ref Unsafe.AsRef(in left))
                .Equals(Unsafe.As<T, ImageSource>(ref Unsafe.AsRef(in right)));
        }

        if (typeof(T) == typeof(ImageSource?))
        {
            ImageSource? l = Unsafe.As<T, ImageSource?>(ref Unsafe.AsRef(in left));
            ImageSource? r = Unsafe.As<T, ImageSource?>(ref Unsafe.AsRef(in right));
            return l.HasValue == r.HasValue && (!l.HasValue || l.GetValueOrDefault().Equals(r.GetValueOrDefault()));
        }

        if (typeof(T) == typeof(RaviaCallback))
        {
            return Unsafe.As<T, RaviaCallback>(ref Unsafe.AsRef(in left))
                .Equals(Unsafe.As<T, RaviaCallback>(ref Unsafe.AsRef(in right)));
        }

        if (typeof(T) == typeof(RaviaCallback?))
        {
            RaviaCallback? l = Unsafe.As<T, RaviaCallback?>(ref Unsafe.AsRef(in left));
            RaviaCallback? r = Unsafe.As<T, RaviaCallback?>(ref Unsafe.AsRef(in right));
            return l.HasValue == r.HasValue && (!l.HasValue || l.GetValueOrDefault().Equals(r.GetValueOrDefault()));
        }

        if (!typeof(T).IsValueType)
        {
            return ReferenceEquals(left, right) || (left is not null && left.Equals(right));
        }

        if (!RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            ReadOnlySpan<byte> leftBytes = MemoryMarshal.CreateReadOnlySpan(
                ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in left)),
                Unsafe.SizeOf<T>());
            ReadOnlySpan<byte> rightBytes = MemoryMarshal.CreateReadOnlySpan(
                ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in right)),
                Unsafe.SizeOf<T>());
            if (leftBytes.SequenceEqual(rightBytes))
            {
                return true;
            }
        }

        RaviaByRefEquality<T>? registered = Volatile.Read(ref RegisteredEquality<T>.Comparer);
        if (registered is not null)
        {
            return registered(in left, in right);
        }

        return EqualityComparer<T>.Default.Equals(left, right);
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
            return !ValuesEqual(in _current, in next);
        }
    }

    /// <summary>Zero-GC parameter comparison carrier specialized for <see cref="RenderFragment{TContext}"/>.</summary>
    public readonly struct RenderFragmentParameterSlot<TContext>
    {
        private readonly RenderFragment<TContext> _current;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal RenderFragmentParameterSlot(RenderFragment<TContext> current) => _current = current;

        /// <summary>
        /// Evaluates <paramref name="next"/> once, outputs it via <paramref name="assigned"/>, and
        /// returns <c>true</c> when it differs from the captured current fragment.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasChanged(RenderFragment<TContext> next, out RenderFragment<TContext> assigned)
        {
            assigned = next;
            return !_current.Equals(next);
        }
    }

    /// <summary>Zero-GC parameter comparison carrier specialized for nullable <see cref="RenderFragment{TContext}"/>.</summary>
    public readonly struct NullableRenderFragmentParameterSlot<TContext>
    {
        private readonly RenderFragment<TContext>? _current;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal NullableRenderFragmentParameterSlot(RenderFragment<TContext>? current) => _current = current;

        /// <summary>
        /// Evaluates <paramref name="next"/> once, outputs it via <paramref name="assigned"/>, and
        /// returns <c>true</c> when it differs from the captured current nullable fragment.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasChanged(RenderFragment<TContext>? next, out RenderFragment<TContext>? assigned)
        {
            assigned = next;
            if (!_current.HasValue && !next.HasValue)
            {
                return false;
            }

            if (_current.HasValue != next.HasValue)
            {
                return true;
            }

            return !_current.GetValueOrDefault().Equals(next.GetValueOrDefault());
        }
    }

    /// <summary>Zero-GC parameter comparison carrier specialized for <see cref="RaviaCallback{TArg}"/>.</summary>
    public readonly struct RaviaCallbackParameterSlot<TArg>
    {
        private readonly RaviaCallback<TArg> _current;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal RaviaCallbackParameterSlot(RaviaCallback<TArg> current) => _current = current;

        /// <summary>
        /// Evaluates <paramref name="next"/> once, outputs it via <paramref name="assigned"/>, and
        /// returns <c>true</c> when it differs from the captured current callback.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasChanged(RaviaCallback<TArg> next, out RaviaCallback<TArg> assigned)
        {
            assigned = next;
            return !_current.Equals(next);
        }
    }

    /// <summary>Zero-GC parameter comparison carrier specialized for nullable <see cref="RaviaCallback{TArg}"/>.</summary>
    public readonly struct NullableRaviaCallbackParameterSlot<TArg>
    {
        private readonly RaviaCallback<TArg>? _current;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal NullableRaviaCallbackParameterSlot(RaviaCallback<TArg>? current) => _current = current;

        /// <summary>
        /// Evaluates <paramref name="next"/> once, outputs it via <paramref name="assigned"/>, and
        /// returns <c>true</c> when it differs from the captured current nullable callback.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasChanged(RaviaCallback<TArg>? next, out RaviaCallback<TArg>? assigned)
        {
            assigned = next;
            if (!_current.HasValue && !next.HasValue)
            {
                return false;
            }

            if (_current.HasValue != next.HasValue)
            {
                return true;
            }

            return !_current.GetValueOrDefault().Equals(next.GetValueOrDefault());
        }
    }
}
