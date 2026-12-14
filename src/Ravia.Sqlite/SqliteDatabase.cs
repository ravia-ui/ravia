using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Sqlite;

/// <summary>
/// Callback delegate receiving each stepped row in <see cref="SqliteDatabase.QueryEach"/>.
/// </summary>
public delegate void SqliteRowAction(in SqliteRowReader reader);

/// <summary>
/// State-passing callback delegate receiving each stepped row in <see cref="SqliteDatabase.QueryEach{TState}"/>
/// with zero closure allocation.
/// </summary>
public delegate void SqliteRowAction<TState>(ref TState state, in SqliteRowReader reader);

/// <summary>
/// Scoped SQLite database transaction returned by <see cref="SqliteDatabase.BeginTransaction"/>.
/// Automatically rolls back on <see cref="Dispose"/> if <see cref="Commit"/> was not called.
/// </summary>
public sealed class SqliteTransaction : IDisposable
{
    private readonly SqliteDatabase _db;
    private bool _completed;

    internal SqliteTransaction(SqliteDatabase db)
    {
        _db = db;
    }

    /// <summary>Commits the transaction and flushes coalesced table-change notifications.</summary>
    public void Commit()
    {
        if (_completed)
        {
            throw new InvalidOperationException("SqliteTransaction has already been committed or rolled back.");
        }

        bool transactionEnded = false;
        try
        {
            _db.CommitTransaction(out transactionEnded);
            _completed = true;
        }
        catch
        {
            if (transactionEnded)
            {
                _completed = true;
            }

            throw;
        }
    }

    /// <summary>Rolls back the transaction, suppressing all pending table-change notifications.</summary>
    public void Rollback()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _db.RollbackTransaction();
    }

    /// <summary>Rolls back the transaction if neither <see cref="Commit"/> nor <see cref="Rollback"/> was called.</summary>
    public void Dispose()
    {
        if (!_completed)
        {
            _completed = true;
            _db.RollbackTransaction(suppressExceptions: true);
        }
    }
}

/// <summary>
/// Thread-safe, NativeAOT-first, zero-reflection SQLite database connection with commit-consistent
/// table-keyed <see cref="IRaviaObservable"/> invalidation.
/// </summary>
/// <remarks>
/// For iOS App-Group databases shared with <c>WidgetKit</c> extensions, ensure no read cursors or
/// write transactions remain open across <c>DidEnterBackground</c> (avoiding iOS <c>0xdead10cc</c>
/// watchdog termination) and call <see cref="NotifyAllTablesChanged"/> on foreground resume
/// (<c>AppLifecycleState.Active</c>) to observe external companion writes.
/// </remarks>
public sealed unsafe partial class SqliteDatabase : IDisposable
{
    private readonly Lock _opLock = new();
    private readonly List<SqliteStatement> _trackedStatements = new();
    private readonly SqliteHookCoordinator _hooks;
    private GCHandle _hookGcHandle;
    private nint _db;
    private bool _disposed;
    private bool _inTransaction;

