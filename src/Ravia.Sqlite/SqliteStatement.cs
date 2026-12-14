using System.Buffers;
using System.Buffers.Text;
using System.Text;

namespace Ravia.Sqlite;

/// <summary>
/// Prepared SQLite statement serialized on its owning <see cref="SqliteDatabase"/> connection.
/// Always uses <c>SQLITE_TRANSIENT</c> and a non-null sentinel pointer for empty TEXT/BLOB spans.
/// </summary>
public sealed unsafe class SqliteStatement : IDisposable
{
    private readonly SqliteDatabase _db;
    private nint _stmt;
    private bool _disposed;

    internal SqliteStatement(SqliteDatabase db, nint stmt)
    {
        _db = db;
        _stmt = stmt;
    }

    /// <summary>Binds SQL <c>NULL</c> to 1-based parameter <paramref name="index"/>.</summary>
    public void BindNull(int index)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            CheckBindResultLocked(SqliteNative.BindNull(_stmt, index));
        }
    }

    /// <summary>Binds a 64-bit integer to 1-based parameter <paramref name="index"/>.</summary>
    public void BindInt64(int index, long value)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            CheckBindResultLocked(SqliteNative.BindInt64(_stmt, index, value));
        }
    }

    /// <summary>Binds a boolean (<c>1</c>/<c>0</c>) to 1-based parameter <paramref name="index"/>.</summary>
    public void BindBoolean(int index, bool value) => BindInt64(index, value ? 1L : 0L);

    /// <summary>Binds a 64-bit floating-point value to 1-based parameter <paramref name="index"/>.</summary>
    public void BindDouble(int index, double value)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            CheckBindResultLocked(SqliteNative.BindDouble(_stmt, index, value));
        }
    }

    /// <summary>Binds a UTF-16 character span as UTF-8 <c>TEXT</c> (stack-allocated for short strings, 0 B GC).</summary>
    public void BindText(int index, ReadOnlySpan<char> value)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            BindTextLocked(_stmt, _db.Handle, index, value);
        }
    }

    /// <summary>Binds a pre-encoded UTF-8 byte span as <c>TEXT</c> (0 B GC; empty spans bind as <c>""</c>, never <c>NULL</c>).</summary>
    public void BindUtf8(int index, ReadOnlySpan<byte> utf8)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            BindUtf8Locked(_stmt, _db.Handle, index, utf8);
        }
    }

    /// <summary>Binds a binary span as <c>BLOB</c> (0 B GC; empty spans bind as <c>X''</c>, never <c>NULL</c>).</summary>
    public void BindBlob(int index, ReadOnlySpan<byte> blob)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            BindBlobLocked(_stmt, _db.Handle, index, blob);
        }
    }

    /// <summary>Binds a <see cref="DateTimeOffset"/> as UTC ISO-8601 <c>"O"</c> <c>TEXT</c> at 0 B GC.</summary>
    public void BindDateTimeOffset(int index, DateTimeOffset value)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            BindDateTimeOffsetLocked(_stmt, _db.Handle, index, value);
        }
    }

    /// <summary>Binds a <see cref="Guid"/> as lowercase 36-char <c>"D"</c> <c>TEXT</c> at 0 B GC.</summary>
    public void BindGuid(int index, Guid value)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            BindGuidLocked(_stmt, _db.Handle, index, value);
        }
    }

    /// <summary>Binds a <see cref="SqliteParam"/> at 1-based <paramref name="index"/> (or by <see cref="SqliteParam.Name"/> if set).</summary>
    public void BindParam(int index, in SqliteParam param)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            BindParamLocked(_stmt, _db.Handle, index, in param);
        }
    }

    /// <summary>Binds all parameters in <paramref name="parameters"/>.</summary>
    public void BindParameters(ReadOnlySpan<SqliteParam> parameters)
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            BindParametersLocked(_stmt, _db.Handle, parameters);
        }
    }

    /// <summary>
    /// Advances the statement by one step. Returns <c>true</c> when a result row is ready
    /// (<c>SQLITE_ROW</c>), or <c>false</c> when complete (<c>SQLITE_DONE</c>).
    /// Flushes committed table notifications outside the connection lock after completion.
    /// </summary>
    public bool Step()
    {
        SqliteCommitFlushSnapshot flush = default;
        bool hasRow = false;
        bool faulted = false;

        try
        {
            lock (_db.OperationLock)
            {
                ThrowIfDisposedLocked();
                int rc = SqliteNative.Step(_stmt);
                if (rc == SqliteNative.SQLITE_ROW)
                {
                    hasRow = true;
                }
                else if (rc == SqliteNative.SQLITE_DONE)
                {
                    hasRow = false;
                    flush = _db.CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: false);
                }
                else
                {
                    flush = _db.CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: true);
                    throw SqliteNative.CreateException(_db.Handle, rc, "sqlite3_step failed");
                }
            }
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            _db.FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: faulted);
        }

        return hasRow;
    }

    /// <summary>
    /// Creates a stack-only <see cref="SqliteRowReader"/> over the current stepped row.
    /// </summary>
    public SqliteRowReader GetRowReader()
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            return new SqliteRowReader(_stmt);
        }
    }

    /// <summary>Resets the prepared statement so it can be re-executed and flushes any pending committed table notifications.</summary>
    public void Reset()
    {
        SqliteCommitFlushSnapshot flush;
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            int rc = SqliteNative.Reset(_stmt);
            flush = _db.CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: rc != SqliteNative.SQLITE_OK);
        }

        _db.FlushCommittedNotificationsOutsideLock(in flush);
    }

    /// <summary>Clears all bound parameters back to SQL <c>NULL</c>.</summary>
    public void ClearBindings()
    {
        lock (_db.OperationLock)
        {
            ThrowIfDisposedLocked();
            CheckBindResultLocked(SqliteNative.ClearBindings(_stmt));
        }
    }

    /// <summary>Finalizes the native statement handle, unregisters it from the owning connection, and flushes any committed notifications.</summary>
    public void Dispose()
    {
        SqliteCommitFlushSnapshot flush;
        lock (_db.OperationLock)
        {
            if (_disposed)
            {
                return;
            }

            int rc = FinalizeLocked();
            _db.UntrackStatementLocked(this);
            flush = _db.CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: rc != SqliteNative.SQLITE_OK);
        }

        _db.FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: true);
    }

    internal void FinalizeFromDatabaseDisposeLocked()
    {
        if (_disposed)
        {
            return;
        }

        _ = FinalizeLocked();
    }

    private int FinalizeLocked()
    {
        _disposed = true;
        int rc = SqliteNative.SQLITE_OK;
        if (_stmt != nint.Zero)
        {
            rc = SqliteNative.Finalize(_stmt);
            _stmt = nint.Zero;
        }

        return rc;
    }

    private void ThrowIfDisposedLocked()
    {
        ObjectDisposedException.ThrowIf(_disposed || _stmt == nint.Zero, this);
    }

    private void CheckBindResultLocked(int rc)
    {
        if (rc != SqliteNative.SQLITE_OK)
        {
            throw SqliteNative.CreateException(_db.Handle, rc, "sqlite3_bind failed");
        }
    }

    internal static void BindParametersLocked(nint stmt, nint db, ReadOnlySpan<SqliteParam> parameters)
    {
        for (int i = 0; i < parameters.Length; i++)
        {
            BindParamLocked(stmt, db, i + 1, in parameters[i]);
        }
    }

    internal static void BindParamLocked(nint stmt, nint db, int positionalIndex, in SqliteParam param)
    {
        int index = positionalIndex;
        if (param.Name is not null)
        {
            index = ResolveNamedParameterIndexLocked(stmt, db, param.Name);
        }

        switch (param.Kind)
        {
            case SqliteParamKind.Null:
                CheckStaticBind(db, SqliteNative.BindNull(stmt, index));
                break;
            case SqliteParamKind.Int64:
                CheckStaticBind(db, SqliteNative.BindInt64(stmt, index, param.Int64Value));
                break;
            case SqliteParamKind.Double:
                CheckStaticBind(db, SqliteNative.BindDouble(stmt, index, param.DoubleValue));
                break;
            case SqliteParamKind.Text:
                BindTextLocked(stmt, db, index, param.TextValue.AsSpan());
                break;
            case SqliteParamKind.Utf8Text:
                BindUtf8Locked(stmt, db, index, param.BytesValue.Span);
                break;
            case SqliteParamKind.Blob:
                BindBlobLocked(stmt, db, index, param.BytesValue.Span);
                break;
            case SqliteParamKind.DateTimeOffset:
                BindDateTimeOffsetLocked(stmt, db, index, param.DateTimeOffsetValue);
                break;
            case SqliteParamKind.Guid:
                BindGuidLocked(stmt, db, index, param.GuidValue);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(param), param.Kind, "Unsupported SqliteParamKind.");
        }
    }

    internal static void BindTextLocked(nint stmt, nint db, int index, ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            CheckStaticBind(db, SqliteNative.BindText(stmt, index, SqliteNative.EmptySentinelPtr, 0, SqliteNative.SQLITE_TRANSIENT));
            return;
        }

        int maxBytes = Encoding.UTF8.GetMaxByteCount(value.Length);
        if (maxBytes <= 512)
        {
            Span<byte> stackBuf = stackalloc byte[512];
            int written = Encoding.UTF8.GetBytes(value, stackBuf);
            fixed (byte* ptr = stackBuf)
            {
                CheckStaticBind(db, SqliteNative.BindText(stmt, index, ptr, written, SqliteNative.SQLITE_TRANSIENT));
            }

            return;
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(maxBytes);
        try
        {
            int written = Encoding.UTF8.GetBytes(value, rented);
            fixed (byte* ptr = rented)
            {
                CheckStaticBind(db, SqliteNative.BindText(stmt, index, ptr, written, SqliteNative.SQLITE_TRANSIENT));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    internal static void BindUtf8Locked(nint stmt, nint db, int index, ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            CheckStaticBind(db, SqliteNative.BindText(stmt, index, SqliteNative.EmptySentinelPtr, 0, SqliteNative.SQLITE_TRANSIENT));
            return;
        }

        fixed (byte* ptr = utf8)
        {
            CheckStaticBind(db, SqliteNative.BindText(stmt, index, ptr, utf8.Length, SqliteNative.SQLITE_TRANSIENT));
        }
    }

    internal static void BindBlobLocked(nint stmt, nint db, int index, ReadOnlySpan<byte> blob)
    {
        if (blob.IsEmpty)
        {
            CheckStaticBind(db, SqliteNative.BindBlob(stmt, index, SqliteNative.EmptySentinelPtr, 0, SqliteNative.SQLITE_TRANSIENT));
            return;
        }

        fixed (byte* ptr = blob)
        {
            CheckStaticBind(db, SqliteNative.BindBlob(stmt, index, ptr, blob.Length, SqliteNative.SQLITE_TRANSIENT));
        }
    }

    internal static void BindDateTimeOffsetLocked(nint stmt, nint db, int index, DateTimeOffset value)
    {
        Span<byte> buf = stackalloc byte[64];
        DateTimeOffset utc = value.ToUniversalTime();
        if (!Utf8Formatter.TryFormat(utc, buf, out int written, 'O'))
        {
            throw new SqliteException(SqliteErrorCode.Internal, "Failed to format DateTimeOffset as UTC ISO-8601 UTF-8.");
        }

        fixed (byte* ptr = buf)
        {
            CheckStaticBind(db, SqliteNative.BindText(stmt, index, ptr, written, SqliteNative.SQLITE_TRANSIENT));
        }
    }

    internal static void BindGuidLocked(nint stmt, nint db, int index, Guid value)
    {
        Span<byte> buf = stackalloc byte[36];
        if (!Utf8Formatter.TryFormat(value, buf, out int written, 'D'))
        {
            throw new SqliteException(SqliteErrorCode.Internal, "Failed to format Guid as lowercase 'D' UTF-8.");
        }

        fixed (byte* ptr = buf)
        {
            CheckStaticBind(db, SqliteNative.BindText(stmt, index, ptr, written, SqliteNative.SQLITE_TRANSIENT));
        }
    }

    private static int ResolveNamedParameterIndexLocked(nint stmt, nint db, string name)
    {
        int maxBytes = Encoding.UTF8.GetMaxByteCount(name.Length) + 1;
        int index;
        if (maxBytes <= 256)
        {
            Span<byte> buf = stackalloc byte[256];
            int written = Encoding.UTF8.GetBytes(name, buf);
            buf[written] = 0;
            fixed (byte* ptr = buf)
            {
                index = SqliteNative.BindParameterIndex(stmt, ptr);
            }
        }
        else
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(maxBytes);
            try
            {
                int written = Encoding.UTF8.GetBytes(name, rented);
                rented[written] = 0;
                fixed (byte* ptr = rented)
                {
                    index = SqliteNative.BindParameterIndex(stmt, ptr);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        if (index <= 0)
        {
            throw new SqliteException(SqliteErrorCode.Range, $"Named SQLite parameter '{name}' was not found in the SQL statement.");
        }

        _ = db;
        return index;
    }

    private static void CheckStaticBind(nint db, int rc)
    {
        if (rc != SqliteNative.SQLITE_OK)
        {
            throw SqliteNative.CreateException(db, rc, "sqlite3_bind failed");
        }
    }
}
