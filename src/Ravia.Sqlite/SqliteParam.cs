using System.Runtime.CompilerServices;

namespace Ravia.Sqlite;

/// <summary>
/// Discriminator for <see cref="SqliteParam"/> inline tagged union values.
/// </summary>
public enum SqliteParamKind : byte
{
    /// <summary>SQL <c>NULL</c>.</summary>
    Null = 0,

    /// <summary>64-bit signed integer (<c>INTEGER</c>).</summary>
    Int64 = 1,

    /// <summary>64-bit IEEE floating-point number (<c>REAL</c>).</summary>
    Double = 2,

    /// <summary>UTF-16 managed <see cref="string"/> bound as UTF-8 <c>TEXT</c>.</summary>
    Text = 3,

    /// <summary>Pre-encoded UTF-8 byte sequence bound as <c>TEXT</c>.</summary>
    Utf8Text = 4,

    /// <summary>Raw binary payload bound as <c>BLOB</c>.</summary>
    Blob = 5,

    /// <summary><see cref="System.DateTimeOffset"/> bound at 0 B GC as UTC ISO-8601 <c>"O"</c> <c>TEXT</c>.</summary>
    DateTimeOffset = 6,

    /// <summary><see cref="System.Guid"/> bound at 0 B GC as lowercase 36-char <c>"D"</c> <c>TEXT</c>.</summary>
    Guid = 7,
}