    private SqliteDatabase(nint db, string databasePath, SqliteOpenOptions options, bool isMemory)
    {
        _db = db;
        DatabasePath = databasePath;
        Options = options;
        _hooks = new SqliteHookCoordinator();
        _hookGcHandle = GCHandle.Alloc(_hooks);
        nint userData = GCHandle.ToIntPtr(_hookGcHandle);

        try
        {
            _ = SqliteNative.ExtendedResultCodes(_db, 1);
            if (options.BusyTimeoutMs > 0)
            {
                int busyRc = SqliteNative.BusyTimeout(_db, options.BusyTimeoutMs);
                if (busyRc != SqliteNative.SQLITE_OK)
                {
                    throw SqliteNative.CreateException(_db, busyRc, "sqlite3_busy_timeout failed");
                }
            }

            if (options.EnableForeignKeys)
            {
                ExecutePragmaLocked("PRAGMA foreign_keys = ON;"u8);
            }

            if (options.EnableWal && options.Mode != SqliteOpenMode.ReadOnly && !isMemory)
            {
                ExecutePragmaLocked("PRAGMA journal_mode = WAL;"u8);
                ExecutePragmaLocked("PRAGMA synchronous = NORMAL;"u8);
            }

            SqliteNative.UpdateHook(_db, &SqliteHookCoordinator.OnNativeUpdate, userData);
            SqliteNative.CommitHook(_db, &SqliteHookCoordinator.OnNativeCommit, userData);
            SqliteNative.RollbackHook(_db, &SqliteHookCoordinator.OnNativeRollback, userData);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Database file path or SQLite URI passed to <see cref="Open"/>.</summary>
    public string DatabasePath { get; }

    /// <summary>Effective options applied when this connection was opened.</summary>
    public SqliteOpenOptions Options { get; }

    /// <summary>Wildcard <see cref="IRaviaObservable"/> signaled whenever any table write commits on this connection.</summary>
    public SqliteTableObservable TableChanges => _hooks.WildcardObservable;

    /// <summary>Returns the ROWID of the most recent successful <c>INSERT</c> on this connection.</summary>
    public long LastInsertRowId
    {
        get
        {
            lock (_opLock)
            {
                ThrowIfDisposedLocked();
                return SqliteNative.LastInsertRowId(_db);
            }
        }
    }

    internal Lock OperationLock => _opLock;

    internal nint Handle => _db;

    /// <summary>Opens a SQLite database at <paramref name="path"/> using <paramref name="options"/> (or <see cref="SqliteOpenOptions.Default"/>).</summary>
    public static SqliteDatabase Open(string path, SqliteOpenOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        SqliteOpenOptions effective = options ?? SqliteOpenOptions.Default;
        bool isMemory = effective.Mode == SqliteOpenMode.Memory ||
            string.Equals(path, ":memory:", StringComparison.Ordinal) ||
            path.Contains("mode=memory", StringComparison.OrdinalIgnoreCase);

        int flags = SqliteNative.SQLITE_OPEN_URI | SqliteNative.SQLITE_OPEN_FULLMUTEX;
        flags |= effective.Mode switch
        {
            SqliteOpenMode.ReadOnly => SqliteNative.SQLITE_OPEN_READONLY,
            SqliteOpenMode.ReadWrite => SqliteNative.SQLITE_OPEN_READWRITE,
            SqliteOpenMode.Memory => SqliteNative.SQLITE_OPEN_READWRITE | SqliteNative.SQLITE_OPEN_CREATE | SqliteNative.SQLITE_OPEN_MEMORY,
            _ => SqliteNative.SQLITE_OPEN_READWRITE | SqliteNative.SQLITE_OPEN_CREATE,
        };

        byte[] pathUtf8 = EncodeNullTerminatedUtf8(path);
        nint db;
        int rc;
        fixed (byte* ptr = pathUtf8)
        {
            rc = SqliteNative.OpenV2(ptr, out db, flags, null);
        }

        if (rc != SqliteNative.SQLITE_OK)
        {
            SqliteException ex = SqliteNative.CreateException(db, rc, $"Failed to open SQLite database '{path}'");
            if (db != nint.Zero)
            {
                _ = SqliteNative.CloseV2(db);
            }

            throw ex;
        }

        return new SqliteDatabase(db, path, effective, isMemory);
    }

    /// <summary>Opens an in-memory SQLite database (optionally named with shared cache).</summary>
    public static SqliteDatabase OpenInMemory(string? sharedCacheName = null, SqliteOpenOptions? options = null)
    {
        SqliteOpenOptions baseOpts = options ?? SqliteOpenOptions.Default;
        SqliteOpenOptions effective = baseOpts with { Mode = SqliteOpenMode.Memory, EnableWal = false };
        string uri = string.IsNullOrWhiteSpace(sharedCacheName)
            ? ":memory:"
            : $"file:{sharedCacheName.Trim()}?mode=memory&cache=shared";
        return Open(uri, effective);
    }

    /// <summary>
    /// Opens a SQLite database inside <see cref="IAppDirectories.AppDataDirectory"/>, rejecting unsupported
    /// hosts, empty directories, or path-traversal <paramref name="fileName"/>s.
    /// </summary>
    public static SqliteDatabase OpenInAppData(
        IAppDirectories directories,
        string fileName,
        SqliteOpenOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(directories);
        string safeFile = ValidateSafeFileName(fileName);
        if (!directories.IsSupported || string.IsNullOrWhiteSpace(directories.AppDataDirectory))
        {
            throw new InvalidOperationException(
                "IAppDirectories.AppDataDirectory is unavailable on the active host. Use OpenInMemory() or provide an explicit file path.");
        }

        return OpenInResolvedDirectory(directories, directories.AppDataDirectory, safeFile, options);
    }

    /// <summary>
    /// Opens a SQLite database inside the shared companion container resolved by
    /// <see cref="IAppDirectories.GetSharedContainerPath(string)"/> (for iOS <c>WidgetKit</c> or
    /// Android <c>Glance</c>). Throws <see cref="InvalidOperationException"/> when the container is unavailable.
    /// </summary>
    public static SqliteDatabase OpenInSharedContainer(
        IAppDirectories directories,
        string groupId,
        string fileName,
        SqliteOpenOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(directories);
        string safeFile = ValidateSafeFileName(fileName);
        if (!directories.IsSupported)
        {
            throw new InvalidOperationException(
                $"Shared container for group '{groupId}' is unavailable or not entitled on the active host.");
        }

        string? containerPath = directories.GetSharedContainerPath(groupId);
        if (string.IsNullOrWhiteSpace(containerPath))
        {
            throw new InvalidOperationException(
                $"Shared container for group '{groupId}' is unavailable or not entitled on the active host.");
        }

        return OpenInResolvedDirectory(directories, containerPath, safeFile, options);
    }

    /// <summary>
    /// Attempts to open a SQLite database in the shared container for <paramref name="groupId"/>,
    /// returning <c>false</c> when the host does not support or entitle the group.
    /// </summary>
    public static bool TryOpenInSharedContainer(
        IAppDirectories directories,
        string groupId,
        string fileName,
        [NotNullWhen(true)] out SqliteDatabase? database,
        SqliteOpenOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(directories);
        string safeFile = ValidateSafeFileName(fileName);
        if (!directories.IsSupported)
        {
            database = null;
            return false;
        }

        string? containerPath = directories.GetSharedContainerPath(groupId);
        if (string.IsNullOrWhiteSpace(containerPath))
        {
            database = null;
            return false;
        }

        try
        {
            database = OpenInResolvedDirectory(directories, containerPath, safeFile, options);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException ||
            ex is SqliteException { ErrorCode: SqliteErrorCode.CantOpen or SqliteErrorCode.Perm or SqliteErrorCode.Auth })
        {
            database = null;
            return false;
        }
    }

    /// <summary>Prepares a reusable <see cref="SqliteStatement"/> tracked by this connection.</summary>
    public SqliteStatement Prepare(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        byte[] utf8 = Encoding.UTF8.GetBytes(sql);
        return Prepare(utf8);
    }

    /// <summary>Prepares a reusable <see cref="SqliteStatement"/> from UTF-8 SQL bytes.</summary>
    public SqliteStatement Prepare(ReadOnlySpan<byte> utf8Sql)
    {
        if (utf8Sql.IsEmpty)
        {
            throw new ArgumentException("SQL statement cannot be empty.", nameof(utf8Sql));
        }

        lock (_opLock)
        {
            ThrowIfDisposedLocked();
            nint stmt = PrepareSingleLocked(utf8Sql);
            var wrapped = new SqliteStatement(this, stmt);
            _trackedStatements.Add(wrapped);
            return wrapped;
        }
    }

    /// <summary>
    /// Executes one or more SQL statements (semicolon-separated when parameterless, e.g., migrations)
    /// and returns the total number of affected rows.
    /// </summary>
    public int Execute(string sql, params ReadOnlySpan<SqliteParam> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        SqliteCommitFlushSnapshot flush = default;
        int totalChanges = 0;
        bool faulted = false;

        byte[] rented = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(sql.Length) + 1);
        try
        {
            int utf8Len = Encoding.UTF8.GetBytes(sql, rented);
            rented[utf8Len] = 0;

            lock (_opLock)
            {
                ThrowIfDisposedLocked();
                bool failedUnderLock = false;
                try
                {
                    fixed (byte* basePtr = rented)
                    {
                        byte* cursor = basePtr;
                        byte* end = basePtr + utf8Len;
                        int statementIndex = 0;

                        while (cursor < end)
                        {
                            int remaining = (int)(end - cursor);
                            int prepRc = SqliteNative.PrepareV2(_db, cursor, remaining, out nint stmt, out byte* tail);
                            if (prepRc != SqliteNative.SQLITE_OK)
                            {
                                throw SqliteNative.CreateException(_db, prepRc, "sqlite3_prepare_v2 failed");
                            }

                            if (stmt == nint.Zero)
                            {
                                // Trailing whitespace or comments after ';'.
                                if (tail is null || tail <= cursor)
                                {
                                    break;
                                }

                                cursor = tail;
                                continue;
                            }

                            try
                            {
                                if (statementIndex == 0 && parameters.Length > 0)
                                {
                                    // Reject multi-statement parameterized SQL BEFORE stepping statement 0 so nothing commits partially.
                                    if (tail is not null && tail < end)
                                    {
                                        byte* probeCursor = tail;
                                        while (probeCursor < end)
                                        {
                                            int probeRem = (int)(end - probeCursor);
                                            int probeRc = SqliteNative.PrepareV2(_db, probeCursor, probeRem, out nint probeStmt, out byte* probeTail);
                                            if (probeStmt != nint.Zero)
                                            {
                                                _ = SqliteNative.Finalize(probeStmt);
                                                throw new ArgumentException(
                                                    "Parameterized Execute() supports only a single SQL statement. Use parameterless Execute() for multi-statement scripts.",
                                                    nameof(sql));
                                            }

                                            if (probeRc != SqliteNative.SQLITE_OK)
                                            {
                                                throw SqliteNative.CreateException(_db, probeRc, "sqlite3_prepare_v2 failed");
                                            }

                                            if (probeTail is null || probeTail <= probeCursor)
                                            {
                                                break;
                                            }

                                            probeCursor = probeTail;
                                        }
                                    }

                                    SqliteStatement.BindParametersLocked(stmt, _db, parameters);
                                }

                                int totalBefore = SqliteNative.TotalChanges(_db);
                                while (true)
                                {
                                    int stepRc = SqliteNative.Step(stmt);
                                    if (stepRc == SqliteNative.SQLITE_DONE)
                                    {
                                        break;
                                    }

                                    if (stepRc == SqliteNative.SQLITE_ROW)
                                    {
                                        continue;
                                    }

                                    throw SqliteNative.CreateException(_db, stepRc, "sqlite3_step failed");
                                }

                                int totalAfter = SqliteNative.TotalChanges(_db);
                                if (totalAfter != totalBefore)
                                {
                                    totalChanges += SqliteNative.Changes(_db);
                                }

                                statementIndex++;
                            }
                            finally
                            {
                                _ = SqliteNative.Finalize(stmt);
                            }

                            if (tail is null || tail <= cursor)
                            {
                                break;
                            }

                            cursor = tail;
                        }
                    }
                }
                catch
                {
                    failedUnderLock = true;
                    throw;
                }
                finally
                {
                    flush = CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: failedUnderLock);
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
            ArrayPool<byte>.Shared.Return(rented);
            FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: faulted);
        }

        return totalChanges;
    }

    /// <summary>
    /// Finalizes all remaining active prepared statements, unregisters native SQLite hooks,
    /// closes the native connection, and frees the hook <see cref="GCHandle"/>.
    /// </summary>
    public void Dispose()
    {
        lock (_opLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = _trackedStatements.Count - 1; i >= 0; i--)
            {
                _trackedStatements[i].FinalizeFromDatabaseDisposeLocked();
            }

            _trackedStatements.Clear();

            if (_db != nint.Zero)
            {
                SqliteNative.UpdateHook(_db, null, nint.Zero);
                SqliteNative.CommitHook(_db, null, nint.Zero);
                SqliteNative.RollbackHook(_db, null, nint.Zero);
                _ = SqliteNative.CloseV2(_db);
                _db = nint.Zero;
            }

            if (_hookGcHandle.IsAllocated)
            {
                _hookGcHandle.Free();
            }
        }
    }

