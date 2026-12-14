using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Ravia.Sqlite;

internal static unsafe partial class SqliteNative
{
    internal const int SQLITE_OK = 0;
    internal const int SQLITE_ROW = 100;
    internal const int SQLITE_DONE = 101;

    internal const int SQLITE_OPEN_READONLY = 0x00000001;
    internal const int SQLITE_OPEN_READWRITE = 0x00000002;
    internal const int SQLITE_OPEN_CREATE = 0x00000004;
    internal const int SQLITE_OPEN_URI = 0x00000040;
    internal const int SQLITE_OPEN_MEMORY = 0x00000080;
    internal const int SQLITE_OPEN_FULLMUTEX = 0x00010000;

    internal const int SQLITE_INTEGER = 1;
    internal const int SQLITE_FLOAT = 2;
    internal const int SQLITE_TEXT = 3;
    internal const int SQLITE_BLOB = 4;
    internal const int SQLITE_NULL = 5;

    /// <summary>SQLite transient destructor sentinel (<c>(void(*)(void*))-1</c>).</summary>
    internal static readonly nint SQLITE_TRANSIENT = (nint)(-1);

    /// <summary>Non-null, non-moving native sentinel pointer used when binding non-null 0-byte TEXT/BLOB spans so SQLite never coerces them to SQL NULL.</summary>
    internal static readonly byte* EmptySentinelPtr = (byte*)NativeMemory.AllocZeroed(1);

    static SqliteNative()
    {
        SqliteNativeResolver.EnsureRegistered();
    }

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_libversion")]
    internal static partial byte* LibVersion();

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_open_v2")]
    internal static partial int OpenV2(byte* filenameUtf8, out nint db, int flags, byte* zVfs);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_close_v2")]
    internal static partial int CloseV2(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_busy_timeout")]
    internal static partial int BusyTimeout(nint db, int ms);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_extended_result_codes")]
    internal static partial int ExtendedResultCodes(nint db, int onoff);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_errcode")]
    internal static partial int ErrCode(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_extended_errcode")]
    internal static partial int ExtendedErrCode(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_errmsg")]
    internal static partial byte* ErrMsg(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_errstr")]
    internal static partial byte* ErrStr(int rc);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_changes")]
    internal static partial int Changes(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_total_changes")]
    internal static partial int TotalChanges(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_last_insert_rowid")]
    internal static partial long LastInsertRowId(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_get_autocommit")]
    internal static partial int GetAutocommit(nint db);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_prepare_v2")]
    internal static partial int PrepareV2(nint db, byte* zSql, int nByte, out nint ppStmt, out byte* pzTail);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_finalize")]
    internal static partial int Finalize(nint stmt);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_step")]
    internal static partial int Step(nint stmt);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_reset")]
    internal static partial int Reset(nint stmt);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_clear_bindings")]
    internal static partial int ClearBindings(nint stmt);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_bind_parameter_index")]
    internal static partial int BindParameterIndex(nint stmt, byte* zNameUtf8);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_bind_null")]
    internal static partial int BindNull(nint stmt, int index);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_bind_int64")]
    internal static partial int BindInt64(nint stmt, int index, long value);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_bind_double")]
    internal static partial int BindDouble(nint stmt, int index, double value);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_bind_text")]
    internal static partial int BindText(nint stmt, int index, byte* value, int nBytes, nint destructor);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_bind_blob")]
    internal static partial int BindBlob(nint stmt, int index, byte* value, int nBytes, nint destructor);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_count")]
    internal static partial int ColumnCount(nint stmt);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_name")]
    internal static partial byte* ColumnName(nint stmt, int ordinal);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_type")]
    internal static partial int ColumnType(nint stmt, int ordinal);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_int64")]
    internal static partial long ColumnInt64(nint stmt, int ordinal);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_double")]
    internal static partial double ColumnDouble(nint stmt, int ordinal);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_text")]
    internal static partial byte* ColumnText(nint stmt, int ordinal);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_blob")]
    internal static partial byte* ColumnBlob(nint stmt, int ordinal);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_column_bytes")]
    internal static partial int ColumnBytes(nint stmt, int ordinal);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_update_hook")]
    internal static partial nint UpdateHook(
        nint db,
        delegate* unmanaged[Cdecl]<nint, int, byte*, byte*, long, void> callback,
        nint userData);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_commit_hook")]
    internal static partial nint CommitHook(
        nint db,
        delegate* unmanaged[Cdecl]<nint, int> callback,
        nint userData);

    [LibraryImport(SqliteNativeResolver.LogicalLibraryName, EntryPoint = "sqlite3_rollback_hook")]
    internal static partial nint RollbackHook(
        nint db,
        delegate* unmanaged[Cdecl]<nint, void> callback,
        nint userData);

    internal static SqliteException CreateException(nint db, int rc, string? context = null)
    {
        int ext = db != nint.Zero ? ExtendedErrCode(db) : rc;
        byte* msgPtr = db != nint.Zero ? ErrMsg(db) : ErrStr(rc);
        string nativeMsg = msgPtr is not null
            ? Marshal.PtrToStringUTF8((nint)msgPtr) ?? $"SQLite error {rc}"
            : $"SQLite error {rc}";
        string fullMessage = string.IsNullOrEmpty(context)
            ? nativeMsg
            : $"{context}: {nativeMsg} (code {rc}, ext {ext})";
        return new SqliteException(rc, ext, fullMessage);
    }
}
