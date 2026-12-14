using System.Buffers.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.Sqlite;

/// <summary>
/// Stack-only, zero-GC reader over the current result row of a stepped <see cref="SqliteStatement"/>.
/// UTF-8 and BLOB spans returned by this reader are valid strictly until the statement is stepped,
/// reset, or disposed.
/// </summary>
public readonly unsafe ref struct SqliteRowReader
{
    private readonly nint _stmt;

    internal SqliteRowReader(nint stmt)
    {
        _stmt = stmt;
    }

    /// <summary>Total number of columns in the current result row.</summary>
    public int ColumnCount => SqliteNative.ColumnCount(_stmt);

    /// <summary>Returns the SQLite storage class of column <paramref name="ordinal"/>.</summary>
    public SqliteColumnType GetColumnType(int ordinal) =>
        (SqliteColumnType)SqliteNative.ColumnType(_stmt, ordinal);

    /// <summary>Returns <c>true</c> when column <paramref name="ordinal"/> is SQL <c>NULL</c>.</summary>
    public bool IsNull(int ordinal) =>
        SqliteNative.ColumnType(_stmt, ordinal) == SqliteNative.SQLITE_NULL;

    /// <summary>Reads a non-null 64-bit signed integer from column <paramref name="ordinal"/>.</summary>
    public long GetInt64(int ordinal)
    {
        ThrowIfNull(ordinal);
        return SqliteNative.ColumnInt64(_stmt, ordinal);
    }

    /// <summary>Reads a nullable 64-bit signed integer from column <paramref name="ordinal"/>.</summary>
    public long? GetNullableInt64(int ordinal) =>
        IsNull(ordinal) ? null : SqliteNative.ColumnInt64(_stmt, ordinal);

    /// <summary>Reads a non-null 32-bit signed integer from column <paramref name="ordinal"/>.</summary>
    public int GetInt32(int ordinal) => checked((int)GetInt64(ordinal));

    /// <summary>Reads a nullable 32-bit signed integer from column <paramref name="ordinal"/>.</summary>
    public int? GetNullableInt32(int ordinal) =>
        IsNull(ordinal) ? null : checked((int)SqliteNative.ColumnInt64(_stmt, ordinal));

    /// <summary>Reads a non-null 16-bit signed integer from column <paramref name="ordinal"/>.</summary>
    public short GetInt16(int ordinal) => checked((short)GetInt64(ordinal));

    /// <summary>Reads a nullable 16-bit signed integer from column <paramref name="ordinal"/>.</summary>
    public short? GetNullableInt16(int ordinal) =>
        IsNull(ordinal) ? null : checked((short)SqliteNative.ColumnInt64(_stmt, ordinal));

    /// <summary>Reads a non-null unsigned byte from column <paramref name="ordinal"/>.</summary>
    public byte GetByte(int ordinal) => checked((byte)GetInt64(ordinal));

    /// <summary>Reads a nullable unsigned byte from column <paramref name="ordinal"/>.</summary>
    public byte? GetNullableByte(int ordinal) =>
        IsNull(ordinal) ? null : checked((byte)SqliteNative.ColumnInt64(_stmt, ordinal));

    /// <summary>Reads a non-null boolean (<c>!= 0</c>) from column <paramref name="ordinal"/>.</summary>
    public bool GetBoolean(int ordinal) => GetInt64(ordinal) != 0;

    /// <summary>Reads a nullable boolean from column <paramref name="ordinal"/>.</summary>
    public bool? GetNullableBoolean(int ordinal) =>
        IsNull(ordinal) ? null : SqliteNative.ColumnInt64(_stmt, ordinal) != 0;

    /// <summary>Reads a non-null 64-bit floating-point value from column <paramref name="ordinal"/>.</summary>
    public double GetDouble(int ordinal)
    {
        ThrowIfNull(ordinal);
        return SqliteNative.ColumnDouble(_stmt, ordinal);
    }

    /// <summary>Reads a nullable 64-bit floating-point value from column <paramref name="ordinal"/>.</summary>
    public double? GetNullableDouble(int ordinal) =>
        IsNull(ordinal) ? null : SqliteNative.ColumnDouble(_stmt, ordinal);

    /// <summary>Reads a non-null 32-bit floating-point value from column <paramref name="ordinal"/>.</summary>
    public float GetSingle(int ordinal) => (float)GetDouble(ordinal);

    /// <summary>Reads a nullable 32-bit floating-point value from column <paramref name="ordinal"/>.</summary>
    public float? GetNullableSingle(int ordinal) =>
        IsNull(ordinal) ? null : (float)SqliteNative.ColumnDouble(_stmt, ordinal);

    /// <summary>
    /// Returns a zero-GC UTF-8 span over column <paramref name="ordinal"/>.
    /// Calls <c>sqlite3_column_text</c> strictly before <c>sqlite3_column_bytes</c>.
    /// Throws <see cref="SqliteException"/> when the column value is SQL <c>NULL</c>.
    /// </summary>
    public ReadOnlySpan<byte> GetUtf8Span(int ordinal)
    {
        ThrowIfNull(ordinal);
        byte* ptr = SqliteNative.ColumnText(_stmt, ordinal);
        int byteCount = SqliteNative.ColumnBytes(_stmt, ordinal);
        return ptr is null || byteCount <= 0
            ? ReadOnlySpan<byte>.Empty
            : new ReadOnlySpan<byte>(ptr, byteCount);
    }

    /// <summary>Reads a non-null UTF-16 <see cref="string"/> from column <paramref name="ordinal"/>.</summary>
    public string GetString(int ordinal)
    {
        ReadOnlySpan<byte> utf8 = GetUtf8Span(ordinal);
        return utf8.IsEmpty ? string.Empty : Encoding.UTF8.GetString(utf8);
    }

    /// <summary>Reads a nullable UTF-16 <see cref="string"/> from column <paramref name="ordinal"/>.</summary>
    public string? GetStringOrNull(int ordinal) =>
        IsNull(ordinal) ? null : GetString(ordinal);

    /// <summary>
    /// Returns a zero-GC span over a BLOB column <paramref name="ordinal"/>.
    /// Calls <c>sqlite3_column_blob</c> strictly before <c>sqlite3_column_bytes</c> and returns
    /// <see cref="ReadOnlySpan{T}.Empty"/> for non-NULL 0-byte <c>X''</c> blobs.
    /// Throws <see cref="SqliteException"/> when the column value is SQL <c>NULL</c>.
    /// </summary>
    public ReadOnlySpan<byte> GetBlobSpan(int ordinal)
    {
        ThrowIfNull(ordinal);
        byte* ptr = SqliteNative.ColumnBlob(_stmt, ordinal);
        int byteCount = SqliteNative.ColumnBytes(_stmt, ordinal);
        return ptr is null || byteCount <= 0
            ? ReadOnlySpan<byte>.Empty
            : new ReadOnlySpan<byte>(ptr, byteCount);
    }

    /// <summary>Reads a non-null <see cref="byte"/> array copy from BLOB column <paramref name="ordinal"/>.</summary>
    public byte[] GetBlob(int ordinal)
    {
        ReadOnlySpan<byte> blob = GetBlobSpan(ordinal);
        return blob.IsEmpty ? Array.Empty<byte>() : blob.ToArray();
    }

    /// <summary>Reads a nullable <see cref="byte"/> array copy from BLOB column <paramref name="ordinal"/>.</summary>
    public byte[]? GetBlobOrNull(int ordinal) =>
        IsNull(ordinal) ? null : GetBlob(ordinal);

    /// <summary>
    /// Reads a non-null <see cref="DateTimeOffset"/> from either ISO-8601 UTF-8 <c>TEXT</c>
    /// or Unix-epoch milliseconds <c>INTEGER</c>.
    /// </summary>
    public DateTimeOffset GetDateTimeOffset(int ordinal)
    {
        int type = SqliteNative.ColumnType(_stmt, ordinal);
        if (type == SqliteNative.SQLITE_NULL)
        {
            ThrowNullColumn(ordinal);
        }

        if (type == SqliteNative.SQLITE_INTEGER)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(SqliteNative.ColumnInt64(_stmt, ordinal));
        }

        ReadOnlySpan<byte> utf8 = GetUtf8Span(ordinal);
        if (Utf8Parser.TryParse(utf8, out DateTimeOffset parsedO, out int consumedO, 'O') && consumedO == utf8.Length)
        {
            return parsedO;
        }

        if (utf8.Length <= 128)
        {
            Span<char> chars = stackalloc char[128];
            int charCount = Encoding.UTF8.GetChars(utf8, chars);
            if (DateTimeOffset.TryParse(
                chars[..charCount],
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out DateTimeOffset parsed))
            {
                return parsed;
            }
        }

        throw new SqliteException(
            SqliteErrorCode.Mismatch,
            $"Column {ordinal} ('{GetColumnNameString(ordinal)}') cannot be parsed as a DateTimeOffset.");
    }

    /// <summary>Reads a nullable <see cref="DateTimeOffset"/> from column <paramref name="ordinal"/>.</summary>
    public DateTimeOffset? GetNullableDateTimeOffset(int ordinal) =>
        IsNull(ordinal) ? null : GetDateTimeOffset(ordinal);

    /// <summary>
    /// Reads a non-null <see cref="Guid"/> from either 36-char UTF-8 <c>TEXT</c> (<c>"D"</c>/<c>"N"</c>/<c>"B"</c>/<c>"P"</c>)
    /// or a 16-byte <c>BLOB</c>.
    /// </summary>
    public Guid GetGuid(int ordinal)
    {
        int type = SqliteNative.ColumnType(_stmt, ordinal);
        if (type == SqliteNative.SQLITE_NULL)
        {
            ThrowNullColumn(ordinal);
        }

        if (type == SqliteNative.SQLITE_BLOB)
        {
            ReadOnlySpan<byte> blob = GetBlobSpan(ordinal);
            if (blob.Length == 16)
            {
                return new Guid(blob);
            }

            throw new SqliteException(
                SqliteErrorCode.Mismatch,
                $"Column {ordinal} ('{GetColumnNameString(ordinal)}') BLOB length {blob.Length} cannot be read as a 16-byte Guid.");
        }

        ReadOnlySpan<byte> utf8 = GetUtf8Span(ordinal);
        if ((Utf8Parser.TryParse(utf8, out Guid g, out int consumed, 'D') && consumed == utf8.Length) ||
            (Utf8Parser.TryParse(utf8, out g, out consumed, 'N') && consumed == utf8.Length) ||
            (Utf8Parser.TryParse(utf8, out g, out consumed, 'B') && consumed == utf8.Length) ||
            (Utf8Parser.TryParse(utf8, out g, out consumed, 'P') && consumed == utf8.Length))
        {
            return g;
        }

        throw new SqliteException(
            SqliteErrorCode.Mismatch,
            $"Column {ordinal} ('{GetColumnNameString(ordinal)}') cannot be parsed as a Guid.");
    }

    /// <summary>Reads a nullable <see cref="Guid"/> from column <paramref name="ordinal"/>.</summary>
    public Guid? GetNullableGuid(int ordinal) =>
        IsNull(ordinal) ? null : GetGuid(ordinal);

    /// <summary>
    /// Finds the 0-based ordinal of <paramref name="utf8ColumnName"/> using zero-GC ASCII
    /// case-insensitive comparison, or returns <c>-1</c> if absent.
    /// </summary>
    public int GetOrdinal(ReadOnlySpan<byte> utf8ColumnName)
    {
        int count = SqliteNative.ColumnCount(_stmt);
        for (int i = 0; i < count; i++)
        {
            byte* namePtr = SqliteNative.ColumnName(_stmt, i);
            if (namePtr is null)
            {
                continue;
            }

            ReadOnlySpan<byte> colName = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(namePtr);
            if (AsciiEqualsIgnoreCase(colName, utf8ColumnName))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Resolves a required column ordinal by <paramref name="primaryUtf8"/> (with optional
    /// <paramref name="fallbackUtf8"/> such as a compile-time <c>snake_case</c> alias).
    /// Throws <see cref="SqliteException"/> when missing.
    /// </summary>
    public int GetRequiredOrdinal(ReadOnlySpan<byte> primaryUtf8, ReadOnlySpan<byte> fallbackUtf8 = default)
    {
        int ordinal = GetOrdinal(primaryUtf8);
        if (ordinal >= 0)
        {
            return ordinal;
        }

        if (!fallbackUtf8.IsEmpty)
        {
            ordinal = GetOrdinal(fallbackUtf8);
            if (ordinal >= 0)
            {
                return ordinal;
            }
        }

        string primary = Encoding.UTF8.GetString(primaryUtf8);
        string msg = fallbackUtf8.IsEmpty
            ? $"Required SQLite result column '{primary}' was not found in the query projection."
            : $"Required SQLite result column '{primary}' (or '{Encoding.UTF8.GetString(fallbackUtf8)}') was not found in the query projection.";
        throw new SqliteException(SqliteErrorCode.NotFound, msg);
    }

    private void ThrowIfNull(int ordinal)
    {
        if (SqliteNative.ColumnType(_stmt, ordinal) == SqliteNative.SQLITE_NULL)
        {
            ThrowNullColumn(ordinal);
        }
    }

    private void ThrowNullColumn(int ordinal) =>
        throw new SqliteException(
            SqliteErrorCode.Mismatch,
            $"SQLite column {ordinal} ('{GetColumnNameString(ordinal)}') contains SQL NULL for a non-nullable target.");

    private string GetColumnNameString(int ordinal)
    {
        byte* ptr = SqliteNative.ColumnName(_stmt, ordinal);
        return ptr is null ? ordinal.ToString(CultureInfo.InvariantCulture) : Marshal.PtrToStringUTF8((nint)ptr) ?? string.Empty;
    }

    internal static bool AsciiEqualsIgnoreCase(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (int i = 0; i < a.Length; i++)
        {
            byte ca = a[i];
            byte cb = b[i];
            if (ca == cb)
            {
                continue;
            }

            if (ca is >= (byte)'A' and <= (byte)'Z')
            {
                ca = (byte)(ca + 32);
            }

            if (cb is >= (byte)'A' and <= (byte)'Z')
            {
                cb = (byte)(cb + 32);
            }

            if (ca != cb)
            {
                return false;
            }
        }

        return true;
    }
}