    internal void CommitTransaction(out bool transactionEnded)
    {
        SqliteCommitFlushSnapshot flush = default;
        bool faulted = false;
        transactionEnded = false;
        try
        {
            lock (_opLock)
            {
                ThrowIfDisposedLocked();
                bool failedUnderLock = false;
                try
                {
                    ExecutePragmaLocked("COMMIT;"u8);
                }
                catch
                {
                    failedUnderLock = true;
                    throw;
                }
                finally
                {
                    _inTransaction = SqliteNative.GetAutocommit(_db) == 0;
                    transactionEnded = !_inTransaction;
                    flush = CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: failedUnderLock);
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
            FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: faulted);
        }
    }

    internal void RollbackTransaction(bool suppressExceptions = false)
    {
        lock (_opLock)
        {
            if (_disposed || _db == nint.Zero)
            {
                return;
            }

            try
            {
                if (SqliteNative.GetAutocommit(_db) == 0)
                {
                    ExecutePragmaLocked("ROLLBACK;"u8);
                }
            }
            catch when (suppressExceptions)
            {
                // Best-effort rollback during Dispose().
            }
            finally
            {
                _inTransaction = SqliteNative.GetAutocommit(_db) == 0;
                _hooks.ClearPendingLocked();
            }
        }
    }

