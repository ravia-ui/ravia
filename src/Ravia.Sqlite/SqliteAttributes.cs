namespace Ravia.Sqlite;

/// <summary>
/// Marks a <c>partial</c> struct, record struct, class, or record for compile-time
/// <see cref="ISqlRowReader{TSelf}"/> generation by <c>Ravia.Sqlite.Generators</c>
/// (zero runtime reflection, NativeAOT-safe).
/// </summary>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class RaviaSqlRowAttribute : Attribute
{
}

/// <summary>
/// Maps a property or positional record constructor parameter on a <see cref="RaviaSqlRowAttribute"/>
/// type to an explicit SQLite result column name (matched ASCII case-insensitively).
/// </summary>
/// <param name="name">The SQLite result column name.</param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter, Inherited = false, AllowMultiple = false)]
public sealed class RaviaSqlColumnAttribute(string name) : Attribute
{
    /// <summary>The explicit SQLite result column name.</summary>
    public string Name { get; } = name;
}

/// <summary>
/// Excludes a property or positional record parameter on a <see cref="RaviaSqlRowAttribute"/>
/// type from compile-time SQLite column mapping.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter, Inherited = false, AllowMultiple = false)]
public sealed class RaviaSqlIgnoreAttribute : Attribute
{
}

/// <summary>
/// Zero-reflection static-abstract contract implemented by source-generated
/// <see cref="RaviaSqlRowAttribute"/> types (or manual high-performance row types)
/// to resolve column ordinals once per query and materialize rows without boxing.
/// </summary>
/// <typeparam name="TSelf">The concrete row type being materialized.</typeparam>
public interface ISqlRowReader<TSelf>
    where TSelf : ISqlRowReader<TSelf>
{
    /// <summary>Number of mapped columns required by <see cref="ResolveOrdinals"/> and <see cref="ReadRow"/>.</summary>
    static abstract int ColumnCount { get; }

    /// <summary>
    /// Resolves every mapped column ordinal once per query execution into <paramref name="ordinals"/>
    /// (length &gt;= <see cref="ColumnCount"/>). Throws <see cref="SqliteException"/> when a required
    /// column is missing from the result set.
    /// </summary>
    static abstract void ResolveOrdinals(in SqliteRowReader reader, Span<int> ordinals);

    /// <summary>
    /// Materializes a single <typeparamref name="TSelf"/> row from <paramref name="reader"/>
    /// using pre-resolved <paramref name="ordinals"/>.
    /// </summary>
    static abstract TSelf ReadRow(in SqliteRowReader reader, ReadOnlySpan<int> ordinals);
}