/// <summary>
/// Zero-boxing inline tagged-union SQLite parameter value passed via <c>params ReadOnlySpan&lt;SqliteParam&gt;</c>.
/// </summary>
public readonly struct SqliteParam
{
    /// <summary>Positional SQL <c>NULL</c> parameter.</summary>
    public static SqliteParam Null => default;

    /// <summary>Optional named parameter token (e.g., <c>"@title"</c> or <c>":id"</c>), or <c>null</c> for positional binding.</summary>
    public string? Name { get; }

    /// <summary>Active tagged-union kind.</summary>
    public SqliteParamKind Kind { get; }

    internal long Int64Value { get; }
    internal double DoubleValue { get; }
    internal string? TextValue { get; }
    internal ReadOnlyMemory<byte> BytesValue { get; }
    internal DateTimeOffset DateTimeOffsetValue { get; }
    internal Guid GuidValue { get; }

    private SqliteParam(
        string? name,
        SqliteParamKind kind,
        long int64Value = 0,
        double doubleValue = 0,
        string? textValue = null,
        ReadOnlyMemory<byte> bytesValue = default,
        DateTimeOffset dateTimeOffsetValue = default,
        Guid guidValue = default)
    {
        Name = name;
        Kind = kind;
        Int64Value = int64Value;
        DoubleValue = doubleValue;
        TextValue = textValue;
        BytesValue = bytesValue;
        DateTimeOffsetValue = dateTimeOffsetValue;
        GuidValue = guidValue;
    }

    /// <summary>Creates a named SQL <c>NULL</c> parameter.</summary>
    public static SqliteParam NamedNull(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Null);
    }

    /// <summary>Creates a named boolean parameter (<c>1</c>/<c>0</c>).</summary>
    public static SqliteParam Named(string name, bool value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Int64, int64Value: value ? 1L : 0L);
    }

    /// <summary>Creates a named nullable boolean parameter.</summary>
    public static SqliteParam Named(string name, bool? value) =>
        value.HasValue ? Named(name, value.Value) : NamedNull(name);

    /// <summary>Creates a named 32-bit integer parameter.</summary>
    public static SqliteParam Named(string name, int value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Int64, int64Value: value);
    }

    /// <summary>Creates a named nullable 32-bit integer parameter.</summary>
    public static SqliteParam Named(string name, int? value) =>
        value.HasValue ? Named(name, value.Value) : NamedNull(name);

    /// <summary>Creates a named 64-bit integer parameter.</summary>
    public static SqliteParam Named(string name, long value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Int64, int64Value: value);
    }

    /// <summary>Creates a named nullable 64-bit integer parameter.</summary>
    public static SqliteParam Named(string name, long? value) =>
        value.HasValue ? Named(name, value.Value) : NamedNull(name);

    /// <summary>Creates a named 32-bit floating-point parameter.</summary>
    public static SqliteParam Named(string name, float value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Double, doubleValue: value);
    }

    /// <summary>Creates a named nullable 32-bit floating-point parameter.</summary>
    public static SqliteParam Named(string name, float? value) =>
        value.HasValue ? Named(name, value.Value) : NamedNull(name);

    /// <summary>Creates a named 64-bit floating-point parameter.</summary>
    public static SqliteParam Named(string name, double value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Double, doubleValue: value);
    }

    /// <summary>Creates a named nullable 64-bit floating-point parameter.</summary>
    public static SqliteParam Named(string name, double? value) =>
        value.HasValue ? Named(name, value.Value) : NamedNull(name);

    /// <summary>Creates a named UTF-8 text parameter (or SQL <c>NULL</c> when <paramref name="value"/> is <c>null</c>).</summary>
    public static SqliteParam Named(string name, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return value is null
            ? new SqliteParam(name, SqliteParamKind.Null)
            : new SqliteParam(name, SqliteParamKind.Text, textValue: value);
    }

    /// <summary>Creates a named binary BLOB parameter (or SQL <c>NULL</c> when <paramref name="value"/> is <c>null</c>).</summary>
    public static SqliteParam Named(string name, byte[]? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return value is null
            ? new SqliteParam(name, SqliteParamKind.Null)
            : new SqliteParam(name, SqliteParamKind.Blob, bytesValue: value);
    }

    /// <summary>Creates a named binary BLOB parameter.</summary>
    public static SqliteParam Named(string name, ReadOnlyMemory<byte> value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Blob, bytesValue: value);
    }

    /// <summary>Creates a named <see cref="DateTimeOffset"/> parameter bound as UTC ISO-8601 <c>"O"</c> text.</summary>
    public static SqliteParam Named(string name, DateTimeOffset value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.DateTimeOffset, dateTimeOffsetValue: value);
    }

    /// <summary>Creates a named nullable <see cref="DateTimeOffset"/> parameter.</summary>
    public static SqliteParam Named(string name, DateTimeOffset? value) =>
        value.HasValue ? Named(name, value.Value) : NamedNull(name);

    /// <summary>Creates a named <see cref="Guid"/> parameter bound as lowercase 36-char <c>"D"</c> text.</summary>
    public static SqliteParam Named(string name, Guid value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new SqliteParam(name, SqliteParamKind.Guid, guidValue: value);
    }

    /// <summary>Creates a named nullable <see cref="Guid"/> parameter.</summary>
    public static SqliteParam Named(string name, Guid? value) =>
        value.HasValue ? Named(name, value.Value) : NamedNull(name);

    /// <summary>Creates a pre-encoded UTF-8 <c>TEXT</c> parameter (positional or named).</summary>
    public static SqliteParam Utf8(ReadOnlyMemory<byte> utf8, string? name = null) =>
        new(name, SqliteParamKind.Utf8Text, bytesValue: utf8);

    /// <summary>
    /// Converts <paramref name="value"/> to an integer <see cref="SqliteParam"/> with zero boxing.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SqliteParam FromEnum<TEnum>(TEnum value, string? name = null)
        where TEnum : struct, Enum
    {
        long raw = EnumToInt64(value);
        return new SqliteParam(name, SqliteParamKind.Int64, int64Value: raw);
    }

    /// <summary>
    /// Converts a nullable enum <paramref name="value"/> to an integer or <c>NULL</c> <see cref="SqliteParam"/> with zero boxing.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SqliteParam FromEnum<TEnum>(TEnum? value, string? name = null)
        where TEnum : struct, Enum =>
        value.HasValue ? FromEnum(value.Value, name) : new SqliteParam(name, SqliteParamKind.Null);

    /// <summary>Implicitly converts a <see cref="bool"/> to an integer <see cref="SqliteParam"/> (<c>1</c>/<c>0</c>).</summary>
    public static implicit operator SqliteParam(bool value) =>
        new(null, SqliteParamKind.Int64, int64Value: value ? 1L : 0L);

    /// <summary>Implicitly converts a nullable <see cref="bool"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(bool? value) =>
        value.HasValue ? (SqliteParam)value.Value : Null;

    /// <summary>Implicitly converts an <see cref="int"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(int value) =>
        new(null, SqliteParamKind.Int64, int64Value: value);

    /// <summary>Implicitly converts a nullable <see cref="int"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(int? value) =>
        value.HasValue ? (SqliteParam)value.Value : Null;

    /// <summary>Implicitly converts a <see cref="long"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(long value) =>
        new(null, SqliteParamKind.Int64, int64Value: value);

    /// <summary>Implicitly converts a nullable <see cref="long"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(long? value) =>
        value.HasValue ? (SqliteParam)value.Value : Null;

    /// <summary>Implicitly converts a <see cref="float"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(float value) =>
        new(null, SqliteParamKind.Double, doubleValue: value);

    /// <summary>Implicitly converts a nullable <see cref="float"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(float? value) =>
        value.HasValue ? (SqliteParam)value.Value : Null;

    /// <summary>Implicitly converts a <see cref="double"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(double value) =>
        new(null, SqliteParamKind.Double, doubleValue: value);

    /// <summary>Implicitly converts a nullable <see cref="double"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(double? value) =>
        value.HasValue ? (SqliteParam)value.Value : Null;

    /// <summary>Implicitly converts a <see cref="string"/> (or <c>null</c>) to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(string? value) =>
        value is null ? Null : new SqliteParam(null, SqliteParamKind.Text, textValue: value);

    /// <summary>Implicitly converts a <see cref="byte"/> array (or <c>null</c>) to a BLOB <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(byte[]? value) =>
        value is null ? Null : new SqliteParam(null, SqliteParamKind.Blob, bytesValue: value);

    /// <summary>Implicitly converts a <see cref="ReadOnlyMemory{T}"/> of bytes to a BLOB <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(ReadOnlyMemory<byte> value) =>
        new(null, SqliteParamKind.Blob, bytesValue: value);

    /// <summary>Implicitly converts a <see cref="DateTimeOffset"/> to a UTC ISO-8601 <c>"O"</c> <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(DateTimeOffset value) =>
        new(null, SqliteParamKind.DateTimeOffset, dateTimeOffsetValue: value);

    /// <summary>Implicitly converts a nullable <see cref="DateTimeOffset"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(DateTimeOffset? value) =>
        value.HasValue ? (SqliteParam)value.Value : Null;

    /// <summary>Implicitly converts a <see cref="Guid"/> to a lowercase <c>"D"</c> <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(Guid value) =>
        new(null, SqliteParamKind.Guid, guidValue: value);

    /// <summary>Implicitly converts a nullable <see cref="Guid"/> to a <see cref="SqliteParam"/>.</summary>
    public static implicit operator SqliteParam(Guid? value) =>
        value.HasValue ? (SqliteParam)value.Value : Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long EnumToInt64<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        if (Unsafe.SizeOf<TEnum>() == sizeof(int))
        {
            return Type.GetTypeCode(typeof(TEnum)) == TypeCode.UInt32
                ? Unsafe.As<TEnum, uint>(ref value)
                : Unsafe.As<TEnum, int>(ref value);
        }

        if (Unsafe.SizeOf<TEnum>() == sizeof(long))
        {
            return Unsafe.As<TEnum, long>(ref value);
        }

        if (Unsafe.SizeOf<TEnum>() == sizeof(short))
        {
            return Type.GetTypeCode(typeof(TEnum)) == TypeCode.UInt16
                ? Unsafe.As<TEnum, ushort>(ref value)
                : Unsafe.As<TEnum, short>(ref value);
        }

        return Type.GetTypeCode(typeof(TEnum)) == TypeCode.SByte
            ? Unsafe.As<TEnum, sbyte>(ref value)
            : Unsafe.As<TEnum, byte>(ref value);
    }
}