    internal SqliteCommitFlushSnapshot CompleteStepAndCaptureFlushLocked(bool clearPendingOnAutocommit = false)
    {
        if (clearPendingOnAutocommit && _db != nint.Zero && SqliteNative.GetAutocommit(_db) != 0)
        {
            // Clear any pending dirty bits left behind by ON CONFLICT ABORT / failed autocommit statements.
            _hooks.ClearPendingLocked();
        }

        return _hooks.DrainCommittedSnapshotLocked();
    }

    internal void FlushCommittedNotificationsOutsideLock(in SqliteCommitFlushSnapshot flush, bool suppressExceptions = false)
    {
        if (!suppressExceptions)
        {
            _hooks.FlushOutsideLock(in flush);
            return;
        }

        try
        {
            _hooks.FlushOutsideLock(in flush);
        }
        catch
        {
            // Preserve the original SQLite/caller exception currently unwinding.
        }
    }

    internal void UntrackStatementLocked(SqliteStatement stmt) =>
        _ = _trackedStatements.Remove(stmt);

    private void ThrowIfDisposedLocked()
    {
        ObjectDisposedException.ThrowIf(_disposed || _db == nint.Zero, this);
    }

    private nint PrepareSingleFromStringLocked(string sql)
    {
        int maxBytes = Encoding.UTF8.GetMaxByteCount(sql.Length);
        if (maxBytes <= 1024)
        {
            Span<byte> buf = stackalloc byte[1024];
            int len = Encoding.UTF8.GetBytes(sql, buf);
            return PrepareSingleLocked(buf[..len]);
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(maxBytes);
        try
        {
            int len = Encoding.UTF8.GetBytes(sql, rented);
            return PrepareSingleLocked(rented.AsSpan(0, len));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private nint PrepareSingleLocked(ReadOnlySpan<byte> utf8Sql)
    {
        fixed (byte* ptr = utf8Sql)
        {
            int rc = SqliteNative.PrepareV2(_db, ptr, utf8Sql.Length, out nint stmt, out _);
            if (rc != SqliteNative.SQLITE_OK)
            {
                throw SqliteNative.CreateException(_db, rc, "sqlite3_prepare_v2 failed");
            }

            if (stmt == nint.Zero)
            {
                throw new SqliteException(SqliteErrorCode.Error, "SQL string did not contain an executable SQLite statement.");
            }

            return stmt;
        }
    }

    private void ExecutePragmaLocked(ReadOnlySpan<byte> utf8Sql)
    {
        nint stmt = PrepareSingleLocked(utf8Sql);
        try
        {
            while (true)
            {
                int rc = SqliteNative.Step(stmt);
                if (rc == SqliteNative.SQLITE_DONE)
                {
                    return;
                }

                if (rc == SqliteNative.SQLITE_ROW)
                {
                    continue;
                }

                throw SqliteNative.CreateException(_db, rc, "SQLite PRAGMA/transaction command failed");
            }
        }
        finally
        {
            _ = SqliteNative.Finalize(stmt);
        }
    }

    private static SqliteDatabase OpenInResolvedDirectory(
        IAppDirectories directories,
        string directoryPath,
        string safeFileName,
        SqliteOpenOptions? options)
    {
        SqliteOpenOptions effective = options ?? SqliteOpenOptions.Default;
        if (effective.Mode != SqliteOpenMode.ReadOnly)
        {
            Directory.CreateDirectory(directoryPath);
        }

        string fullPath = Path.Combine(directoryPath, safeFileName);
        SqliteDatabase db = Open(fullPath, effective);
        if (effective.ExcludeFromBackup)
        {
            _ = directories.TrySetExcludeFromBackup(fullPath, exclude: true);
        }

        return db;
    }

    private static string ValidateSafeFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        string trimmed = fileName.Trim();
        if (trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Equals(".", StringComparison.Ordinal) || trimmed.IndexOf('\0') >= 0)
        {
            throw new ArgumentException("Database fileName must be a single file name without directory separators or traversal.", nameof(fileName));
        }

        return trimmed;
    }

    private static byte[] EncodeNullTerminatedUtf8(string value)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        byte[] buffer = new byte[byteCount + 1];
        _ = Encoding.UTF8.GetBytes(value, buffer);
        buffer[byteCount] = 0;
        return buffer;
    }
}
